using CopilotInsights.Infrastructure;
using CopilotInsights.Pages;
using Governance.Web.Infrastructure;
using Xunit;
using AppRoles = Governance.Domain.AppRoles;
using GrantRow = CopilotInsights.Infrastructure.ViewerService.GrantRow;

namespace CopilotInsights.Tests;

/// <summary>
/// The order of the menu, part by part with a rule between: the report sections by name, A to Z; Ad hoc reporting;
/// Agent onboarding; the Workbench's sections (Copilot Seat Management); Admin last. Each section's pages by title, A to
/// Z. Only the order changes: every section and page a person had is still there, none is added, and the section a page
/// listed in several is reached through is the one it was.
/// </summary>
public class MenuOrderTests
{
    static readonly string[] Reports =
        ["Adoption", "Agents", "AI apps and controls", "AI platforms", "App owners", "Compliance",
         "Enablement", "Forecasting", "Leadership", "Licensing", "People", "Regions", "Security", "Weekly report"];

    /// <summary>The report sections as the menu shows them: the reports, then Ad hoc reporting, then Agent onboarding.</summary>
    static readonly string[] ByName = [.. Reports, "Ad hoc reporting", "Agent onboarding"];

    /// <summary>The sections as Nav.Groups declares them: the order that decides the section a shared page is reached through.</summary>
    static readonly string[] Declared =
        ["Leadership", "Adoption", "Licensing", "Security", "Compliance", "Agents", "Agent onboarding", "Enablement", "Forecasting", "Regions",
         "People", "App owners", "AI apps and controls", "AI platforms", "Ad hoc reporting", "Weekly report", "Admin"];

    static GrantRow Role(string role, bool wide = false) => new("me@contoso.com", "User", role, null, wide, null);

    static GrantRow Section(string keys, bool wide = false, bool named = false) => new("me@contoso.com", "User", Roles.Sections, null, wide, null, keys, named);

    static Viewer V(int? level, params GrantRow[] grants)
    {
        var a = AccessRules.Resolve(grants);
        return new()
        {
            WindowsName = @"CONTOSO\me", Upn = "me@contoso.com", Level = level, InDirectory = true, Roles = a.Roles, AdminPaths = a.Paths,
            SectionKeys = a.Sections, OrgWideSections = a.OrgWideSections, NamedSectionKeys = a.NamedSections, OrgWideRoles = a.OrgWideRoles,
        };
    }

    static Viewer Everything(bool admin = false) =>
        V(1, [Section(string.Join(",", Sections.Keys), true, true), Role(Roles.Organization), .. admin ? new[] { Role(Roles.Admin) } : []]);

    static NavGroup Seats() => new(Sections.SeatManagement, "Each line of business's Copilot license holders and their use", [new NavPage("Copilot seats", "/workbench/Registry/Seats")]);

    static IReadOnlyList<NavGroup> WholeWorkbench() =>
        WorkbenchNav.For(new WebPrincipal { IsAuthenticated = true, AppRoles = new HashSet<string>([AppRoles.User, AppRoles.Central, AppRoles.Operator, AppRoles.Auditor, AppRoles.Admin], StringComparer.OrdinalIgnoreCase) }, true);

    static List<string> Names(IEnumerable<NavGroup> groups) => [.. groups.Select(g => g.Persona)];

    static string Source(params string[] path)
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine([d.FullName, .. path]))) return File.ReadAllText(Path.Combine([d.FullName, .. path]));
        throw new FileNotFoundException(string.Join('/', path));
    }

    [Fact]
    public void The_report_sections_are_listed_by_name_whatever_order_they_come_in()
    {
        var given = Nav.For(Everything());
        Assert.Equal(Declared[..^1], Names(given));   // every report section, as declared
        Assert.Equal(ByName, Names(SiteMenu.Order(given)));
        Assert.Equal(ByName, Names(SiteMenu.Order([.. given.Reverse()])));
        /* By name without regard to case: AI apps and controls is among the A's, after Agents. */
        Assert.Equal(Reports.OrderBy(n => n, StringComparer.OrdinalIgnoreCase), Reports);
        /* A person with a few sections has those few, by name, and Agent onboarding in its own part after them. */
        Assert.Equal(["Agents", "Leadership", "Security", "Agent onboarding"],
            Names(SiteMenu.Order(Nav.For(V(4, Section($"{Sections.Security},{Sections.Leadership},{Sections.AgentOnboarding}"))))));
    }

    [Fact]
    public void Copilot_Seat_Management_follows_the_reports_and_Admin_is_always_last()
    {
        /* Wherever the seat section and Admin are given, the reports come first, then seat management, then Admin. */
        var reports = Nav.For(Everything(admin: true));
        Assert.Equal("Admin", reports[^1].Persona);
        foreach (var given in new IReadOnlyList<NavGroup>[] { [.. reports, Seats()], [Seats(), .. reports], [reports[^1], Seats(), .. reports.Take(reports.Count - 1)] })
        {
            Assert.Equal([.. ByName, Sections.SeatManagement, "Admin"], Names(SiteMenu.Order(given)));
            /* And as the menu is shown, with Admin as its entries. */
            Assert.Equal([.. ByName, Sections.SeatManagement, "Admin"], Names(AdminMenu.Arrange(SiteMenu.Order(given)).Groups));
        }
        /* Someone who is no administrator: the reports, then seat management, and no Admin. */
        Assert.Equal(["Leadership", Sections.SeatManagement], Names(AdminMenu.Arrange(SiteMenu.Order([Seats(), .. Nav.For(V(4, Section(Sections.Leadership)))])).Groups));
        /* Seat management alone, and Admin alone, are the whole menu. */
        Assert.Equal([Sections.SeatManagement], Names(SiteMenu.Order([Seats()])));
        Assert.Equal(["Admin"], Names(SiteMenu.Order(Nav.For(V(null, Role(Roles.Admin))))));
        Assert.Empty(SiteMenu.Order([]));
    }

    [Fact]
    public void The_whole_Workbench_keeps_its_sections_together_by_name()
    {
        var workbench = WholeWorkbench();
        Assert.True(workbench.Count > 1);
        var menu = SiteMenu.Order([.. workbench, .. Nav.For(Everything(admin: true))]);
        Assert.Equal([.. ByName, .. Names(workbench).Order(StringComparer.OrdinalIgnoreCase), "Admin"], Names(menu));
    }

    [Fact]
    public void Only_the_order_changes_for_anyone()
    {
        var random = new Random(398);
        var keys = Sections.Keys.ToList();
        for (var n = 0; n < 400; n++)
        {
            var mine = keys.Where(_ => random.Next(3) == 0).ToList();
            var grants = new List<GrantRow>();
            if (mine.Count > 0) grants.Add(Section(string.Join(",", mine), random.Next(2) == 0, random.Next(2) == 0));
            grants.AddRange(AccessRules.OlderRoles.Where(_ => random.Next(6) == 0).Select(r => Role(r, random.Next(2) == 0)));
            if (random.Next(4) == 0) grants.Add(Role(Roles.Admin));
            var v = V(random.Next(1, 8), [.. grants]);
            List<NavGroup> given = [.. Nav.For(v, privacyMode: random.Next(5) == 0)];
            if (random.Next(2) == 0) given.Insert(random.Next(given.Count + 1), Seats());
            var ordered = SiteMenu.Order(given);
            /* The same sections with the same pages, each section's pages by title, A to Z. */
            Assert.Equal(given.Count, ordered.Count);
            Assert.All(given, g => Assert.Equal(g.Pages.Select(p => p.Path).Order(), Assert.Single(ordered, o => o.Persona == g.Persona && o.Who == g.Who).Pages.Select(p => p.Path).Order()));
            /* Admin's own pages become its entries, which AdminMenu.Arrange puts in order. */
            Assert.All(ordered.Where(o => SiteMenu.PartOf(o) != SiteMenu.Part.Admin), o => Assert.Equal(o.Pages.Select(p => p.Title).Order(StringComparer.OrdinalIgnoreCase), o.Pages.Select(p => p.Title)));
            Assert.Equal(given.SelectMany(g => g.Pages).Select(p => p.Path).Order(), ordered.SelectMany(g => g.Pages).Select(p => p.Path).Order());
            /* By name within the reports; the parts in their order. */
            var parts = ordered.Select(SiteMenu.PartOf).ToList();
            Assert.Equal(parts.Order(), parts);
            var names = Names(ordered.Where(g => SiteMenu.PartOf(g) == SiteMenu.Part.Reports));
            Assert.Equal(names.OrderBy(x => x, StringComparer.OrdinalIgnoreCase), names);
        }
    }

    [Fact]
    public void The_sections_keep_their_own_order_so_a_shared_page_is_reached_as_before()
    {
        /* Nav.Groups is not sorted: the first section listing a page that a person may open is the one they reach it
           through, and that decides whose figures the page shows them. */
        Assert.Equal(Declared, Names(Nav.Groups));
        Assert.Equal(Declared[..^1], Names(Nav.For(Everything())));
        var v = Everything();
        Assert.Equal("Licensing", Nav.SectionFor(Nav.NonHuman, v)?.Persona);
        Assert.Equal("Compliance", Nav.SectionFor("/compliance/person", v)?.Persona);
        Assert.Equal("AI apps and controls", Nav.SectionFor("/governance/ai-apps", v)?.Persona);
        Assert.Equal("Leadership", Nav.SectionOf("/leadership")?.Persona);
        /* The keys a grant stores keep their order too. */
        Assert.Equal("agents,agent-onboarding", Sections.Format([Sections.AgentOnboarding]));
        var sorter = Source("dashboard", "CopilotInsights", "Pages", "AdminMenu.cs");
        Assert.Contains("var menu = AdminMenu.Arrange(Order([.. groups, .. workbench]), seats);", sorter);
        Assert.DoesNotContain("OrderBy", Source("dashboard", "CopilotInsights", "Pages", "Nav.cs").Split("public static readonly IReadOnlyList<NavGroup> Groups")[0]);
    }

    [Fact]
    public void The_menu_has_its_parts_and_says_which_is_which()
    {
        var zones = SiteMenu.Zones([Seats(), .. Nav.For(Everything(admin: true))]);
        Assert.Equal([SiteMenu.Part.Reports, SiteMenu.Part.Adhoc, SiteMenu.Part.Onboarding, SiteMenu.Part.Workbench, SiteMenu.Part.Admin], zones.Select(z => z.Part));
        Assert.Equal(Reports, Names(zones[0].Groups));
        Assert.Equal("Reports, A to Z", zones[0].Name);
        Assert.True(zones[0].Named);
        /* One section named as its part is not announced twice. */
        Assert.Equal(["Ad hoc reporting"], Names(zones[1].Groups));
        Assert.False(zones[1].Named);
        Assert.Equal(["Agent onboarding"], Names(zones[2].Groups));
        Assert.False(zones[2].Named);
        Assert.Equal(Sections.SeatManagement, zones[3].Name);
        Assert.False(zones[3].Named);
        Assert.Equal("Admin", zones[4].Name);
        Assert.False(zones[4].Named);
        /* The three report parts are AI Insights' reports, for Help. */
        Assert.Equal([true, true, true, false, false], zones.Select(z => SiteMenu.IsReports(z.Part)));
        /* A part with no section is left out, so no rule is drawn for it. */
        Assert.Equal([SiteMenu.Part.Reports], SiteMenu.Zones(Nav.For(V(4, Section(Sections.Leadership)))).Select(z => z.Part));
        Assert.Equal([SiteMenu.Part.Workbench], SiteMenu.Zones([Seats()]).Select(z => z.Part));
        Assert.Empty(SiteMenu.Zones([]));
        /* With the whole Workbench its sections are one part, named for it. */
        var whole = SiteMenu.Zones([.. WholeWorkbench(), .. Nav.For(Everything())], seatsOnly: false);
        var wz = Assert.Single(whole, z => z.Part == SiteMenu.Part.Workbench);
        Assert.Equal(Sections.WholeWorkbench, wz.Name);
        Assert.True(wz.Named);
        Assert.Equal(Names(WholeWorkbench()).Order(StringComparer.OrdinalIgnoreCase), Names(wz.Groups));
    }

    [Fact]
    public void The_layout_draws_the_parts_and_the_start_page_follows_the_same_order()
    {
        var layout = Source("dashboard", "CopilotInsights", "Pages", "Shared", "_Layout.cshtml");
        Assert.Contains("@foreach (var z in SiteMenu.Zones(groups, menu.SeatsOnly))", layout);
        Assert.Contains("<div class=\"zone\" data-zone=\"@z.Part\" role=\"@(z.Named ? \"group\" : null)\" aria-label=\"@(z.Named ? z.Name : null)\">", layout);
        Assert.Contains("@foreach (var g in z.Groups)", layout);
        /* Your most used stays above the parts, and the sections still fold and are found as they were. */
        Assert.True(layout.IndexOf("class=\"grp mine\"", StringComparison.Ordinal) < layout.IndexOf("SiteMenu.Zones(", StringComparison.Ordinal));
        Assert.Contains("<div class=\"grp @(here ? \"here open\" : \"\")\" data-grp=\"@g.Persona\" data-who=\"@g.Who\">", layout);
        /* On a narrow window the button names the section this person reaches the page through. */
        Assert.Contains("var through = page is null ? null : Nav.SectionFor(path, viewer, page.HiddenReports)?.Persona;", layout);
        var css = Source("dashboard", "CopilotInsights", "wwwroot", "site.css");
        Assert.Contains("nav.side .zone + .zone { border-top: 1px solid var(--rule);", css);
        Assert.Contains("nav.side.finding .zone + .zone { border-top: 0;", css);
        /* The script finds the sections wherever they are in the list. */
        Assert.Contains("nav.querySelectorAll('.grp')", Source("dashboard", "CopilotInsights", "wwwroot", "site.js"));
        Assert.Contains("var groups = (await SiteMenu.ForAsync(Model.HttpContext, Model)).Groups.ToList();", Source("dashboard", "CopilotInsights", "Pages", "Index.cshtml"));
    }
}
