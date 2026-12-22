using CopilotInsights.Charts;
using CopilotInsights.Infrastructure;
using Microsoft.AspNetCore.Html;
using Sites = CopilotInsights.Pages.Compliance.Sites;

namespace CopilotInsights.Pages.Security;

/// <summary>
/// The security signals in the content Copilot read and wrote, each on its own: answers that carry a
/// sensitivity label of their own, web searches made with labeled content in hand, and where injected and blocked
/// content came from. Read from tables the dashboard already has (bi.FactInteraction, bi.FactAccessedResource): no
/// record type, column or Graph permission is added. Totals and sites only: no one is named.
/// </summary>
public sealed class ContentModel(PageServices s) : InsightsPage(s)
{
    public override string Title => "Content signals";
    public override string Persona => "Security";
    public override string Intro => "What in Copilot's reading and writing is worth a security look, each on its own: answers that carry a sensitivity label of their own, web searches made while labeled content was in hand, and the types and sites of content carrying a prompt injection or blocked by a Purview policy. Totals and sites only: no one is named.";

    protected override async Task BuildAsync()
    {
        /* One pass over the period's interactions: all of them, those whose own label (the prompt's or the answer's,
           CopilotEventData.SensitivityLabelId) is set, and those that searched the web with labeled content read. The
           '(none)' label is the row whose LabelId is NULL, whatever its key. */
        var trendTask = Db.QueryAsync<(DateTime Bucket, long All, long OwnLabel, long WebLabeled)>($@"
SELECT {Ctx.BucketSql("d")}, COUNT_BIG(*),
       SUM(CAST(CASE WHEN l.LabelId IS NOT NULL THEN 1 ELSE 0 END AS BIGINT)),
       SUM(CAST(CASE WHEN f.UsedWebSearch = 1 AND f.HasSensitivityLabel = 1 THEN 1 ELSE 0 END AS BIGINT))
FROM bi.FactInteraction AS f {Ctx.Scope("f.UserKey")}
JOIN bi.DimDate AS d ON d.DateKey = f.DateKey
LEFT JOIN bi.DimSensitivityLabel AS l ON l.SensitivityLabelKey = f.SensitivityLabelKey
WHERE f.DateKey BETWEEN @k0 AND @k1
GROUP BY {Ctx.BucketSql("d")};", Ctx.Args());
        /* The labels on the answers themselves, named and ranked as Admin › Reference data names and ranks them. */
        var ownTask = Db.QueryAsync<(string Label, int Rank, long N)>($@"
WITH g AS (SELECT LOWER(CAST(l.LabelId AS NVARCHAR(36))) AS Item, COUNT_BIG(*) AS N
           FROM bi.FactInteraction AS f {Ctx.Scope("f.UserKey")}
           JOIN bi.DimSensitivityLabel AS l ON l.SensitivityLabelKey = f.SensitivityLabelKey AND l.LabelId IS NOT NULL
           WHERE f.DateKey BETWEEN @k0 AND @k1
           GROUP BY l.LabelId)
SELECT COALESCE(sl.Name, N'Label ' + LEFT(g.Item, 8)), ISNULL(sl.Rank, 0), g.N
FROM g LEFT JOIN dash.SensitivityLabel AS sl ON sl.LabelId = g.Item;", Ctx.Args());
        /* Each resource Copilot read with a prompt injection in it, or that a policy blocked: few in every thousand,
           counted by type and by site, then named. */
        var resTask = Db.QueryAsync<(string Type, string Site, bool Injected, bool Blocked, int N)>($@"
WITH g AS (SELECT f.ResourceTypeKey, f.SiteKey, f.XPIADetected, f.IsBlocked, COUNT(*) AS N
           FROM bi.FactAccessedResource AS f {Ctx.Scope("f.UserKey")}
           WHERE f.DateKey BETWEEN @k0 AND @k1 AND (f.XPIADetected = 1 OR f.IsBlocked = 1)
           GROUP BY f.ResourceTypeKey, f.SiteKey, f.XPIADetected, f.IsBlocked)
SELECT COALESCE(vn.Name, t.ResourceType), s.Site, g.XPIADetected, g.IsBlocked, g.N
FROM g
JOIN bi.DimResourceType AS t ON t.ResourceTypeKey = g.ResourceTypeKey
JOIN bi.DimSite AS s ON s.SiteKey = g.SiteKey
LEFT JOIN dash.ValueName AS vn ON vn.ColumnId = 31 AND vn.Value = t.ResourceType;", Ctx.Args());
        await Task.WhenAll(trendTask, ownTask, resTask);

        var trend = await trendTask;
        long all = trend.Sum(x => x.All), own = trend.Sum(x => x.OwnLabel), webLabeled = trend.Sum(x => x.WebLabeled);
        var res = await resTask;
        var injected = res.Where(r => r.Injected).ToList();
        var blocked = res.Where(r => r.Blocked).ToList();
        var named = Viewer.Has(Roles.Compliance) && !PrivacyMode;

        Kpis.Add(new("Labeled answers", Num(own), (all > 0 ? $"{Pct(Ratio(own, all))} of interactions; " : "") + "the prompt or Copilot's answer carries a sensitivity label of its own", Metric: "labeled-answers"));
        Kpis.Add(new("Web search with labeled content", Num(webLabeled), "in the period", webLabeled > 0 ? "warn" : null, Metric: "web-search-with-labeled-content"));
        Kpis.Add(new("Injected resources", Num(injected.Sum(r => r.N)), $"files, emails and pages carrying one, in {injected.Select(r => r.Site).Distinct().Count():#,0} sites; Flagged interactions lists the interactions", injected.Count > 0 ? "crit" : null, Metric: "injected-resources"));
        Kpis.Add(new("Blocked files", Num(blocked.Sum(r => r.N)), "in the period. Blocked interactions, on Security signals and Flagged interactions, counts the interactions", Metric: "blocked-files"));

        Panels.Add(new("Labeled answers and web searches with labeled content over time",
            Chart.Columns(Labels(), [
                new Series("Labeled answer", Buckets().Select(b => (double?)trend.Where(x => x.Bucket == b.Key).Sum(x => x.OwnLabel)).ToList(), 3),
                new Series("Web search with labeled content", Buckets().Select(b => (double?)trend.Where(x => x.Bucket == b.Key).Sum(x => x.WebLabeled)).ToList(), 4),
            ], Fmt.Count, "Labeled answers and web searches with labeled content", stacked: false),
            "Labeled answer: the interaction's own sensitivity label (CopilotEventData.SensitivityLabelId in the audit record), usually inherited from the content Copilot used. " +
            $"Web search with labeled content: Copilot searched the public web in an interaction that also read labeled content; the audit record does not say what the query held. {TrendNote}", Term: "sensitivity-label"));

        var ownLabels = await ownTask;
        Panels.Add(new("Labeled answers by label",
            Chart.Bars(ownLabels.OrderByDescending(x => x.Rank).ThenByDescending(x => x.N).Take(12).Select(x => new Bar(x.Label, x.N, Slot: 3)).ToList(), Fmt.Count, "Interactions by their own label"),
            "Interactions whose prompt or answer carries each label, most sensitive first where Admin › Reference data ranks labels. Compliance › Sensitive content counts the labels on what Copilot read.", "half", Term: "sensitivity-label"));

        HtmlString Types(List<(string Type, string Site, bool Injected, bool Blocked, int N)> rows, int slot, string title) =>
            Chart.Bars(rows.GroupBy(r => r.Type).Select(g => new Bar(g.Key, g.Sum(r => r.N), Slot: slot)).OrderByDescending(b => b.Value).Take(12).ToList(), Fmt.Count, title);
        Panels.Add(new("Injected content by type", Types(injected, 2, "Resources with a prompt injection, by type"),
            "Files, emails, messages and web pages Copilot read that carried instructions trying to steer it (XPIADetected in the audit record), by type of content.", "half", Term: "prompt-injection"));
        Panels.Add(new("Sites holding injected content",
            Chart.Bars(injected.GroupBy(r => Sites.Show(r.Site, named)).Select(g => new Bar(g.Key, g.Sum(r => r.N), Slot: 2)).OrderByDescending(b => b.Value).Take(12).ToList(), Fmt.Count, "Resources with a prompt injection, by site"),
            "Where the injected content lives: worth cleaning up at the source." + (named ? "" : PrivacyMode ? " Personal OneDrive sites are grouped: privacy mode is on." : " Personal OneDrive sites are grouped; the Compliance role shows them."), "half", Term: "prompt-injection"));
        Panels.Add(new("Blocked content by type", Types(blocked, 7, "Files a policy blocked, by type"),
            "By type of content. Security signals counts the same blocks by policy; Compliance › Sensitive content by site.", "half", Term: "blocked-file"));
    }
}

/// <summary>
/// The security signals in how agents are built and run, from Copilot Studio's and the Microsoft 365 admin
/// center's own audit records (bi.FactAgentEvent, loaded with the license events) and the flagged interactions: no
/// record type or permission is added. Who made each change is named for the Security role, with the whole
/// organization in view and privacy mode off, as Agents › Build and publish names makers for the Agents role.
/// </summary>
public sealed class AgentsModel(PageServices s) : InsightsPage(s)
{
    public override string Title => "Agent signals";
    public override string Persona => "Security";
    public override string Intro => "What in how agents are built and run is worth a security look: agents whose sign-in settings changed, agents shared and published, what administrators unblocked, deployed or changed, agents built or changed by guests or accounts now disabled, and the agents most flags came through.";

    /// <summary>The admin center's actions on agents and the tenant: the organization's, whatever team is chosen.</summary>
    public const string AdminActions = "'Blocked', 'Unblocked', 'Deployed', 'Removed', 'AdminDeleted', 'AdminUpdated', 'Settings'";
    /// <summary>A change to how people sign in to an agent: possibly to none.</summary>
    public const string AuthUpdate = "BotUpdateOperation-BotAuthUpdate";
    /// <summary>A maker who is a guest, or whose account is now disabled: an agent with no one accountable for it.</summary>
    const string Unaccountable = "(e.ActorUpn LIKE N'%#EXT#%' OR u.AccountEnabled = 0)";

    sealed class Event
    {
        public DateTime EventUtc { get; set; }
        public string Kind { get; set; } = "";
        public string? Agent { get; set; }
        public string? ActorUpn { get; set; }
        /// <summary>The agent's key and the name the agent lists give it, where the audit log has the agent.</summary>
        public int? AgentKey { get; set; }
        public string? AgentName { get; set; }
    }

    protected override async Task BuildAsync()
    {
        if (await Db.ScalarAsync<int>("SELECT CASE WHEN OBJECT_ID(N'bi.FactAgentEvent', N'U') IS NULL THEN 0 ELSE 1 END") == 0)
        { Notice = "Nothing has been recorded yet about agents being built and published. An administrator sets this up by running Install-CopilotAudit.ps1 from the current release; the records then arrive with the nightly load."; return; }
        /* A maker's events are in a team's view where the maker is in the team; the admin center's actions are the
           organization's (Build and publish's rule). */
        var inScope = Ctx.Root is null ? "1 = 1" : $"(e.Action IN ({AdminActions}) OR sc.UserKey IS NOT NULL)";
        var scope = Ctx.Root is null ? "" : "LEFT JOIN dash.fnScopeUsers(@root) AS sc ON sc.UserKey = e.ActorKey";
        var kind = $@"CASE WHEN e.Operation = N'{AuthUpdate}' THEN 'Sign-in changed'
            WHEN e.Action = 'Shared' THEN 'Shared' WHEN e.Action = 'Published' THEN 'Published'
            WHEN e.Action IN ('Unblocked', 'Deployed') THEN 'Unblocked or deployed' WHEN e.Action = 'Blocked' THEN 'Blocked'
            WHEN e.Action = 'Settings' THEN 'Tenant settings' WHEN e.Action NOT IN ({AdminActions}) AND {Unaccountable} THEN 'Guest or disabled maker' END";
        var picked = $@"(SELECT e.DateKey, {kind} AS Kind, COALESCE(e.BotSchemaName, e.ComponentName, NULLIF(e.BotId, N'')) AS Agent
      FROM bi.FactAgentEvent AS e {scope}
      LEFT JOIN bi.DimUser AS u ON u.UserKey = e.ActorKey
      WHERE e.DateKey BETWEEN @k0 AND @k1 AND {inScope})";
        var eventsTask = Db.QueryAsync<(DateTime Bucket, string Kind, int N)>($@"
SELECT {Ctx.BucketSql("d")}, x.Kind, COUNT(*)
FROM {picked} AS x
JOIN bi.DimDate AS d ON d.DateKey = x.DateKey
WHERE x.Kind IS NOT NULL
GROUP BY {Ctx.BucketSql("d")}, x.Kind;", Ctx.Args());
        var agentsTask = Db.QueryAsync<(string Kind, int Agents)>($@"
SELECT x.Kind, COUNT(DISTINCT x.Agent) FROM {picked} AS x WHERE x.Kind IS NOT NULL GROUP BY x.Kind;", Ctx.Args());
        /* Every change by a guest or a disabled account, whatever else it was: the chart counts each event under its
           first kind only, so a guest's share is a share there and counted here too. */
        var unaccountableTask = Db.QueryAsync<(int Events, int Agents)>($@"
SELECT COUNT(*), COUNT(DISTINCT COALESCE(e.BotSchemaName, e.ComponentName, NULLIF(e.BotId, N'')))
FROM bi.FactAgentEvent AS e {scope}
LEFT JOIN bi.DimUser AS u ON u.UserKey = e.ActorKey
WHERE e.DateKey BETWEEN @k0 AND @k1 AND {inScope} AND e.Action NOT IN ({AdminActions}) AND {Unaccountable};", Ctx.Args());
        var listTask = Db.QueryAsync<Event>($@"
SELECT TOP (200) e.EventUtc, x.Kind, COALESCE(e.BotSchemaName, e.ComponentName, NULLIF(e.BotId, N'')) AS Agent, e.ActorUpn, k.AgentKey,
       (SELECT MAX(da.AgentName) FROM dash.Agent AS da WHERE da.AgentKey = k.AgentKey AND da.AgentName <> e.BotSchemaName) AS AgentName
FROM bi.FactAgentEvent AS e {scope}
LEFT JOIN bi.DimUser AS u ON u.UserKey = e.ActorKey
CROSS APPLY (SELECT {kind} AS Kind) AS x
/* The agent behind the schema name, as Build and publish finds it, one agent or none: its name, and its key for the link to Agent detail. */
OUTER APPLY (SELECT CASE WHEN MIN(ag.AgentKey) = MAX(ag.AgentKey) THEN MIN(ag.AgentKey) END AS AgentKey
             FROM bi.DimAgent AS ag
             WHERE ag.AgentId = e.BotSchemaName
                OR (ag.AgentSource = N'Copilot Studio' AND RIGHT(ag.AgentId, LEN(e.BotSchemaName) + 1) = N'-' + e.BotSchemaName)) AS k
WHERE e.DateKey BETWEEN @k0 AND @k1 AND {inScope} AND x.Kind IS NOT NULL
ORDER BY e.EventUtc DESC;", Ctx.Args());
        /* The agents the period's security signals came through, from the refresh's list of flagged interactions. */
        var flagged = await HttpContext.RequestServices.GetRequiredService<CopilotInsights.Data.OpsData>().HasAsync("dash.FlaggedInteraction");
        var byAgentTask = flagged ? Db.QueryAsync<(string Agent, string Source, int Jb, int Inj, int Blk, int? AgentKey)>($@"
SELECT a.AgentName, a.AgentSource, SUM(CAST(f.JailbreakDetected AS INT)), SUM(CAST(f.PromptInjectionDetected AS INT)), SUM(CAST(f.HasBlockedResource AS INT)),
       CASE WHEN MIN(a.AgentKey) = MAX(a.AgentKey) THEN MIN(a.AgentKey) END
FROM dash.FlaggedInteraction AS f {Ctx.Scope("f.UserKey")}
JOIN dash.Agent AS a ON a.AgentKey = f.AgentKey AND a.AgentSource <> N'(no agent)'
WHERE f.DateKey BETWEEN @k0 AND @k1
GROUP BY a.AgentName, a.AgentSource;", Ctx.Args()) : Task.FromResult(new List<(string Agent, string Source, int Jb, int Inj, int Blk, int? AgentKey)>());
        await Task.WhenAll(eventsTask, agentsTask, unaccountableTask, listTask, byAgentTask);

        var events = await eventsTask;
        int N(string k) => events.Where(x => x.Kind == k).Sum(x => x.N);
        var agents = (await agentsTask).ToDictionary(x => x.Kind, x => x.Agents);
        string Agents(string k) { var a = agents.GetValueOrDefault(k); return a == 1 ? "1 agent" : $"{a:#,0} agents"; }
        var un = (await unaccountableTask).Single();
        Kpis.Add(new("Sign-in settings changed", Num(N("Sign-in changed")), $"{Agents("Sign-in changed")}; possibly to no sign-in", N("Sign-in changed") > 0 ? "warn" : null, Metric: "sign-in-settings-changed"));
        Kpis.Add(new("Sharing changes", Num(N("Shared")), $"{Agents("Shared")}: each share widens who can use an agent", Metric: "sharing-changes"));
        Kpis.Add(new("Agents published", Num(N("Published")), Agents("Published"), Metric: "times-published"));
        Kpis.Add(new("Unblocked or deployed", Num(N("Unblocked or deployed")), $"by an administrator in the Microsoft 365 admin center; {N("Blocked"):#,0} blocked", N("Unblocked or deployed") > 0 ? "warn" : null, Metric: "unblocked-or-deployed"));
        Kpis.Add(new("Tenant agent settings changed", Num(N("Tenant settings")), "changes to the tenant-wide agent settings in the admin center", N("Tenant settings") > 0 ? "warn" : null, Metric: "tenant-agent-settings-changed"));
        Kpis.Add(new("Guest or disabled makers", Num(un.Events), $"changes by guests or accounts now disabled, to {un.Agents:#,0} agents: agents no one in the organization answers for", un.Events > 0 ? "warn" : null, Term: "maker", Metric: "guest-or-disabled-makers"));

        var buckets = Buckets();
        Series S(string k, int slot) => new(k, buckets.Select(b => (double?)events.Where(x => x.Bucket == b.Key && x.Kind == k).Sum(x => x.N)).ToList(), slot);
        Panels.Add(new("Agent security events over time",
            Chart.Columns(Labels(), [S("Sign-in changed", 8), S("Shared", 5), S("Published", 3), S("Unblocked or deployed", 7), S("Tenant settings", 2), S("Guest or disabled maker", 6)], Fmt.Count, "Agent security events", stacked: false),
            "From Copilot Studio's own audit records (sign-in changed: BotUpdateOperation-BotAuthUpdate; shared; published) and the Microsoft 365 admin center's (CopilotAgentManagement: unblocked, deployed, tenant settings). " +
            "Each event counts under the first of these that applies. " +
            $"Guest or disabled maker: any other change by a guest account or one disabled now (not necessarily then). {TrendNote}"));

        var byAgent = await byAgentTask;
        if (flagged)
            Panels.Add(new("Flags by agent",
                Chart.Bars(byAgent.OrderByDescending(a => a.Jb + a.Inj + a.Blk).Take(15)
                    .Select(a => new Bar($"{a.Agent} ({a.Source})", a.Jb + a.Inj + a.Blk, a.AgentKey is { } k ? Open(AgentDetailPath, $"agent={k}") : null, $"jailbreak {a.Jb:#,0}, injection {a.Inj:#,0}, blocked {a.Blk:#,0}", 8)).ToList(), Fmt.Count, "Flags by agent"),
                "The 15 agents with the most jailbreak attempts, prompt injections and blocks by a Purview policy in interactions they answered. Interactions with no agent are left out. Hover for each kind.", "half", Term: "flag"));

        var named = Viewer.Has(Roles.Security) && !PrivacyMode && Ctx.Root is null;
        var list = await listTask;
        var byName = named ? await NamesAsync(list.Select(e => e.ActorUpn)) : null;
        var t = new Table { Headers = named ? ["When", "Change", "Agent", "By"] : ["When", "Change", "Agent"], EmptyText = "None in the period." };
        foreach (var e in list)
        {
            /* The agent by the name the agent lists give it, its schema name beside it as on Build and publish; the name opens Agent detail. */
            var agent = AgentCell(e.AgentName is { Length: > 0 } friendly && e.Agent is not null ? $"{friendly} ({e.Agent})" : e.Agent ?? "(the tenant)", e.AgentKey);
            t.Rows.Add(named ? [When(e.EventUtc), e.Kind, agent, PersonCell(byName!(e.ActorUpn), e.ActorUpn)] : [When(e.EventUtc), e.Kind, agent]);
        }
        CsvTable = t;
        Panels.Add(new("Agent changes to review", t.Render(),
            "The last 200 in the period." + (named ? "" : " Who made each change is shown to the Security role, with the whole organization in view and privacy mode off."), flagged ? "half" : "full", CsvUrl()));
    }
}
