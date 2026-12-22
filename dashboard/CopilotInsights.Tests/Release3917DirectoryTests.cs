using System.Text.RegularExpressions;
using CopilotInsights.Infrastructure;
using CopilotInsights.Pages;
using CopilotInsights.Pages.Licensing;
using Xunit;

namespace CopilotInsights.Tests;

/// <summary>
/// The directory's history read back: Licensing's Directory changes, the Person record's Directory history, the
/// function and the view they read, and the export tool. History is shown as history; no figure is counted from it.
/// </summary>
public class Release3917DirectoryTests
{
    static string Root()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "dashboard", "CopilotInsights", "Pages"))) return d.FullName;
        throw new DirectoryNotFoundException("dashboard/CopilotInsights");
    }

    static string Repo(params string[] path) => File.ReadAllText(Path.Combine([Root(), .. path])).Replace("\r\n", "\n");

    static string Source(params string[] path) => Repo(["dashboard", "CopilotInsights", .. path]);

    const string PagePath = "/licensing/directory-changes";

    static DateTime D(int day) => new(2026, 1, day);

    /* ---- What the page works out itself ---- */

    [Fact]
    public void The_kind_asked_for_is_one_of_the_views_kinds_or_none()
    {
        Assert.Equal(["Joined", "Left", "Disabled", "Enabled", "Manager", "Department", "JobTitle"], DirectoryChangesModel.Kinds);
        Assert.Equal("Left", DirectoryChangesModel.KindAsked("left"));
        Assert.Equal("JobTitle", DirectoryChangesModel.KindAsked(" jobtitle "));
        Assert.Null(DirectoryChangesModel.KindAsked(null));
        Assert.Null(DirectoryChangesModel.KindAsked(""));
        /* Anything else is every kind: the value goes to the query as a parameter, and only one of the seven ever does. */
        Assert.Null(DirectoryChangesModel.KindAsked("Left' OR 1=1 --"));
        Assert.Null(DirectoryChangesModel.KindAsked("Job title"));
    }

    [Fact]
    public void Each_kind_has_a_name_in_plain_words_shown_whole()
    {
        Assert.Equal("Enabled again", DirectoryChangesModel.KindLabel("Enabled"));
        Assert.Equal("Job title", DirectoryChangesModel.KindLabel("JobTitle"));
        Assert.Equal("Joined", DirectoryChangesModel.KindLabel("Joined"));
        Assert.Equal("Changed manager", DirectoryChangesModel.KindHeadline("Manager"));
        Assert.Equal("Changed department", DirectoryChangesModel.KindHeadline("Department"));
        Assert.Equal("Changed job title", DirectoryChangesModel.KindHeadline("JobTitle"));
        Assert.Equal("Enabled again", DirectoryChangesModel.KindHeadline("Enabled"));
        foreach (var k in DirectoryChangesModel.Kinds)
        {
            Assert.DoesNotContain("...", DirectoryChangesModel.KindHeadline(k));
            Assert.DoesNotContain('…', DirectoryChangesModel.KindHeadline(k));
        }
    }

    [Fact]
    public void The_days_covered_start_no_earlier_than_the_first_day_kept_and_run_to_the_last_day_compared()
    {
        /* The period reaches back before history began: it starts on the first day kept. */
        Assert.Equal((D(10), D(20)), DirectoryChangesModel.Window(D(1), D(20), firstKept: D(10), lastCompared: D(18)));
        /* The directory is compared on the day of the refresh, after the period's last complete day: that day is shown. */
        Assert.Equal((D(5), D(21)), DirectoryChangesModel.Window(D(5), D(20), firstKept: D(2), lastCompared: D(21)));
        /* Times of day are dropped. */
        Assert.Equal((D(5), D(20)), DirectoryChangesModel.Window(D(5).AddHours(7), D(20).AddHours(23), D(2), D(20)));
    }

    [Fact]
    public void Each_day_is_listed_newest_first_with_the_baseline_marked_and_the_days_not_compared_said()
    {
        var lines = DirectoryChangesModel.DayLines(D(1), D(5), firstKept: D(1),
            [(D(1), 100, 98, 100, 0, 0), (D(2), 101, 98, 2, 3, 1), (D(5), 100, 97, 0, 1, 1)]);
        Assert.Equal([D(5), D(4), D(3), D(2), D(1)], lines.Select(l => l.Day));
        Assert.Equal("First day kept: everyone counted as added", lines[4].Note);
        Assert.Equal(100, lines[4].Added);
        Assert.Null(lines[3].Note);
        Assert.Equal((101, 98, 2, 3, 1), (lines[3].People!.Value, lines[3].Enabled!.Value, lines[3].Added!.Value, lines[3].Changed!.Value, lines[3].Left!.Value));
        foreach (var gap in new[] { lines[1], lines[2] })
        {
            Assert.Equal("Not compared", gap.Note);
            Assert.Null(gap.People);
            Assert.Null(gap.Added);
        }
        /* A period that starts after the first day kept marks no day as the baseline. */
        Assert.DoesNotContain(DirectoryChangesModel.DayLines(D(2), D(5), D(1), [(D(2), 101, 98, 2, 3, 1)]), l => l.Note == DirectoryChangesModel.BaselineNote);
        Assert.Empty(DirectoryChangesModel.DayLines(D(6), D(5), D(1), []));
    }

    /* ---- The page ---- */

    [Fact]
    public void Directory_changes_is_a_Licensing_page_that_names_people_and_reads_the_view()
    {
        var page = Nav.Groups.Single(g => g.Persona == "Licensing").Pages.Single(p => p.Path == PagePath);
        Assert.Equal("Directory changes", page.Title);
        Assert.Equal(Roles.Licensing, page.Role);
        Assert.False(page.InPrivacy);   // privacy mode closes it, as it closes every list a role opens
        var departures = Nav.Groups.Single(g => g.Persona == "Licensing").Pages.Single(p => p.Path == "/licensing/departures");
        Assert.Equal(departures.Role, page.Role);
        Assert.NotNull(NavText.What(page));
        Assert.NotNull(Guidance.For(PagePath));

        Assert.Contains("@page \"" + PagePath + "\"", Source("Pages", "Licensing", "DirectoryChanges.cshtml"));
        var src = Source("Pages", "Licensing", "DirectoryChanges.cs");
        Assert.Contains("public override string? RequiredRole => Roles.Licensing;", src);
        Assert.DoesNotContain("AllowedInPrivacyMode", src);
        /* The changes come from the view, for the part of the organization shown, by each person's place in it today. */
        Assert.Contains("FROM dash.DirectoryChange AS dc {Ctx.PersonScope(\"dc.Upn\")}", src);
        Assert.Contains("WHERE dc.[Day] BETWEEN @from AND @to", src);
        Assert.Contains("FROM dash.DirectoryDay WHERE [Day] BETWEEN @dayFrom AND @to", src);
        /* Paged, sorted and searched in SQL, exported as CSV, the kind a parameter. */
        Assert.Contains("{pg.OrderAndPage()}", src);
        Assert.Contains("(@kind IS NULL OR c.Kind = @kind)", src);
        Assert.Contains("CsvTable = t;", src);
        Assert.Contains("CsvUrl()", src);
        /* The license is the one held on the latest day of license data. */
        Assert.Contains("SELECT MAX(DateKey) FROM bi.FactLicensedDay;", src);
        Assert.Contains("ld.DateKey = @lk", src);
    }

    [Fact]
    public void Without_the_history_the_page_says_what_to_run_and_that_nothing_earlier_can_be_read()
    {
        var src = Source("Pages", "Licensing", "DirectoryChanges.cs");
        Assert.Contains("Notice = \"The directory's history is not set up in this database yet. \" + howTo;", src);
        Assert.Contains("Notice = \"No day of the directory has been kept yet: the nightly refresh keeps the first one. \" + howTo;", src);
        Assert.Contains("Install-CopilotAudit.ps1 -Dashboard", src);
        Assert.Contains("History starts on the first day kept and cannot be read back before it.", src);
        /* The check comes before any query that names the view. */
        Assert.True(src.IndexOf("OBJECT_ID(N'dash.DirectoryChange', N'V') IS NULL", StringComparison.Ordinal) < src.IndexOf("var counts = ", StringComparison.Ordinal));
        /* Every figure says when history begins, and no error text reaches the page. */
        Assert.Contains("var began = $\"History begins on {firstKept:d MMM yyyy}", src);
        Assert.Equal(DirectoryChangesModel.Kinds.Count, Regex.Matches(src, @"\] = Tip\(""").Count);
        Assert.DoesNotContain("ex.Message", src);
        Assert.DoesNotContain("catch", src);
    }

    [Fact]
    public void The_figure_for_licenses_links_nowhere_since_no_page_shows_that_number()
    {
        var src = Source("Pages", "Licensing", "DirectoryChanges.cs");
        var at = src.IndexOf("Kpis.Add(new(\"Left or disabled, and hold a Copilot license\"", StringComparison.Ordinal);
        Assert.True(at > 0);
        var figure = src[at..src.IndexOf("if (Ctx.Root is null)", at, StringComparison.Ordinal)];
        Assert.DoesNotContain("Href", figure);
        Assert.DoesNotContain("Open(", figure);
        Assert.DoesNotContain("/licensing/leavers", src);
        /* The others open this page's own list with the kind chosen, whose row count is the figure. */
        Assert.Contains("Ctx.Url(Request.Path, extra: \"kind=\" + kd) + \"#p-changes\"", src);
    }

    /* ---- One population test ---- */

    [Fact]
    public void Only_the_two_history_views_read_the_history_and_no_count_is_taken_as_of_another_day()
    {
        var dir = Path.Combine(Root(), "dashboard", "CopilotInsights");
        var readers = Directory.EnumerateFiles(dir, "*.cs*", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
            .Where(f => File.ReadAllText(f) is var t && (t.Contains("dash.PersonHistory") || t.Contains("dash.DirectoryDay") || t.Contains("dash.DirectoryChange") || t.Contains("dash.DirectoryAsOf")))
            .Select(f => Path.GetRelativePath(dir, f).Replace('\\', '/')).Order().ToList();
        Assert.Equal(["Pages/Licensing/DirectoryChanges.cs", "Pages/PeopleReports.cs"], readers);

        /* The page counts changes and nothing else: it joins no usage, takes no enabled-today test of its own, and
           hands no figure to another page. */
        var page = Source("Pages", "Licensing", "DirectoryChanges.cs");
        foreach (var not in new[] { "EnabledJoin", "IsEnabled(", "AccountEnabled = 1", "dash.UserDay", "PerPerson(", "bi.FactInteraction", "dash.DirectoryAsOf" })
            Assert.DoesNotContain(not, page);

        /* The one test of who is counted stays where it was, in the words it had. */
        var context = Source("Infrastructure", "ReportContext.cs");
        Assert.Contains("JOIN bi.DimUser AS {alias} ON {alias}.UserKey = {userKeyExpr} AND {alias}.AccountEnabled = 1", context);
        Assert.Contains("JOIN dash.OrgClosure AS psc ON psc.AncestorUpn = @root AND psc.DescendantUpn = {upnExpr}", context);

        /* The refresh keeps the history and reads neither the function nor the view: nothing it builds is as of another day. */
        var proc = Repo("sql", "Create-CopilotDashboardProcedure.sql");
        Assert.DoesNotContain("DirectoryAsOf", proc);
        Assert.DoesNotContain("DirectoryChange", proc);
        foreach (var file in Directory.EnumerateFiles(Path.Combine(Root(), "sql"), "*.sql").Where(f => Path.GetFileName(f) != "Create-CopilotDashboardSchema.sql"))
        {
            var sql = File.ReadAllText(file);
            Assert.DoesNotContain("dash.DirectoryAsOf", sql);
            Assert.DoesNotContain("dash.DirectoryChange", sql);
        }
    }

    [Fact]
    public void A_persons_directory_history_is_shown_only_once_the_record_has_found_them()
    {
        var src = Source("Pages", "PeopleReports.cs");
        var found = src.IndexOf("if (who is null) { Notice = await NotFoundAsync(upn); return; }", StringComparison.Ordinal);
        var shown = src.IndexOf("var history = await DirectoryHistoryAsync(who.UserPrincipalName);", StringComparison.Ordinal);
        Assert.True(found > 0 && shown > found);
        /* Shown inside the folded Directory and license part, at the foot of the record. */
        Assert.True(src.IndexOf("Folded(record, history)", shown, StringComparison.Ordinal) > shown);
        /* Called once, with the sign-in the record's own query returned, never the one typed. */
        Assert.Single(Regex.Matches(src, @"DirectoryHistoryAsync\(").Where(m => !src[..m.Index].EndsWith("async Task<Panel?> ", StringComparison.Ordinal)));
        Assert.DoesNotContain("DirectoryHistoryAsync(upn)", src.Replace("async Task<Panel?> DirectoryHistoryAsync(string upn)", ""));
        var from = src.IndexOf("async Task<Panel?> DirectoryHistoryAsync(string upn)", StringComparison.Ordinal);
        var body = src[from..src.IndexOf("protected override async Task BuildAsync()", from, StringComparison.Ordinal)];
        Assert.Contains("FROM dash.PersonHistory AS h WHERE h.Upn = @upn ORDER BY h.ValidFrom DESC;", body);
        Assert.Contains("History begins on {first:d MMM yyyy}", body);
        Assert.Contains("[\"From\", \"Until\", \"In the directory\", \"Account enabled\", \"Manager\", \"Department\", \"Job title\"]", body);
        /* The record's own checks are as they were. */
        Assert.Contains("public override string? RequiredRole => Viewer?.Has(Roles.AdhocReporting) == true && !Viewer.Has(Roles.Compliance) ? Roles.AdhocReporting : Roles.Compliance;", src);
        Assert.Contains("($\"FROM bi.DimUser AS du {Ctx.Scope(\"du.UserKey\")} WHERE du.UserPrincipalName = @upn\", new { upn });", src);
    }

    /* ---- The function, the view and the tool ---- */

    [Fact]
    public void The_schema_adds_the_function_and_the_view_and_drops_nothing()
    {
        var sql = Repo("sql", "Create-CopilotDashboardSchema.sql");
        Assert.Contains("CREATE OR ALTER FUNCTION dash.DirectoryAsOf (@day DATE)\nRETURNS TABLE", sql);
        Assert.Contains("WHERE h.ValidFrom <= @day AND (h.ValidTo IS NULL OR h.ValidTo > @day);", sql);
        Assert.Contains("CREATE OR ALTER VIEW dash.DirectoryChange\nAS\nSELECT h.Upn, h.ValidFrom AS [Day], v.Kind, v.FromValue, v.ToValue", sql);
        /* Each row against the one it ended, found on the clustered key. */
        Assert.Contains("LEFT JOIN dash.PersonHistory AS p ON p.Upn = h.Upn AND p.ValidTo = h.ValidFrom", sql);
        foreach (var kind in DirectoryChangesModel.Kinds) Assert.Contains($"(N''{kind}'', CASE WHEN ", sql);
        /* The first day kept is no one's joining. */
        Assert.Contains("h.ValidFrom > (SELECT MIN(d.[Day]) FROM dash.DirectoryDay AS d)", sql);
        Assert.Contains("IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dash.PersonHistory') AND name = N'IX_DashPersonHistory_From')", sql);
        /* The tables are as they were made. */
        Assert.Contains("IF OBJECT_ID(N'dash.PersonHistory', N'U') IS NULL\n    CREATE TABLE dash.PersonHistory", sql);
        Assert.Contains("CONSTRAINT PK_DashPersonHistory PRIMARY KEY CLUSTERED (Upn, ValidFrom)", sql);
        Assert.DoesNotMatch(@"DROP\s+(TABLE|VIEW|FUNCTION|INDEX)\s+(IF EXISTS\s+)?dash\.(PersonHistory|DirectoryDay|DirectoryChange|DirectoryAsOf)", sql);
        /* The dashboard's role reads the whole dash schema, so the two need no grant of their own. */
        Assert.Contains("GRANT SELECT ON SCHEMA::dash TO CopilotInsightsApp;", Repo("sql", "Create-CopilotOperationsSchema.sql"));
    }

    [Fact]
    public void The_export_tool_only_reads_and_passes_every_value_as_a_parameter()
    {
        var path = Path.Combine(Root(), "tools", "Export-DirectoryHistory.ps1");
        var bytes = File.ReadAllBytes(path);
        Assert.DoesNotContain(bytes, b => b > 127);   // ASCII, so no byte-order mark is needed
        var raw = File.ReadAllText(path);
        Assert.DoesNotContain("\n", raw.Replace("\r\n", ""));   // CRLF throughout
        var tool = raw.Replace("\r\n", "\n");
        foreach (var p in new[] { "$SqlServer", "$Database", "[switch] $TrustServerCertificate", "[datetime] $AsOf", "[datetime] $ChangesFrom", "[datetime] $ChangesTo", "[string] $Upn", "[switch] $Summary", "[string] $OutCsv" })
            Assert.Contains(p, tool);
        Assert.DoesNotMatch(@"(?i)\b(INSERT\s+INTO|UPDATE\s+\w+\.|DELETE\s+FROM|MERGE\s+\w+\.|TRUNCATE|DROP\s+|ALTER\s+|EXEC(UTE)?\s)", tool[tool.IndexOf("#>", StringComparison.Ordinal)..]);
        Assert.Contains("$b['Integrated Security'] = $true", tool);
        Assert.Contains("FROM dash.DirectoryAsOf(@day) AS a", tool);
        Assert.Contains("FROM dash.DirectoryChange AS c", tool);
        Assert.Contains("WHERE h.Upn = @upn", tool);
        /* No value is written into a statement: the statements are fixed text, here-strings with no variable in them. */
        foreach (Match m in Regex.Matches(tool, "(?s)@\"\n(.*?)\n\"@"))
            Assert.DoesNotContain("$", m.Groups[1].Value);
        /* Placeholders only in the examples. */
        Assert.Contains(".EXAMPLE", tool);
        Assert.Contains("avery.morgan@contoso.com", tool);
        Assert.Contains("cannot be read back before it", tool);
    }
}
