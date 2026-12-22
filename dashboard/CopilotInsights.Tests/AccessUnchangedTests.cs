using System.Text.RegularExpressions;
using CopilotInsights.Data;
using CopilotInsights.Infrastructure;
using CopilotInsights.Pages;
using CopilotInsights.Pages.Admin;
using CopilotInsights.Tests.Review2412A;
using Xunit;
using GrantRow = CopilotInsights.Infrastructure.ViewerService.GrantRow;

namespace CopilotInsights.Tests;

/// <summary>
/// What a set of grants gives, written out so two sets can be compared: the roles, the sections, the sections shown for
/// the whole organization, the Admin pages, the beta reports, and whether the grants let their holder past the level
/// limit. The Sections role itself is left out: it marks that a section grant is held and decides nothing (a holder of
/// an older role is let in by that role, as a holder of a section grant is by this one, which the last value shows).
/// </summary>
static class Effective
{
    static string J(IEnumerable<string> values) => string.Join(",", values.Select(v => v.ToLowerInvariant()).Distinct().Order(StringComparer.Ordinal));

    public static string Of(IEnumerable<GrantRow> grants)
    {
        var a = AccessRules.Resolve(grants);
        return $"roles={J(a.Roles.Where(r => !string.Equals(r, Roles.Sections, StringComparison.OrdinalIgnoreCase)))} | sections={J(a.Sections)} | whole-org={J(a.OrgWideSections)}" +
               $" | admin-pages={J(a.Paths)} | preview={(a.PreviewAll ? "all" : J(a.Preview))} | let-in={a.Roles.Any(Roles.Admits)}";
    }
}

/// <summary>
/// The rule dash.usp_ConvertOlderRoles follows (sql/Create-CopilotDashboardProcedure.sql), written here a second time
/// so it can be run against the dashboard's own reading of grants (<see cref="AccessRules.Resolve"/>): a holder's older
/// roles become one section grant with named people, unless one of four things would make that a different access.
/// </summary>
static class OlderRoleConversion
{
    public const string MixedScope = "mixed scope", StoredForm = "stored form", ScopeDiffers = "scope differs", NamedPeople = "named people";

    static bool Is(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>One holder's rows (a person's or group's own grants, or a profile's roles) after the conversion, and why they were left if they were.</summary>
    public static (List<GrantRow> After, string? Left) Convert(IReadOnlyList<GrantRow> holder)
    {
        var older = holder.Where(g => AccessRules.IsOlder(g.Role)).ToList();
        if (older.Count == 0) return ([.. holder], null);
        var row = holder.FirstOrDefault(g => Is(g.Role, Roles.Sections));
        var keys = Sections.Parse(row?.Sections);
        /* As the procedure reads the column: lower case, spaces out; each known key once and nothing else, or it is not rewritten. */
        var stored = (row?.Sections ?? "").ToLowerInvariant().Replace(" ", "");
        var tokens = stored.Split(',');
        var plain = stored.Length == 0 || (tokens.All(t => Sections.Keys.Contains(t)) && tokens.Distinct().Count() == tokens.Length);
        var wide = older[0].OrgWide;
        string? left =
            older.Any(o => o.OrgWide != wide) ? MixedScope
            : !plain ? StoredForm
            : keys.Count > 0 && row!.OrgWide != wide ? ScopeDiffers
            : row is { NamedPeople: false } && keys.Any(k => Sections.Find(k)!.NamedRole is { } need && !older.Any(o => Is(o.Role, need))) ? NamedPeople
            : null;
        if (left is not null) return ([.. holder], left);
        var merged = Sections.All.Where(s => keys.Contains(s.Key) || older.Any(o => Is(o.Role, s.NamedRole ?? ""))).Select(s => s.Key);
        var first = holder[0];
        var after = holder.Where(g => !AccessRules.IsOlder(g.Role) && !Is(g.Role, Roles.Sections)).ToList();
        after.Add(new GrantRow(first.Principal, first.PrincipalType, Roles.Sections, null, wide, first.ProfileId, string.Join(",", merged), true));
        return (after, null);
    }
}

/// <summary>
/// 3.9.0 moves the Access pages, the Admin menu and the older role grants. Nobody sees more or less for it: these tests
/// hold that, beside <see cref="SecurityModelTests"/>.
/// </summary>
public class AccessUnchangedTests
{
    const string P = "holder@contoso.com";
    static GrantRow G(string role, bool wide = false, string? sections = null, bool named = false, string? pages = null) => new(P, "User", role, pages, wide, null, sections, named);
    static string Sql(string file) => Source.Read("..", "..", "sql", file);

    /* ---- The older roles ------------------------------------------------------------------------ */

    public static TheoryData<string, GrantRow[], string?> Cases => new()
    {
        { "one older role", [G(Roles.Licensing)], null },
        { "two, both for the whole organization", [G(Roles.Adoption, true), G(Roles.Security, true)], null },
        { "two that differ on the whole organization", [G(Roles.Adoption, true), G(Roles.Security)], OlderRoleConversion.MixedScope },
        { "beside sections without named lists", [G(Roles.Sections, sections: "leadership,regions"), G(Roles.Agents)], null },
        { "beside a section whose named lists are not shown", [G(Roles.Sections, sections: "leadership,security"), G(Roles.Adoption)], OlderRoleConversion.NamedPeople },
        { "beside sections for the whole organization", [G(Roles.Sections, true, "leadership"), G(Roles.Compliance)], OlderRoleConversion.ScopeDiffers },
        { "its own section, with named people already", [G(Roles.Sections, sections: "adoption", named: true), G(Roles.Adoption)], null },
        { "a section grant with a key nobody knows", [G(Roles.Sections, sections: "leadership,bogus"), G(Roles.Agents)], OlderRoleConversion.StoredForm },
        { "beside Organization and a limited Admin", [G(Roles.Enablement), G(Roles.Platforms), G(Roles.Organization), G(Roles.Admin, pages: "/admin/health,/admin/audit")], null },
        { "an empty section grant", [G(Roles.Sections), G(Roles.Licensing, true)], null },
        { "a section grant typed with capitals and spaces", [G(Roles.Sections, sections: "Leadership, Security", named: true), G(Roles.Agents)], null },
        { "Ad hoc reporting's section without its named lists", [G(Roles.Sections, sections: "adhoc,people"), G(Roles.Compliance)], OlderRoleConversion.NamedPeople },
        { "no older role at all", [G(Roles.AdhocReporting), G(Roles.Preview)], null },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void An_older_role_becomes_a_section_grant_only_where_that_is_the_same_access(string what, GrantRow[] holder, string? left)
    {
        var (after, why) = OlderRoleConversion.Convert(holder);
        Assert.True(left == why, $"{what}: left for '{why}', expected '{left}'");
        Assert.Equal(Effective.Of(holder), Effective.Of(after));
        if (why is not null) Assert.Equal(holder, after);                                   // left exactly as it was
        else Assert.DoesNotContain(after, g => AccessRules.IsOlder(g.Role));               // or no older role remains
        /* A second pass finds nothing to do. */
        Assert.Equal(after, OlderRoleConversion.Convert(after).After);
    }

    [Fact]
    public void Every_mix_of_older_roles_and_a_section_grant_gives_the_same_access_after_as_before()
    {
        string?[] stored = [null, "leadership", "adoption", "licensing,forecasting", "leadership,security,adhoc", "wb-ownership,regions", string.Join(",", Sections.Keys), "Platforms , agents", "people,nothing"];
        var older = AccessRules.OlderRoles;
        int tried = 0, converted = 0;
        for (var mask = 1; mask < 1 << older.Length; mask++)
        {
            var held = older.Where((_, i) => (mask & 1 << i) != 0).ToList();
            /* All for the holder's own team, all for the whole organization, and the first one only. */
            foreach (var scope in held.Count > 1 ? new[] { 0, 1, 2 } : [0, 1])
            {
                var roles = held.Select((r, i) => G(r, scope == 1 || (scope == 2 && i == 0))).ToList();
                var rows = new List<GrantRow?> { null };
                foreach (var s in stored) foreach (var wide in new[] { false, true }) foreach (var named in new[] { false, true }) rows.Add(G(Roles.Sections, wide, s, named));
                foreach (var row in rows)
                {
                    /* Beside grants the conversion never touches. */
                    List<GrantRow> holder = [.. roles, G(Roles.Organization), G(Roles.Preview, pages: "/leadership/act"), G(Roles.Admin, pages: "/admin/access")];
                    if (row is not null) holder.Insert(0, row);
                    var (after, why) = OlderRoleConversion.Convert(holder);
                    Assert.Equal(Effective.Of(holder), Effective.Of(after));
                    if (why is not null) Assert.Equal(holder, after); else converted++;
                    tried++;
                }
            }
        }
        Assert.True(tried > 10_000 && converted > 2_000, $"{tried} tried, {converted} converted");
    }

    [Fact]
    public void People_reached_through_several_grants_see_the_same_after_each_holder_is_converted()
    {
        /* Access is the union of what reaches a person: their own grants, their groups', their profiles'. Each holder is
           converted on its own, so the union is unchanged when each part is. */
        List<List<GrantRow>> holders =
        [
            [G(Roles.Licensing, true)],
            [G(Roles.Sections, sections: "leadership,security"), G(Roles.Adoption)],              // left
            [G(Roles.Sections, sections: "agents", named: true), G(Roles.Agents), G(Roles.Organization)],
            [G(Roles.Compliance), G(Roles.Security, true)],                                        // left
        ];
        for (var mask = 1; mask < 1 << holders.Count; mask++)
        {
            var mine = holders.Where((_, i) => (mask & 1 << i) != 0).ToList();
            Assert.Equal(Effective.Of(mine.SelectMany(h => h)), Effective.Of(mine.SelectMany(h => OlderRoleConversion.Convert(h).After)));
        }
    }

    [Fact]
    public void The_procedure_knows_the_sections_and_the_older_roles_as_the_dashboard_does()
    {
        var proc = Sql("Create-CopilotDashboardProcedure.sql");
        var body = proc[proc.IndexOf("CREATE OR ALTER PROCEDURE dash.usp_ConvertOlderRoles", StringComparison.Ordinal)..];
        /* Each section, in the menu's order, with the role its named lists need. */
        var values = Regex.Match(body, @"INSERT INTO @sec VALUES (.*?);", RegexOptions.Singleline).Groups[1].Value;
        var listed = Regex.Matches(values, @"\((\d+), '([^']+)', (NULL|'[^']+')\)").Select(m => (Ord: int.Parse(m.Groups[1].Value), Key: m.Groups[2].Value, Role: m.Groups[3].Value.Trim('\''))).ToList();
        Assert.Equal(Sections.All.Select((s, i) => (i + 1, s.Key, s.NamedRole ?? "NULL")), listed);
        var old = Regex.Match(body, @"INSERT INTO @old VALUES (.*?);").Groups[1].Value;
        Assert.Equal(AccessRules.OlderRoles.Order(), Regex.Matches(old, @"'([^']+)'").Select(m => m.Groups[1].Value).Order());
        /* An older role is one whose own sections are exactly those whose named lists need it. */
        foreach (var r in AccessRules.OlderRoles)
            Assert.Equal(Sections.OfRole(r).Order(), Sections.All.Where(s => s.NamedRole == r).Select(s => s.Key).Order());
        /* The four reasons something is left, each said in words on Admin > Access. */
        Assert.Contains("Some of its older roles are for the whole organization and some are not", body);
        Assert.Contains("stored in a form this step does not rewrite", body);
        Assert.Contains("differ on whole organization", body);
        Assert.Contains("merged with the older roles it would show them in more sections", body);
        /* Nothing changes with @WhatIf, both tables change together, and what it did is in the audit log. */
        Assert.Contains("IF @WhatIf = 1", body);
        Assert.Contains("SET XACT_ABORT ON", body);
        Assert.True(body.IndexOf("BEGIN TRANSACTION", StringComparison.Ordinal) > body.IndexOf("IF @WhatIf = 1", StringComparison.Ordinal));
        Assert.Contains("INSERT INTO dash.AuditLog (Viewer, Kind, Page, Detail)", body);
    }

    [Fact]
    public void The_install_runs_the_conversion_and_the_dashboard_keeps_reading_the_older_roles()
    {
        var install = Source.Read("..", "..", "Install-CopilotAudit.ps1");
        Assert.Contains("if ($Dashboard -and -not $KeepOlderRoles) {", install);
        Assert.Contains("Invoke-Sql -Catalog $Database -Sql 'EXEC dash.usp_ConvertOlderRoles;'", install);
        Assert.Contains("IF OBJECT_ID(N'dash.RoleConversion', N'U') IS NULL", Sql("Create-CopilotDashboardSchema.sql"));
        /* An unconverted database works as it did: every older role still opens its own section with its named lists. */
        foreach (var r in AccessRules.OlderRoles)
        {
            var a = AccessRules.Resolve([G(r)]);
            Assert.Contains(r, a.Roles);
            Assert.NotEmpty(Sections.OfRole(r));
            Assert.Superset(Sections.OfRole(r).ToHashSet(), a.Sections);
            Assert.Empty(a.OrgWideSections);
            Assert.Superset(Sections.OfRole(r).ToHashSet(), AccessRules.Resolve([G(r, true)]).OrgWideSections);
        }
        /* The database still accepts them, so a grant made by a script or an older dashboard is not refused. */
        var schema = Sql("Create-CopilotDashboardSchema.sql");
        foreach (var r in AccessRules.OlderRoles) Assert.Contains($"'{r}'", schema);
    }

    [Fact]
    public void The_editor_never_grants_an_older_role_and_never_takes_one_away_unasked()
    {
        var page = Source.Read("Pages", "Admin", "Admin.cs");
        /* Offered only where held, ticked; a save touches it only then. */
        Assert.Contains("var older = rows.Where(r => AccessRules.IsOlder(r.Role))", page);
        Assert.Contains("|| (AccessRules.IsOlder(r) && rows.Any(x => Is(x.Role, r)))", page);
        /* What a save does not offer, it leaves: Admin for anyone but a full administrator, the Workbench's roles while it is off. */
        var save = Source.Method(page[page.IndexOf("public sealed partial class AccessModel", StringComparison.Ordinal)..], "OnPostSaveAsync");
        Assert.Contains("foreach (var r in editable)", save);
        Assert.DoesNotContain("DELETE FROM dash.RoleGrant WHERE Principal", save);   // only by the id of a row the form showed
    }

    /* ---- The Admin menu ------------------------------------------------------------------------- */

    static readonly IReadOnlyList<NavPage> AdminNav = Nav.Groups.First(g => g.Persona == AdminMenu.Persona).Pages;

    static Viewer Admin(params string[] limitedTo) => new()
    {
        WindowsName = @"CONTOSO\me", Upn = "me@contoso.com", Level = 4, InDirectory = true,
        Roles = new HashSet<string>(limitedTo.Length == 0 ? [Roles.Admin] : [], StringComparer.OrdinalIgnoreCase),
        AdminPaths = AccessRules.Resolve([new GrantRow("me@contoso.com", "User", Roles.Admin, limitedTo.Length == 0 ? null : string.Join(",", limitedTo), false, null)]).Paths,
    };

    [Fact]
    public void Six_entries_hold_every_Admin_page_and_each_keeps_its_address_as_its_right()
    {
        Assert.Equal(6, AdminMenu.Entries.Count);
        Assert.Equal(17, AdminNav.Count);
        var rights = AdminMenu.Entries.SelectMany(e => e.Items).Where(i => !i.Right.StartsWith("/workbench", StringComparison.OrdinalIgnoreCase)).Select(i => i.Right).Distinct().ToList();
        /* Every Admin page is reached through an entry, by the address an Admin grant limited to it has always stored. */
        Assert.Equal(AdminNav.Select(p => p.Path).Order(), rights.Order());
        /* And a link opens the page that its right names, or a tab of Access for Profiles. */
        foreach (var i in AdminMenu.Entries.SelectMany(e => e.Items))
            Assert.True(i.Path == i.Right || (i.Right == AccessModel.ProfilesAddress && i.Path == AccessModel.Address && i.Tab == "profiles"), i.Href);
        /* The boxes that limit an Admin grant store the same seventeen addresses, each once. */
        var boxes = Regex.Matches(AdminMenu.PageBoxes(new HashSet<string>()), "name=\"adminPage\" value=\"([^\"]+)\"").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(AdminNav.Select(p => p.Path).Order(), boxes.Order());
        Assert.Equal(AdminPages.Choices.Select(p => p.Path), AdminNav.Select(p => p.Path));
    }

    [Fact]
    public void The_menu_offers_nothing_the_viewer_could_not_open_before_and_loses_nothing()
    {
        var workbench = AdminMenu.Entries.SelectMany(e => e.Items).Select(i => i.Right).Where(r => r.StartsWith("/workbench", StringComparison.OrdinalIgnoreCase)).Distinct().ToList();
        var random = new Random(390);
        for (var n = 0; n < 500; n++)
        {
            /* Any mix of Admin pages (a limited grant), report sections and Workbench pages. */
            var admin = AdminNav.Where(_ => random.Next(3) == 0).Select(p => p.Path).ToArray();
            var groups = Nav.For(admin.Length == 0 ? Admin() : Admin(admin)).ToList();
            var wb = workbench.Where(_ => random.Next(2) == 0).Select(p => new NavPage(p, p)).ToList();
            if (wb.Count > 0) groups.Insert(Math.Max(0, groups.Count - 1), new NavGroup("Copilot Seat Management", "", [.. wb, new NavPage("Copilot seats", "/workbench/Registry/Seats")]));
            var before = groups.SelectMany(g => g.Pages).Select(p => p.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var menu = AdminMenu.Arrange(groups);
            /* Every link of every entry needs a page that was open; every page that was open is still reached. */
            var offered = menu.Admin.SelectMany(x => x.Items).ToList();
            Assert.All(offered, i => Assert.Contains(i.Right, before));
            var after = menu.Groups.Where(g => g.Persona != AdminMenu.Persona).SelectMany(g => g.Pages).Select(p => p.Path).Concat(offered.Select(i => i.Right)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            Assert.Equal(before.Order(), after.Order());
            /* The Admin section lists one link an entry, to a page the viewer has. */
            var links = menu.Groups.FirstOrDefault(g => g.Persona == AdminMenu.Persona)?.Pages ?? [];
            Assert.Equal(menu.Admin.Select(x => x.Items[0].Href), links.Select(p => p.Path));
            /* The strip across a page lists only that viewer's links, and marks the one shown. */
            foreach (var i in offered)
                if (AdminMenu.Strip(menu, i.Path, i.Tab) is { } strip)
                {
                    Assert.All(strip.Links, l => Assert.Contains(offered, o => o.Href == l.Href));
                    Assert.Single(strip.Links, l => l.On);
                }
        }
    }

    [Fact]
    public void An_Admin_grant_limited_by_the_old_addresses_opens_what_it_opened()
    {
        /* Profiles was a page; it is a tab of Access. A grant limited to it opens that tab and nothing else of Access. */
        var profiles = AdminMenu.Arrange(Nav.For(Admin(AccessModel.ProfilesAddress)));
        var only = Assert.Single(profiles.Admin);
        Assert.Equal("Access", only.Entry.Title);
        Assert.Equal(["/admin/access?tab=profiles"], only.Items.Select(i => i.Href));
        /* One limited to Access opens its other tabs (Organization views among them), and not Profiles. */
        var access = AdminMenu.Arrange(Nav.For(Admin(AccessModel.Address)));
        Assert.Equal(["check", "views", "people", "rules"], Assert.Single(access.Admin).Items.Select(i => i.Tab));   // by label, A to Z
        Assert.Equal(AccessModel.ProfilesAddress, AccessModel.RightOf("profiles"));
        Assert.All(new[] { "people", "rules", "check", "views" }, t => Assert.Equal(AccessModel.Address, AccessModel.RightOf(t)));
        /* The page itself: each tab by its right, a change to a profile by the Profiles right, any other by Access. */
        var page = Source.Read("Pages", "Admin", "Admin.cs");
        Assert.Contains("public override IReadOnlyList<PageTab> Tabs => Viewer is null ? Parts : [.. Parts.Where(t => Viewer.CanAdmin(RightOf(t.Key)))];", page);
        Assert.Contains("protected override bool MayOpenAdmin => MayPeople || MayProfiles;", page);
        Assert.Contains("protected override bool MayChangeAdmin => Request.Query[\"handler\"].ToString().StartsWith(\"profile\", StringComparison.OrdinalIgnoreCase) ? MayProfiles : MayPeople;", page);
        Assert.Contains("bool On(string key) => OnTab(key) && Viewer.CanAdmin(RightOf(key));", page);
        /* Every change on the Profiles tab is named so, and no other is. */
        var tab = Source.Read("Pages", "Admin", "Profiles.cs");
        var handlers = Regex.Matches(tab, @"Task<IActionResult> (OnPost\w+)\(").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(5, handlers.Count);
        Assert.All(handlers, h => Assert.StartsWith("OnPostProfile", h));
        Assert.DoesNotContain("OnPostProfile", page);
        /* The old address forwards, so a link or a bookmark still arrives. */
        Assert.Contains("app.MapGet(CopilotInsights.Pages.Admin.AccessModel.ProfilesAddress, (HttpRequest r) => Moved(r, CopilotInsights.Pages.Admin.AccessModel.Address,", Source.Read("Program.cs"));
        /* Health and the audit log, each by its own address still. */
        var health = AdminMenu.Arrange(Nav.For(Admin("/admin/audit")));
        Assert.Equal(["/admin/audit"], Assert.Single(health.Admin).Items.Select(i => i.Href));
    }

    static global::Governance.Web.Infrastructure.WebPrincipal Seat(string[] pageRoles, params string[] central) => new()
    {
        IsAuthenticated = true, AppRoles = new HashSet<string>(pageRoles),
        Roles = [.. central.Select(c => new global::Governance.Domain.RoleGrant(c, "TENANT", null))],
    };

    static IReadOnlyList<NavGroup> SeatMenu(global::Governance.Web.Infrastructure.WebPrincipal me, bool seatsOnly = true) =>
        global::Governance.Web.Infrastructure.WorkbenchNav.For(me, true, seatsOnly);

    /// <summary>Someone the dashboard lets in with one section and no Admin page.</summary>
    static Viewer Reader() => new()
    {
        WindowsName = @"CONTOSO\owner", Upn = "owner@contoso.com", Level = 4, InDirectory = true,
        Roles = new HashSet<string>(StringComparer.OrdinalIgnoreCase), SectionKeys = new HashSet<string>(["leadership"], StringComparer.OrdinalIgnoreCase),
    };

    const string User = global::Governance.Domain.AppRoles.User, PlatformOwner = global::Governance.Domain.Roles.PlatformOwner;
    static readonly string[] Setup = ["/workbench/Admin/SeatGroups", "/workbench/Admin/Roles", "/workbench/Admin/Settings"];
    static string Shape(IEnumerable<NavGroup> groups) => string.Join("\n", groups.Select(g => g.Persona + ": " + string.Join(", ", g.Pages.Select(p => p.Title + " " + p.Path))));

    [Fact]
    public void A_Workbench_admin_page_is_offered_only_to_whoever_the_Workbench_offers_it_to()
    {
        var settingsPerson = SeatMenu(Seat([User, global::Governance.Domain.AppRoles.Admin], PlatformOwner));
        var reader = SeatMenu(Seat([User, global::Governance.Domain.AppRoles.Auditor]));
        /* An administrator: the entries hold the Workbench's own admin pages too, and the seat section no longer lists them. */
        var menu = AdminMenu.Arrange([.. Nav.For(Admin()), .. settingsPerson]);
        Assert.Contains(menu.Admin.SelectMany(x => x.Items), i => i.Right.EndsWith("/Admin/SeatGroups", StringComparison.Ordinal));
        Assert.Contains(menu.Admin.SelectMany(x => x.Items), i => i.Right.EndsWith("/Admin/Roles", StringComparison.Ordinal));
        Assert.DoesNotContain(menu.Groups.Where(g => g.Persona != AdminMenu.Persona).SelectMany(g => g.Pages), p => Setup.Contains(p.Path));
        /* An administrator the Workbench offers no setup page: the dashboard's own Admin pages and none of the Workbench's. */
        var without = AdminMenu.Arrange([.. Nav.For(Admin()), .. reader]);
        Assert.NotEmpty(without.Admin);
        Assert.DoesNotContain(without.Admin.SelectMany(x => x.Items), i => i.Right.StartsWith("/workbench", StringComparison.OrdinalIgnoreCase));
        /* Someone who reads the seat reports has no Admin section, and keeps every page they had where it was. */
        var plain = AdminMenu.Arrange(reader);
        Assert.Empty(plain.Admin);
        Assert.Equal(reader.SelectMany(g => g.Pages).Select(p => p.Path), plain.Groups.SelectMany(g => g.Pages).Select(p => p.Path));
        /* Hierarchy mapping stays with the seat reports for everyone. */
        Assert.DoesNotContain(AdminMenu.Entries.SelectMany(e => e.Items), i => i.Path.EndsWith("/SeatMapping", StringComparison.Ordinal));
    }

    [Fact]
    public void A_seat_role_alone_puts_no_Admin_section_in_the_menu()
    {
        /* The Platform Owner or Steering with no Admin grant: the role opens setup pages, and that makes nobody an administrator.
           Seat management roles is the Platform Owner's alone with seats only. */
        Assert.NotEmpty(Nav.For(Reader()));
        foreach (var role in new[] { PlatformOwner, global::Governance.Domain.Roles.Steering })
        {
            IReadOnlyList<NavGroup> given = [.. Nav.For(Reader()), .. SeatMenu(Seat([User], role))];
            var setup = role == PlatformOwner ? Setup : [.. Setup.Where(p => !p.EndsWith("/Roles", StringComparison.Ordinal))];
            Assert.Equal(setup.Order(), given.SelectMany(g => g.Pages).Select(p => p.Path).Where(Setup.Contains).Order());
            var menu = AdminMenu.Arrange(given);
            Assert.DoesNotContain(menu.Groups, g => g.Persona == AdminMenu.Persona);
            Assert.Empty(menu.Admin);
            /* Every section and page as the dashboard and the Workbench gave them: nothing gained, nothing lost, nothing moved. */
            Assert.Equal(Shape(given), Shape(menu.Groups));
            var seats = Assert.Single(menu.Groups, g => g.Persona == Sections.SeatManagement);
            Assert.Equal(role == PlatformOwner ? ["Seat groups", "Seat management roles", "Seat management settings"] : ["Seat groups", "Seat management settings"],
                seats.Pages.Where(p => Setup.Contains(p.Path)).Select(p => p.Title));
            /* Each page says it is in that section, has no strip of an Admin entry, and the pages beside it are that section's. */
            foreach (var path in setup)
            {
                Assert.Equal(Sections.SeatManagement, AdminMenu.Crumb(menu, path));
                Assert.Null(AdminMenu.EntryAt(menu, path));
                Assert.Null(AdminMenu.Strip(menu, path, null));
                var (before, after, section) = Nav.Beside(menu.Groups, path);
                Assert.Equal(Sections.SeatManagement, section?.Persona);
                Assert.NotNull(before ?? after);
            }
        }
        /* With the whole Workbench its own section keeps them, under its own name. */
        var whole = AdminMenu.Arrange(SeatMenu(Seat([User], PlatformOwner), seatsOnly: false), seatsOnly: false);
        Assert.Empty(whole.Admin);
        Assert.DoesNotContain(whole.Groups, g => g.Persona == AdminMenu.Persona);
        Assert.Equal("Workbench settings", AdminMenu.Crumb(whole, "/workbench/Admin/Raci"));
        /* The layout and the pages read the person's own menu, not the list of entries. */
        Assert.Contains("var entry = AdminMenu.EntryAt(menu, path);", Source.Read("Pages", "Shared", "_Layout.cshtml"));
        Assert.Contains("CopilotInsights.Pages.AdminMenu.Crumb(await CopilotInsights.Pages.SiteMenu.ForAsync(HttpContext, null), Request.Path);", Source.Read("Workbench", "Web.cs"));
    }

    [Fact]
    public void An_administrator_keeps_the_six_entries_with_the_Workbench_pages_among_them()
    {
        var all = SeatMenu(Seat([User, global::Governance.Domain.AppRoles.Central, global::Governance.Domain.AppRoles.Admin], PlatformOwner));
        var menu = AdminMenu.Arrange([.. Nav.For(Admin()), .. all]);
        /* The entries by name, A to Z, and the links of each too. */
        Assert.Equal(AdminMenu.Entries.Select(e => e.Title).Order(StringComparer.OrdinalIgnoreCase), menu.Admin.Select(x => x.Entry.Title));
        Assert.All(menu.Admin, x => Assert.Equal(x.Items.Select(i => i.Label).Order(StringComparer.OrdinalIgnoreCase), x.Items.Select(i => i.Label)));
        Assert.Equal(6, Assert.Single(menu.Groups, g => g.Persona == AdminMenu.Persona).Pages.Count);
        foreach (var path in Setup)
        {
            Assert.NotNull(AdminMenu.EntryAt(menu, path));
            Assert.Equal(AdminMenu.Crumb(path), AdminMenu.Crumb(menu, path));
            Assert.StartsWith(AdminMenu.Persona, AdminMenu.Crumb(menu, path));
        }
        /* A seat page that is no setup page is in the seat section for an administrator too. */
        Assert.Equal(Sections.SeatManagement, AdminMenu.Crumb(menu, "/workbench/Operations/Findings"));
        /* One Admin page of the dashboard's is enough: a grant limited to Email, held by the Platform Owner. */
        var limited = AdminMenu.Arrange([.. Nav.For(Admin("/admin/email")), .. SeatMenu(Seat([User], PlatformOwner))]);
        Assert.Equal(["Access", "Email and alerts", "Seat management setup", "Settings"], limited.Admin.Select(x => x.Entry.Title));
        Assert.DoesNotContain(limited.Groups.Where(g => g.Persona != AdminMenu.Persona).SelectMany(g => g.Pages), p => Setup.Contains(p.Path));
        /* The same person without that grant has the same pages, and no Admin section. */
        var plain = AdminMenu.Arrange(SeatMenu(Seat([User], PlatformOwner)));
        Assert.Equal(limited.Admin.SelectMany(x => x.Items).Select(i => i.Right).Where(r => r.StartsWith("/workbench", StringComparison.OrdinalIgnoreCase)).Order(),
            plain.Groups.SelectMany(g => g.Pages).Select(p => p.Path).Where(Setup.Contains).Order());
    }

    [Fact]
    public void Without_an_Admin_page_the_menu_is_what_the_sections_gave_whatever_the_Workbench_opens()
    {
        var workbench = AdminMenu.Entries.SelectMany(e => e.Items).Select(i => i.Right).Where(r => r.StartsWith("/workbench", StringComparison.OrdinalIgnoreCase)).Distinct().ToList();
        var random = new Random(391);
        for (var n = 0; n < 300; n++)
        {
            var wb = workbench.Where(_ => random.Next(2) == 0).Select(p => new NavPage(p, p)).ToList();
            IReadOnlyList<NavGroup> groups = [.. Nav.For(Reader()), new NavGroup(Sections.SeatManagement, "", [.. wb, new NavPage("Copilot seats", "/workbench/Registry/Seats")])];
            var menu = AdminMenu.Arrange(groups);
            Assert.Empty(menu.Admin);
            Assert.DoesNotContain(menu.Groups, g => g.Persona == AdminMenu.Persona);
            Assert.Equal(Shape(groups), Shape(menu.Groups));
        }
    }
}

/// <summary>
/// For the release check on a copy of real data: with ACCESS_SNAPSHOT_DB (a connection string) and ACCESS_SNAPSHOT_OUT
/// (a file), writes what every person, group and profile holder is given, as the dashboard reads the grants. Taken
/// before and after dash.usp_ConvertOlderRoles, the two files are compared. Does nothing without the two values.
/// </summary>
public class AccessSnapshot
{
    [Fact]
    public async Task Write()
    {
        var cs = Environment.GetEnvironmentVariable("ACCESS_SNAPSHOT_DB");
        var file = Environment.GetEnvironmentVariable("ACCESS_SNAPSHOT_OUT");
        if (string.IsNullOrEmpty(cs) || string.IsNullOrEmpty(file)) return;
        await using var c = new Microsoft.Data.SqlClient.SqlConnection(cs);
        await c.OpenAsync();
        var grants = (await Dapper.SqlMapper.QueryAsync<GrantRow>(c, ViewerService.GrantsSql)).ToList();
        var members = (await Dapper.SqlMapper.QueryAsync<(string Upn, string Group)>(c,
            "IF OBJECT_ID(N'audit.GroupMember', N'U') IS NOT NULL SELECT UserPrincipalName, GroupName FROM audit.GroupMember ELSE SELECT CAST(NULL AS NVARCHAR(256)), CAST(NULL AS NVARCHAR(256)) WHERE 1 = 0;"))
            .ToLookup(m => m.Upn, m => m.Group, StringComparer.OrdinalIgnoreCase);
        var people = (await Dapper.SqlMapper.QueryAsync<string>(c, "SELECT Upn FROM dash.Person;")).ToList();
        var lines = new List<string>();
        /* Each person or group named in a grant: what its own grants and profiles give. */
        foreach (var p in grants.GroupBy(g => g.Principal, StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
            lines.Add($"holder {p.Key.ToLowerInvariant()} :: {Effective.Of(p)}");
        /* Each person in the directory: their own, and those of the AD groups the directory load records them in. */
        var byPrincipal = grants.ToLookup(g => g.Principal, StringComparer.OrdinalIgnoreCase);
        foreach (var upn in people.Order(StringComparer.OrdinalIgnoreCase))
        {
            var reach = byPrincipal[upn].Concat(members[upn].Distinct(StringComparer.OrdinalIgnoreCase).SelectMany(g => byPrincipal[g])).ToList();
            if (reach.Count > 0) lines.Add($"person {upn.ToLowerInvariant()} :: {Effective.Of(reach)}");
        }
        /* Each profile: what it gives whoever holds it. */
        foreach (var p in grants.Where(g => g.ProfileId is not null).GroupBy(g => g.ProfileId).OrderBy(g => g.Key))
            lines.Add($"profile {p.Key} :: {Effective.Of(p.GroupBy(g => g.Role).Select(g => g.First()))}");
        await File.WriteAllLinesAsync(file, lines);
    }
}
