using CopilotInsights.Charts;
using CopilotInsights.Data;
using CopilotInsights.Infrastructure;
using Microsoft.AspNetCore.Html;

namespace CopilotInsights.Pages.Agents;

public sealed class IndexModel(PageServices s, CopilotInsights.Data.CreditData creditData) : InsightsPage(s)
{
    public override string Title => "Agents in use";
    public override string Persona => "Agents";
    public override string Intro => "Every agent people used in the period: how many people, how often, whether they come back, and which agents are new.";

    sealed class Row
    {
        public int AgentKey { get; set; }
        public string AgentName { get; set; } = "";
        public string? AgentSource { get; set; }
        public string? Owner { get; set; }
        public DateTime FirstSeenUtc { get; set; }
        public long N { get; set; }
        public int People { get; set; }
        public int Returning { get; set; }
        public string? InventoryAgentId { get; set; }
    }

    protected override async Task BuildAsync()
    {
        var book = await Workbook.HasAsync(Db);   // Names, owners and sharing from the agent workbook
        /* Each person's use of each agent and each trend point's people come from the totals the refresh keeps per
           person and agent; the agents the page lists are still those dash.Agent does not mark "(no agent)". The three
           reads are independent: run side by side. */
        var creditsTask = creditData.TotalsAsync(Ctx);   // read beside the three below
        var (rows, trend, agentPeople) = await Queries(Db.QueryAsync<Row>($@"
/* People are accounts enabled today; interactions are everyone's. Summed per agent before the join to dash.Agent, a
   view of four tables: joined first, its two million rows were sorted and looked up one by one (5 s of processor at
   160 million interactions, against under 1 s). */
WITH g AS (SELECT u.Item, SUM(CAST(u.Interactions AS BIGINT)) AS N, COUNT(CASE WHEN {ReportContext.IsEnabled()} THEN 1 END) AS People,
                  COUNT(CASE WHEN u.ActiveDays > 1 AND {ReportContext.IsEnabled()} THEN 1 END) AS Returning
           FROM {Ctx.PerItem('G')} AS u {Ctx.Scope("u.UserKey")}
           {ReportContext.EnabledJoin("u.UserKey", left: true)}
           GROUP BY u.Item)
SELECT ag.AgentKey, ag.AgentName, ag.AgentSource, ag.Owner, ag.FirstSeenUtc, SUM(g.N) AS N, SUM(g.People) AS People, SUM(g.Returning) AS Returning, ag.InventoryAgentId
FROM g JOIN dash.Agent AS ag ON ag.AgentKey = g.Item
WHERE ag.AgentSource <> N'(no agent)'
GROUP BY ag.AgentKey, ag.AgentName, ag.AgentSource, ag.Owner, ag.FirstSeenUtc, ag.InventoryAgentId;", Ctx.Args()),
            Db.QueryAsync<(int AgentKey, DateTime Bucket, int People)>($@"
SELECT u.Item, u.Bucket, COUNT(*)
FROM {Ctx.PerItemPoint('G')} AS u {Ctx.Scope("u.UserKey")} {ReportContext.EnabledJoin("u.UserKey")}
JOIN bi.DimAgent AS a ON a.AgentKey = u.Item AND a.AgentSource <> N'(no agent)'
GROUP BY u.Item, u.Bucket;", Ctx.Args()),
            Db.ScalarAsync<int>($@"
SELECT COUNT(*) FROM {Ctx.PerPerson()} AS p {Ctx.Scope("p.UserKey")} {ReportContext.EnabledJoin("p.UserKey")}
WHERE p.AgentInteractions > 0;", Ctx.Args()));
        var trendAt = trend.ToDictionary(t => (t.AgentKey, t.Bucket), t => t.People);
        var buckets = Buckets();
        var axis = Labels();
        var isNew = (Row r) => r.FirstSeenUtc.Date >= Ctx.Start;

        Kpis.Add(new("Agents used", Num(rows.Count), $"{rows.Count(r => r.AgentSource == "Copilot Studio"):#,0} built in Copilot Studio", Metric: "agents-used"));
        Kpis.Add(new("New in the period", Num(rows.Count(isNew)), $"of {rows.Count:#,0} used", Metric: "new-agents"));
        Kpis.Add(new("People using agents", Num(agentPeople), "in the period", Term: Glossary.None, Metric: "people-using-agents"));
        Kpis.Add(new("Interactions through an agent", Num(rows.Sum(r => r.N)), "in the period", Metric: "agent-interactions"));
        if (book)
        {
            /* The same counts as Agent inventory's: workbook agents, used when the audit agent they match was used
               in the period. Several workbook agents can match one audit agent, so they are counted from the workbook. */
            /* An autonomous agent (triggers or flows) with no interaction is not counted as unused, as on Agent inventory. */
            var auto = await Db.ScalarAsync<int>("SELECT CASE WHEN COL_LENGTH(N'dash.AgentInventory', N'IsAutonomous') IS NULL THEN 0 ELSE 1 END;") == 1;
            /* For a viewer without organization-level access, the agents of their part of the organization: owned in it,
               or used by someone in it in the period (as Agent inventory lists them). */
            var used = rows.Select(r => r.AgentKey).ToHashSet();
            var inv = (await Db.QueryAsync<(string Id, int? AgentKey, bool Autonomous, bool Owned)>(
                $@"SELECT i.InventoryAgentId, i.AgentKey, {(auto ? "i.IsAutonomous" : "CAST(0 AS BIT)")},
       CAST(CASE WHEN @root IS NULL OR EXISTS (SELECT 1 FROM dash.OrgClosure AS osc WHERE osc.AncestorUpn = @root AND osc.DescendantUpn = i.OwnerUpn) THEN 1 ELSE 0 END AS BIT)
FROM dash.AgentInventory AS i;", Ctx.Args())).Where(i => i.Owned || i.AgentKey is { } k && used.Contains(k)).ToList();
            var listedUsed = inv.Count(i => i.AgentKey is { } k && used.Contains(k));
            var autonomous = inv.Count(i => i.Autonomous && !(i.AgentKey is { } k && used.Contains(k)));
            var listedKeys = inv.Where(i => i.AgentKey is not null).Select(i => i.AgentKey!.Value).ToHashSet();
            var inBook = rows.Count(r => listedKeys.Contains(r.AgentKey));
            var at = Kpis.FindIndex(k => k.Label == "Agents used");
            if (at >= 0) Kpis[at] = Kpis[at] with { Note = $"{inBook:#,0} in the agent workbook, {rows.Count - inBook:#,0} not in it (deleted, unmatched or Microsoft's)" };
            var notUsed = inv.Count - listedUsed - autonomous;
            Kpis.Add(new("Listed agents not used", Num(notUsed), $"of {inv.Count:#,0} in the agent workbook; {listedUsed:#,0} used in the period, {autonomous:#,0} autonomous", notUsed > 0 ? "warn" : null, Href: Open("/agents/inventory"), Metric: "agents-not-used"));
        }

        /* People per agent are a group at every point too: agents with fewer than the minimum in the period are
           left out, and a point under it is a gap, as the table's counts are. */
        double? Point(int agentKey, DateTime bucket) => PointAtMin(trendAt.GetValueOrDefault((agentKey, bucket)));
        var top = rows.Where(r => AtLeastMin(r.People) is not null).OrderByDescending(r => r.People).Take(6).ToList();
        Panels.Add(new("People using the top agents",
            Chart.Line(axis, top.Select((r, i) => new Series(r.AgentName, buckets.Select(b => Point(r.AgentKey, b.Key)).ToList(), i + 1)).ToList(), Fmt.Count, "People per agent"),
            $"The six agents with the most people in the period. A point where fewer than {Ctx.MinGroupSize} people used an agent is left out. {TrendNote}"));

        var t = new Table
        {
            Headers = book
                ? ["Agent", "Built in", "Owner", "Shared", "In the agent list", "First used", "People", "Came back", "Interactions", "Interactions per person", "Credits a month (estimate)", "Trend (people)"]
                : ["Agent", "Built in", "Owner", "First used", "People", "Came back", "Interactions", "Interactions per person", "Credits a month (estimate)", "Trend (people)"],
            Numeric = book ? new HashSet<int> { 6, 7, 8, 9, 10 } : new HashSet<int> { 4, 5, 6, 7, 8 }, EmptyText = "No agents were used in the period.",
            Terms = new Dictionary<string, string> { ["Shared"] = "shared-agent", ["In the agent list"] = "agent-inventory", ["Interactions per person"] = "agent-interaction", ["Owner"] = "agent-owner" },
        };
        var ownerName = await NamesAsync(rows.Select(r => r.Owner));   // Owners by name
        /* 3.4.0: each agent's Copilot Credits a month, as Agents costing credits estimates it (kept), and each owner
           opening their My agents, for those who may open another owner's. */
        var credits = (await creditsTask).Agents.GroupBy(a => a.AgentKey).ToDictionary(g => g.Key, g => g.First().Month.Credits);
        /* Shared as Agent inventory counts it: viewers or editors, and nothing said where the workbook does not record them. */
        var shared = book ? (await Db.QueryAsync<(string Id, bool? Shared)>($"SELECT i.InventoryAgentId, CAST({Workbook.SharedSql} AS BIT) FROM dash.AgentInventory AS i;")).ToDictionary(x => x.Id, x => x.Shared, StringComparer.OrdinalIgnoreCase) : [];
        foreach (var r in rows.OrderByDescending(r => r.People))
        {
            var cells = new List<object?> { AgentCell(r.AgentName + (isNew(r) ? " (new)" : ""), r.AgentKey), r.AgentSource, PrivacyMode ? null : OwnerCell(ownerName(r.Owner), r.Owner) };
            /* The workbook lists Copilot Studio agents: one of those it does not list was deleted, or is not in it yet. */
            if (book) cells.AddRange([Workbook.SharedText(r.InventoryAgentId is { } inWorkbook ? shared.GetValueOrDefault(inWorkbook) : null),
                                      r.InventoryAgentId is not null ? "Yes" : r.AgentSource == "Copilot Studio" ? "No: deleted, or not listed" : "No"]);
            cells.AddRange([r.FirstSeenUtc.Date,
                AtLeastMin(r.People), AtLeastMin(r.People) is null ? null : Pct(Ratio(r.Returning, r.People)), r.N,
                AtLeastMin(r.People) is null ? null : Math.Round(r.N / (double)Math.Max(1, r.People), 1),
                credits.TryGetValue(r.AgentKey, out var cr) && cr > 0 ? Math.Round(cr) : null,
                AtLeastMin(r.People) is null ? null : Chart.Sparkline(axis, buckets.Select(b => Point(r.AgentKey, b.Key)).ToList(), r.AgentName)]);
            t.Rows.Add([.. cells]);
        }
        Panels.Add(new("All agents", WithTrendNote(t.Render()),
            $"People are shown only where {Ctx.MinGroupSize} or more used an agent. Names and owners come from the agent workbook; an agent it does not list (one since deleted) has the one set in Admin › Reference data, else the audit log's. Select an agent for its detail, an owner for their agents. Credits a month: its billed use, as Agents costing credits estimates it." +
            (PrivacyMode ? " Privacy mode is on, so owners are not shown." : ""), "full", CsvUrl(), Term: "agents-in-use"));
        CsvTable = t;
    }
}

public sealed class DetailModel(PageServices s, CopilotInsights.Data.CreditData creditData) : InsightsPage(s)
{
    public override string Title => AgentName ?? "Agent detail";
    public override string Persona => "Agents";
    public override string Intro => "One agent: who uses it, where, in which apps and how that is changing.";
    string? AgentName { get; set; }

    static readonly Dictionary<string, string> Sorts = new()
    {
        /* Ties are broken by name, so a page of the list is the same rows on every visit. */
        ["most"] = "x.N DESC, du.DisplayName, du.UserPrincipalName", ["recent"] = "x.LastKey DESC, du.DisplayName, du.UserPrincipalName", ["name"] = "du.DisplayName", ["dept"] = "du.Department, du.DisplayName",
        ["upn"] = "du.UserPrincipalName", ["days"] = "x.Days DESC, du.DisplayName, du.UserPrincipalName",
        ["since"] = SinceOrder("du.LicensedSinceUtc", "du.DisplayName, du.UserPrincipalName"),
    };
    static readonly Dictionary<string, string> SortLabels = new() { ["most"] = "Most interactions", ["recent"] = "Most recent", ["name"] = "Name", ["dept"] = "Department" };

    sealed class Row
    {
        public string? DisplayName { get; set; }
        public string UserPrincipalName { get; set; } = "";
        public string? Department { get; set; }
        public DateTime? LicensedSinceUtc { get; set; }
        public long N { get; set; }
        public int Days { get; set; }
        public DateTime Last { get; set; }
        public int TotalRows { get; set; }
    }

    protected override async Task BuildAsync()
    {
        var agents = await Db.QueryAsync<(int AgentKey, string AgentName, string? AgentSource)>(
            "SELECT AgentKey, AgentName, AgentSource FROM dash.Agent WHERE AgentSource <> N'(no agent)' ORDER BY AgentName;");
        var key = int.TryParse(Request.Query["agent"], out var k) && agents.Any(a => a.AgentKey == k) ? k : (int?)null;
        /* An agent from the workbook, by its workbook id: the audit log's agent where it knows it, else the
           workbook's row alone, flagged as unused. */
        string? invId = Request.Query["inv"].FirstOrDefault() is { Length: > 0 and <= 100 } iv ? iv : null;
        if (key is null && invId is not null && await Workbook.HasAsync(Db))
        {
            var inv = (await Db.QueryAsync<(int? AgentKey, string? AgentName)>(
                "SELECT AgentKey, AgentName FROM dash.AgentInventory WHERE InventoryAgentId = @invId;", new { invId })).FirstOrDefault();
            if (inv.AgentKey is { } ik && agents.Any(a => a.AgentKey == ik)) key = ik;
            else if (inv.AgentName is not null || await Db.ScalarAsync<int>("SELECT COUNT(*) FROM dash.AgentInventory WHERE InventoryAgentId = @invId;", new { invId }) > 0)
            {
                AgentName = inv.AgentName ?? invId;
                var autonomous = await Db.ScalarAsync<int>(@"IF COL_LENGTH(N'dash.AgentInventory', N'IsAutonomous') IS NULL SELECT 0
ELSE EXEC sp_executesql N'SELECT ISNULL(MAX(CAST(IsAutonomous AS INT)), 0) FROM dash.AgentInventory WHERE InventoryAgentId = @i', N'@i NVARCHAR(100)', @i = @invId;", new { invId }) == 1;
                Kpis.Add(autonomous
                    ? new("Use", "Autonomous", "no interaction in the audit log, but it has triggers or flows: it can work with nobody chatting to it")
                    : new("Use", "Not used", "the audit log has no interaction with this agent", "warn"));
                await AddWorkbookMetadataAsync(invId);
                return;
            }
        }
        var options = string.Concat(agents.Select(a =>
            $"<option value=\"{System.Net.WebUtility.HtmlEncode(Ctx.Url(Request.Path, extra: $"agent={a.AgentKey}"))}\"{(a.AgentKey == key ? " selected" : "")}>{System.Net.WebUtility.HtmlEncode(a.AgentName)} ({System.Net.WebUtility.HtmlEncode(a.AgentSource)})</option>"));
        /* With none chosen the box is the page: it says what to do, and where else an agent can be picked (the
           hint sat above it and said "above"). */
        Panels.Add(new(key is null ? "Choose an agent" : "Agent", new HtmlString(
            $"<select class=\"pick\" aria-label=\"Agent\" data-navigate><option value=\"\">Choose an agent</option>{options}</select>" +
            (key is null ? $"<p class=\"sub\">Or select an agent's name on <a href=\"{System.Net.WebUtility.HtmlEncode(Ctx.Url("/agents"))}\">Agents in use</a>.</p>" : ""))));
        if (key is null) return;
        AgentName = agents.First(a => a.AgentKey == key).AgentName;
        var args = Ctx.Args(new { agent = key });

        /* Its people, their days and their interactions from each person's use of each agent the refresh keeps; only
           the apps it ran in need the fact. The four reads are independent: run side by side. */
        var (tr, totals, depts, apps) = await Queries(Db.QueryAsync<(DateTime Bucket, int People, long N)>($@"
SELECT u.Bucket, COUNT(CASE WHEN {ReportContext.IsEnabled()} THEN 1 END), SUM(CAST(u.Interactions AS BIGINT))
FROM {Ctx.PerItemPoint('G')} AS u {Ctx.Scope("u.UserKey")}
{ReportContext.EnabledJoin("u.UserKey", left: true)}
WHERE u.Item = @agent
GROUP BY u.Bucket;", args),
            /* New: a person whose days with it up to the period's last day are all in the period. */
            Db.QueryAsync<(int People, long N, int Returning, int NewPeople)>($@"
WITH p AS (SELECT u.UserKey, CAST(u.Interactions AS BIGINT) AS N, u.ActiveDays AS Days
           FROM {Ctx.PerItem('G')} AS u {Ctx.Scope("u.UserKey")} WHERE u.Item = @agent),
b AS (SELECT a.UserKey, a.ActiveDays AS Days FROM {Ctx.PerItem('G', 0, "0")} AS a WHERE a.Item = @agent)
/* People are accounts enabled today; interactions are everyone's. */
SELECT (SELECT COUNT(*) FROM p {ReportContext.EnabledJoin("p.UserKey")}), (SELECT ISNULL(SUM(p.N), 0) FROM p),
       (SELECT COUNT(*) FROM p {ReportContext.EnabledJoin("p.UserKey")} WHERE p.Days > 1),
       (SELECT COUNT(*) FROM p {ReportContext.EnabledJoin("p.UserKey")} JOIN b ON b.UserKey = p.UserKey WHERE b.Days <= p.Days);", args),
            Db.QueryAsync<(string Dept, int People, long N)>($@"
SELECT ISNULL(NULLIF(du.Department, N''), N'(no department)'), COUNT(CASE WHEN du.AccountEnabled = 1 THEN 1 END), SUM(CAST(u.Interactions AS BIGINT))
FROM {Ctx.PerItem('G')} AS u {Ctx.Scope("u.UserKey")}
JOIN bi.DimUser AS du ON du.UserKey = u.UserKey
WHERE u.Item = @agent
GROUP BY ISNULL(NULLIF(du.Department, N''), N'(no department)');", args),
            Db.QueryAsync<(string App, long N, int AppKey)>($@"
SELECT COALESCE(vn.Name, a.App), COUNT_BIG(*), MIN(a.AppKey) FROM bi.FactInteraction AS f {Ctx.Scope("f.UserKey")} JOIN bi.DimApp AS a ON a.AppKey = f.AppKey
LEFT JOIN dash.ValueName AS vn ON vn.ColumnId = 2 AND vn.Value = a.App
WHERE f.AgentKey = @agent AND f.DateKey BETWEEN @k0 AND @k1 GROUP BY a.App, vn.Name;", args));
        var tot = totals.Single();
        /* Its people are a group: counted only at the minimum group size or more. */
        var few = tot.People > 0 && AtLeastMin(tot.People) is null;
        Kpis.Add(new("People who used it", few ? "—" : Num(tot.People), few ? $"fewer than {Ctx.MinGroupSize} used it in the period" : "used it in the period", Metric: "agent-people"));
        Kpis.Add(new("New people", few ? "—" : Num(tot.NewPeople), "first used it in the period", Metric: "agent-new-people"));
        Kpis.Add(new("Came back", few ? "—" : Pct(Ratio(tot.Returning, tot.People)), "in the period", Metric: "came-back"));
        Kpis.Add(new("Interactions", Num(tot.N), tot.People > 0 && !few ? $"{tot.N / (double)tot.People:0.0} per person; includes use by accounts since disabled" : null, Metric: "agent-interactions-one"));
        await BuilderFiguresAsync(key.Value);

        var buckets = Buckets();
        /* Each point at the minimum group size or more, as the KPI above is. */
        Panels.Add(new("People using it", Chart.Line(Labels(), [new Series("People", buckets.Select(b => PointAtMin(tr.Where(x => x.Bucket == b.Key).Sum(x => x.People))).ToList(), 1)], Fmt.Count, "People using the agent"),
            $"A point where fewer than {Ctx.MinGroupSize} people used it is left out. {TrendNote}", "half"));
        Panels.Add(new("Interactions", Chart.Columns(Labels(), [new Series("Interactions", buckets.Select(b => (double?)tr.Where(x => x.Bucket == b.Key).Sum(x => x.N)).ToList(), 1)], Fmt.Count, "Agent interactions"),
            $"Interactions with this agent, by anyone, including people since disabled. {TrendNote}", "half", Term: "agent-interaction"));

        /* The combined row is left out when even it is under the minimum: with every department small, it was
           everyone who used the agent, one or two people. */
        var shownDepts = FoldSmall(depts, d => d.People, small => ("Smaller departments", small.Sum(x => x.People), small.Sum(x => x.N)), out _)
            .Where(d => d.People >= Ctx.MinGroupSize).ToList();
        Panels.Add(new("By department", Chart.Bars(shownDepts.OrderByDescending(d => d.People).Take(15).Select(d => new Bar(d.Dept, d.People, (DepartmentCell(d.Dept) as Link)?.Href, $"{d.N:#,0} interactions")).ToList(), Fmt.Count, "People by department"),
            $"People who used it. Departments where fewer than {Ctx.MinGroupSize} people used it are combined.", "half"));
        Panels.Add(new("Where it is used", Chart.Bars(apps.OrderByDescending(a => a.N).Select(a => new Bar(a.App, a.N, Open("/apps/detail", $"app={a.AppKey}"))).ToList(), Fmt.Count, "Agent interactions by app"), "Interactions with this agent in each app in the period.", "half"));

        if (await Db.ScalarAsync<string?>("SELECT InventoryAgentId FROM dash.Agent WHERE AgentKey = @key;", new { key }) is { } bookId)
        {
            if (await Workbook.HasAsync(Db)) await AddWorkbookMetadataAsync(bookId);
            await AddBusinessWinsAsync(bookId);
        }

        if (!Viewer.Has(Roles.Agents) || PrivacyMode) return;   // the named users are for the Agents role only, and never in privacy mode
        var pg = new Paging(Request, Sorts, "most");
        var rows = await Db.QueryAsync<Row>($@"
WITH x AS (SELECT u.UserKey, CAST(u.Interactions AS BIGINT) AS N, CAST(u.ActiveDays AS INT) AS Days, u.LastActiveKey AS LastKey
           FROM {Ctx.PerItem('G')} AS u {Ctx.Scope("u.UserKey")} WHERE u.Item = @agent)
SELECT du.DisplayName, du.UserPrincipalName, du.Department, du.LicensedSinceUtc, x.N, x.Days, dl.[Date] AS Last, COUNT(*) OVER () AS TotalRows
FROM x JOIN bi.DimUser AS du ON du.UserKey = x.UserKey JOIN bi.DimDate AS dl ON dl.DateKey = x.LastKey
WHERE du.AccountEnabled = 1   -- a ranking of people: enabled accounts only (3.1.3)
  AND (@q IS NULL OR du.DisplayName LIKE @q OR du.UserPrincipalName LIKE @q OR du.Department LIKE @q)
{pg.OrderAndPage()};", Ctx.Args(new { agent = key, q = pg.Like }));
        pg.Total = rows.FirstOrDefault()?.TotalRows ?? 0;
        var t = new Table { Tips = SinceTips, Headers = ["Name", "Sign-in", "Department", "Licensed since", "Interactions", "Days", "Last used"], Numeric = new HashSet<int> { 4, 5 },
            Server = new(pg, Request, ["name", "upn", "dept", "since", "most", "days", "recent"], new HashSet<int> { 4, 5, 6 }) };
        foreach (var r in rows) t.Rows.Add([PersonRecordCell(r.DisplayName, r.UserPrincipalName), r.UserPrincipalName, r.Department, r.LicensedSinceUtc?.Date, r.N, r.Days, r.Last]);
        CsvTable = t;
        Panels.Add(new("People who used it", new HtmlString(pg.Controls(Request, SortLabels).Value + t.Render().Value),
            "Each person who used the agent in the period, enabled accounts only. A name opens the person's record for the period, where you may open Person record (the Compliance or Ad hoc reporting role).", "full", CsvUrl()));
    }

    /// <summary>
    /// The business wins that name this agent, counted, with the way to them on Leadership › Business wins: for those
    /// who may open that page. Wins stay the business's own account; nothing here adds them
    /// to the agent's use.
    /// </summary>
    async Task AddBusinessWinsAsync(string inventoryAgentId)
    {
        if (Open(BusinessWins.Address, "agent=" + Uri.EscapeDataString(inventoryAgentId)) is not { } href
            || await Db.ScalarAsync<int?>("SELECT OBJECT_ID(N'dash.BusinessWin', N'U');") is null) return;
        var (all, validated) = (await Db.QueryAsync<(int All, int Validated)>(
            "SELECT COUNT(*), ISNULL(SUM(CASE WHEN Status = 'Validated' THEN 1 ELSE 0 END), 0) FROM dash.BusinessWin WHERE InventoryAgentId = @id;", new { id = inventoryAgentId })).Single();
        if (all == 0) return;
        var text = $"{all:#,0} business {(all == 1 ? "win names" : "wins name")} this agent, {validated:#,0} validated.";
        Panels.Add(new("Business wins", new HtmlString($"<p><a href=\"{E(href)}\">{E(text)}</a></p>"),
            "The wins teams report on the business wins list that name this agent's ID. They are the business's own account, apart from the agent's use above.", "full", Term: "business-win"));
    }

    /// <summary>
    /// The agent's row of the workbook's first sheet, every column as it comes: a column the workbook gains
    /// shows without a change here. Read from dbo.AgentInventory, which the import grants the site.
    /// </summary>
    async Task AddWorkbookMetadataAsync(string inventoryAgentId)
    {
        IDictionary<string, object?>? row;
        try
        {
            row = (await Db.QueryAsync<dynamic>(
                "IF OBJECT_ID(N'dbo.AgentInventory', N'U') IS NOT NULL SELECT TOP (1) * FROM dbo.AgentInventory WHERE CAST(AgentId AS NVARCHAR(100)) = @id;",
                new { id = inventoryAgentId })).Cast<IDictionary<string, object?>>().FirstOrDefault();
        }
        catch (Microsoft.Data.SqlClient.SqlException) { row = null; }
        if (row is null) return;
        var named = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "CreatedByUPN", "OwnerIdUPN", "CreatedBy", "OwnerId" };
        var t = new Table { Headers = ["Field", "Value"], Sortable = false };
        foreach (var (field, value) in row)
            t.Rows.Add([field, PrivacyMode && named.Contains(field) ? null : value?.ToString()]);
        Panels.Add(new("From the agent workbook", t.Render(),
            "Every column of this agent's row on the workbook's first sheet, as loaded last." + (PrivacyMode ? " Privacy mode is on, so the people behind it are not shown." : ""), "full"));
    }

    /// <summary>
    /// What an agent's builder looks at every day (3.4.0): its owner (opening their My agents where the viewer may),
    /// its interactions in the last 7 days against the 7 before, and what its billed use costs in Copilot Credits a
    /// month, as Agents costing credits estimates it.
    /// </summary>
    async Task BuilderFiguresAsync(int key)
    {
        var creditsTask = creditData.TotalsAsync(Ctx);
        var weekTask = Db.QueryAsync<(long Now, long Before)>($@"
SELECT ISNULL(SUM(CASE WHEN f.DateKey >= @w0 THEN 1 END), 0), ISNULL(SUM(CASE WHEN f.DateKey < @w0 THEN 1 END), 0)
FROM bi.FactInteraction AS f {Ctx.Scope("f.UserKey")} WHERE f.AgentKey = @agent AND f.DateKey BETWEEN @b0 AND @k1;",
            Ctx.Args(new { agent = key, w0 = ReportContext.Key(Ctx.End.AddDays(-6)), b0 = ReportContext.Key(Ctx.End.AddDays(-13)) }));
        var ownerTask = Db.ScalarAsync<string?>("SELECT Owner FROM dash.Agent WHERE AgentKey = @key;", new { key });
        await Task.WhenAll(creditsTask, weekTask, ownerTask);
        var (now, before) = (await weekTask).Single();
        Kpis.Add(new("Last 7 days", Num(now), before == 0 ? "no interaction the 7 days before" : $"{now / (double)before - 1:+0%;-0%;0%} on the 7 days before",
            before > 0 && now >= before * 1.02 ? "good" : before > 0 && now <= before * 0.95 ? "warn" : null, Metric: "agent-last-7-days"));
        var month = (await creditsTask).Agents.FirstOrDefault(a => a.AgentKey == key)?.Month;
        if (month is { Credits: > 0 } m)
            Kpis.Add(new("Copilot Credits a month (estimate)", Num((long)Math.Round(m.Credits)), $"{CopilotInsights.Data.CostRules.Money(Math.Round(m.Cost), (await creditsTask).Currency)} a month from its billed use",
                "warn", Href: Open("/agents/credits"), Term: "copilot-credit", Metric: "agent-credits-a-month"));
        if (await ownerTask is { Length: > 0 } owner && !PrivacyMode)
        {
            var name = (await NamesAsync([owner]))(owner) ?? owner;
            var mine = string.Equals(owner, Viewer.Upn, StringComparison.OrdinalIgnoreCase) ? Open("/agents/mine")
                     : Viewer.OrgWide || Viewer.AnyAdmin ? Open("/agents/mine", "owner=" + Uri.EscapeDataString(owner)) : null;
            Kpis.Add(new("Owner", name, mine is null ? null : "opens the owner's agents", Href: mine, Term: "agent-owner"));
        }
    }
}
