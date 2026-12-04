using System.Text.RegularExpressions;
using CopilotInsights.Data;
using CopilotInsights.Infrastructure;
using Xunit;

namespace CopilotInsights.Tests;

/// <summary>3.9.0: a save, a filter and a page of a list keep the place on the page; long Admin pages a tab at a time.</summary>
public class Release390Tests
{
    static string Root()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(d.FullName, "CHANGELOG.md"))) d = d.Parent!;
        return d.FullName;
    }

    static string Read(params string[] p) => File.ReadAllText(Path.Combine([Root(), "dashboard", "CopilotInsights", .. p]));

    /* ---- A panel's id ---------------------------------------------------------------------------- */

    [Theory]
    [InlineData("Who can open the dashboard", "p-who-can-open-the-dashboard")]
    [InlineData("Suites: E3, E5 and E7", "p-suites-e3-e5-and-e7")]
    [InlineData("Teams, ServiceNow or any webhook", "p-teams-servicenow-or-any-webhook")]
    [InlineData("  Grants  ", "p-grants")]
    [InlineData("Change Zoë's sections", "p-change-zo-s-sections")]
    [InlineData("", "p-panel")]
    [InlineData(null, "p-panel")]
    [InlineData("éè", "p-panel")]
    public void A_panels_id_is_read_from_its_title(string? title, string id)
    {
        Assert.Equal(id, PanelLinks.Slug(title));
        Assert.Equal(id, PanelLinks.Valid(PanelLinks.Slug(title)));
    }

    [Fact]
    public void A_long_title_still_gives_an_id_that_can_come_back()
    {
        var id = PanelLinks.Slug(new string('a', 40) + " " + new string('b', 200));
        Assert.True(id.Length <= 80);
        Assert.Equal(id, PanelLinks.Valid(id));
    }

    [Theory]
    [InlineData("p-grants", true)]
    [InlineData("p-who-loses-access-2", true)]
    [InlineData("grants", false)]                       // not one of ours
    [InlineData("p-", false)]
    [InlineData("p-Grants", false)]
    [InlineData("p-a--b", false)]
    [InlineData("p-a\"><script>", false)]               // it goes into an address and an attribute
    [InlineData("p-a b", false)]
    [InlineData("p-a/../b", false)]
    [InlineData("p-a\r\nLocation: x", false)]
    [InlineData(null, false)]
    public void Only_an_id_of_ours_is_put_in_an_address(string? id, bool ok) => Assert.Equal(ok ? id : null, PanelLinks.Valid(id));

    [Fact]
    public void Two_panels_of_one_name_have_ids_of_their_own()
    {
        var ids = PanelLinks.Ids([(null, "Checks"), (null, "Checks"), ("p-grants", "Anything"), (null, "Grants"), ("not ours", "Checks")]);
        Assert.Equal(["p-checks", "p-checks-2", "p-grants", "p-grants-2", "p-checks-3"], ids);
        Assert.Equal(ids.Count, ids.Distinct().Count());
    }

    /* ---- What carries the id --------------------------------------------------------------------- */

    const string Id = "p-grants";

    [Fact]
    public void A_form_that_saves_names_its_panel()
    {
        var html = PanelLinks.Anchor("<form class=\"admin\" method=\"post\" action=\"/admin/access?handler=grant\"><button>Save</button></form>", Id, "/admin/access");
        Assert.Equal("<form class=\"admin\" method=\"post\" action=\"/admin/access?handler=grant\"><input type=\"hidden\" name=\"__panel\" value=\"p-grants\"/><button>Save</button></form>", html);
        /* Every form in the panel, each once. */
        var two = PanelLinks.Anchor("<form method=\"post\" action=\"?handler=a\"></form><form method=\"POST\" action=\"?handler=b\"></form>", Id, "/admin/access");
        Assert.Equal(2, Regex.Matches(two, "name=\"__panel\"").Count);
        /* One that asks not to be followed is left alone. */
        var no = "<form method=\"post\" data-nopanel action=\"?handler=a\"></form>";
        Assert.Equal(no, PanelLinks.Anchor(no, Id, "/admin/access"));
    }

    [Fact]
    public void A_search_and_a_link_to_the_same_page_open_at_the_panel()
    {
        Assert.Equal("<form method=\"get\" action=\"/admin/audit#p-grants\">", PanelLinks.Anchor("<form method=\"get\" action=\"/admin/audit\">", Id, "/admin/audit"));
        Assert.Equal("<form method=\"get\" class=\"search\" action=\"#p-grants\">", PanelLinks.Anchor("<form method=\"get\" class=\"search\">", Id, "/admin/audit"));
        Assert.Equal("<a href=\"/admin/audit?page=2&amp;sort=who#p-grants\">2</a>", PanelLinks.Anchor("<a href=\"/admin/audit?page=2&amp;sort=who\">2</a>", Id, "/admin/audit"));
        Assert.Equal("<a href=\"?role=Admin#p-grants\">Admin</a>", PanelLinks.Anchor("<a href=\"?role=Admin\">Admin</a>", Id, "/admin/access"));
        /* In a virtual directory the link may carry the site's base already, or get it later. */
        Assert.Equal("<a href=\"/CopilotDashboard/admin/audit?page=2#p-grants\">2</a>", PanelLinks.Anchor("<a href=\"/CopilotDashboard/admin/audit?page=2\">2</a>", Id, "/admin/audit", "/CopilotDashboard"));
        Assert.Equal("<a href=\"/admin/audit?page=2#p-grants\">2</a>", PanelLinks.Anchor("<a href=\"/admin/audit?page=2\">2</a>", Id, "/admin/audit", "/CopilotDashboard"));
        Assert.Equal("<a href=\"/Admin/Audit/?page=2#p-grants\">2</a>", PanelLinks.Anchor("<a href=\"/Admin/Audit/?page=2\">2</a>", Id, "/admin/audit"));
    }

    [Theory]
    [InlineData("<a href=\"/admin/health?tab=speed\">Health</a>")]                       // another page
    [InlineData("<a href=\"/admin/audit\">All</a>")]                                     // this page from its top: no query
    [InlineData("<a href=\"/admin/audit?handler=csv&amp;page=2\">Download</a>")]         // a download does not load the page
    [InlineData("<a href=\"/admin/audit?lose=1#lose\">Show</a>")]                        // it says where to open already
    [InlineData("<a href=\"https://learn.microsoft.com/x?view=1\">Docs</a>")]
    [InlineData("<a href=\"/admin/auditing?page=2\">2</a>")]                              // a path that only starts the same
    [InlineData("<form method=\"get\" action=\"/people/person\">")]
    [InlineData("<form method=\"get\" action=\"/admin/audit#entries\">")]
    [InlineData("<p>No form, no link: nothing to do.</p>")]
    public void What_does_not_load_this_page_again_is_left_as_it_is(string html) => Assert.Equal(html, PanelLinks.Anchor(html, Id, "/admin/audit"));

    [Fact]
    public void An_id_that_is_not_ours_changes_nothing()
    {
        const string html = "<form method=\"post\" action=\"?handler=a\"></form><a href=\"?page=2\">2</a>";
        Assert.Equal(html, PanelLinks.Anchor(html, "x\"><script>", "/admin/audit"));
    }

    /* ---- The page and the script ------------------------------------------------------------------ */

    [Fact]
    public void An_admin_change_returns_to_the_panel_it_was_made_in()
    {
        var page = Read("Pages", "InsightsPage.cs");
        /* Both kinds of change go back the same way: the panel's id, checked, as the fragment, and where the notice shows. */
        Assert.Equal(2, Regex.Matches(page, @"return Back\(await AuditedAsync\(").Count);
        Assert.Contains("PanelLinks.Valid(Request.Form[PanelLinks.Field].ToString())", page);
        Assert.Contains("(at is null ? \"\" : \"#\" + at)", page);
        Assert.Contains("NoticeAt = PanelLinks.Valid(at)", page);
        /* The field is not an admin's entry: the audit log leaves out what starts with two underscores. */
        Assert.StartsWith("__", PanelLinks.Field);
        Assert.Contains("StartsWith(\"__\"", Read("Infrastructure", "AuditChange.cs"));
        var view = Read("Pages", "Shared", "_Report.cshtml");
        Assert.Contains("<section class=\"panel @p.Size\" id=\"@id\">", view);
        /* A chart stays a chart on its way to the view, which draws it narrower in a half or third panel: handed over as
           plain HTML it was drawn at full width and its text shrank with it. */
        Assert.Contains("p.Body is HtmlString { Value: { } html } and not Charts.ChartSvg", page);
        Assert.Contains("body is CopilotInsights.Charts.ChartSvg chart", view);
        Assert.Contains("chart.Render(narrow ? 320 : p.Size.Contains(\"third\") ? 360 : 440)", view);
        Assert.Contains("role=\"status\"", view);
    }

    [Fact]
    public void The_script_keeps_the_place_and_never_against_a_link_that_says_where_to_open()
    {
        var js = Read("wwwroot", "site.js");
        Assert.Contains("var PLACE = 'insights-place'", js);
        Assert.Contains("sessionStorage", js);
        Assert.Contains("document.addEventListener('submit'", js);
        Assert.Contains("requestSubmit", js);
        /* Not after ?focus=, and not after a fragment other than the panel the change was made in. */
        Assert.Contains("if (new URLSearchParams(location.search).get('focus')) return;", js);
        Assert.Contains("if (location.hash && (!was.a || location.hash !== '#' + was.a)) return;", js);
        /* The content security policy allows no inline script: the place is kept by the site's own file. */
        Assert.DoesNotContain("<script>", Read("Pages", "Shared", "_Report.cshtml"));
    }

    [Fact]
    public void Workbench_pages_send_a_form_once_and_ask_once()
    {
        var wb = Read("wwwroot", "workbench.js");
        /* site.js is on every Workbench page too: what it does is not done again here. */
        Assert.DoesNotContain("querySelectorAll('select[data-autosubmit]')", wb);
        Assert.DoesNotContain("querySelectorAll('form[data-confirm]')", wb);
        Assert.DoesNotContain("confirm(", wb);
        Assert.Contains("if (!e.defaultPrevented)", wb);
        var layout = Read("Pages", "Shared", "_Layout.cshtml");
        Assert.Contains("site.js", layout);
        Assert.Contains("workbench.js", layout);
    }

    /* ---- Tabs -------------------------------------------------------------------------------------- */

    [Theory]
    [InlineData("Admin.cs", 3)]         // Health, Access, Reference data
    [InlineData("Operations.cs", 3)]    // Email, Alerts and digests, Targets and assumptions
    [InlineData("Directory.cs", 2)]     // Directory quality, Classifications and events
    public void Every_tab_has_panels_and_every_panel_group_a_tab(string file, int pages)
    {
        var src = Read("Pages", "Admin", file);
        var lines = Regex.Matches(src, @"IReadOnlyList<PageTab> Tabs => \[(.*)\];");
        Assert.Equal(pages, lines.Count);
        var named = lines.SelectMany(l => Regex.Matches(l.Groups[1].Value, "new\\(\"([a-z]+)\", \"([^\"]+)\"\\)")).Select(m => m.Groups[1].Value).ToList();
        var used = Regex.Matches(src, "OnTab\\(\"([a-z]+)\"\\)").Select(m => m.Groups[1].Value).Distinct().ToList();
        Assert.Equal(named.Distinct().Order(), used.Order());
        /* A page has two tabs or more, and no tab twice. */
        foreach (Match l in lines)
        {
            var keys = Regex.Matches(l.Groups[1].Value, "new\\(\"([a-z]+)\"").Select(m => m.Groups[1].Value).ToList();
            Assert.True(keys.Count >= 2);
            Assert.Equal(keys.Count, keys.Distinct().Count());
        }
    }

    [Fact]
    public void Tabs_are_links_so_they_work_without_script_and_a_save_returns_to_its_tab()
    {
        var view = Read("Pages", "Shared", "_Report.cshtml");
        Assert.Contains("<nav class=\"tabs\" aria-label=\"Parts of @Model.Title\">", view);
        Assert.Contains("<a href=\"@Model.TabHref(t.Key)\"", view);
        Assert.Contains("aria-current=\"@(on ? \"page\" : null)\"", view);
        var page = Read("Pages", "InsightsPage.cs");
        /* A form sent from a tab the address names comes back to it; a link to a field (?focus=) and a download find every tab. */
        Assert.Contains("+ TabQuery + TenantQuery", page);
        Assert.Contains("Request.Query.ContainsKey(\"focus\") || Request.Query[\"handler\"] == \"csv\"", page);
        Assert.Contains("nav.tabs", Read("wwwroot", "site.css"));
    }

    [Fact]
    public void Help_is_behind_the_icon_or_folded_on_admin_pages()
    {
        var view = Read("Pages", "Shared", "_Report.cshtml");
        Assert.Contains("InfoTip.After(Model.Title, Model.Intro, \"About this page\")", view);
        Assert.Contains("<details class=\"phelp\"><summary>About this</summary>", view);
        Assert.Contains("details.phelp", Read("wwwroot", "site.css"));
    }

    /* ---- The general settings moved ---------------------------------------------------------------- */

    [Fact]
    public void General_settings_are_on_Targets_and_assumptions_and_Access_keeps_its_own()
    {
        var access = Read("Pages", "Admin", "Admin.cs");
        var targets = Read("Pages", "Admin", "Operations.cs");
        Assert.Contains("Select(\"DefaultDays\"", targets);
        Assert.DoesNotContain("Select(\"DefaultDays\"", access);
        foreach (var name in new[] { "InactiveDays", "DisabledGraceDays", "LicenseMonthlyCost", "LicenseCurrency", "PaygInteractionCost" })
        {
            Assert.Contains($"Input(\"{name}\"", targets);
            Assert.DoesNotContain($"Input(\"{name}\"", access);
        }
        Assert.Contains("ZonePicker(", targets);
        Assert.DoesNotContain("ZonePicker(", access);
        Assert.Contains("OnPostGeneralAsync(int DefaultDays, int InactiveDays, string? LicenseMonthlyCost, string? LicenseCurrency, string? PaygInteractionCost, string? TimeZone, int? DisabledGraceDays = null)", targets);
        /* The same refusals as before. */
        Assert.Contains("if (DisabledGraceDays is < 0 or > 365)", targets);
        /* What decides who sees what stays on Access: the top of the organization and the smallest group shown. */
        Assert.Contains("OnPostSettingsAsync(string? OrgTopUpn, int MinGroupSize)", access);
        Assert.Contains("Input(\"MinGroupSize\"", access);
        foreach (var key in new[] { "LicenseMonthlyCost", "LicenseCurrency", "PaygInteractionCost", "InactiveDays", "DisabledGraceDays" })
            Assert.Equal(Assumptions.Targets, Assumptions.Settings.Single(d => d.Key == key).Page);
        Assert.Equal(Assumptions.Access, Assumptions.Settings.Single(d => d.Key == "MinGroupSize").Page);
    }

    [Fact]
    public void No_page_still_sends_people_to_Access_for_a_price_or_a_threshold()
    {
        var dir = Path.Combine(Root(), "dashboard", "CopilotInsights");
        foreach (var f in Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories).Concat(Directory.GetFiles(dir, "*.cshtml", SearchOption.AllDirectories))
                     .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)))
            foreach (Match m in Regex.Matches(File.ReadAllText(f), @"[^.\r\n]*\b(set|price|currency|default \d+ days)\b[^.\r\n]*Admin › Access\b[^.\r\n]*"))
                Assert.True(Regex.IsMatch(m.Value, "organization|level|group size|grant|role|section|open the dashboard", RegexOptions.IgnoreCase), $"{Path.GetFileName(f)}: {m.Value.Trim()}");
    }
}
