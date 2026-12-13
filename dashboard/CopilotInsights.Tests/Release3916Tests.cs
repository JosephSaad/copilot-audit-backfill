using System.Text.RegularExpressions;
using CopilotInsights.Data;
using CopilotInsights.Infrastructure;
using CopilotInsights.Pages;
using CopilotInsights.Pages.Agents;
using CopilotInsights.Pages.Forecasting;
using CopilotInsights.Pages.Platforms;
using Xunit;

namespace CopilotInsights.Tests;

/// <summary>
/// The directory's changes kept, views inside a page found by search, what's new on the start page, a check to run
/// after an upgrade, one lookup in AD for a save, and a second column that says "shared" as the pages do.
/// </summary>
public class Release3916Tests
{
    static string Root()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "dashboard", "CopilotInsights", "Pages"))) return d.FullName;
        throw new DirectoryNotFoundException("dashboard/CopilotInsights");
    }

    static string Repo(params string[] path) => File.ReadAllText(Path.Combine([Root(), .. path])).Replace("\r\n", "\n");

    static string Source(params string[] path) => Repo(["dashboard", "CopilotInsights", .. path]);

    static Viewer V(params string[] sections) => new()
    {
        WindowsName = "a@contoso.com", Upn = "a@contoso.com", Level = 5, InDirectory = true,
        SectionKeys = sections.ToHashSet(StringComparer.OrdinalIgnoreCase),
        OrgWideSections = sections.ToHashSet(StringComparer.OrdinalIgnoreCase),
        Roles = new HashSet<string>(sections.Where(AccessRules.IsPersona), StringComparer.OrdinalIgnoreCase),
    };

    static readonly HashSet<string> MenuPages = Nav.Groups.SelectMany(g => g.Pages).Select(p => p.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /* ---- Views inside a page ---- */

    [Fact]
    public void Every_view_is_of_a_page_in_the_menu_and_has_a_name_and_a_line_of_its_own()
    {
        Assert.NotEmpty(NavViews.Views);
        foreach (var (path, views) in NavViews.Views)
        {
            Assert.Contains(path, MenuPages);
            Assert.NotEmpty(views);
            foreach (var v in views)
            {
                Assert.False(string.IsNullOrWhiteSpace(v.Title));
                Assert.False(string.IsNullOrWhiteSpace(v.What));
                Assert.EndsWith(".", v.What);
                Assert.Matches("^[a-z]+=[a-z-]+(&[a-z]+=[a-z-]+)*$", v.Query);
            }
        }
        var titles = NavViews.Views.Values.SelectMany(v => v).Select(v => v.Title).ToList();
        Assert.Equal(titles.Count, titles.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        /* A view's name is not a page's: the list would show the same words twice. */
        Assert.Empty(titles.Intersect(Nav.Groups.SelectMany(g => g.Pages).Select(p => p.Title), StringComparer.OrdinalIgnoreCase));
    }

    static IEnumerable<(string Key, string Value)> Choices(string path) =>
        NavViews.Views[path].SelectMany(v => v.Query.Split('&')).Select(kv => (kv.Split('=')[0], kv.Split('=')[1]));

    [Fact]
    public void Each_view_makes_a_choice_its_page_still_reads()
    {
        /* Agent inventory: show= and only=, as InventoryModel and the workbook page read them. */
        var inventory = Source("Pages", "OperationsReports.cs");
        foreach (var (key, value) in Choices("/agents/inventory"))
            if (key == "show") Assert.Contains($"\"{value}\" => \"{value}\"", inventory);
            else { Assert.Equal(("only", "unused"), (key, value)); Assert.Contains("Request.Query[\"only\"].FirstOrDefault() == \"unused\"", Source("Pages", "Agents", "Workbook.cs")); }

        var tracker = Source("Pages", "Agents", "Tracker.cs");
        Assert.Equal([("on", "tracker"), ("s", "most")], Choices("/agents/registry"));
        Assert.Contains("V(\"on\") == \"tracker\" && pg.SortKey == \"most\"", tracker);
        Assert.Contains("request.Query[\"s\"]", Source("Infrastructure", "Paging.cs"));

        foreach (var (key, value) in Choices("/agents/sharing"))
        {
            Assert.Equal("change", key);
            Assert.Contains(SharingModel.Changes, c => c.Key == value);
        }
        Assert.Contains("Request.Query[\"change\"]", Source("Pages", "Agents", "Sharing.cs"));

        Assert.Equal([("show", PlatformRules.Idle), ("show", PlatformRules.Retiring), ("show", PlatformRules.PtuLow)], Choices("/platforms/foundry/deployments"));
        Assert.Contains("Request.Query[\"show\"].FirstOrDefault() is PlatformRules.Idle or PlatformRules.Retiring or PlatformRules.PtuLow", Source("Pages", "Platforms", "Foundry.cs"));

        foreach (var (key, value) in Choices("/platforms/github/seats"))
        {
            Assert.Equal("show", key);
            Assert.True(GitHubSeatsModel.Shows.ContainsKey(value), value);
        }

        foreach (var (key, value) in Choices("/forecasting/actions"))
        {
            Assert.Equal("kind", key);
            Assert.True(ActionsModel.Kinds.ContainsKey(value), value);
        }
    }

    [Fact]
    public void A_view_turned_off_by_its_old_address_is_not_offered()
    {
        var off = HiddenReports.Parts.Select(p => p.Part.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var v in NavViews.Views.Values.SelectMany(v => v).Where(v => v.OffKey is not null)) Assert.Contains(v.OffKey!, off);
        /* The three parts of Agent inventory that Reports shown lists are the three views that carry a key. */
        Assert.Equal(["/agents/production", "/agents/shared", "/agents/unshared"],
            NavViews.Views["/agents/inventory"].Where(v => v.OffKey is not null).Select(v => v.OffKey!).Order());

        Assert.Equal(4, NavViews.Of("/agents/inventory").Count());
        Assert.Equal(4, NavViews.Of("/agents/inventory/").Count());
        var hidden = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "/agents/unshared" };
        Assert.DoesNotContain(NavViews.Of("/agents/inventory", hidden), v => v.Title == "Agents not shared");
        Assert.Equal(3, NavViews.Of("/agents/inventory", hidden).Count());
        Assert.Empty(NavViews.Of("/adoption"));
        Assert.Empty(NavViews.Of(null));
    }

    [Fact]
    public void A_view_opens_its_page_with_the_choice_added_to_what_the_address_carries()
    {
        var view = NavViews.Views["/agents/inventory"][1];
        Assert.Equal("/agents/inventory?show=unshared", NavViews.Href("/agents/inventory", view));
        Assert.Equal("/agents/inventory?d=90&show=unshared", NavViews.Href("/agents/inventory?d=90", view));
        /* From the page already on another view: the choice kept there goes, or the page would open that one again. */
        Assert.Equal("/agents/inventory?d=90&org=x&show=unshared", NavViews.Href("/agents/inventory?d=90&show=shared&org=x&only=unused", view));
        Assert.Equal("/agents/sharing?change=stopped", NavViews.Href("/agents/sharing?change=now", NavViews.Views["/agents/sharing"][1]));
        Assert.Equal("/agents/registry?d=30&on=tracker&s=most", NavViews.Href("/agents/registry?s=name&d=30", NavViews.Views["/agents/registry"][0]));
    }

    [Fact]
    public void The_menu_lists_each_view_under_its_page_and_the_search_shows_it_only_when_it_matches()
    {
        var layout = Source("Pages", "Shared", "_Layout.cshtml");
        Assert.Contains("@foreach (var v in NavViews.Of(p.Path, page?.HiddenReports))", layout);
        Assert.Contains("<a class=\"vw\" data-view data-name=\"@v.Title\" href=\"@NavViews.Href(href, v)\" data-what=\"@v.What\"", layout);
        Assert.Contains(" hidden>@p.Title › @v.Title</a>", layout);

        var js = Source("wwwroot", "site.js");
        Assert.All(js.Split('\n').Where(l => l.Contains("data-view") || l.Contains("match") || l.Contains("words")), l => Assert.DoesNotContain(l, c => c > 127));
        Assert.Contains("var m = view ? q !== '' && !mine && has(text) : q === '' || whole || has(text);", js);
        /* A view is found by its own name and description, not by its page's. */
        Assert.Contains("(view ? a.getAttribute('data-name') || '' : a.textContent)", js);
        Assert.Contains("'1 match'", js);
        Assert.Contains("' matches'", js);

        var css = Source("wwwroot", "site.css");
        Assert.Contains(".glinks a.vw", css);
        Assert.Contains("details.notice.whatsnew", css);
    }

    /* ---- What's new ---- */

    [Fact]
    public void Whats_new_names_pages_in_the_menu_and_views_that_exist()
    {
        Assert.InRange(WhatsNew.Items.Count, 1, 6);
        foreach (var i in WhatsNew.Items)
        {
            Assert.Contains(i.Path, MenuPages);
            if (i.Query is not null) Assert.Contains(NavViews.Views[i.Path], v => v.Query == i.Query);
            Assert.EndsWith(".", i.What);
        }
        Assert.Equal(WhatsNew.Items.Count, WhatsNew.Items.Select(i => i.Title).Distinct().Count());
    }

    [Fact]
    public void Whats_new_lists_only_what_the_viewer_may_open()
    {
        var agents = WhatsNew.For(Nav.For(V(Sections.Agents)), null);
        Assert.NotEmpty(agents);
        Assert.All(agents, x => Assert.StartsWith("/agents/", x.Href));
        Assert.Contains(agents, x => x.Href == "/agents/inventory?show=unshared");
        Assert.DoesNotContain(agents, x => x.Item.Path.StartsWith("/security/"));

        Assert.All(WhatsNew.For(Nav.For(V(Sections.Licensing)), null), x => Assert.StartsWith("/licensing/", x.Item.Path));   // only what Licensing opens
        Assert.Empty(WhatsNew.For([], null));

        /* A view turned off is not announced, and neither is a page turned off. */
        var hidden = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "/agents/unshared", "/agents/sharing" };
        var some = WhatsNew.For(Nav.For(V(Sections.Agents), hidden: hidden), hidden);
        Assert.DoesNotContain(some, x => x.Href.Contains("show=unshared"));
        Assert.DoesNotContain(some, x => x.Item.Path == "/agents/sharing");

        var index = Source("Pages", "Index.cshtml");
        Assert.Contains("var fresh = WhatsNew.For(groups, Model.HiddenReports);", index);
        Assert.Contains("<details class=\"notice whatsnew\">", index);
    }

    /* ---- One lookup in AD for a save ---- */

    [Fact]
    public void A_save_asks_AD_once_however_many_times_it_checks()
    {
        var was = GroupGrants.AdGroup;
        try
        {
            var asked = 0;
            GroupGrants.AdGroup = p => { asked++; return p == @"CONTOSO\Dashboard-Security"; };

            var group = GroupGrants.ForSave(true, "Group", @"CONTOSO\Dashboard-Security");
            Assert.Equal(1, asked);   // when the save begins, before it writes
            for (var i = 0; i < 6; i++) group();
            Assert.Equal(1, asked);

            asked = 0;
            var notOne = GroupGrants.ForSave(true, "Group", @"CONTOSO\alice");
            Assert.Equal(1, asked);
            for (var i = 0; i < 3; i++) Assert.Contains("is not a group in AD", Assert.Throws<ArgumentException>(notOne).Message);
            Assert.Equal(1, asked);

            /* A person is refused without AD; the setting off, and an Entra group, ask nothing and pass. */
            asked = 0;
            Assert.Equal(GroupGrants.Refusal, Assert.Throws<ArgumentException>(GroupGrants.ForSave(true, "User", "alice@contoso.com")).Message);
            GroupGrants.ForSave(false, "Group", @"CONTOSO\alice")();
            GroupGrants.ForSave(false, "User", "alice@contoso.com")();
            GroupGrants.ForSave(true, "Group", "entra:00000000-0000-0000-0000-000000000001")();
            Assert.Equal(0, asked);
        }
        finally { GroupGrants.AdGroup = was; }
    }

    [Fact]
    public void The_Access_save_makes_its_one_check_before_its_first_write()
    {
        var access = Source("Pages", "Admin", "Admin.cs");
        var check = access.IndexOf("var checkGroupsOnly = GroupGrants.ForSave(await GroupGrants.OnlyAsync(S.Settings), type, principal);", StringComparison.Ordinal);
        Assert.True(check > 0);
        var save = access.LastIndexOf("public Task<IActionResult> OnPostSaveAsync(string? principal", check, StringComparison.Ordinal);
        Assert.True(save > 0);
        var before = access[save..check];
        Assert.DoesNotContain("ExecuteAsync", before);
        Assert.DoesNotContain("INSERT INTO", before);
        Assert.DoesNotContain("GroupGrants.Check(", access);
    }

    /* ---- Shared, in one meaning ---- */

    [Fact]
    public void IsSharedWithAnyone_is_shared_as_the_pages_mean_it_and_IsShared_is_as_it_was()
    {
        var sql = Repo("sql", "Create-CopilotDashboardSchema.sql");
        Assert.Contains("IsShared          AS CAST(CASE WHEN ViewerUsers > 0 OR ViewerGroups > 0 THEN 1 ELSE 0 END AS BIT),", sql);
        var added = Regex.Match(sql, @"IF COL_LENGTH\(N'dash\.AgentInventory', N'IsSharedWithAnyone'\) IS NULL\s+ALTER TABLE dash\.AgentInventory ADD IsSharedWithAnyone AS CAST\((?<rule>CASE .+? END) AS BIT\);", RegexOptions.Singleline);
        Assert.True(added.Success);
        Assert.Equal(Workbook.SharedSql.Replace("i.", ""), Regex.Replace(added.Groups["rule"].Value, @"\s+", " "));
        /* The view gains it after the columns it had. */
        var view = sql[sql.IndexOf("VIEW dash.Agent", StringComparison.Ordinal)..];
        view = view[..view.IndexOf("FROM bi.DimAgent", StringComparison.Ordinal)];
        Assert.True(view.IndexOf("inv.InProduction", StringComparison.Ordinal) < view.IndexOf("inv.IsSharedWithAnyone", StringComparison.Ordinal));
        Assert.EndsWith("inv.IsSharedWithAnyone", view.TrimEnd());

        foreach (var doc in new[] { Repo("docs", "SCHEMA.md"), Repo("docs", "REPORTING-REFERENCE.md") })
        {
            Assert.Contains("`IsSharedWithAnyone`", doc);
            Assert.Contains("`IsShared`", doc);
            Assert.Contains("editors", doc);
        }
    }

    /* ---- The directory as it was ---- */

    [Fact]
    public void The_refresh_keeps_the_directorys_changes_in_tables_of_their_own()
    {
        var sql = Repo("sql", "Create-CopilotDashboardSchema.sql");
        Assert.Contains("IF OBJECT_ID(N'dash.PersonHistory', N'U') IS NULL\n    CREATE TABLE dash.PersonHistory", sql);
        Assert.Contains("IF OBJECT_ID(N'dash.DirectoryDay', N'U') IS NULL\n    CREATE TABLE dash.DirectoryDay", sql);
        Assert.Contains("CONSTRAINT PK_DashPersonHistory PRIMARY KEY CLUSTERED (Upn, ValidFrom)", sql);

        var proc = Repo("sql", "Create-CopilotDashboardProcedure.sql");
        var from = proc.IndexOf("/* ---- 1b. The directory as it was", StringComparison.Ordinal);
        var to = proc.IndexOf("/* ---- 2. The daily rollup", StringComparison.Ordinal);
        Assert.True(from > 0 && to > from);
        var step = proc[from..to];
        /* Only where the tables are, never on an empty directory, and never in the way of the refresh. */
        Assert.Contains("IF OBJECT_ID(N'dash.PersonHistory', N'U') IS NOT NULL AND OBJECT_ID(N'dash.DirectoryDay', N'U') IS NOT NULL", step);
        Assert.Contains("IF EXISTS (SELECT 1 FROM #dirNow)", step);
        Assert.Contains("BEGIN TRY", step);
        Assert.Contains("IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;", step);
        Assert.Contains("Directory history was not kept this time", step);
        /* It writes the two tables and nothing else: every report reads what it read before. */
        var written = Regex.Matches(step, @"\b(?:INSERT INTO|UPDATE|DELETE|MERGE)\s+(?:FROM\s+)?(dash|bi|audit)\.(\w+)").Select(m => m.Groups[1].Value + "." + m.Groups[2].Value).Distinct().Order();
        Assert.Equal(["dash.DirectoryDay", "dash.PersonHistory"], written);
        Assert.DoesNotContain("PersonHistory", proc[to..]);

        /* The history is read only where it is shown as history: Directory changes, and a person's own record. */
        var pages = Directory.EnumerateFiles(Path.Combine(Root(), "dashboard", "CopilotInsights"), "*.cs*", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar));
        Assert.Equal(["DirectoryChanges.cs", "PeopleReports.cs"],
            pages.Where(f => File.ReadAllText(f) is var t && (t.Contains("dash.PersonHistory") || t.Contains("dash.DirectoryDay"))).Select(Path.GetFileName).Order());

        Assert.Contains("### dash.PersonHistory", Repo("docs", "SCHEMA.md"));
        Assert.Contains("### dash.DirectoryDay", Repo("docs", "SCHEMA.md"));
        Assert.Contains("**The directory as it was (3.9.16).**", Repo("docs", "OPERATIONS.md"));
    }

    /* ---- The check to run after an upgrade ---- */

    [Fact]
    public void The_upgrade_check_looks_for_this_release_and_for_things_that_are_there()
    {
        var list = Repo("tools", "upgrade-check.psd1");
        var version = Regex.Match(list, @"Version = '(\d+\.\d+\.\d+)'").Groups[1].Value;
        Assert.Equal(Regex.Match(Repo("CHANGELOG.md"), @"^## \[(\d+\.\d+\.\d+)\]", RegexOptions.Multiline).Groups[1].Value, version);

        var files = Regex.Matches(list, @"@\{ Path = '([^']+)'; Contains = '([^']+)' \}");
        Assert.True(files.Count >= 5);
        foreach (Match f in files)
            Assert.True(Repo(f.Groups[1].Value.Split('\\')).Contains(f.Groups[2].Value), f.Groups[1].Value);
        Assert.Contains(files, f => f.Groups[1].Value == "CHANGELOG.md" && f.Groups[2].Value == $"## [{version}]");

        var schema = string.Concat(Directory.EnumerateFiles(Path.Combine(Root(), "sql"), "*.sql").Select(File.ReadAllText));
        string[] Names(string key) => [.. Regex.Matches(Regex.Match(list, key + @"\s*=\s*@\(([^)]*)\)").Groups[1].Value, "'([^']+)'").Select(m => m.Groups[1].Value)];
        Assert.NotEmpty(Names("Tables"));
        foreach (var t in Names("Tables")) Assert.Contains($"CREATE TABLE {t}", schema);
        foreach (var v in Names("Views")) Assert.Matches($@"CREATE (OR ALTER )?VIEW {Regex.Escape(v)}\b", schema);
        foreach (var c in Names("Columns")) Assert.Contains(c[(c.LastIndexOf('.') + 1)..], schema);
        var proc = Regex.Match(list, @"@\{ Name = '([^']+)'; Contains = '([^']+)' \}");
        Assert.True(proc.Success);
        Assert.Contains(proc.Groups[2].Value, Repo("sql", "Create-CopilotDashboardProcedure.sql"));

        var guides = Directory.EnumerateFiles(Path.Combine(Root(), "docs"), "*.md").Count() + 1;
        Assert.Equal(guides, int.Parse(Regex.Match(list, @"Guides = (\d+)").Groups[1].Value));

        /* The text it looks for in the built dashboard is in a page of this release, as a string the program keeps. */
        var text = Regex.Match(list, @"DashboardText = '([^']+)'").Groups[1].Value;
        Assert.Contains($"new(\"{text}\"", Source("Pages", "NavViews.cs"));
        Assert.Equal(text, WhatsNew.Items[0].Title);
    }

    [Fact]
    public void The_upgrade_check_reads_and_never_writes_and_the_guides_say_how_to_run_it()
    {
        var script = Repo("tools", "Test-CopilotUpgrade.ps1");
        Assert.DoesNotContain(script, c => c > 127);
        Assert.DoesNotMatch(@"(?i)\b(INSERT|UPDATE|DELETE|MERGE|ALTER|DROP|CREATE|EXEC|TRUNCATE)\s", Regex.Replace(script, @"(?m)^\s*#.*$|<#.*?#>", "", RegexOptions.Singleline));
        Assert.DoesNotMatch(@"(?i)Set-Content|Out-File|Remove-Item|New-Item|WriteAllText", script);
        foreach (var p in new[] { "$Root", "$SqlServer", "$Database", "$DashboardPath", "$SkipDashboard", "$SourceOnly", "$TrustServerCertificate" }) Assert.Contains(p, script);
        /* A dashboard that was never built fails the check; it is not passed over. */
        Assert.Matches(@"elseif \(-not \(Test-Path -LiteralPath \$dll\)\) \{\s+Write-Miss", script);
        Assert.Contains("exit 1", script);
        Assert.Contains("exit 0", script);

        Assert.Contains("**Check an upgrade (3.9.16).**", Repo("docs", "OPERATIONS.md"));
        Assert.Contains(@".\tools\Test-CopilotUpgrade.ps1 -SqlServer SQLPROD01 -Database CopilotAudit", Repo("docs", "OPERATIONS.md"));
        Assert.Contains(@"`tools\Test-CopilotUpgrade.ps1`", Repo("docs", "SCRIPTS.md"));
        Assert.Contains(@".\tools\Test-CopilotUpgrade.ps1", Repo("docs", "BUILD-FROM-SOURCE.md"));
    }

    [Fact]
    public void Help_says_how_to_find_a_view_and_where_whats_new_is()
    {
        var howTo = Repo("docs", "HOW-TO.md");
        Assert.Contains("**Views inside a report.**", howTo);
        Assert.Contains("**What's new.**", howTo);
        Assert.Contains("**Finding a view (3.9.16).**", Repo("docs", "DASHBOARD.md"));
    }
}
