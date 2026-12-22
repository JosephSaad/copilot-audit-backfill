using CopilotInsights.Infrastructure;
using CopilotInsights.Pages;
using CopilotInsights.Pages.Admin;
using Xunit;
using GrantRow = CopilotInsights.Infrastructure.ViewerService.GrantRow;

namespace CopilotInsights.Tests;

/// <summary>
/// The Agent onboarding section: its three pages open to whoever is granted it and to nobody by Agents alone; granting
/// it gives Agents too, never the other way round; it shows the whole organization to everyone who has it, whatever the
/// grant says and whatever their level or team, and widens nothing else; and every other section and grant gives what
/// it gave.
/// </summary>
public class AgentOnboardingAccessTests
{
    static readonly string[] Pages = ["/agents/registry", "/agents/tracker", "/agents/coe"];

    /// <summary>The Agents section's own pages, as they were before the three moved out.</summary>
    static readonly string[] AgentsPages =
        ["/agents/mine", "/agents", "/agents/inventory", "/agents/sharing", "/agents/owners", "/agents/checks", "/agents/build", "/agents/detail", "/agents/handoffs", "/agents/children", "/agents/credits"];

    static GrantRow Role(string role, bool wide = false) => new("me@contoso.com", "User", role, null, wide, null);

    static GrantRow Section(string keys, bool wide = false, bool named = false) => new("me@contoso.com", "User", Roles.Sections, null, wide, null, keys, named);

    static Viewer V(int? level, bool inDirectory, params GrantRow[] grants)
    {
        var a = AccessRules.Resolve(grants);
        return new()
        {
            WindowsName = @"CONTOSO\me", Upn = inDirectory ? "me@contoso.com" : null, Level = level, InDirectory = inDirectory, Roles = a.Roles,
            SectionKeys = a.Sections, OrgWideSections = a.OrgWideSections, NamedSectionKeys = a.NamedSections, OrgWideRoles = a.OrgWideRoles,
        };
    }

    static List<string> Menu(Viewer v, bool privacy = false) => [.. Nav.For(v, privacy).SelectMany(g => g.Pages).Select(p => p.Path)];

    static string Source(params string[] path)
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine([d.FullName, .. path]))) return File.ReadAllText(Path.Combine([d.FullName, .. path]));
        throw new FileNotFoundException(string.Join('/', path));
    }

    /* ---- Agents alone does not open it ---- */

    public static TheoryData<string, int?, GrantRow[]> WithoutIt()
    {
        var everyOther = string.Join(",", Sections.Keys.Where(k => k != Sections.AgentOnboarding));
        return new()
        {
            { "the Agents role, as granted before sections", 4, [Role(Roles.Agents)] },
            { "the Agents role for the whole organization", 4, [Role(Roles.Agents, true)] },
            { "the Agents section", 5, [Section(Sections.Agents)] },
            { "the Agents section, whole organization, named people", 5, [Section(Sections.Agents, true, true)] },
            { "every other section, whole organization, named people", 5, [Section(everyOther, true, true)] },
            { "every older role", 4, [.. AccessRules.OlderRoles.Select(r => Role(r, true))] },
            { "Organization and every other section", 6, [Role(Roles.Organization), Section(everyOther)] },
            { "the top of the organization with Agents", 1, [Section(Sections.Agents)] },
            { "an administrator with Agents", 3, [Role(Roles.Admin), Role(Roles.Agents)] },
            { "ad hoc reporting with Agents", 3, [Role(Roles.AdhocReporting), Section(Sections.Agents)] },
            { "no grant at all", 2, [] },
        };
    }

    [Theory]
    [MemberData(nameof(WithoutIt))]
    public void Without_the_section_its_pages_are_not_listed_and_not_opened(string who, int? level, GrantRow[] grants)
    {
        var v = V(level, true, grants);
        Assert.False(v.Sees(Sections.AgentOnboarding), who);
        Assert.DoesNotContain(Sections.AgentOnboarding, v.OrgWideSections);
        foreach (var privacy in new[] { false, true })
        {
            var menu = Menu(v, privacy);
            foreach (var p in Pages)
            {
                Assert.DoesNotContain(p, menu);
                Assert.False(Nav.SectionOpen(p, v), $"{who}: {p}");
                /* The page is refused in the words every section's refusal uses, naming this section. */
                Assert.Equal("Agent onboarding", Nav.SectionFor(p, v)!.Persona);
            }
        }
        Assert.DoesNotContain(Nav.For(v), g => g.Key == Sections.AgentOnboarding);
    }

    [Fact]
    public void A_page_of_a_section_not_granted_is_refused_by_the_page_itself()
    {
        var page = Source("dashboard", "CopilotInsights", "Pages", "InsightsPage.cs");
        Assert.Contains("if (!shared && !Nav.SectionOpen(Request.Path, Viewer, HiddenReports) && Nav.SectionOf(Request.Path) is { Key: not null } g)", page);
        /* Only a view of a leader's organization, checked on this request, passes it, on the three pages a view opens. */
        Assert.Contains("Denied = ViewingFor is not null ? Refusal(true) :", page);
        Assert.Contains("Viewer = signedIn.ForSection(Nav.SectionFor(Request.Path, signedIn)?.Key);", page);
        /* The three pages say which section they are in, so the page's header and color follow it. */
        Assert.Contains("public override string Persona => \"Agent onboarding\";", Source("dashboard", "CopilotInsights", "Pages", "Agents", "Tracker.cs"));
    }

    /* ---- Granting it gives Agents too, and never the other way round ---- */

    [Fact]
    public void The_section_brings_agents_wherever_the_grant_is_read_or_saved()
    {
        Assert.Equal([Sections.Agents], Sections.BroughtBy(Sections.AgentOnboarding));
        Assert.Equal([Sections.Agents, Sections.AgentOnboarding], Sections.Parse("agent-onboarding"));
        Assert.Equal([Sections.Agents, Sections.AgentOnboarding], Sections.Parse(" Agent-Onboarding , agents "));
        Assert.Equal("agents,agent-onboarding", Sections.Format(["agent-onboarding"]));
        Assert.Equal("leadership,agents,agent-onboarding", Sections.Format(["agent-onboarding", "leadership"]));
        Assert.Equal("Agents, Agent onboarding", Sections.Names("agent-onboarding"));

        var a = AccessRules.Resolve([Section("agent-onboarding")]);
        Assert.Equal([Sections.AgentOnboarding, Sections.Agents], a.Sections.Order());

        var v = V(5, true, Section("agent-onboarding"));
        var menu = Menu(v);
        foreach (var p in Pages.Concat(AgentsPages)) Assert.Contains(p, menu);
        foreach (var p in Pages.Concat(AgentsPages)) Assert.True(Nav.SectionOpen(p, v), p);
        /* And nothing but those two sections. */
        Assert.Equal(["Agents", "Agent onboarding"], Nav.For(v).Select(g => g.Persona));
    }

    [Fact]
    public void Agents_brings_nothing_and_no_other_section_brings_anything()
    {
        foreach (var k in Sections.Keys.Where(k => k != Sections.AgentOnboarding))
        {
            Assert.Empty(Sections.BroughtBy(k));
            Assert.Equal([k], Sections.Parse(k));
            Assert.Equal(k, Sections.Format([k]));
        }
        Assert.Empty(Sections.BroughtBy(null));
        var others = Sections.Keys.Where(k => k != Sections.AgentOnboarding).ToList();
        Assert.Equal(others, Sections.Parse(string.Join(",", others)));
        Assert.DoesNotContain(Sections.AgentOnboarding, Sections.OfRole(Roles.Agents));
        foreach (var r in Roles.All) Assert.DoesNotContain(Sections.AgentOnboarding, Sections.OfRole(r));
    }

    [Fact]
    public void Named_people_on_the_grant_give_agents_its_named_lists_as_an_agents_grant_does()
    {
        /* Agent onboarding has no role of its own; the Agents it brings has, and gets it exactly as a grant of Agents would. */
        Assert.Null(Sections.Find(Sections.AgentOnboarding)!.NamedRole);
        Assert.Equal(AccessRules.Resolve([Section("agents", named: true)]).Roles.Order(), AccessRules.Resolve([Section("agent-onboarding", named: true)]).Roles.Order());
        Assert.Equal(AccessRules.Resolve([Section("agents")]).Roles.Order(), AccessRules.Resolve([Section("agent-onboarding")]).Roles.Order());
        Assert.DoesNotContain(Roles.Agents, AccessRules.Resolve([Section("agent-onboarding")]).Roles);
    }

    /* ---- Always the whole organization, and only there ---- */

    [Theory]
    [InlineData(5, true)]
    [InlineData(9, true)]
    [InlineData(3, true)]
    [InlineData(null, true)]    // in the directory and not under the top
    [InlineData(null, false)]   // not in the directory at all: a service account, a contractor
    public void Whoever_has_it_sees_the_whole_organization_on_its_pages_whatever_the_grant_says(int? level, bool inDirectory)
    {
        var v = V(level, inDirectory, Section("agent-onboarding", wide: false));
        Assert.False(v.OrgWide);
        Assert.Equal([Sections.AgentOnboarding], v.OrgWideSections);

        var there = v.ForSection(Sections.AgentOnboarding);
        Assert.True(there.OrgWide);
        Assert.True(AccessRules.MayViewSubtree(there, "anyone@contoso.com", rootIsUnderViewer: false));

        /* The Agents it brings, and every other section, keep the grant's own reach. */
        foreach (var k in Sections.Keys.Where(k => k != Sections.AgentOnboarding))
            Assert.False(v.ForSection(k).OrgWide, k);
        Assert.False(v.ForSection(null).OrgWide);

        /* Its pages are in the menu even for someone the directory does not know; the Agents pages then are not. */
        var menu = Menu(v);
        foreach (var p in Pages) Assert.Contains(p, menu);
        if (!inDirectory) foreach (var p in AgentsPages) Assert.DoesNotContain(p, menu);
    }

    [Fact]
    public void The_grant_lets_its_holder_past_the_level_limit()
    {
        var a = AccessRules.Resolve([Section("agent-onboarding")]);
        Assert.True(AccessRules.MayUseDashboard(9, a.Roles, 3));
        Assert.True(AccessRules.MayUseDashboard(null, a.Roles, 3));
        Assert.False(AccessRules.MayUseDashboard(9, new HashSet<string>(), 3));
    }

    [Fact]
    public void A_grant_for_the_whole_organization_widens_agents_too_as_it_always_did()
    {
        var v = V(5, true, Section("agent-onboarding", wide: true));
        Assert.Equal([Sections.AgentOnboarding, Sections.Agents], v.OrgWideSections.Order());
        Assert.True(v.ForSection(Sections.Agents).OrgWide);
        Assert.True(v.ForSection(Sections.AgentOnboarding).OrgWide);
        Assert.False(v.ForSection(Sections.Leadership).OrgWide);
    }

    [Fact]
    public void It_is_the_only_section_that_is_always_the_whole_organization()
    {
        /* And Weekly report, the weekly email's company-wide totals, which its own role gives (Release3919WeeklyReportTests). */
        Assert.Equal([Sections.AgentOnboarding, Sections.WeeklyReport], Sections.All.Where(s => s.AlwaysWide).Select(s => s.Key));
        foreach (var k in Sections.Keys) Assert.Equal(k is Sections.AgentOnboarding or Sections.WeeklyReport, Sections.AlwaysWholeOrganization(k));
        Assert.False(Sections.AlwaysWholeOrganization(null));
        Assert.False(Sections.AlwaysWholeOrganization("nothing"));
    }

    /* ---- Everything else gives what it gave ---- */

    [Fact]
    public void Every_other_section_grant_gives_exactly_its_own_sections_with_the_reach_it_says()
    {
        foreach (var k in Sections.Keys.Where(k => k != Sections.AgentOnboarding))
            foreach (var wide in new[] { false, true })
                foreach (var named in new[] { false, true })
                {
                    var a = AccessRules.Resolve([Section(k, wide, named)]);
                    Assert.Equal([k], a.Sections);
                    /* Weekly report is the whole company's however it is given, as Agent onboarding is. */
                    Assert.Equal(wide || k == Sections.WeeklyReport ? [k] : [], a.OrgWideSections);
                    Assert.Equal(named ? [k] : [], a.NamedSections);
                    var roles = new List<string> { Roles.Sections };
                    if (named && Sections.Find(k)!.NamedRole is { } need) roles.Add(need);
                    Assert.Equal(roles.Order(), a.Roles.Order());
                    Assert.Empty(a.OrgWideRoles);
                    Assert.Empty(a.Paths);
                }
    }

    [Fact]
    public void Every_older_role_opens_its_own_sections_and_never_this_one()
    {
        foreach (var r in AccessRules.OlderRoles)
            foreach (var wide in new[] { false, true })
            {
                var a = AccessRules.Resolve([Role(r, wide)]);
                Assert.Equal(Sections.OfRole(r).Order(), a.Sections.Order());
                Assert.Equal(wide ? Sections.OfRole(r).Order() : [], a.OrgWideSections.Order());
                Assert.DoesNotContain(Sections.AgentOnboarding, a.Sections);
            }
        Assert.Equal([Sections.Agents], AccessRules.Resolve([Role(Roles.Agents)]).Sections);
    }

    [Fact]
    public void The_agents_section_keeps_its_own_pages_and_the_rest_of_the_menu_its_order()
    {
        var agents = Nav.Groups.Single(g => g.Key == Sections.Agents);
        Assert.Equal(AgentsPages, agents.Pages.Select(p => p.Path));
        Assert.Equal(Roles.Agents, agents.Role);
        /* The new section sits right after Agents; every keyed header is still one section, in the sections' order. */
        var keyed = Nav.Groups.Where(g => g.Key is not null).Select(g => g.Key!).ToList();
        Assert.Equal(keyed.IndexOf(Sections.Agents) + 1, keyed.IndexOf(Sections.AgentOnboarding));
        Assert.Equal(Sections.All.Where(s => !s.Workbench).Select(s => s.Key), keyed);
        /* A holder of Agents alone has every Agents page, as before. */
        var menu = Menu(V(4, true, Section(Sections.Agents)));
        foreach (var p in AgentsPages) Assert.Contains(p, menu);
        /* The built-in starting profiles are as they were: none gives the new section. */
        foreach (var p in CopilotInsights.Data.AccessProfiles.Starters.Concat(CopilotInsights.Data.AccessProfiles.WorkbenchStarters).Concat(CopilotInsights.Data.AccessProfiles.SeatStarters))
            foreach (var r in p.Roles)
                Assert.DoesNotContain(Sections.AgentOnboarding, Sections.Parse(r.Sections));
    }

    /* ---- What the administrator is told, and the other places that write a grant ---- */

    [Fact]
    public void Admin_access_says_what_ticking_it_gives()
    {
        var s = Sections.Find(Sections.AgentOnboarding)!;
        var tip = SectionPicker.Tip(s);
        Assert.Contains("Agent registry, Onboarding tracker check, COE Measures", tip);
        Assert.Contains("Ticking it gives Agents too, and saves both", tip);
        Assert.Contains("Agents alone does not open it", tip);
        Assert.Contains("always shows the whole company, whatever is chosen under it and whatever the person's level or team", tip);
        var boxes = SectionPicker.Boxes(new HashSet<string>());
        Assert.Contains("value=\"agent-onboarding\"", boxes);
        Assert.Contains(" · gives Agents too · always the whole company", boxes);
        Assert.Contains("Agent onboarding always shows the whole company, to everyone who has it", SectionPicker.Help);
        Assert.DoesNotContain("gives Agents too", SectionPicker.Tip(Sections.Find(Sections.Agents)!));
        Assert.DoesNotContain("always shows the whole company", SectionPicker.Tip(Sections.Find(Sections.Agents)!));

        /* A grant for their own team says where that does not hold; one for the whole organization needs no note. */
        Assert.Equal(", Agent onboarding always the whole company", Sections.AlwaysWideNote("agent-onboarding"));
        Assert.Equal("", Sections.AlwaysWideNote("agents,leadership"));
        Assert.Equal("", Sections.AlwaysWideNote(null));
        var admin = Source("dashboard", "CopilotInsights", "Pages", "Admin", "Admin.cs");
        Assert.Contains("\"; their own team\" + E(Sections.AlwaysWideNote(g.Sections))", admin);
        /* Check access reads what sign-in reads, so it shows Whole company for this section. */
        Assert.Contains("org || gives.OrgWideSections.Contains(s.Key) ? \"Whole company\" : \"Their own part\"", admin);
        Assert.Contains("for their own team, Agent onboarding always the whole company",
            CopilotInsights.Data.AccessProfiles.Describe([CopilotInsights.Data.AccessProfiles.SectionsOf(false, false, Sections.AgentOnboarding)]));
    }

    [Fact]
    public void The_maintenance_script_and_the_conversion_know_the_section()
    {
        var script = Source("tools", "Invoke-CopilotMaintenance.ps1");
        Assert.Contains("'agents', 'agent-onboarding', 'enablement'", script);
        Assert.Contains("if ($Sections -contains 'agent-onboarding' -and $Sections -notcontains 'agents') { $Sections = @($Sections) + 'agents' }", script);
        /* The conversion of older roles lists it with no role, so no older role is ever converted into it. */
        Assert.Contains("'agent-onboarding', NULL)", Source("sql", "Create-CopilotDashboardProcedure.sql"));
        Assert.Contains("agent-onboarding", Source("dashboard", "demo", "New-InsightsDemo.ps1"));
    }

    [Fact]
    public void The_measures_page_is_called_COE_Measures_everywhere()
    {
        Assert.Equal("COE Measures", Nav.Groups.SelectMany(g => g.Pages).Single(p => p.Path == "/agents/coe").Title);
        foreach (var f in new[] { Source("dashboard", "CopilotInsights", "Pages", "Agents", "Tracker.cs"), Source("dashboard", "CopilotInsights", "Pages", "Admin", "AgentTracker.cs"),
                                  Source("dashboard", "CopilotInsights", "Pages", "Nav.cs"), Source("dashboard", "CopilotInsights", "Pages", "NavText.cs") })
        {
            Assert.DoesNotContain("CoE", f);
        }
        Assert.Contains("public override string Title => \"COE Measures\";", Source("dashboard", "CopilotInsights", "Pages", "Agents", "Tracker.cs"));
    }
}
