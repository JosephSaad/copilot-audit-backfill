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
        /* A page's tabs, or its parts where the menu lists them too (Health, Access). */
        var lines = Regex.Matches(src, @"IReadOnlyList<PageTab> (?:Tabs =>|Parts =) \[(.*)\];");
        Assert.Equal(pages, lines.Count);
        var named = lines.SelectMany(l => Regex.Matches(l.Groups[1].Value, "new\\(\"([a-z]+)\", \"([^\"]+)\"\\)")).Select(m => m.Groups[1].Value).ToList();
        var used = Regex.Matches(src, "\\bOn(?:Tab)?\\(\"([a-z]+)\"\\)").Select(m => m.Groups[1].Value).Distinct().ToList();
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
        Assert.Contains("OnPostGeneralAsync(int DefaultDays, int InactiveDays, string? LicenseMonthlyCost, string? LicenseCurrency, string? PaygInteractionCost, string? TimeZone, int? DisabledGraceDays = null, int? HeavyDays = null)", targets);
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

    /* ---- The Workbench's admin pages: the same tabs, messages and one editor a person ---------------- */

    static readonly Guid A = Guid.Parse("11111111-1111-1111-1111-111111111111"), B = Guid.Parse("22222222-2222-2222-2222-222222222222"), C = Guid.Parse("33333333-3333-3333-3333-333333333333");
    static readonly string[] Central = ["PLATFORM_OWNER", "FINOPS_LEAD", "WORKBENCH_ADMIN", "AUDITOR"];

    [Fact]
    public void Saving_a_persons_central_roles_assigns_what_is_new_and_ends_what_is_no_longer_ticked()
    {
        var held = new[] { (A, "FINOPS_LEAD", "WORKBENCH"), (B, "AUDITOR", "WORKBENCH") };
        var (assign, end) = Governance.Application.Commands.RegistryCommands.PlanCentralRoles(held, Central, ["FINOPS_LEAD", "WORKBENCH_ADMIN"]);
        Assert.Equal(["WORKBENCH_ADMIN"], assign);
        Assert.Equal([B], end);
    }

    [Fact]
    public void Saving_what_is_already_held_changes_nothing()
    {
        var held = new[] { (A, "FINOPS_LEAD", "WORKBENCH"), (B, "AUDITOR", "ENTRA_GROUP") };
        var (assign, end) = Governance.Application.Commands.RegistryCommands.PlanCentralRoles(held, Central, ["FINOPS_LEAD"]);
        Assert.Empty(assign);
        Assert.Empty(end);
    }

    [Fact]
    public void A_role_held_through_an_Entra_group_is_neither_ended_nor_assigned_again()
    {
        var held = new[] { (A, "AUDITOR", "ENTRA_GROUP"), (B, "PLATFORM_OWNER", "WORKBENCH"), (C, "FINOPS_LEAD", "IMPORT") };
        /* The group's role is left whether its box came back ticked or not (a box that cannot be changed is not sent). */
        var (assign, end) = Governance.Application.Commands.RegistryCommands.PlanCentralRoles(held, Central, []);
        Assert.Empty(assign);
        Assert.Equal([B, C], end);
        (assign, end) = Governance.Application.Commands.RegistryCommands.PlanCentralRoles(held, Central, ["AUDITOR", "PLATFORM_OWNER", "FINOPS_LEAD"]);
        Assert.Empty(assign);
        Assert.Empty(end);
    }

    [Fact]
    public void Roles_are_assigned_in_the_lists_order_and_only_central_ones()
    {
        var (assign, _) = Governance.Application.Commands.RegistryCommands.PlanCentralRoles([], Central, ["AUDITOR", "LOB_CHAMPION", "PLATFORM_OWNER"]);
        Assert.Equal(["PLATFORM_OWNER", "AUDITOR"], assign);
    }

    [Fact]
    public void The_one_step_save_goes_through_the_same_rules_as_assigning_and_ending_one_role()
    {
        var commands = File.ReadAllText(Path.Combine(Root(), "governance", "src", "Governance.Application", "Commands", "RegistryCommands.cs"));
        var set = commands[commands.IndexOf("public async Task<CentralRoleChange?> SetCentralRolesAsync", StringComparison.Ordinal)..];
        set = set[..set.IndexOf("\n    }", StringComparison.Ordinal)];
        /* Nothing is written here but through the two methods the single commands use, in one transaction. */
        Assert.Contains("await AssignRoleAsync(uow, personId, code, null, effectiveTo);", set);
        Assert.Contains("await EndRoleAsync(uow, id);", set);
        Assert.DoesNotContain("INSERT", set);
        Assert.DoesNotContain("UPDATE", set);
        Assert.Contains("=> run.RunAsync(idem, \"role.assign\", uow => AssignRoleAsync(uow, personId, roleCode, fundingOwnerId, effectiveTo));", commands);
        Assert.Contains("=> run.RunAsync(idem, \"role.end\", uow => EndRoleAsync(uow, roleAssignmentPublicId));", commands);
        /* The refusals are where they were. */
        Assert.Contains("if (!first) run.Require(Permissions.RoleAssignCentral, null, \"The Platform Owner assigns central roles.\");", commands);
        Assert.Contains("You cannot assign a role to yourself.", commands);
        Assert.Contains("else run.Require(Permissions.RoleAssignCentral);", commands);
        /* The role codes stored are the ones the role list holds. */
        Assert.Contains("VALUES (@personId, @roleCode, @scope, @fundingOwnerId, @today, @effectiveTo, 'WORKBENCH', @review, @me)", commands);
    }

    [Fact]
    public void The_people_tab_lists_each_person_once_with_what_they_hold_today()
    {
        var today = new DateTime(2026, 12, 4);
        Governance.Application.Queries.RoleAssignmentRow Row(int person, string name, string code, string source, DateTime from, DateTime? to = null) =>
            new() { PersonId = person, PersonName = name, Upn = name.ToLowerInvariant() + "@contoso.com", RoleCode = code, RoleName = code, Source = source, EffectiveFrom = from, EffectiveTo = to };
        var holders = Governance.Web.Pages.Admin.RolesModel.HoldersOf(
        [
            Row(2, "Jo", "AUDITOR", "WORKBENCH", today.AddDays(-30)),
            Row(1, "Avery", "FINOPS_LEAD", "ENTRA_GROUP", today.AddDays(-9)),
            Row(1, "Avery", "PLATFORM_OWNER", "WORKBENCH", today.AddDays(-9), today),
            Row(1, "Avery", "AUDITOR", "WORKBENCH", today.AddDays(-90), today.AddDays(-1)),   // ended yesterday
            Row(1, "Avery", "STEERING", "WORKBENCH", today.AddDays(1)),                       // starts tomorrow
            Row(3, "Kim", "AUDITOR", "WORKBENCH", today.AddDays(-90), today.AddDays(-20)),
        ], today);
        Assert.Equal(["Avery", "Jo"], holders.Select(h => h.Name));
        Assert.Equal([("FINOPS_LEAD", "FINOPS_LEAD", true), ("PLATFORM_OWNER", "PLATFORM_OWNER", false)], holders[0].Roles);
    }

    [Theory]
    [InlineData("Platform Owner;Auditor", "", "Assigned: Platform Owner, Auditor.")]
    [InlineData("", "FinOps lead", "Ended: FinOps lead.")]
    [InlineData("Auditor", "FinOps lead", "Assigned: Auditor. Ended: FinOps lead.")]
    [InlineData("", "", "Nothing changed: the person holds exactly these roles.")]
    public void A_save_says_what_it_did(string assigned, string ended, string said)
    {
        static string[] List(string s) => s.Length == 0 ? [] : s.Split(';');
        Assert.Equal(said, Governance.Web.Pages.Admin.RolesModel.Said(new(List(assigned), List(ended))));
        Assert.Equal("Central roles saved.", Governance.Web.Pages.Admin.RolesModel.Said(null));
    }

    [Fact]
    public void Long_Workbench_admin_pages_show_a_part_at_a_time_and_a_form_returns_to_its_part()
    {
        var web = Read("Workbench", "Web.cs");
        /* The part is a link (no script), carried by every form, and kept by the redirect after a change. */
        Assert.Contains("<input type=\\\"hidden\\\" name=\\\"tab\\\"", web);
        Assert.Contains("[BindProperty(SupportsGet = true, Name = \"tab\")] public string? TabAsked { get; set; }", web);
        /* A public method named On... is a handler to Razor Pages unless it says otherwise: the page would not open. */
        Assert.Contains("[NonHandler] public bool OnTab(string key)", web);
        Assert.Equal(4, Regex.Matches(web, @"\?\? Back\(\);|return Back\(\);").Count);
        var tabs = Read("Pages", "Workbench", "_Tabs.cshtml");
        Assert.Contains("<nav class=\"tabs\"", tabs);
        Assert.Contains("aria-current=", tabs);
        foreach (var (file, keys) in new[] { ("Roles.cshtml", new[] { "people", "assignments", "groups" }), ("SeatGroups.cshtml", ["groups", "import", "environments", "skus", "settings"]) })
        {
            var page = Read("Pages", "Workbench", "Admin", file);
            Assert.Contains("<partial name=\"_Tabs\" model=\"Model\" />", page);
            foreach (var k in keys) Assert.Contains($"@if (Model.OnTab(\"{k}\"))", page);
            /* Nothing of the page is outside a part: after the tabs, every top-level block opens with its part. */
            var body = page[page.IndexOf("<partial name=\"_Tabs\"", StringComparison.Ordinal)..];
            Assert.Equal(keys.Length, Regex.Matches(body, @"(?m)^@if \(Model\.OnTab\(").Count);
            Assert.DoesNotMatch(@"(?m)^<(div|h2|form|table)", body);
        }
        /* A search and its Clear stay on the part. */
        var search = Read("Pages", "Workbench", "_Search.cshtml");
        Assert.Contains("var keep = new[] { \"tab\", \"edit\",", search);
        var models = Read("Pages", "Workbench", "Admin", "SeatGroups.cshtml.cs") + Read("Pages", "Workbench", "Admin", "Admin.cshtml.cs");
        Assert.DoesNotContain("RedirectToPage(", Read("Pages", "Workbench", "Admin", "SeatGroups.cshtml.cs"));
        Assert.Contains("public override IReadOnlyList<CopilotInsights.Pages.PageTab> Parts", models);
    }

    [Fact]
    public void What_a_Workbench_change_did_stays_in_view_where_the_page_was_left()
    {
        var css = Read("wwwroot", "workbench.css");
        Assert.Matches(@"\.wb > \.alert-ok, \.wb > \.alert-bad \{ position: sticky; top: calc\(var\(--pin, 0px\) \+ 8px\);", css);
        /* A form or card with an id is a place the script keeps, as a panel is; and it opens under the message. */
        Assert.Contains("el.closest('section.panel[id], .wb form[id], .wb .card[id]')", Read("wwwroot", "site.js"));
        Assert.Contains(".wb form[id], .wb .card[id] { scroll-margin-top:", css);
        var layout = Read("Pages", "Shared", "_Layout.cshtml");
        Assert.Contains("<div class=\"alert alert-ok\" role=\"status\">", layout);
        Assert.Contains("<div class=\"alert alert-bad\" role=\"alert\">", layout);
    }

    [Fact]
    public void A_Workbench_admin_page_says_where_it_is_under_Admin()
    {
        foreach (var f in Directory.GetFiles(Path.Combine(Root(), "dashboard", "CopilotInsights", "Pages", "Workbench", "Admin"), "*.cshtml"))
        {
            var page = File.ReadAllText(f);
            Assert.DoesNotContain("<div class=\"crumbs\">Workbench settings</div>", page);
            Assert.Contains("<div class=\"crumbs\">@await Model.CrumbAsync()</div>", page);
        }
        Assert.Equal("Admin › Access", CopilotInsights.Pages.AdminMenu.Crumb("/workbench/Admin/Roles"));
        Assert.Equal("Admin › Seat management setup", CopilotInsights.Pages.AdminMenu.Crumb("/workbench/Admin/SeatGroups"));
        Assert.Equal("Admin › Workbench setup", CopilotInsights.Pages.AdminMenu.Crumb("/workbench/Admin/Raci", seatsOnly: false));
        Assert.Equal("Admin › Settings", CopilotInsights.Pages.AdminMenu.Crumb("/workbench/Admin/Settings"));
    }

    /* ---- The start page ------------------------------------------------------------------------------- */

    [Fact]
    public void The_start_page_has_a_card_for_every_section_of_the_menu_the_Workbenchs_included()
    {
        var index = Read("Pages", "Index.cshtml");
        Assert.Contains("var groups = (await SiteMenu.ForAsync(Model.HttpContext, Model)).Groups.ToList();", index);
        Assert.DoesNotContain("IsWorkbenchPath", index);
        Assert.Contains("@foreach (var g in groups)", index);
        /* The section has its color on a card as in the menu. */
        Assert.Contains("[data-grp=\"Copilot Seat Management\"] { --sec:", Read("wwwroot", "site.css"));
    }

    /// <summary>
    /// Ad hoc reporting is offered once: as its role. Every report in the section needs the role, so a section box would
    /// open a header with nothing under it; a tick stored before is still shown, so a save keeps it, and the rules that
    /// read grants are untouched.
    /// </summary>
    [Fact]
    public void Ad_hoc_reporting_is_offered_once_as_its_role_and_a_tick_stored_before_is_kept()
    {
        var none = CopilotInsights.Pages.Admin.SectionPicker.Boxes(new HashSet<string>());
        Assert.DoesNotContain("value=\"adhoc\"", none);
        /* Weekly report is given as its role too, the same way. */
        Assert.DoesNotContain("value=\"weekly-report\"", none);
        foreach (var s in Sections.All.Where(s => s.Key is not (Sections.Adhoc or Sections.WeeklyReport) && !s.Workbench)) Assert.Contains($"value=\"{s.Key}\"", none);
        var held = CopilotInsights.Pages.Admin.SectionPicker.Boxes(new HashSet<string> { Sections.Adhoc, Sections.People });
        Assert.Contains("value=\"adhoc\" checked", held);
        Assert.Contains("It is given as the role Ad hoc reporting, under Other roles", CopilotInsights.Pages.Admin.SectionPicker.Tip(Sections.Find(Sections.Adhoc)!));
        /* Every report of the section needs the role: that is why the box alone gave nothing. */
        Assert.Equal(Roles.AdhocReporting, CopilotInsights.Pages.Nav.Groups.Single(g => g.Key == Sections.Adhoc).Role);
        Assert.Contains("public override string? RequiredRole => Roles.AdhocReporting;", Read("Pages", "Adhoc", "Adhoc.cs"));
        /* The editor and a profile both offer the role; what a grant gives is read as before. */
        Assert.Contains("r == Roles.Organization || r == Roles.AdhocReporting || r == Roles.Preview", Read("Pages", "Admin", "Admin.cs"));
        Assert.Contains("|| r == Roles.Organization || r == Roles.AdhocReporting || current.Any(c => c.Role == r)", Read("Pages", "Admin", "Profiles.cs"));
        var bySection = AccessRules.Resolve([new ViewerService.GrantRow("a@contoso.com", "User", Roles.Sections, null, false, null, "adhoc", true)]);
        var byRole = AccessRules.Resolve([new ViewerService.GrantRow("a@contoso.com", "User", Roles.AdhocReporting, null, false, null)]);
        Assert.Contains(Roles.AdhocReporting, bySection.Roles);
        Assert.Contains(Sections.Adhoc, byRole.Sections);
    }

    /// <summary>
    /// The Workbench has one step in the access editor and in a profile, under the name its menu has, holding everything
    /// that opens it: its section and its three central roles. Only the words follow what the Workbench is used for.
    /// </summary>
    [Fact]
    public void The_Workbench_has_one_name_and_one_step_in_the_access_editor()
    {
        static HashSet<string> Ticked(params string[] k) => new(k, StringComparer.OrdinalIgnoreCase);
        /* Copilot seats only: the menu's own name, one box for it, and Ownership and approvals only where ticked before. */
        Assert.Equal("Copilot Seat Management", CopilotInsights.Pages.Admin.SectionPicker.WorkbenchLegend(true));
        Assert.Equal("Copilot Seat Management", Sections.NameOf(Sections.WorkbenchRegistry, true));
        Assert.Equal([Sections.WorkbenchRegistry], CopilotInsights.Pages.Admin.SectionPicker.WorkbenchOffered(Ticked(), true).Select(s => s.Key));
        Assert.Equal([Sections.WorkbenchOwnership, Sections.WorkbenchRegistry],
            CopilotInsights.Pages.Admin.SectionPicker.WorkbenchOffered(Ticked(Sections.WorkbenchOwnership), true).Select(s => s.Key));
        Assert.Equal(["Copilot seats", "Lines of business"], CopilotInsights.Pages.Admin.SectionPicker.Reports(Sections.WorkbenchRegistry, true));
        var fresh = CopilotInsights.Pages.Admin.SectionPicker.WorkbenchStep(Ticked(), true, true, "ROLES");
        Assert.Contains("value=\"wb-registry\"", fresh);
        Assert.DoesNotContain("wb-ownership", fresh);
        Assert.Contains("For their own line of business", fresh);
        Assert.Contains("For every line of business: the central team", fresh);
        Assert.Contains("<fieldset class=\"roles\"><legend>Roles</legend>ROLES</fieldset>", fresh);
        Assert.Contains("Seat management roles", fresh);
        foreach (var old in new[] { "Governance Workbench", "Ownership registry", "Ownership and approvals" }) Assert.DoesNotContain(old, fresh);
        /* A tick stored before is shown, so a save keeps it, and says it opens nothing in this menu. */
        var kept = CopilotInsights.Pages.Admin.SectionPicker.WorkbenchStep(Ticked(Sections.WorkbenchOwnership), true, true, "");
        Assert.Contains("value=\"wb-ownership\" checked", kept);
        Assert.Contains("Ownership and approvals (whole Workbench only)", kept);
        /* A database that cannot store sections yet: the roles only. */
        Assert.DoesNotContain("name=\"section\"", CopilotInsights.Pages.Admin.SectionPicker.WorkbenchStep(Ticked(), true, false, "ROLES"));

        /* The whole Workbench: its own name, both sections, and the roles named for it. */
        Assert.Equal("Governance Workbench", CopilotInsights.Pages.Admin.SectionPicker.WorkbenchLegend(false));
        Assert.Equal(2, CopilotInsights.Pages.Admin.SectionPicker.WorkbenchOffered(Ticked(), false).Count);
        Assert.Equal("Ownership registry", Sections.NameOf(Sections.WorkbenchRegistry, false));
        Assert.Equal("Ownership and approvals", Sections.NameOf(Sections.WorkbenchOwnership, false));
        Assert.Equal(["Workbench", "Workbench operator", "Workbench auditor"], Roles.Workbench.Select(r => Roles.Title(r, false)));
        Assert.Equal(["Seat management", "Seat management operator", "Seat management auditor"], Roles.Workbench.Select(r => Roles.Title(r, true)));
        Assert.Equal("Licensing", Roles.Title(Roles.Licensing, false));

        /* Nothing about the Workbench is ticked in two places: not among Insights' sections, not among the other roles. */
        Assert.DoesNotContain("wb-", CopilotInsights.Pages.Admin.SectionPicker.Boxes(Ticked(Sections.WorkbenchRegistry, Sections.WorkbenchOwnership)));
        var editor = Read("Pages", "Admin", "Admin.cs");
        Assert.Contains("var offered = Roles.All.Where(r => r == Roles.Organization || r == Roles.AdhocReporting || r == Roles.Preview\n            || (r == Roles.Stories && (SuccessStories.Offered || rows.Any(x => Is(x.Role, r))))).ToList();", editor.Replace("\r\n", "\n"));
        Assert.Contains("SectionPicker.WorkbenchStep(ticked, _seatsOnly, _has31, string.Concat(Roles.Workbench.Select(r => RoleBox(r))))", editor);
        var profile = Read("Pages", "Admin", "Profiles.cs");
        Assert.Contains("SectionPicker.WorkbenchStep(ticked, _seatsOnly, hasSections,", profile);
        Assert.Contains("(Viewer.IsAdmin || r != Roles.Admin) && !Roles.IsWorkbench(r)", profile);
        Assert.DoesNotContain("Governance Workbench", Read("Pages", "Admin", "SectionPicker.cs").Split("public static class")[1]);
        /* The field names are the ones the save has always read: a section, a role. */
        Assert.Contains("string[]? section, string[]? role", editor);
        Assert.Contains("|| (workbenchOn && Roles.IsWorkbench(r))", editor);
        /* The words on the other pages follow the same rule. */
        Assert.Contains("Copilot seats also needs Copilot Seat Management opened for the person in Admin › Access", Read("Pages", "Workbench", "AccessDenied.cshtml"));
        Assert.DoesNotContain("GovernanceOperator, GovernanceAuditor: work in the Governance Workbench", Read("Infrastructure", "FieldTips.cs"));
        Assert.Contains("[\"seatAccess\"]", Read("Infrastructure", "FieldTips.cs"));
        /* A link to a panel that sits on a tab names the tab: the fragment alone would open the first tab, where the panel is not. */
        Assert.Contains("/workbench/Admin/SeatGroups?tab=environments#environments", Read("Pages", "Workbench", "Registry", "_StudioFigures.cshtml"));
    }

    /// <summary>
    /// The new words change nothing a grant stores or opens: the keys and role codes are the ones stored before, and the
    /// Workbench pages a grant opens are worked out by the same rule, whatever the Workbench is used for.
    /// </summary>
    [Fact]
    public void The_Workbench_names_change_no_key_no_role_and_nothing_a_grant_opens()
    {
        Assert.Equal("wb-ownership", Sections.WorkbenchOwnership);
        Assert.Equal("wb-registry", Sections.WorkbenchRegistry);
        Assert.Equal(["Governance", "GovernanceOperator", "GovernanceAuditor"], Roles.Workbench);
        foreach (var seats in new[] { true, false })
            foreach (var s in Sections.All)
            {
                var shown = Sections.Shown(s, seats);
                Assert.Equal((s.Key, s.NamedRole, s.Workbench), (shown.Key, shown.NamedRole, shown.Workbench));
                if (!s.Workbench) Assert.Equal(s, shown);
            }
        /* The stored names stay the default, for everything that reads them without asking. */
        Assert.Equal("Ownership registry", Sections.NameOf(Sections.WorkbenchRegistry));
        Assert.Equal("Leadership, Ownership and approvals", Sections.Names("wb-ownership,leadership"));
        Assert.Equal("Leadership, Copilot Seat Management", Sections.Names("wb-registry,leadership", true));

        static HashSet<string> Set(params string[] r) => new(r, StringComparer.OrdinalIgnoreCase);
        static void Opens(string[] expected, HashSet<string> roles, HashSet<string> sections) =>
            Assert.True(Governance.Web.Infrastructure.PrincipalLoader.PageRoles(roles, sections).SetEquals(expected),
                $"{string.Join(",", roles)} + {string.Join(",", sections)}: {string.Join(",", Governance.Web.Infrastructure.PrincipalLoader.PageRoles(roles, sections))}");
        const string User = Governance.Domain.AppRoles.User, Registry = Governance.Domain.AppRoles.Registry, Central = Governance.Domain.AppRoles.Central,
            Operator = Governance.Domain.AppRoles.Operator, Auditor = Governance.Domain.AppRoles.Auditor, Admin = Governance.Domain.AppRoles.Admin;
        Opens([], Set(), Set());
        Opens([Registry], Set(), Set(Sections.WorkbenchRegistry));
        Opens([User], Set(), Set(Sections.WorkbenchOwnership));
        Opens([User, Registry], Set(), Set(Sections.WorkbenchOwnership, Sections.WorkbenchRegistry));
        Opens([User, Registry, Central], Set(Roles.Governance), Set());
        Opens([User, Registry, Central, Operator], Set(Roles.GovernanceOperator), Set());
        Opens([Auditor], Set(Roles.GovernanceAuditor), Set());
        Opens([Auditor, Registry], Set(Roles.GovernanceAuditor), Set(Sections.WorkbenchRegistry));
        Opens([User, Registry, Admin], Set(Roles.Admin), Set());
        /* A grant resolves to the same roles and sections: the section keys in, the section keys out. */
        var seat = AccessRules.Resolve([new ViewerService.GrantRow("a@contoso.com", "User", Roles.Sections, null, false, null, "wb-registry,wb-ownership", false)]);
        Assert.True(seat.Sections.SetEquals([Sections.WorkbenchRegistry, Sections.WorkbenchOwnership]));
        Assert.DoesNotContain(seat.Roles, Roles.IsWorkbench);
        var team = AccessRules.Resolve([new ViewerService.GrantRow("a@contoso.com", "User", Roles.Governance, null, false, null)]);
        Assert.Contains(Roles.Governance, team.Roles);
        Assert.DoesNotContain(Sections.WorkbenchRegistry, team.Sections);

        /* Check access says it in the menu's words. */
        var own = Governance.Web.Infrastructure.WorkbenchAccess.PagesOpened(Governance.Web.Infrastructure.PrincipalLoader.PageRoles(Set(), Set(Sections.WorkbenchRegistry)), seatsOnly: true);
        Assert.Equal(["Copilot seats for the lines of business their seat roles cover, and the list of lines of business"], own);
        var all = Governance.Web.Infrastructure.WorkbenchAccess.PagesOpened(Governance.Web.Infrastructure.PrincipalLoader.PageRoles(Set(Roles.GovernanceOperator)), seatsOnly: true);
        Assert.Contains("Copilot seats and Lines of business, for every line of business", all);
        Assert.Contains(all, p => p.Contains("sync and freshness"));
        Assert.DoesNotContain(all, p => p.Contains("Ownership") || p.Contains("approval"));
        Assert.Empty(Governance.Web.Infrastructure.WorkbenchAccess.PagesOpened(Governance.Web.Infrastructure.PrincipalLoader.PageRoles(Set(), Set(Sections.WorkbenchOwnership)), seatsOnly: true));

        /* Who loses access: the section the work is done in, by what the Workbench is used for. */
        Assert.Equal(Sections.WorkbenchRegistry, CopilotInsights.Pages.Admin.AccessModel.WorkSection(true));
        Assert.Equal(Sections.WorkbenchOwnership, CopilotInsights.Pages.Admin.AccessModel.WorkSection(false));

        /* Profiles: named as the roles are, and the owner's starter holds only what opens something. */
        Assert.Equal("Seat management", AccessProfiles.Describe([new(Roles.Governance)]));
        Assert.Equal("Workbench", AccessProfiles.Describe([new(Roles.Governance)], false));
        Assert.Equal("Leadership, Copilot Seat Management for their own team", AccessProfiles.Describe([AccessProfiles.SectionsOf(false, false, Sections.Leadership, Sections.WorkbenchRegistry)]));
        var seatNames = AccessProfiles.Proposals([], [], [], true, true);
        Assert.Contains(seatNames, p => p.Name == "Seat management team");
        Assert.Contains(seatNames, p => p.Name == "Seat management auditor");
        Assert.DoesNotContain(seatNames, p => p.Name.Contains("Governance") || p.Name.Contains("Workbench"));
        Assert.DoesNotContain(seatNames, p => p.Roles.Any(r => (r.Sections ?? "").Contains(Sections.WorkbenchOwnership)));
        Assert.Contains(AccessProfiles.Proposals([], [], [], true, false), p => p.Roles.Any(r => (r.Sections ?? "").Contains(Sections.WorkbenchOwnership)));
    }
}
