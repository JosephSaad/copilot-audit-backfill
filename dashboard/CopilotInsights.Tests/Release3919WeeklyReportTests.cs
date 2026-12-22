using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using CopilotInsights.Charts;
using CopilotInsights.Data;
using CopilotInsights.Infrastructure;
using CopilotInsights.Pages;
using CopilotInsights.Pages.Weekly;
using Xunit;
using GrantRow = CopilotInsights.Infrastructure.ViewerService.GrantRow;

namespace CopilotInsights.Tests;

/// <summary>
/// The Weekly report: a section and a role of that name, the weekly Copilot email's figures for any week as they were
/// emailed (audit.WeeklyReportSnapshot) or worked out again, in the email's words, and a workbook for Excel written
/// without a library.
/// </summary>
public class Release3919WeeklyReportTests
{
    static string Repo(params string[] path)
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine([d.FullName, .. path]))) return File.ReadAllText(Path.Combine([d.FullName, .. path])).Replace("\r\n", "\n");
        throw new FileNotFoundException(string.Join('/', path));
    }

    static GrantRow Role(string role, string? pages = null, bool wide = false) => new("avery.morgan@contoso.com", "User", role, pages, wide, null);

    static GrantRow Section(string keys, bool wide = false, bool named = false) => new("avery.morgan@contoso.com", "User", Roles.Sections, null, wide, null, keys, named);

    /// <summary>A viewer as ViewerService builds one: their grants, what full administrators have besides, and the level limit (3).</summary>
    static Viewer V(int? level, bool inDirectory, params GrantRow[] grants)
    {
        var a = AccessRules.WithAdminSections(AccessRules.Resolve(grants));
        return new()
        {
            WindowsName = @"CONTOSO\avery", Upn = "avery.morgan@contoso.com", Level = level, InDirectory = inDirectory, Roles = a.Roles, AdminPaths = a.Paths,
            SectionKeys = a.Sections, OrgWideSections = a.OrgWideSections, NamedSectionKeys = a.NamedSections, OrgWideRoles = a.OrgWideRoles,
            MaxLevel = 3, Admitted = AccessRules.MayUseDashboard(level, a.Roles, 3),
        };
    }

    static bool InMenu(Viewer v) => Nav.For(v).Any(g => g.Key == Sections.WeeklyReport && g.Pages.Any(p => p.Path == Nav.WeeklyReport));

    /// <summary>
    /// Whether the page lets a viewer in, by its two gates in the order the page checks them: admitted to the dashboard (or,
    /// for a page open to administrators, any administrator), then its section granted to them.
    /// </summary>
    static bool Opens(Viewer v)
    {
        var page = (WeeklyReportModel)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(WeeklyReportModel));
        return (v.Admitted || page.OpenToAdmins && v.AnyAdmin) && Nav.SectionOpen(Nav.WeeklyReport, v);
    }

    /* ---- The section and the role ---------------------------------------------------------------------------- */

    [Fact]
    public void The_section_and_the_role_are_both_named_Weekly_report()
    {
        Assert.Contains(Roles.WeeklyReport, Roles.All);
        Assert.Equal("Weekly report", Roles.Title(Roles.WeeklyReport));
        Assert.Contains("opens no other section", Roles.Describe[Roles.WeeklyReport]);
        var s = Sections.Find(Sections.WeeklyReport)!;
        Assert.Equal("Weekly report", s.Name);
        Assert.True(s.AlwaysWide);
        Assert.True(s.Admins);
        Assert.Null(s.NamedRole);
        Assert.Equal([Sections.WeeklyReport], Sections.OfRole(Roles.WeeklyReport));
        var g = Assert.Single(Nav.Groups, g => g.Key == Sections.WeeklyReport);
        Assert.Equal("Weekly report", g.Persona);
        Assert.Equal(Roles.WeeklyReport, g.Role);
        var page = Assert.Single(g.Pages);
        Assert.Equal(("Weekly report", "/weekly-report"), (page.Title, page.Path));
        Assert.Equal(Nav.WeeklyReport, page.Path);
        /* In the reports, A to Z, given as its role in Access and in profiles, never as a section box. */
        Assert.Equal(SiteMenu.Part.Reports, SiteMenu.PartOf(g));
        Assert.True(Pages.Admin.SectionPicker.GivenAsRole(Sections.WeeklyReport));
        Assert.DoesNotContain("value=\"weekly-report\"", Pages.Admin.SectionPicker.Boxes(new HashSet<string>()));
        /* Known everywhere a role or a section must be: the database's checks, the conversion of older grants, the task that grants roles. */
        Assert.Contains("'WeeklyReport'", Repo("sql", "Create-CopilotDashboardSchema.sql"));
        Assert.Contains("(16, 'weekly-report', NULL)", Repo("sql", "Create-CopilotDashboardProcedure.sql"));
        Assert.Contains("'AdhocReporting', 'WeeklyReport', 'GlossaryManager')][string] $Role", Repo("tools", "Invoke-CopilotMaintenance.ps1"));
        Assert.Contains("offered.Add(Roles.WeeklyReport);", Repo("dashboard", "CopilotInsights", "Pages", "Admin", "Admin.cs"));
        Assert.Contains("editable.Add(Roles.WeeklyReport);", Repo("dashboard", "CopilotInsights", "Pages", "Admin", "Admin.cs"));
        Assert.Contains("r == Roles.AdhocReporting || current.Any(c => c.Role == r) || r == Roles.WeeklyReport)", Repo("dashboard", "CopilotInsights", "Pages", "Admin", "Profiles.cs"));
        /* Its page has its words in the menu, its guidance, a color, and somewhere to go next. */
        Assert.True(Guidance.For(Nav.WeeklyReport) is not null);
        Assert.True(RelatedReports.For(Nav.WeeklyReport).Count >= 2);
        Assert.Contains("body[data-section=\"weekly-report\"]", Repo("dashboard", "CopilotInsights", "wwwroot", "site.css"));
    }

    [Fact]
    public void The_role_opens_this_section_and_nothing_else()
    {
        var a = AccessRules.Resolve([Role(Roles.WeeklyReport)]);
        Assert.Equal([Roles.WeeklyReport], a.Roles);
        Assert.Equal([Sections.WeeklyReport], a.Sections);
        Assert.Equal([Sections.WeeklyReport], a.OrgWideSections);
        Assert.Empty(a.NamedSections);
        Assert.Empty(a.OrgWideRoles);
        Assert.Empty(a.Paths);
        /* It widens nothing else: not a company-wide role, and a holder's own sections stay their own team's. */
        Assert.False(AccessRules.SeesWholeOrganization(6, a.Roles));
        var both = AccessRules.Resolve([Role(Roles.WeeklyReport), Section(Sections.Adoption)]);
        Assert.Equal([Sections.WeeklyReport], both.OrgWideSections);
        /* Granted alone, to someone outside the dashboard's levels and outside the directory: the one section, the one page. */
        foreach (var inDirectory in new[] { true, false })
        {
            var v = V(7, inDirectory, Role(Roles.WeeklyReport));
            Assert.True(v.Admitted);
            var menu = Nav.For(v);
            var g = Assert.Single(menu);
            Assert.Equal(Sections.WeeklyReport, g.Key);
            Assert.Equal([Nav.WeeklyReport], g.Pages.Select(p => p.Path));
            Assert.True(Nav.SectionOpen(Nav.WeeklyReport, v));
            /* It sees the whole company there, and only there. */
            Assert.True(v.ForSection(Sections.WeeklyReport).OrgWide);
            Assert.False(v.OrgWide);
            Assert.False(v.ForSection(Sections.Adoption).OrgWide);
            foreach (var other in Sections.Keys.Where(k => k != Sections.WeeklyReport)) Assert.False(v.Sees(other));
        }
    }

    [Fact]
    public void Without_the_role_the_section_is_not_in_the_menu_and_its_address_is_refused()
    {
        /* Every other section, for the whole company with the named lists, Company-wide access and Ad hoc reporting: not this one. */
        var others = string.Join(",", Sections.Keys.Where(k => k != Sections.WeeklyReport));
        var v = V(1, true, Section(others, true, true), Role(Roles.Organization), Role(Roles.AdhocReporting), Role(Roles.Licensing));
        Assert.False(v.Sees(Sections.WeeklyReport));
        Assert.False(InMenu(v));
        Assert.False(Nav.SectionOpen(Nav.WeeklyReport, v));
        /* So the page refuses it, as every section page does, naming the section. */
        Assert.Contains("if (!shared && !Nav.SectionOpen(Request.Path, Viewer, HiddenReports) && Nav.SectionOf(Request.Path) is { Key: not null } g)", Repo("dashboard", "CopilotInsights", "Pages", "InsightsPage.cs"));
        Assert.Equal(Sections.WeeklyReport, Nav.SectionOf(Nav.WeeklyReport)?.Key);
        /* Turned off in Admin › Reports shown, it is gone even with the role. */
        var holder = V(5, true, Role(Roles.WeeklyReport));
        Assert.False(Nav.SectionOpen(Nav.WeeklyReport, holder, new HashSet<string>([Nav.WeeklyReport], StringComparer.OrdinalIgnoreCase)));
    }

    [Fact]
    public void Administrators_see_it_too_and_a_limited_administrator_does_not()
    {
        var admin = V(2, true, Role(Roles.Admin));
        Assert.True(admin.Sees(Sections.WeeklyReport));
        Assert.True(InMenu(admin));
        Assert.True(Nav.SectionOpen(Nav.WeeklyReport, admin));
        /* What an administrator has besides their grants, added where every viewer is built. */
        Assert.Contains("access = AccessRules.WithAdminSections(access);", Repo("dashboard", "CopilotInsights", "Infrastructure", "Viewer.cs"));
        /* An Admin grant limited to some Admin pages is not a full administrator. */
        var limited = V(2, true, Role(Roles.Admin, "/admin/health"));
        Assert.False(limited.Sees(Sections.WeeklyReport));
        Assert.False(InMenu(limited));
        /* Admin alone admits no one outside the levels, so the menu of an administrator outside them is the Admin pages, as
           before; the page is open to administrators, so a full administrator outside the levels still opens it. */
        var outside = V(7, true, Role(Roles.Admin));
        Assert.False(outside.Admitted);
        Assert.False(InMenu(outside));
        Assert.True(Opens(outside));
        Assert.True(Opens(admin));
        /* An Admin grant limited to some Admin pages opens it neither inside the levels nor outside them. */
        Assert.False(Opens(limited));
        Assert.False(Opens(V(7, true, Role(Roles.Admin, "/admin/health"))));
        /* Nor does anyone else outside the levels without the role; the role holder inside them does. */
        Assert.False(Opens(V(7, true, Role(Roles.Organization))));
        Assert.True(Opens(V(2, true, Role(Roles.WeeklyReport))));
        /* The page's gate, as the page declares it. */
        Assert.Contains("public override bool OpenToAdmins => true;", Repo("dashboard", "CopilotInsights", "Pages", "Weekly", "WeeklyReport.cs"));
        /* And no one else gets it from the administrators' rule. */
        Assert.DoesNotContain(Sections.WeeklyReport, AccessRules.WithAdminSections(AccessRules.Resolve([Role(Roles.Organization)])).Sections);
        Assert.Equal([Sections.WeeklyReport], Sections.All.Where(s => s.Admins).Select(s => s.Key));
    }

    /* ---- The email's words --------------------------------------------------------------------------------- */

    [Fact]
    public void The_page_shows_the_emails_numbers_whatever_their_size()
    {
        /* The email shows every count as it is, so the page does too: one person outside their group is "1 person". */
        var m = Meta(groups: new(2026, 11, 26), m365Outside: 1, chatOutside: 12);
        var notes = WeeklyEmail.WeekNotes(m, Weeks());
        Assert.Equal("1 person active with a license was not found among the members of the Copilot license group, so is not among its people given Copilot.", notes[0]);
        Assert.Equal("12 people active without a license were not found among the members of the Copilot Chat group, so are not among its people given Copilot.", notes[1]);
        Assert.Contains(("This week", notes[0]), WeeklyEmail.Notes(m, Weeks()));
        var table = Table();
        table[1].WeekChat = 4;
        var html = WeeklyReportModel.EmailTable(new WeeklyFigures(Meta(), table, Weeks(2), 13, null));
        Assert.Contains("<td class=\"num\">4</td>", html);
        Assert.DoesNotContain("Fewer than", html);
        /* Nothing on the page, in its charts or in its files holds a count back. */
        var page = Repo("dashboard", "CopilotInsights", "Pages", "Weekly", "WeeklyReport.cs");
        foreach (var gone in new[] { "MinGroupSize", "AtMin", "HeldBack", "heldNote" }) Assert.DoesNotContain(gone, page);
        Assert.DoesNotContain("Fewer than", Repo("dashboard", "CopilotInsights", "Data", "WeeklyEmail.cs"));
    }

    /* ---- The page and the email, from the same result sets ----------------------------------------------------- */

    /// <summary>
    /// One emailed week (tests/WeeklyEmail.fixture.json): its three result sets, and what the email showed, read from the
    /// email. Test-WeeklyReport.ps1 holds the script to the same Expected.
    /// </summary>
    static System.Text.Json.JsonElement Fixture() => System.Text.Json.JsonDocument.Parse(Repo("tests", "WeeklyEmail.fixture.json")).RootElement;

    /// <summary>
    /// The fixture's week three ways: "worked out" from its result sets as the page works a week out today (no copy, the
    /// rows named in the email's words); "kept now", kept by a send in the email's words now, with its words; "kept
    /// before", kept by the send that went in the words the email used then (the fixture's own rows), with those words.
    /// </summary>
    static WeeklyFigures FromFixture(System.Text.Json.JsonElement x, string how)
    {
        var e = x.GetProperty(how == "kept before" ? "ExpectedBefore" : "Expected");
        var words = how == "worked out" ? null
            : WeeklyEmail.WordsFrom(e.GetProperty("Line").GetString(), e.GetProperty("Notes").GetRawText(), e.GetProperty("Warnings").GetRawText(), "[]", "Sent");
        var f = WeeklyEmail.FromSnapshot(x.GetProperty("WeekJson").GetRawText(), x.GetProperty("TableJson").GetRawText(), x.GetProperty("WeeksJson").GetRawText(),
            x.GetProperty("Weeks").GetInt32(), new DateTime(2026, 12, 7, 13, 0, 0), words);
        return how switch
        {
            "worked out" => f with { Table = WeeklyEmail.Named(f.Table), StoredUtc = null },
            "kept now" => f with { Table = WeeklyEmail.Named(f.Table) },
            _ => f,
        };
    }

    static string Plain(string html) => System.Net.WebUtility.HtmlDecode(Regex.Replace(
        Regex.Replace(html, "<button[^>]*>.*?</button>|<span class=\"print-only print-note\">.*?</span>", ""), "<[^>]+>", "")).Trim();

    [Theory]
    [InlineData("worked out")]
    [InlineData("kept now")]
    [InlineData("kept before")]
    public void The_page_shows_what_the_email_showed_from_the_same_result_sets(string how)
    {
        /* Worked out (the words written from the figures) or kept (the words as the email said them): the same either way.
           A week kept in the words the email used before is shown in those words, as it went: history is not rewritten. */
        var x = Fixture();
        var e = x.GetProperty(how == "kept before" ? "ExpectedBefore" : "Expected");
        var f = FromFixture(x, how);
        var words = WeeklyEmail.WordingOf(f);
        Assert.Same(how == "kept before" ? WeeklyEmail.Before : WeeklyEmail.Now, words);
        Assert.Equal(words.Title, e.GetProperty("Title").GetString());
        Assert.Equal(e.GetProperty("WeekOf").GetString(), "Week of " + f.Meta.WeekLabel);
        Assert.Equal(e.GetProperty("Warnings").EnumerateArray().Select(w => w.GetString()!), WeeklyEmail.WarningsOf(f));
        Assert.Equal(e.GetProperty("Line").GetString(), WeeklyEmail.LineOf(f));
        Assert.Equal(e.GetProperty("Notes").EnumerateArray().Select(n => (n.GetProperty("Label").GetString()!, n.GetProperty("Text").GetString()!)), WeeklyEmail.NotesOf(f));
        /* The table, cell by cell: an empty corner, the week, the two columns, the four figures as the email writes them. */
        var html = WeeklyReportModel.EmailTable(f);
        var rows = Regex.Matches(html, "<tr>(.*?)</tr>").Select(r => Regex.Matches(r.Groups[1].Value, "<t[hd][^>]*>(.*?)</t[hd]>").Select(c => Plain(c.Groups[1].Value)).ToList()).ToList();
        var want = e.GetProperty("Table").EnumerateArray().Select(r => r.EnumerateArray().Select(c => c.GetString()!).ToList()).ToList();
        Assert.Equal(want.Count, rows.Count);
        for (var i = 0; i < want.Count; i++) Assert.Equal(want[i], rows[i]);
        /* The workbook: the Summary line and the Weekly sheet's rows, value by value. */
        using var zip = new ZipArchive(new MemoryStream(WeeklyReportModel.Workbook(f, DateTime.UtcNow)), ZipArchiveMode.Read);
        Assert.Equal(e.GetProperty("SummaryB12").GetString(), Cell(Part(zip, "xl/worksheets/sheet1.xml"), "B12"));
        var weekly = Part(zip, "xl/worksheets/sheet2.xml");
        var r0 = 2;
        foreach (var row in e.GetProperty("Weekly").EnumerateArray())
        {
            var c = 1;
            foreach (var v in row.EnumerateArray())
            {
                var got = Cell(weekly, Xlsx.Ref(r0, c));
                var expected = v.ValueKind switch
                {
                    System.Text.Json.JsonValueKind.Null => null,
                    System.Text.Json.JsonValueKind.Number => v.GetInt64().ToString(System.Globalization.CultureInfo.InvariantCulture),
                    _ when c is 2 or 3 => DateTime.ParseExact(v.GetString()!, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture).ToOADate().ToString("R", System.Globalization.CultureInfo.InvariantCulture),
                    _ => v.GetString(),
                };
                Assert.True(expected == got, $"Weekly {Xlsx.Ref(r0, c)}: {expected} / {got}");
                c++;
            }
            r0++;
        }
        /* The charts: each axis's top and step as the email works them out, every week labeled, the legend in the email's order, the last week's value bold. */
        foreach (var (key, title, prefix, names) in new[] { ("Chat", words.ChatChartTitle, "Chat", (words.ChatSeries[0], words.ChatSeries[1], words.ChatSeries[2])),
                                                            ("M365", words.M365ChartTitle, "M365", (words.M365Series[0], words.M365Series[1], words.M365Series[2])) })
        {
            var c = e.GetProperty("Charts").GetProperty(key);
            double? D(long? v) => v is { } n ? n : null;
            Func<WeeklyPoint, long?> en = prefix == "Chat" ? w => w.ChatEnabled : w => w.M365Enabled, ac = prefix == "Chat" ? w => w.ChatActive : w => w.M365Active, at = prefix == "Chat" ? w => w.ChatActions : w => w.M365Actions;
            var svg = Chart.EmailCombo(f.Weeks.Select(w => w.WeekLabel).ToList(), new(names.Item1, f.Weeks.Select(w => D(en(w))).ToList(), 1), new(names.Item2, f.Weeks.Select(w => D(ac(w))).ToList(), 2),
                new(names.Item3, f.Weeks.Select(w => D(at(w))).ToList(), 3), title, words.UsersAxis, words.ActionsAxis, WeeklyEmail.WeekAxis).Value!;
            Assert.Equal(c.GetProperty("Title").GetString(), title);
            static List<string> Ticks(string svg, string cls) => Regex.Matches(svg, $"<text class=\"tick {cls}\"[^>]*>([^<]*)</text>").Select(m => System.Net.WebUtility.HtmlDecode(m.Groups[1].Value)).ToList();
            static string N0(double v) => v.ToString("#,##0", System.Globalization.CultureInfo.InvariantCulture);
            Assert.Equal(Enumerable.Range(0, 6).Select(k => N0(c.GetProperty("Step").GetDouble() * k)), Ticks(svg, "yl"));
            Assert.Equal(Enumerable.Range(0, 6).Select(k => N0(c.GetProperty("Step2").GetDouble() * k)), Ticks(svg, "yr"));
            Assert.Equal(c.GetProperty("X").EnumerateArray().Select(v => v.GetString()!), Ticks(svg, "xl"));
            var legend = Regex.Matches(svg, "<span><i class=\"sw\"[^>]*></i>([^<]*)</span>").Select(m => m.Groups[1].Value);
            Assert.Equal(c.GetProperty("Legend").EnumerateArray().Select(v => v.GetString()!), legend);
            var last = c.GetProperty("Last").EnumerateArray().ToList();
            for (var s = 0; s < 3; s++)
            {
                var label = Regex.Match(svg, $"<text class=\"plabel last\" data-s=\"{s}\"[^>]*?(?: font-weight=\"(\\d+)\")? font-size=\"([\\d.]+)\">([^<]*)</text>");
                if (last[s].ValueKind == System.Text.Json.JsonValueKind.Null) { Assert.False(label.Success); continue; }
                Assert.Equal(N0(last[s][0].GetDouble()), label.Groups[3].Value);
                Assert.Equal(last[s][1].GetBoolean(), label.Groups[1].Value == "700");
                Assert.Equal(last[s][2].GetDouble(), double.Parse(label.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture));
            }
            var (top, step, top2, step2) = WeeklyEmail.Scale(f.Weeks.Select(w => D(en(w))), f.Weeks.Select(w => D(ac(w))), f.Weeks.Select(w => D(at(w))));
            Assert.Equal((c.GetProperty("Top").GetDouble(), c.GetProperty("Step").GetDouble(), c.GetProperty("Top2").GetDouble(), c.GetProperty("Step2").GetDouble()), (top, step, top2, step2));
        }
    }

    [Fact]
    public void The_axis_tops_are_the_emails()
    {
        /* Get-NiceMax: 1, 2, 2.5, 5 or 10 times a power of ten at or above the value; 10 for none. */
        Assert.Equal(10, WeeklyEmail.NiceMax(0));
        Assert.Equal(1000, WeeklyEmail.NiceMax(1000));
        Assert.Equal(2500, WeeklyEmail.NiceMax(2001));
        Assert.Equal(5000, WeeklyEmail.NiceMax(2501));
        Assert.Equal(10000, WeeklyEmail.NiceMax(5001));
        Assert.Equal(0.5, WeeklyEmail.NiceMax(0.42));
        Assert.Equal((2500, 500, 50000, 10000), WeeklyEmail.Scale([2000, null], [1500], [30000]));
        var chart = Body(Script(), "New-WeeklyChartPng");
        Assert.Contains("$yMax = Get-NiceMax ([math]::Max($enabledMax, $activeMax) * 1.12)", chart);
        Assert.Contains("$y2Max = Get-NiceMax ($actionsMax * 1.55)", chart);
        Assert.Contains("foreach ($m in 1, 2, 2.5, 5, 10) { if ($m * $p -ge $Value) { return $m * $p } }", Body(Script(), "Get-NiceMax"));
        /* The email's colors, the same as the page's chart. */
        foreach (var c in new[] { Chart.EmailNavy, Chart.EmailOrange, Chart.EmailAreaFill, Chart.EmailAreaEdge }) Assert.Contains($"'{c}'", Script());
        Assert.Contains("$sArea.Color = & $col $script:Palette.AreaFill 190", chart);
    }


    static string Script() => Repo("tools", "Send-CopilotWeeklyReport.ps1");

    static string Body(string script, string function)
    {
        var at = script.IndexOf("function " + function + " {", StringComparison.Ordinal);
        Assert.True(at >= 0, function);
        var next = script.IndexOf("\nfunction ", at + 10, StringComparison.Ordinal);
        return script[at..(next < 0 ? script.Length : next)];
    }

    static WeeklyMeta Meta(bool all = false, bool? estimated = false, DateTime? groups = null, bool complete = true, long? m365Outside = null, long? chatOutside = null) => new()
    {
        WeekStart = new(2026, 11, 21), WeekEnding = new(2026, 11, 27), WeekLabel = "11/21 - 11/27/2026", DataThrough = new(2026, 12, 3), DataComplete = complete,
        GroupsCounted = groups, GroupCount = all ? "All" : "Enabled", M365Group = "CopilotLicenseGroup", M365Estimated = estimated, GroupsFirstCounted = new(2026, 10, 1),
        ChatGroup = "CopilotChatGroup", ReportingTimeZone = "Eastern Standard Time", M365OutsideGroup = m365Outside, ChatOutsideGroup = chatOutside,
    };

    static List<WeeklyMetric> Table(long? m365Enabled = 2655, long? chatEnabled = 812) =>
    [
        new() { SortOrder = 1, Metric = "People given Copilot", WeekM365 = m365Enabled, WeekChat = chatEnabled },
        new() { SortOrder = 2, Metric = "Active users", WeekM365 = 1900, WeekChat = 199 },
        new() { SortOrder = 3, Metric = "Interactions", WeekM365 = 27905, WeekChat = 1623 },
        new() { SortOrder = 4, Metric = "Security flags", WeekM365 = 50, WeekChat = 1 },
    ];

    static List<WeeklyPoint> Weeks(int n = 3, bool estimated = false) =>
        [.. Enumerable.Range(0, n).Select(i => new WeeklyPoint
        {
            WeekEnding = new DateTime(2026, 11, 27).AddDays(-7 * (n - 1 - i)), WeekStart = new DateTime(2026, 11, 21).AddDays(-7 * (n - 1 - i)),
            WeekLabel = new DateTime(2026, 11, 21).AddDays(-7 * (n - 1 - i)).ToString("M/d", System.Globalization.CultureInfo.InvariantCulture),
            M365Enabled = 2600 + i, M365Active = 1800 + i, M365Actions = 27000 + i, M365Signals = 40 + i,
            ChatEnabled = i == 0 ? null : 800 + i, ChatActive = 190 + i, ChatActions = 1500 + i, ChatSignals = i, M365Estimated = estimated && i == 0,
        })];

    [Fact]
    public void The_line_under_the_table_says_what_the_email_says()
    {
        Assert.Equal("Users leave out disabled accounts. Interactions and flags count all use in the week.", WeeklyEmail.Line(Meta(), Table()));
        Assert.Equal("Users include disabled accounts and people who have left. Interactions and flags count all use in the week.", WeeklyEmail.Line(Meta(all: true), Table()));
        Assert.EndsWith(" People given Copilot with a license is an estimate this week, and without a license was not counted.", WeeklyEmail.Line(Meta(estimated: true), Table(chatEnabled: null)));
        Assert.EndsWith(" People given Copilot with a license is an estimate this week.", WeeklyEmail.Line(Meta(estimated: true), Table()));
        Assert.EndsWith(" People given Copilot was not counted this week.", WeeklyEmail.Line(Meta(), Table(null, null)));
        Assert.EndsWith(" People given Copilot without a license was not counted this week.", WeeklyEmail.Line(Meta(), Table(chatEnabled: null)));
        Assert.EndsWith(" People given Copilot with a license was not counted this week.", WeeklyEmail.Line(Meta(), Table(m365Enabled: null)));
        Assert.Null(WeeklyEmail.Warning(Meta()));
        Assert.Equal("The data reaches 12/3/2026 so far, so the last days of the week may be low.", WeeklyEmail.Warning(Meta(complete: false)));
        /* Every piece is the script's, word for word. */
        var line = Body(Script(), "Get-ReportLine");
        foreach (var piece in new[] { "'Users include disabled accounts and people who have left.'", "'Users leave out disabled accounts.'", "' Interactions and flags count all use in the week.'",
                                      "\" People given Copilot with a license is an estimate this week", "', and without a license was not counted'", "' People given Copilot was not counted this week.'",
                                      "\" People given Copilot $(if ($noChat) { 'without' } else { 'with' }) a license was not counted this week.\"" })
            Assert.Contains(piece, line);
        Assert.Contains("$warnings.Add(\"The data reaches $through so far, so the last days of the week may be low.\")", Script());
        Assert.Contains("Title = 'Copilot use and security'", Body(Script(), "Get-ReportWord"));
        Assert.Equal("2,655", WeeklyEmail.Count(2655));
        Assert.Equal("\u2013", WeeklyEmail.Count(null));
    }

    [Fact]
    public void The_notes_are_the_workbooks_notes_word_for_word()
    {
        var notes = WeeklyEmail.Notes(Meta(groups: new(2026, 11, 26), m365Outside: 1, chatOutside: 12), Weeks(3, estimated: true));
        Assert.Equal(["Week", "With a license", "Without a license", "Who is counted", "People given Copilot", "Active users", "Interactions", "Security flags", "Data through", "Source", "This week", "This week", "This week"],
            notes.Select(n => n.Label));
        var script = Script();
        var book = Body(script, "Get-ReportNoteRow") + Body(script, "New-ReportWorkbook");
        /* The fixed sentences, as the script writes them. */
        foreach (var (label, text) in notes.Take(10))
        {
            if (label is "Week" or "People given Copilot" or "Data through" or "Active users") continue;   // these carry the week's own values
            Assert.Contains($"'{text.Replace("'", "''")}'", book);
        }
        Assert.Contains("Saturday 00:00 to Friday 23:59:59.9999 in the reporting time zone (Eastern Standard Time): the weeks the dashboard and Power BI model use.", notes[0].Text);
        Assert.StartsWith("The members of the directory group that gives Microsoft 365 Copilot, or Copilot Chat, counted on the week's last day. In this report: the members whose directory account is enabled of each column's group (With a license: CopilotLicenseGroup; Without a license: CopilotChatGroup; named on the dashboard, Admin > Directory quality,", notes[4].Text);
        Assert.Contains("(counted on 11/26/2026). Group members, not license holders. Blank for a week before the groups were counted.", notes[4].Text);
        Assert.Equal("12/3/2026. Data is complete when it reaches the Monday after the week: True.", notes[8].Text);
        Assert.Equal("People given Copilot with a license is estimated for 1 of the weeks shown (the directory groups were first counted on 10/1/2026), from the people holding a Copilot license on each week's last day. Without a license it has no such history and is blank for those weeks.", notes[10].Text);
        Assert.Equal("1 person active with a license was not found among the members of the Copilot license group, so is not among its people given Copilot.", notes[11].Text);
        Assert.Equal("12 people active without a license were not found among the members of the Copilot Chat group, so are not among its people given Copilot.", notes[12].Text);
        var note = Body(script, "Get-ReportNote");
        Assert.Contains("from the people holding a Copilot license on each week's last day. Without a license it has no such history and is blank for those weeks.", note);
        Assert.Contains("'People given Copilot was not counted this week: the nightly directory load counts the two groups named on the dashboard (Admin > Directory quality) or in copilot-audit.settings.psd1, from the night they are set.'", note);
        Assert.Contains("not found among the members of $($o[1]), so", note);
        /* The week's ungrouped note, and none estimated where the week's figure with a license is the license holders. */
        Assert.Contains("People given Copilot was not counted this week: the nightly directory load", WeeklyEmail.WeekNotes(Meta(groups: null), Weeks()).Single());
        Assert.Empty(WeeklyEmail.WeekNotes(Meta(estimated: true, groups: null, m365Outside: 5), Weeks()));
        /* The email's words, the Weekly sheet's headers and the charts' names, as the script's Get-ReportWord has them. */
        var words = Body(script, "Get-ReportWord");
        var now = WeeklyEmail.Now;
        foreach (var t in new[] { now.Title, now.M365, now.Chat, now.ChatChartTitle, now.M365ChartTitle, now.UsersAxis, now.ActionsAxis, WeeklyEmail.TermsLink }
                     .Concat(now.Metrics).Concat(now.ChatSeries).Concat(now.M365Series).Concat(now.WeeklyHeaders))
            Assert.Contains($"'{t}'", words);
        Assert.Contains("$heads = $words.WeeklyHeaders", book);
        Assert.Contains("'" + WeeklyEmail.WeekAxis + "'", Body(script, "New-WeeklyChartPng"));
        Assert.Contains("$area.AxisY.Title = (Get-ReportWord).PeopleAxis", Body(script, "New-WeeklyChartPng"));
        Assert.Contains("$area.AxisY2.Title = (Get-ReportWord).InteractionsAxis", Body(script, "New-WeeklyChartPng"));
        Assert.Contains("'Estimated from licenses'", book);
        Assert.Contains("'AD group'", book);
        Assert.Contains("'How the figures are counted'", book);
        Assert.Contains("' The Notes sheet says how each figure is counted.'", book);
    }

    [Fact]
    public void The_week_first_shown_is_the_one_the_last_email_covered()
    {
        /* Yesterday back to a Friday, in the reporting time zone. */
        Assert.Equal(new DateTime(2026, 12, 18), WeeklyEmail.ScriptWeek(new DateTime(2026, 12, 21)));   // a Monday
        Assert.Equal(new DateTime(2026, 12, 11), WeeklyEmail.ScriptWeek(new DateTime(2026, 12, 18)));   // a Friday: the week before
        Assert.Equal(new DateTime(2026, 12, 18), WeeklyEmail.ScriptWeek(new DateTime(2026, 12, 19)));   // a Saturday: the week just ended
        Assert.Contains("$week = $nowLocal.Date.AddDays(-1)\n        while ($week.DayOfWeek -ne [DayOfWeek]::Friday) { $week = $week.AddDays(-1) }", Script());
        /* Every Friday from the first day of data to the week the email would send today, even past the data, newest
           first, and every week sent; none after the week it would send. */
        var weeks = WeeklyReportModel.Offered(new DateTime(2026, 11, 3), new DateTime(2026, 12, 3), new DateTime(2026, 12, 18), [new DateTime(2026, 10, 23), new DateTime(2026, 12, 25), new DateTime(2026, 11, 26)]);
        Assert.Equal([new DateTime(2026, 12, 18), new DateTime(2026, 12, 11), new DateTime(2026, 12, 4), new DateTime(2026, 11, 27), new DateTime(2026, 11, 20), new DateTime(2026, 11, 13), new DateTime(2026, 11, 6), new DateTime(2026, 10, 23)], weeks);
        Assert.Empty(WeeklyReportModel.Offered(null, null, new DateTime(2026, 12, 18), []));
        /* First shown: the week the last email covered; before any, the week the email would send today. */
        Assert.Equal(new DateTime(2026, 11, 20), WeeklyReportModel.DefaultWeek(weeks, [(new DateTime(2026, 11, 13), "Sent"), (new DateTime(2026, 11, 20), "Sent"), (new DateTime(2026, 11, 27), "Failed")], new DateTime(2026, 12, 18)));
        Assert.Equal(new DateTime(2026, 12, 18), WeeklyReportModel.DefaultWeek(weeks, [(new DateTime(2026, 11, 27), "Failed")], new DateTime(2026, 12, 18)));
        Assert.Equal(new DateTime(2026, 12, 18), WeeklyReportModel.DefaultWeek(weeks, [], new DateTime(2026, 12, 18)));
        Assert.Equal("11/21 \u2013 11/27/2026", WeeklyReportModel.Label(new DateTime(2026, 11, 27)));
    }

    /* ---- As emailed, or worked out again ------------------------------------------------------------------- */

    [Fact]
    public void A_week_kept_when_it_was_emailed_is_shown_from_its_copy_and_any_other_is_worked_out_and_says_so()
    {
        /* One short line, with its information beside it; a week emailed without a copy says it may differ from that email. */
        Assert.Equal("Worked out from today's data, so it may differ from the email sent for this week.", WeeklyEmail.WorkedOutSent);
        Assert.Equal((WeeklyEmail.WorkedOutSent, WeeklyEmail.WorkedOutSentTip), WeeklyReportModel.SourceNote(false, "Sent", null));
        Assert.Contains("Send-CopilotWeeklyReport.ps1 -ImportKept", WeeklyEmail.WorkedOutSentTip);
        Assert.Equal("Worked out from today's data: this week was not emailed.", WeeklyReportModel.SourceNote(false, null, null).Text);
        Assert.Equal(WeeklyEmail.WorkedOutNotSent, WeeklyReportModel.SourceNote(false, "Failed", null).Text);
        Assert.Equal(("As emailed on 2026-11-24 08:02 Eastern Time.", WeeklyEmail.KeptTip), WeeklyReportModel.SourceNote(true, "Sent", "on 2026-11-24 08:02 Eastern Time"));
        Assert.Equal(WeeklyEmail.KeptFromWorkbookTip, WeeklyReportModel.SourceNote(true, "Sent", null, "Workbook").Tip);
        var source = Repo("dashboard", "CopilotInsights", "Pages", "Weekly", "WeeklyReport.cs");
        Assert.Contains("weekly-source\\\" role=\\\"status\\\">{Beside(l.Source.Text, l.Source.Tip)}</p>", source);
        /* The words kept with a copy are read back as the script writes them, and none means the copy has none. */
        var words = WeeklyEmail.WordsFrom("The line.", "[{\"Label\":\"Week\",\"Text\":\"A week.\"}]", "[\"A notice.\"]",
            "[{\"Quote\":\"It helps.\",\"Who\":\"A colleague\",\"Detail\":\"Word\"}]", "Sent")!;
        Assert.Equal("The line.", words.Line);
        Assert.Equal([("Week", "A week.")], words.Notes!);
        Assert.Equal(["A notice."], words.Warnings!);
        Assert.Equal(new WeeklyStory("It helps.", "A colleague", "Word"), words.Stories!.Single());
        Assert.Null(WeeklyEmail.WordsFrom(null, null, null, null, null));
        Assert.Null(WeeklyEmail.WordsFrom("x", null, null, null, "Workbook")!.Stories);
        /* The copy is read back whole, as the script writes it (ConvertTo-ReportJson): never mixed with today's figures. */
        var f = WeeklyEmail.FromSnapshot(
            "[{\"WeekStart\":\"2026-11-21\",\"WeekEnding\":\"2026-11-27\",\"WeekLabel\":\"11/21 - 11/27/2026\",\"DataThrough\":\"2026-12-03\",\"DataComplete\":true,\"GroupsCounted\":null,\"GroupCount\":\"Enabled\",\"M365Group\":null,\"M365Estimated\":true,\"GroupsFirstCounted\":null,\"ChatGroup\":null,\"ReportingTimeZone\":\"Eastern Standard Time\",\"M365OutsideGroup\":null,\"ChatOutsideGroup\":null}]",
            "[{\"SortOrder\":2,\"Metric\":\"Active Users\",\"WeekM365\":1900,\"WeekChat\":199},{\"SortOrder\":1,\"Metric\":\"Number of Users Enabled\",\"WeekM365\":2655,\"WeekChat\":null}]",
            "[{\"WeekStart\":\"2026-11-21\",\"WeekEnding\":\"2026-11-27\",\"WeekLabel\":\"11/21\",\"WeekRange\":\"11/21-11/27\",\"M365Enabled\":2655,\"M365Active\":1900,\"M365Actions\":27905,\"M365Signals\":50,\"ChatEnabled\":null,\"ChatActive\":199,\"ChatActions\":1623,\"ChatSignals\":1,\"M365Estimated\":1}," +
            "{\"WeekStart\":\"2026-11-14\",\"WeekEnding\":\"2026-11-20\",\"WeekLabel\":\"11/14\",\"WeekRange\":\"11/14-11/20\",\"M365Enabled\":2664,\"M365Active\":1861,\"M365Actions\":27897,\"M365Signals\":49,\"ChatEnabled\":null,\"ChatActive\":204,\"ChatActions\":1597,\"ChatSignals\":0,\"M365Estimated\":0}]",
            13, new DateTime(2026, 11, 24, 13, 2, 0));
        Assert.True(f.Stored);
        Assert.Equal(13, f.WeeksShown);
        Assert.Equal(new DateTime(2026, 11, 27), f.Meta.WeekEnding);
        Assert.True(f.Meta.DataComplete);
        Assert.True(WeeklyEmail.Estimated(f.Meta));
        Assert.Equal([1, 2], f.Table.Select(r => r.SortOrder));
        Assert.Null(f.Table[0].WeekChat);
        Assert.Equal([new DateTime(2026, 11, 20), new DateTime(2026, 11, 27)], f.Weeks.Select(w => w.WeekEnding));
        Assert.True(f.Weeks[1].M365Estimated);
        Assert.False(f.Weeks[0].M365Estimated);
        Assert.Throws<FormatException>(() => WeeklyEmail.FromSnapshot("[]", "[]", "[]", 13, DateTime.UtcNow));
        Assert.ThrowsAny<System.Text.Json.JsonException>(() => WeeklyEmail.FromSnapshot("[{", "[]", "[]", 13, DateTime.UtcNow));
        /* The page reads the copy when the week has one, and runs the procedure only when it has none (or cannot be read). */
        var page = Repo("dashboard", "CopilotInsights", "Pages", "Weekly", "WeeklyReport.cs");
        var kept = page.IndexOf("if (keptBy.ContainsKey(week))", StringComparison.Ordinal);
        var worked = page.IndexOf("if (figures is null)", StringComparison.Ordinal);
        var exec = page.IndexOf("EXEC bi.usp_WeeklyCopilotReport", StringComparison.Ordinal);
        Assert.True(kept > 0 && kept < worked && worked < exec);
        Assert.Contains("using (QueryCache.Off())", page);
        /* Every view and every file is in the audit log. */
        Assert.Contains("await S.Audit.WriteAsync(Viewer, \"Export\", Request.Path, Ctx.ScopeLabel, $\"xlsx week=", page);
        Assert.DoesNotContain("override async Task<IActionResult> OnGetAsync", page);   // the page view is written by InsightsPage
        Assert.DoesNotContain("override async Task<IActionResult> OnGetCsvAsync", page);
    }

    /* ---- The script keeps what it sent ------------------------------------------------------------------- */

    [Fact]
    public void Only_the_scheduled_send_keeps_the_copy_after_it_is_recorded_as_sent()
    {
        var s = Script();
        var preview = s.IndexOf("    if ($Preview) {\n        $fileRefs", StringComparison.Ordinal);
        var failed = s.IndexOf("Set-SendRecord -Connection $conn -Week $week -Status 'Failed'", StringComparison.Ordinal);
        var sent = s.IndexOf("Set-SendRecord -Connection $conn -Week $week -Status 'Sent'", StringComparison.Ordinal);
        var keep = s.IndexOf("if (Test-SnapshotWanted -Preview ([bool] $Preview) -To $To -Sent ($keepRecord -and -not $alreadySent) -Scheduled ([bool] $Scheduled)) {", StringComparison.Ordinal);
        var save = s.IndexOf("$kept = Save-ReportSnapshot -Connection $conn -Week $week -Data $ds", StringComparison.Ordinal);
        var email = s.IndexOf("Save-ReportEmail -Connection $conn -Week $week -Html (ConvertTo-InlineEmail -Html $html -Images $cidFiles) -KeepExisting", StringComparison.Ordinal);
        Assert.True(preview > 0 && preview < failed && failed < sent && sent < keep && keep < save && save < email, $"{preview} {failed} {sent} {keep} {save} {email}");
        Assert.Contains("$keepRecord = -not $To", s);
        /* Only the scheduled run that went and was recorded as the week's first send: never a preview, a test to other
           addresses, a -Force resend or another run by hand; and never over a copy already kept. */
        Assert.Contains("$Sent -and $Scheduled -and -not $Preview -and -not @($To | Where-Object { $_ }).Count", Body(s, "Test-SnapshotWanted"));
        Assert.Contains("-HasCharts ([bool] $images.Count) -HasWorkbook ([bool] $workbook) -KeepExisting", s);
        /* A copy that cannot be kept is a warning, after the week is already marked sent: it never sends again. */
        Assert.Contains("catch { Write-ReportLog \"The figures sent were not kept for the dashboard, which works the week out again from the data instead: $($_.Exception.Message)\" 'WARN' }", s);
        var store = Body(s, "Save-ReportSnapshot");
        Assert.Contains("MERGE audit.WeeklyReportSnapshot WITH (HOLDLOCK) AS t", store);
        Assert.Contains("OBJECT_ID(N'audit.WeeklyReportSnapshot', N'U') IS NULL", store);
        /* Windows PowerShell 5.1, plain ASCII. */
        Assert.StartsWith("#Requires -Version 5.1", s);
        Assert.DoesNotMatch("[^\\x00-\\x7F]", s);
        Assert.Contains("also keeps\n    the figures it was made from in audit.WeeklyReportSnapshot", s);
    }

    [Fact]
    public void A_test_a_resend_or_a_run_by_hand_writes_its_own_folder_and_never_changes_the_send_of_record()
    {
        var s = Script();
        Assert.Contains("$runKind = if ($Preview) { 'preview' } elseif ($To) { 'test' } elseif ($alreadySent) { 'resend' } elseif ($Scheduled) { 'scheduled' } else { 'manual' }", s);
        Assert.Contains("elseif ($To -or $alreadySent -or -not $Scheduled) {", s);
        Assert.Contains("(Join-Path $stamp (\"$runKind-\" + (Get-Date).ToString('yyyyMMdd-HHmmss'", s);
        /* A resend leaves the week's status, tries, time, recipients and how it counted as the scheduled send left them. */
        var record = Body(s, "Set-SendRecord");
        Assert.True(record.IndexOf("if ($Resend) {", StringComparison.Ordinal) < record.IndexOf("MERGE", StringComparison.Ordinal));
        Assert.Contains("'UPDATE audit.WeeklyReportSend SET ResentUtc = SYSUTCDATETIME() WHERE WeekEnding = @w;'", record);
        Assert.Contains("-Scheduled ([bool] $Scheduled) -Resend:$alreadySent", s);
        /* Each email says which run sent it, and only the send of record is logged as "sent to". */
        Assert.Contains("$msg.Headers.Add('X-Copilot-Weekly-Run', $Run)", s);
        Assert.Contains("test sent to $who (-To; not recorded, nothing kept).", s);
        /* -ImportKept takes only the scheduled send's files or email, and says how to save the email when they are gone. */
        var import = Body(s, "Import-KeptReport");
        Assert.Contains("Get-ScheduledSend -Week $week -Record $record -LogPath $LogPath", import);
        Assert.Contains("run -ImportKept -Email <file.eml>", import);
        Assert.Contains("$eml.SentUtc -gt $send.Utc.AddSeconds(1)", import);
        Assert.Contains("[Alias('IncludeDisabledUsers')]", s);
    }

    [Fact]
    public void A_week_kept_as_its_email_is_shown_in_a_locked_frame_that_names_no_one_in_privacy_mode()
    {
        foreach (var part in new[] { "default-src 'none'", "img-src data:", "frame-ancestors 'self'", "form-action 'none'", "base-uri 'none'", "sandbox" })
            Assert.Contains(part, WeeklyEmail.EmailPolicy);
        Assert.DoesNotContain("script", WeeklyEmail.EmailPolicy);
        var story = "<div style=\"margin:0 0 10px 0;\">Saved me an hour.<div style=\"font-size:12px;color:#5A6B7B;padding:4px 0 0 0;\">\u2014 Avery Morgan \u00b7 Finance</div></div>";
        var masked = WeeklyEmail.WithoutNames(story);
        Assert.DoesNotContain("Avery", masked);
        Assert.Contains("\u2014 a colleague</div></div>", masked);
        Assert.Equal(WeeklyEmail.KeptEmailTip, WeeklyReportModel.SourceNote(true, "Sent", null, "Email").Tip);
        var page = Repo("dashboard", "CopilotInsights", "Pages", "Weekly", "WeeklyReport.cs");
        Assert.Contains("<iframe class=\\\"weekly-frame\\\" sandbox src=", page);
        Assert.Contains("Response.Headers.ContentSecurityPolicy = WeeklyEmail.EmailPolicy;", page);
        Assert.Contains("if (PrivacyMode) html = WeeklyEmail.WithoutNames(html);", page);
        Assert.Contains("await S.Audit.WriteAsync(Viewer, \"View\", Request.Path, Ctx.ScopeLabel, $\"email week={week:yyyy-MM-dd}\");", page);
    }

    [Fact]
    public void A_week_worked_out_counts_the_way_the_emails_were_last_sent()
    {
        DateTime W(string d) => DateTime.Parse(d, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Null(WeeklyReportModel.CountedAs([], []));
        Assert.Equal("All", WeeklyReportModel.CountedAs([(W("2026-11-27"), "Sent", "All"), (W("2026-12-04"), "Failed", "Enabled")], []));
        Assert.Equal("Enabled", WeeklyReportModel.CountedAs([(W("2026-11-27"), "Sent", "All")], [(W("2026-12-04"), "Enabled")]));
        Assert.Equal("All", WeeklyReportModel.CountedAs([(W("2026-12-04"), "Sent", null), (W("2026-11-27"), "Sent", "All")], []));
        Assert.Null(WeeklyReportModel.CountedAs([(W("2026-12-04"), "Sent", "Everyone")], []));
    }

    [Fact]
    public void The_schema_keeps_the_email_and_how_and_by_which_run_each_week_was_sent()
    {
        var sql = Repo("sql", "Create-WeeklyReport.sql");
        Assert.Contains("IF OBJECT_ID(N'audit.WeeklyReportEmail', N'U') IS NULL\n    CREATE TABLE audit.WeeklyReportEmail", sql);
        foreach (var (table, column, type) in new[] { ("WeeklyReportSnapshot", "HasCharts", "BIT"), ("WeeklyReportSnapshot", "HasWorkbook", "BIT"),
                                                     ("WeeklyReportSend", "GroupCount", "VARCHAR(8)"), ("WeeklyReportSend", "Scheduled", "BIT"), ("WeeklyReportSend", "ResentUtc", "DATETIME2(0)") })
            Assert.Contains($"IF COL_LENGTH(N'audit.{table}', N'{column}') IS NULL\n    ALTER TABLE audit.{table} ADD {column} {type} NULL;", sql);
        Assert.Contains("(N'WeeklyReportEmail')", Repo("sql", "Create-CopilotOperationsSchema.sql"));
        var schema = Repo("docs", "SCHEMA.md");
        Assert.Contains("### audit.WeeklyReportEmail", schema);
        foreach (var c in new[] { "`HasCharts`", "`HasWorkbook`", "`GroupCount`", "`Scheduled`", "`ResentUtc`" }) Assert.Contains(c, schema);
    }

    [Fact]
    public void The_procedure_reads_the_interactions_once_and_keeps_no_table_of_everyones_weeks()
    {
        /* The page works a week out with the procedure the email runs, so it stays set-based: the trend's weeks summed
           in one statement, the license holders read with one pass over the people, and the reported week's people
           kept only when a group's members are listed for the footnote. */
        var sql = Repo("sql", "Create-WeeklyReport.sql");
        var proc = sql[sql.IndexOf("CREATE OR ALTER PROCEDURE bi.usp_WeeklyCopilotReport", StringComparison.Ordinal)..];
        Assert.DoesNotContain("#use", proc);
        Assert.Equal(2, Regex.Matches(proc, @"FROM bi\.FactInteraction AS f").Count);
        Assert.Contains("WHERE DateKey >= @rangeKey);", proc);
        Assert.Contains("GROUP BY p.WeekEnding, p.IsLic;", proc);
        Assert.Contains("LEFT JOIN #act AS l ON l.WeekEnding = w.WeekEnding AND l.IsLic = 1", proc);
        Assert.Contains("INNER LOOP JOIN bi.FactLicensedDay AS ld ON ld.DateKey = k.DateKey", proc);
        Assert.Contains("LEFT HASH JOIN bi.DimUser AS u ON u.UserKey = ld.UserKey", proc);
        Assert.Contains("IF @m365Listed = 1 OR @chatListed = 1", proc);
        Assert.Contains("WHERE f.DateKey BETWEEN @startKey AND @endKey", proc);
        /* No per-week subquery over a temporary table. */
        Assert.DoesNotMatch(@"\(SELECT COUNT\(\*\) FROM #\w+ AS u WHERE u\.WeekEnding = w\.WeekEnding", proc);
    }

    [Fact]
    public void The_copy_has_its_table_and_the_dashboard_may_read_it()
    {
        var sql = Repo("sql", "Create-WeeklyReport.sql");
        Assert.Contains("IF OBJECT_ID(N'audit.WeeklyReportSnapshot', N'U') IS NULL\n    CREATE TABLE audit.WeeklyReportSnapshot", sql);
        foreach (var c in new[] { "WeekEnding   DATE           NOT NULL CONSTRAINT PK_WeeklyReportSnapshot PRIMARY KEY", "GroupCount   VARCHAR(8)     NOT NULL", "Weeks        INT            NOT NULL",
                                  "WeekJson     NVARCHAR(MAX)  NOT NULL", "TableJson    NVARCHAR(MAX)  NOT NULL", "WeeksJson    NVARCHAR(MAX)  NOT NULL", "StoredUtc    DATETIME2(0)   NOT NULL" })
            Assert.Contains(c, sql);
        Assert.DoesNotContain("DROP TABLE", sql);
        /* The email's words, added to a table from before them, each nullable. */
        foreach (var c in new[] { "LineText", "NotesJson", "WarningsJson", "StoriesJson", "Source" })
            Assert.Contains($"IF COL_LENGTH(N'audit.WeeklyReportSnapshot', N'{c}') IS NULL\n    ALTER TABLE audit.WeeklyReportSnapshot ADD {c} ", sql);
        var grants = Repo("sql", "Create-CopilotOperationsSchema.sql");
        Assert.Contains("(N'WeeklyReportSnapshot')", grants);
        Assert.Contains("GRANT EXECUTE ON bi.usp_WeeklyCopilotReport TO CopilotInsightsApp;", grants);
        Assert.Contains("### audit.WeeklyReportSnapshot", Repo("docs", "SCHEMA.md"));
    }

    /* ---- The workbook for Excel ---------------------------------------------------------------------------- */

    static XDocument Part(ZipArchive zip, string name)
    {
        var e = zip.GetEntry(name);
        Assert.True(e is not null, name);
        using var s = e!.Open();
        return XDocument.Load(s);
    }

    static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    static readonly XNamespace Pkg = "http://schemas.openxmlformats.org/package/2006/relationships";

    static string? Cell(XDocument sheet, string at)
    {
        var c = sheet.Descendants(Main + "c").FirstOrDefault(x => (string?)x.Attribute("r") == at);
        return c is null ? null : (string?)c.Attribute("t") == "inlineStr" ? string.Concat(c.Descendants(Main + "t").Select(t => t.Value)) : c.Element(Main + "v")?.Value;
    }

    [Fact]
    public void The_download_is_a_valid_workbook_with_the_email_workbooks_three_sheets()
    {
        var f = new WeeklyFigures(Meta(m365Outside: 3), Table(), Weeks(13), 13, null);
        var bytes = WeeklyReportModel.Workbook(f, new DateTime(2026, 12, 21, 9, 0, 0, DateTimeKind.Utc));
        using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        /* Every part is well-formed XML, and every part the package names is there with its content type. */
        foreach (var e in zip.Entries) { using var s = e.Open(); XDocument.Load(s); }
        var types = Part(zip, "[Content_Types].xml");
        XNamespace ct = "http://schemas.openxmlformats.org/package/2006/content-types";
        var overrides = types.Root!.Elements(ct + "Override").Select(o => (string)o.Attribute("PartName")!.Value).ToList();
        foreach (var p in overrides) Assert.NotNull(zip.GetEntry(p.TrimStart('/')));
        Assert.Contains(types.Root!.Elements(ct + "Default"), d => (string?)d.Attribute("Extension") == "rels");
        var rels = Part(zip, "_rels/.rels");
        Assert.Contains(rels.Root!.Elements(Pkg + "Relationship"), r => (string?)r.Attribute("Target") == "xl/workbook.xml" && ((string?)r.Attribute("Type"))!.EndsWith("/officeDocument"));
        var book = Part(zip, "xl/workbook.xml");
        var sheets = book.Descendants(Main + "sheet").ToList();
        Assert.Equal(["Summary", "Weekly", "Notes"], sheets.Select(s => (string)s.Attribute("name")!));
        var bookRels = Part(zip, "xl/_rels/workbook.xml.rels").Root!.Elements(Pkg + "Relationship").ToDictionary(r => (string)r.Attribute("Id")!, r => (string)r.Attribute("Target")!);
        var parts = sheets.Select(s => Part(zip, "xl/" + bookRels[(string)s.Attribute(R + "id")!])).ToList();
        Assert.Contains(bookRels.Values, v => v == "styles.xml");
        /* No charts and no drawings: the help says so. */
        Assert.DoesNotContain(zip.Entries, e => e.FullName.Contains("chart", StringComparison.OrdinalIgnoreCase) || e.FullName.Contains("drawing", StringComparison.OrdinalIgnoreCase));

        /* Summary: the email's table, as the email workbook lays it out. */
        var summary = parts[0];
        Assert.Equal(WeeklyEmail.Title, Cell(summary, "B2"));
        Assert.Equal("Week of 11/21 - 11/27/2026", Cell(summary, "B3"));
        Assert.Equal("Week of 11/21 - 11/27/2026", Cell(summary, "C5"));
        Assert.Equal(("With a license", "Without a license"), (Cell(summary, "C6"), Cell(summary, "D6")));
        Assert.Equal(["People given Copilot", "Active users", "Interactions", "Security flags"], new[] { "B7", "B8", "B9", "B10" }.Select(a => Cell(summary, a)));
        Assert.Equal(("2655", "812"), (Cell(summary, "C7"), Cell(summary, "D7")));
        Assert.Equal(WeeklyEmail.Line(f.Meta, f.Table) + " The Notes sheet says how each figure is counted.", Cell(summary, "B12"));
        Assert.Equal(["C5:D5", "B5:B6", "B12:D12"], summary.Descendants(Main + "mergeCell").Select(m => (string)m.Attribute("ref")!));

        /* Weekly: the workbook's twelve headers, one row a week, dates as dates and counts as numbers, frozen at B2. */
        var weekly = parts[1];
        Assert.Equal(WeeklyEmail.WeeklyHeaders, Enumerable.Range(1, 12).Select(c => Cell(weekly, Xlsx.Ref(1, c))));
        Assert.Equal(14, weekly.Descendants(Main + "row").Count());
        Assert.Equal(new DateTime(2026, 11, 21).ToOADate().ToString("R", System.Globalization.CultureInfo.InvariantCulture), Cell(weekly, "B14"));
        Assert.Equal("2612", Cell(weekly, "D14"));
        Assert.Null(Cell(weekly, "H2"));   // no Copilot Chat count that week: an empty cell
        Assert.Equal("AD group", Cell(weekly, "L2"));
        Assert.Equal("B2", (string?)weekly.Descendants(Main + "pane").Single().Attribute("topLeftCell"));

        /* Notes: how the figures are counted, then this week's notes. */
        var notes = parts[2];
        Assert.Equal("How the figures are counted", Cell(notes, "A1"));
        var expected = WeeklyEmail.Notes(f.Meta, f.Weeks);
        for (var i = 0; i < expected.Count; i++)
        {
            Assert.Equal(expected[i].Label, Cell(notes, $"A{i + 3}"));
            Assert.Equal(expected[i].Text, Cell(notes, $"B{i + 3}"));
        }

        /* The styles: a date format and the count format, and every cell's style is one that exists. */
        var styles = Part(zip, "xl/styles.xml");
        Assert.Contains(styles.Descendants(Main + "numFmt"), n => (string?)n.Attribute("formatCode") == "m/d/yyyy");
        var xfs = styles.Root!.Element(Main + "cellXfs")!.Elements(Main + "xf").Count();
        Assert.Equal(Enum.GetValues<XlsxStyle>().Length, xfs);
        Assert.Equal(xfs, int.Parse((string)styles.Root!.Element(Main + "cellXfs")!.Attribute("count")!));
        foreach (var c in parts.SelectMany(p => p.Descendants(Main + "c")))
            if (c.Attribute("s") is { } s) Assert.InRange(int.Parse(s.Value), 0, xfs - 1);
        /* Text that would break XML is escaped or left out. */
        using var odd = new ZipArchive(new MemoryStream(Xlsx.Write([new XlsxSheet("Odd").Set(1, 1, "a < b & \"c\" \u0001 > d")])), ZipArchiveMode.Read);
        Assert.Equal("a < b & \"c\"  > d", Cell(Part(odd, "xl/worksheets/sheet1.xml"), "A1"));
        Assert.Throws<ArgumentException>(() => Xlsx.Write([new XlsxSheet("a/b")]));
        Assert.Throws<ArgumentException>(() => Xlsx.Write([new XlsxSheet("Same"), new XlsxSheet("same")]));
        Assert.Equal("AB5", Xlsx.Ref(5, 28));
        Assert.Equal("XFD1", Xlsx.Ref(1, 16384));
    }

    [Fact]
    public void The_download_has_the_email_workbooks_values_and_words()
    {
        var table = Table();
        table[1].WeekChat = 4;
        var f = new WeeklyFigures(Meta(), table, Weeks(2), 13, null);
        using var zip = new ZipArchive(new MemoryStream(WeeklyReportModel.Workbook(f, DateTime.UtcNow)), ZipArchiveMode.Read);
        var summary = Part(zip, "xl/worksheets/sheet1.xml");
        Assert.Equal("4", Cell(summary, "D8"));
        Assert.Equal(WeeklyEmail.Line(f.Meta, f.Table) + " The Notes sheet says how each figure is counted.", Cell(summary, "B12"));
        /* A kept copy's words are the ones written, not written again. */
        var kept = f with { StoredUtc = DateTime.UtcNow, Words = new("The line as sent.", [("Week", "As sent.")], [], [], "Sent") };
        using var zip2 = new ZipArchive(new MemoryStream(WeeklyReportModel.Workbook(kept, DateTime.UtcNow)), ZipArchiveMode.Read);
        Assert.Equal("The line as sent. The Notes sheet says how each figure is counted.", Cell(Part(zip2, "xl/worksheets/sheet1.xml"), "B12"));
        Assert.Equal(("Week", "As sent."), (Cell(Part(zip2, "xl/worksheets/sheet3.xml"), "A3"), Cell(Part(zip2, "xl/worksheets/sheet3.xml"), "B3")));
        Assert.Null(Cell(Part(zip2, "xl/worksheets/sheet3.xml"), "A4"));
    }

    /* ---- The charts ---------------------------------------------------------------------------------------- */

    [Fact]
    public void The_charts_have_users_on_the_left_and_actions_taken_on_the_right()
    {
        var s = WeeklyEmail.Now.ChatSeries;
        var html = Chart.EmailCombo(["11/7", "11/14", "11/21"], new(s[0], [null, 820, 830], 1), new(s[1], [190, null, 199], 2),
            new(s[2], [1500, 1597, 1623], 3), WeeklyEmail.ChatChartTitle, WeeklyEmail.UsersAxis, WeeklyEmail.ActionsAxis, WeeklyEmail.WeekAxis).Value!;
        Assert.Contains("<svg class=\"chart email-chart\"", html);
        Assert.Contains(">People</text>", html);
        Assert.Contains(">Interactions</text>", html);
        Assert.Contains(">Week of (Saturday)</text>", html);
        Assert.Contains("aria-label=\"Without a license: people given Copilot, active users, interactions\"", html);
        foreach (var n in s) Assert.Contains(n, html);
        /* A week without a value breaks its line rather than drawing across it. */
        var active = Regex.Match(html, "<path class=\"line\" data-s=\"2\" d=\"([^\"]+)\" style=\"stroke:#E8743B").Groups[1].Value;
        Assert.Equal(2, Regex.Matches(active, "M").Count);
        Assert.DoesNotContain("L", active);
        Assert.Contains("data-tip=\"11/14: Interactions (without a license) 1,597; People given Copilot (without a license) 820; Active users (without a license) \u2013\"", html);
        /* No label where there is no value; the last week's labels bold and larger. */
        Assert.Equal(7, Regex.Matches(html, "class=\"plabel").Count);
        Assert.Contains("data-s=\"0\" x=", html);
        Assert.Matches("<text class=\"plabel last\" data-s=\"0\"[^>]* font-weight=\"700\" font-size=\"12\">1,623</text>", html);
        Assert.Contains("No data for these weeks.", Chart.EmailCombo([], new("a", [], 1), new("b", [], 2), new("x", [], 3), "a", "b", "c", "d").Value);
    }

    /* ---- The guides ------------------------------------------------------------------------------------------ */

    [Fact]
    public void The_guides_describe_the_section_the_role_the_copy_and_the_download()
    {
        var dash = Repo("docs", "DASHBOARD.md");
        Assert.Contains("| Weekly report | Weekly report |", dash);
        Assert.Contains("### The Weekly report (3.9.19)", dash);
        Assert.Contains("*Worked out from today's data, so it may differ from the email sent for this week.*", dash);
        Assert.Contains("-ImportKept", Repo("docs", "WEEKLY-REPORT.md"));
        Assert.Contains("-ImportKept", Repo("CHANGELOG.md"));
        Assert.Contains("it has **no charts**", dash);
        Assert.Contains("| Weekly report (3.9.19) | The Weekly report section and nothing else", dash);
        var ops = Repo("docs", "OPERATIONS.md");
        Assert.Contains("| Weekly report (3.9.19) |", ops);
        Assert.Contains("**The weekly report on the dashboard (3.9.19).**", ops);
        Assert.Contains("M -Task GrantRole -Role WeeklyReport", ops);
        Assert.Contains("audit.WeeklyReportSnapshot", Repo("docs", "WEEKLY-REPORT.md"));
        Assert.Contains("DROP TABLE IF EXISTS audit.WeeklyReportSnapshot;", Repo("docs", "WEEKLY-REPORT.md"));
        Assert.Contains("`audit.WeeklyReportSnapshot`", Repo("docs", "SCRIPTS.md"));
    }
}
