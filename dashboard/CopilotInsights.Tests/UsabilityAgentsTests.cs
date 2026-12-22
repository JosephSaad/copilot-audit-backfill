using CopilotInsights.Pages;
using Xunit;

namespace CopilotInsights.Tests;

/// <summary>
/// A name in a list opens its detail, on the Agents, Security, Governance, Ad hoc, Apps and Platforms pages: agents,
/// owners, people, apps, departments and AI resources go through the shared helpers, which link only where the viewer
/// may open the detail. No page writes those addresses by hand, the privacy branches stay, and a CSV carries the text.
/// </summary>
public class UsabilityAgentsTests
{
    static string Root()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "dashboard", "CopilotInsights", "Pages"))) return d.FullName;
        throw new DirectoryNotFoundException("dashboard/CopilotInsights");
    }

    static string Source(params string[] path) => File.ReadAllText(Path.Combine([Root(), "dashboard", "CopilotInsights", .. path])).Replace("\r\n", "\n");

    static readonly string[] Folders = ["Agents", "Security", "Governance", "Adhoc", "Apps", "Platforms", "Compliance"];

    static IEnumerable<(string Name, string Text)> Pages() =>
        Folders.SelectMany(f => Directory.GetFiles(Path.Combine(Root(), "dashboard", "CopilotInsights", "Pages", f), "*.cs"))
               .Select(p => (Path.GetFileName(p), File.ReadAllText(p).Replace("\r\n", "\n")));

    [Fact]
    public void No_page_here_writes_a_detail_address_by_hand()
    {
        foreach (var (name, text) in Pages())
        {
            Assert.False(text.Contains("Ctx.Url(\"/agents/detail\""), name);
            Assert.False(text.Contains("Ctx.Url(\"/agents/mine\""), name);
            Assert.False(text.Contains("Ctx.Url(\"/apps/detail\""), name);
            Assert.False(text.Contains("Ctx.Url(\"/governance/ai-apps/resource\""), name);
            /* The workbook's address builder is kept for other pages; none of these calls it. */
            Assert.False(text.Contains("Workbook.DetailUrl(Ctx"), name);
        }
    }

    [Fact]
    public void The_agent_lists_link_agents_and_owners_through_the_shared_helpers()
    {
        var index = Source("Pages", "Agents", "Agents.cs");
        Assert.Contains("AgentCell(r.AgentName + (isNew(r) ? \" (new)\" : \"\"), r.AgentKey)", index);
        Assert.Contains("PrivacyMode ? null : OwnerCell(ownerName(r.Owner), r.Owner)", index);
        Assert.DoesNotContain("object? OwnerCell(string? owner)", index);

        var book = Source("Pages", "Agents", "Workbook.cs");
        Assert.Equal(3, book.Split("PrivacyMode ? null : OwnerCell(ownerName(r.Owner), r.Owner)").Length - 1);
        Assert.Equal(3, book.Split("AgentCell(r.AgentName, r.AgentKey, r.InventoryAgentId)").Length - 1);
        Assert.Contains("PrivacyMode ? null : r.OwnerManager is null ? null : PersonCell(r.OwnerManager, r.OwnerManagerUpn)", book);
        Assert.Contains("NULLIF(ud.ManagerUPN, N'') AS OwnerManagerUpn", book);
        Assert.Contains("dt.Rows.Add([DepartmentCell(d.Department), ", book);
        Assert.Contains("AgentCell(r.ChildAgentName, null, r.ChildInventoryAgentId)", book);
        Assert.Contains("AgentCell(r.ParentName, r.ParentAgentKey, r.ParentInventoryAgentId)", book);
        Assert.Contains("AgentCell(p.ParentName, p.ParentAgentKey, p.ParentInventoryAgentId) is Link l", book);

        Assert.Contains("AgentCell(r.AgentName, r.AgentKey, r.InventoryAgentId), PrivacyMode ? null : OwnerCell(ownerName(r.Owner), r.Owner)", Source("Pages", "Agents", "Sharing.cs"));

        var credits = Source("Pages", "Agents", "Credits.cs");
        Assert.Contains("var name = AgentCell(a.Name, a.AgentKey);", credits);
        Assert.Contains("PrivacyMode ? ownerName(Owner(a)) : OwnerCell(ownerName(Owner(a)), Owner(a))", credits);

        var mine = Source("Pages", "Agents", "Mine.cs");
        Assert.Contains("AgentCell(r.AgentName + (isNew(r) ? \" (new)\" : \"\"), r.AgentKey)", mine);
        Assert.Contains("Open(AgentDetailPath, $\"agent={r.AgentKey}\")", mine);
        Assert.Contains("AgentCell(l.Name ?? l.Id, l.AgentKey, l.Id)", mine);
    }

    [Fact]
    public void Agent_checks_figures_open_their_findings()
    {
        Assert.Contains("Kpis.Add(new(c.Label, Num(n), c.Help, n > 0 ? \"warn\" : null, Open(Request.Path, \"check=\" + c.Key), Metric: \"agent-check-findings\"));", Source("Pages", "Agents", "Workbook.cs"));
    }

    [Fact]
    public void Build_and_publish_links_its_agents_makers_and_owners()
    {
        var build = Source("Pages", "Agents", "Build.cs");
        /* The key is read only where one agent answers to the schema name: two agents of one name get no link. */
        Assert.Equal(2, build.Split("CASE WHEN MIN(ag.AgentKey) = MAX(ag.AgentKey) THEN MIN(ag.AgentKey) END AS AgentKey").Length - 1);
        Assert.Contains("AgentCell(a.Agent ?? \"(the tenant)\", a.AgentKey), PersonCell(byName!(a.ActorUpn), a.ActorUpn)]", build);
        Assert.Contains("PersonCell(ownerName(l.LastMaker), l.LastMaker), owner]", build);
        Assert.Contains("var owner = PrivacyMode ? ownerName(l.Owner) : OwnerCell(ownerName(l.Owner), l.Owner);", build);
        /* Who did it is still named only to the Agents role, with the whole organization in view. */
        Assert.Contains("var byShown = named && Ctx.Root is null;", build);
        Assert.Contains("var named = Viewer.Has(Roles.Agents) && !PrivacyMode;", build);
    }

    [Fact]
    public void The_tracker_pages_link_through_the_shared_agent_helper_and_only_sign_ins_open_a_person()
    {
        var tracker = Source("Pages", "Agents", "Tracker.cs");
        Assert.Contains("agent is null ? name : AgentCell(name.Length > 0 ? name : agent.AgentName, agent.AgentKey, agent.InventoryAgentId);", tracker);
        Assert.Contains("PrivacyMode ? null : value is not null && value.Contains('@') ? PersonCell(names(value), value.Trim()) : names(value);", tracker);
        Assert.Contains("PrivacyMode ? null : TrackerPerson(names, i?.BusinessOwner)", tracker);
        Assert.Contains("PrivacyMode ? null : TrackerPerson(names, i?.ActionOwner)", tracker);
        Assert.Contains("PrivacyMode ? null : TrackerPerson(names, l?.Item?.TechnicalOwner), PrivacyMode ? null : OwnerCell(names(f.Agent?.Owner), f.Agent?.Owner)", tracker);
    }

    [Fact]
    public void Security_lists_and_charts_link_apps_agents_and_people()
    {
        var security = Source("Pages", "Security", "Security.cs");
        Assert.Contains("AppCell(r.App, r.AppKey), AgentCell(r.AgentName, r.AgentKey),", security);
        Assert.Equal(2, security.Split("END AS AgentName, a.AppKey, ag.AgentKey,").Length - 1);
        Assert.Contains("(AppCell(a.App, a.AppKey) as Link)?.Href", security);
        /* The policy bars keep their checked link to the flagged interactions. */
        Assert.Contains("Open(\"/security/flags\", extra: \"kind=blocked&status=any&policy=\" + Uri.EscapeDataString(p.Policy ?? \"-\"))", security);

        var signals = Source("Pages", "Security", "SignalPages.cs");
        Assert.Contains("a.AgentKey is { } k ? Open(AgentDetailPath, $\"agent={k}\") : null", signals);
        Assert.Contains("PersonCell(byName!(e.ActorUpn), e.ActorUpn)] : [When(e.EventUtc), e.Kind, agent]", signals);
        Assert.Contains("$\"{friendly} ({e.Agent})\"", signals);
        Assert.Contains("var named = Viewer.Has(Roles.Security) && !PrivacyMode && Ctx.Root is null;", signals);
        /* The counts are grouped as before: the key is read beside them, never grouped by. */
        Assert.Contains("GROUP BY a.AgentName, a.AgentSource;", signals);
    }

    [Fact]
    public void Governance_apps_and_platforms_link_through_the_shared_helpers()
    {
        var policies = Source("Pages", "Governance", "AgentPolicies.cs");
        Assert.Equal(2, policies.Split("AgentCell(a.AgentName ?? a.InventoryAgentId, null, a.InventoryAgentId)").Length - 1);
        Assert.Contains("names ? a.Owner is null ? \"(none)\" : OwnerCell(person!(a.Owner), a.Owner) : \"\"", policies);
        Assert.Contains("names && a.DecidedBy is { } by && by.Contains('@') ? PersonCell(person!(by), by) : a.DecidedBy", policies);

        var aiApps = Source("Pages", "Governance", "AiApps.cs");
        Assert.Contains("t.Rows.Add([ResourceCell(r.Resource), ", aiApps);
        Assert.Contains("(DepartmentCell(d.Department) as Link)?.Href", aiApps);
        Assert.Contains("(DepartmentCell(d.Department) as Link)?.Href", Source("Pages", "Governance", "AiResource.cs"));

        var apps = Source("Pages", "Apps", "Apps.cs");
        Assert.Contains("t.Rows.Add([AppCell(r.App, r.AppKey), ", apps);
        Assert.Equal(2, apps.Split("Open(\"/apps/detail\", $\"app={r.AppKey}\")").Length - 1);
        Assert.Contains("(DepartmentCell(d.Dept) as Link)?.Href", apps);
        Assert.Contains("a.AgentKey is { } ak ? Open(AgentDetailPath, $\"agent={ak}\") : null", apps);
        Assert.Contains("GROUP BY ag.AgentName;", apps);

        var detail = Source("Pages", "Agents", "Agents.cs");
        Assert.Contains("(DepartmentCell(d.Dept) as Link)?.Href", detail);
        Assert.Contains("Open(\"/apps/detail\", $\"app={a.AppKey}\")", detail);

        var foundry = Source("Pages", "Platforms", "Foundry.cs");
        Assert.Contains("t.Rows.Add([ResourceCell(d.Account), ", foundry);
        Assert.Contains("t.Rows.Add([ResourceCell(a.Name), ", foundry);

        var gitHub = Source("Pages", "Platforms", "GitHub.cs");
        Assert.Contains("t.Rows.Add([r.Login, PersonCell(r.FullName, r.Upn), ", gitHub);
        Assert.Contains("Href: seats.Seats > 0 && Ctx.Root is null ? Open(\"/platforms/github/seats\") : null", gitHub);

        var usage = Source("Pages", "Adhoc", "AgentUsage.cs");
        Assert.Contains("detail ? AgentCell(r.AgentName, r.AgentKey, r.InventoryAgentId) : r.AgentName", usage);
        Assert.Contains("PersonCell(owners(r.Creator), r.Creator)", usage);
        Assert.Contains("PrivacyMode ? owners(r.Owner) : OwnerCell(owners(r.Owner), r.Owner)", usage);
    }

    [Fact]
    public void The_shared_helpers_check_access_and_the_owner_link_is_off_in_privacy_mode()
    {
        var page = Source("Pages", "InsightsPage.cs");
        Assert.Contains("return Open(AgentDetailPath, extra) is { } href ? new Link(name, href) : name;", page);
        Assert.Contains("if (PrivacyMode) return null;", page);
        Assert.Contains("Open(\"/apps/detail\", $\"app={appKey}\") is not { } href ? name : new Link(name, href)", page);
    }

    [Fact]
    public void A_linked_name_is_an_anchor_on_the_page_and_its_text_in_the_csv()
    {
        var t = new Table { Headers = ["Agent", "Owner", "Interactions"] };
        t.Rows.Add([new Link("Help desk", "/agents/detail?d=30&agent=7"), "Avery Morgan", 12]);
        t.Rows.Add(["Unlisted agent", null, 3]);
        var html = t.Render().Value!;
        Assert.Contains("<a href=\"/agents/detail?d=30&amp;agent=7\">Help desk</a>", html);
        Assert.Contains("<td>Unlisted agent</td>", html);
        var csv = t.ToCsv();
        Assert.Contains("\"Help desk\",\"Avery Morgan\",\"12\"", csv);
        Assert.DoesNotContain("href", csv);
    }
}
