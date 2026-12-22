using CopilotInsights.Infrastructure;
using Microsoft.AspNetCore.Html;

namespace CopilotInsights.Pages.Adhoc;

/// <summary>
/// The agents the people in the scope chosen created or own (the agent workbook) and the agents they used between the
/// dates (the audit log), with each agent's type, creator, owner, environment and the scope's use of it.
/// </summary>
public class AgentUsageModel(PageServices s) : AdhocPage(s)
{
    public override string Title => "Agent usage";
    public override string Intro => "The agents that people in a manager's organization, a line of business or an AD group created or own, and the agents they used between two dates: each agent's type, creator, owner, environment and created date, and how many of those people used it, how often, first and last. Choose created or owned, used, either or both, and the type of agent.";

    /// <summary>
    /// Only the agents the people created or own, with their use of them: no relationship to choose (no "rel" box, and
    /// a "rel" in the address is not read), no agent they only used, and no column saying created or owned (every row is).
    /// </summary>
    protected virtual bool OwnedOnly => false;

    protected override IReadOnlyList<string> OwnKeys => OwnedOnly ? ["type", "q", "s"] : ["rel", "type", "q", "s"];

    /// <summary>The kinds of agent offered, as the agent's id and the audit log's source say.</summary>
    public static readonly (string Key, string Name)[] Types =
        [("all", "All"), ("lite", "Copilot Studio Lite"), ("studio", "Copilot Studio"), ("microsoft", "Microsoft"), ("sharepoint", "SharePoint")];

    /// <summary>
    /// SQL for an agent's type from bi.DimAgent AS d (null for an agent only the workbook knows, which is a Copilot
    /// Studio agent of the Power Platform's): SharePoint agents by their id's prefix, Copilot Studio Lite (agents made
    /// in Microsoft 365 Copilot, declarative) by theirs, then the audit log's source.
    /// </summary>
    public const string TypeSql = @"CASE WHEN d.AgentId LIKE N'SharePointAgents.%' OR d.AgentId LIKE N'SPO[_]%' THEN N'SharePoint'
            WHEN d.AgentId LIKE N'Copilot.Studio.Declarative.%' OR d.AgentId LIKE N'T[_]%' THEN N'Copilot Studio Lite'
            WHEN d.AgentSource = N'Microsoft' THEN N'Microsoft'
            WHEN d.AgentKey IS NULL OR d.AgentSource = N'Copilot Studio' THEN N'Copilot Studio'
            ELSE ISNULL(d.AgentSource, N'Other') END";

    string Rel => OwnedOnly ? "owned" : Request.Query["rel"].FirstOrDefault() is "owned" or "used" or "both" or "idle" ? Request.Query["rel"].First()! : "either";
    string TypeKey => Types.Any(t => t.Key == Request.Query["type"].FirstOrDefault()) ? Request.Query["type"].First()! : "all";

    protected override string OwnBoxes() =>
        (OwnedOnly ? "" : Sel("rel", "Agents", Rel, ("either", "Created, owned or used"), ("owned", "Created or owned"), ("used", "Used"), ("both", "Created or owned, and used"), ("idle", "Created or owned, not used"))) +
        Sel("type", "Type", TypeKey, Types);

    static readonly Dictionary<string, string> Sorts = new()
    {
        ["name"] = "AgentName, Id", ["type"] = "AgentType, AgentName, Id", ["owner"] = "Owner, AgentName, Id", ["env"] = "Environment, AgentName, Id",
        ["created"] = "CreatedAt DESC, AgentName, Id", ["users"] = "Users DESC, AgentName, Id", ["n"] = "N DESC, Users DESC, AgentName, Id",
        ["first"] = "FirstKey, AgentName, Id", ["last"] = "LastKey DESC, AgentName, Id",
    };

    sealed class Totals
    {
        public int Agents { get; set; }
        public int Owned { get; set; }
        public int Used { get; set; }
        public int Both { get; set; }
        public long N { get; set; }
    }

    sealed class Row
    {
        public string Id { get; set; } = "";
        public int? AgentKey { get; set; }
        public string? InventoryAgentId { get; set; }
        public string AgentName { get; set; } = "";
        public string AgentType { get; set; } = "";
        public string? Creator { get; set; }
        public string? Owner { get; set; }
        public bool CreatorOutside { get; set; }
        public bool OwnerOutside { get; set; }
        public string? Environment { get; set; }
        public DateTime? CreatedAt { get; set; }
        public bool Owned { get; set; }
        public int Users { get; set; }
        public long N { get; set; }
        public int? FirstKey { get; set; }
        public int? LastKey { get; set; }
        public int TotalRows { get; set; }
    }

    /// <summary>The text that stands for a creator or owner the list does not name: someone outside the viewer's own organization.</summary>
    public const string Outside = "Outside your organization";

    /// <summary>
    /// The creator and owner columns of #x. A list of the viewer's own organization (or one shared with them) names only
    /// the people in it: an agent built elsewhere that the people used, or one whose other creator or owner is elsewhere,
    /// says Outside your organization instead, so no one in another division is named, searched or sorted by. Ad hoc
    /// reporting's list, for anyone in the directory, names them all.
    /// </summary>
    string PeopleSql => OwnOrganization
        ? @"CASE WHEN w.Creator IN (SELECT Upn FROM #people) THEN w.Creator END AS Creator,
       CASE WHEN COALESCE(w.Owner, al.Owner) IN (SELECT Upn FROM #people) THEN COALESCE(w.Owner, al.Owner) END AS Owner,
       CAST(CASE WHEN w.Creator IS NOT NULL AND w.Creator NOT IN (SELECT Upn FROM #people) THEN 1 ELSE 0 END AS BIT) AS CreatorOutside,
       CAST(CASE WHEN COALESCE(w.Owner, al.Owner) IS NOT NULL AND COALESCE(w.Owner, al.Owner) NOT IN (SELECT Upn FROM #people) THEN 1 ELSE 0 END AS BIT) AS OwnerOutside"
        : "w.Creator, COALESCE(w.Owner, al.Owner) AS Owner, CAST(0 AS BIT) AS CreatorOutside, CAST(0 AS BIT) AS OwnerOutside";

    /// <summary>The workbook sheet's column naming who created an agent, the first of these it has; none, no creator.</summary>
    static readonly string[] CreatorColumns = ["CreatedByUPN", "CreatedByUpn", "CreatorUPN", "CreatedBy", "Creator"];

    /// <summary>
    /// SQL that fills #wb: the workbook's agents once, each with its creator where the sheet names one and its owner,
    /// indexed by id, owner, creator and audit-log key. The sheet (dbo.AgentInventory, every column as text) is read
    /// once for all the agents: its ids trimmed as the workbook load trims them, one row for an id (a sheet can hold an
    /// id twice; the row that names a creator, and of those the first by name). Reading the sheet again for each agent
    /// took minutes on a workbook of some thousands of agents.
    /// </summary>
    public static string WorkbookSql(bool inventory, string? creatorCol)
    {
        if (!inventory) return "CREATE TABLE #wb (InventoryAgentId NVARCHAR(100) COLLATE DATABASE_DEFAULT PRIMARY KEY, AgentKey INT NULL, Creator NVARCHAR(256) COLLATE DATABASE_DEFAULT NULL, Owner NVARCHAR(256) COLLATE DATABASE_DEFAULT NULL);";
        const string id = "LEFT(LTRIM(RTRIM(CAST(s.AgentId AS NVARCHAR(4000)))), 100)";
        var creator = creatorCol is null ? null : "LEFT(NULLIF(LTRIM(RTRIM(CAST(s.[" + creatorCol + "] AS NVARCHAR(4000)))), N''), 256)";
        var sheet = creator is null ? "" : $@"
SELECT x.Id, x.Creator INTO #cr
FROM (SELECT {id} AS Id, {creator} AS Creator,
             ROW_NUMBER() OVER (PARTITION BY {id} ORDER BY CASE WHEN {creator} IS NULL THEN 1 ELSE 0 END, {creator}) AS rn
      FROM dbo.AgentInventory AS s) AS x
WHERE x.rn = 1 AND x.Id IS NOT NULL;
CREATE UNIQUE CLUSTERED INDEX IX_cr ON #cr (Id);";
        return $@"{sheet}
SELECT i.InventoryAgentId, i.AgentKey, {(creator is null ? "CAST(NULL AS NVARCHAR(256))" : "c.Creator")} AS Creator,
       NULLIF(LTRIM(RTRIM(COALESCE(i.OwnerUpn, al.Owner))), N'') AS Owner
INTO #wb
FROM dash.AgentInventory AS i
LEFT JOIN dash.AgentAlias AS al ON al.AgentKey = i.AgentKey
{(creator is null ? "" : "LEFT JOIN #cr AS c ON c.Id = i.InventoryAgentId")};
CREATE CLUSTERED INDEX IX_wb ON #wb (InventoryAgentId);
CREATE INDEX IX_wb_Owner ON #wb (Owner);
CREATE INDEX IX_wb_Creator ON #wb (Creator);
CREATE INDEX IX_wb_Key ON #wb (AgentKey) INCLUDE (InventoryAgentId);";
    }

    /// <summary>
    /// SQL that adds to #a the agents the scope used and does not own, each with the workbook's id for its audit-log
    /// key where the workbook has one (the first by id, when it has several): found in one pass over #wb, not by
    /// searching #wb for each agent used.
    /// </summary>
    public const string UsedOnlySql = @"INSERT INTO #a (InventoryAgentId, AgentKey, Owned)
SELECT m.InventoryAgentId, u.AgentKey, 0
FROM #use AS u
LEFT JOIN (SELECT w.AgentKey, MIN(w.InventoryAgentId) AS InventoryAgentId FROM #wb AS w WHERE w.AgentKey IS NOT NULL GROUP BY w.AgentKey) AS m ON m.AgentKey = u.AgentKey
WHERE NOT EXISTS (SELECT 1 FROM #own AS o WHERE o.AgentKey = u.AgentKey);";

    protected override async Task BuildAsync()
    {
        if (await ScopeAsync() is not { } scope) return;
        var inventory = await Db.ScalarAsync<int>("SELECT CASE WHEN OBJECT_ID(N'dash.AgentInventory', N'U') IS NULL THEN 0 ELSE 1 END;") == 1;
        string? creatorCol = null;
        if (inventory)
            foreach (var c in CreatorColumns)
                if (await Db.ScalarAsync<int>($"SELECT CASE WHEN COL_LENGTH(N'dbo.AgentInventory', N'{c}') IS NULL THEN 0 ELSE 1 END;") == 1) { creatorCol = c; break; }

        var pg = new Paging(Request, Sorts, "n");
        scope.Args.Add("q", pg.Like);
        scope.Args.Add("rel", Rel);
        scope.Args.Add("type", Types.First(t => t.Key == TypeKey).Name);
        var wb = WorkbookSql(inventory, creatorCol);
        /* The scope's use of each agent between the dates: the per-agent daily totals' columnstore, joined to the scope's people. */
        var use = Ctx.Rollups
            ? @"SELECT ui.Item AS AgentKey, COUNT(DISTINCT ui.UserKey) AS Users, SUM(CAST(ui.Interactions AS BIGINT)) AS N, MIN(ui.DateKey) AS FirstKey, MAX(ui.DateKey) AS LastKey
INTO #use
FROM dash.UserItemDay AS ui JOIN #people AS p ON p.UserKey = ui.UserKey
WHERE ui.Kind = 'G' AND ui.DateKey BETWEEN @a0 AND @a1 AND ui.Interactions > 0
GROUP BY ui.Item;"
            : @"SELECT f.AgentKey, COUNT(DISTINCT f.UserKey) AS Users, COUNT_BIG(*) AS N, MIN(f.DateKey) AS FirstKey, MAX(f.DateKey) AS LastKey
INTO #use
FROM bi.FactInteraction AS f JOIN #people AS p ON p.UserKey = f.UserKey
WHERE f.DateKey BETWEEN @a0 AND @a1
GROUP BY f.AgentKey;";
        var (totals, rows) = await Db.QueryTwoAsync<Totals, Row>($@"{scope.Sql}
{wb}
{use}
DELETE FROM #use WHERE AgentKey IN (SELECT AgentKey FROM bi.DimAgent WHERE AgentId = N'(none)');
/* Created or owned by someone in the scope. */
SELECT w.InventoryAgentId, w.AgentKey INTO #own FROM #wb AS w WHERE w.Owner IN (SELECT Upn FROM #people) OR w.Creator IN (SELECT Upn FROM #people);
CREATE TABLE #a (InventoryAgentId NVARCHAR(100) COLLATE DATABASE_DEFAULT NULL, AgentKey INT NULL, Owned BIT NOT NULL);
INSERT INTO #a (InventoryAgentId, AgentKey, Owned) SELECT o.InventoryAgentId, o.AgentKey, 1 FROM #own AS o;
{(OwnedOnly ? "" : UsedOnlySql)}
SELECT COALESCE(a.InventoryAgentId, CAST(a.AgentKey AS NVARCHAR(20))) AS Id, a.AgentKey, a.InventoryAgentId,
       COALESCE(NULLIF(i.AgentName, N''), al.FriendlyName, d.AgentName, d.AgentId, a.InventoryAgentId) AS AgentName,
       {TypeSql} AS AgentType, {PeopleSql}, i.Environment, i.CreatedAt, a.Owned,
       ISNULL(u.Users, 0) AS Users, ISNULL(u.N, 0) AS N, u.FirstKey, u.LastKey
INTO #x
FROM #a AS a
LEFT JOIN bi.DimAgent AS d ON d.AgentKey = a.AgentKey
LEFT JOIN {(inventory ? "dash.AgentInventory" : "(SELECT CAST(NULL AS NVARCHAR(100)) AS InventoryAgentId, CAST(NULL AS NVARCHAR(400)) AS AgentName, CAST(NULL AS NVARCHAR(400)) AS Environment, CAST(NULL AS DATETIME2(0)) AS CreatedAt WHERE 1 = 0)")} AS i ON i.InventoryAgentId = a.InventoryAgentId
LEFT JOIN #wb AS w ON w.InventoryAgentId = a.InventoryAgentId
LEFT JOIN dash.AgentAlias AS al ON al.AgentKey = a.AgentKey
LEFT JOIN #use AS u ON u.AgentKey = a.AgentKey
WHERE @type = N'All' OR {TypeSql} = @type;
SELECT COUNT(*) AS Agents, COUNT(CASE WHEN Owned = 1 THEN 1 END) AS Owned, COUNT(CASE WHEN N > 0 THEN 1 END) AS Used,
       COUNT(CASE WHEN Owned = 1 AND N > 0 THEN 1 END) AS Both, ISNULL(SUM(N), 0) AS N
FROM #x;
SELECT *, COUNT(*) OVER () AS TotalRows
FROM #x
WHERE (@q IS NULL OR AgentName LIKE @q OR Owner LIKE @q OR Creator LIKE @q OR Environment LIKE @q)
  AND (@rel = 'either' OR (@rel = 'owned' AND Owned = 1) OR (@rel = 'used' AND N > 0) OR (@rel = 'both' AND Owned = 1 AND N > 0) OR (@rel = 'idle' AND Owned = 1 AND N = 0))
{pg.OrderAndPage()};", scope.Args);
        var t0 = totals.Single();
        pg.Total = rows.FirstOrDefault()?.TotalRows ?? 0;
        string Open(string extra) => Link(extra, "rel");
        if (OwnedOnly)
        {
            Kpis.Add(new("Agents", Num(t0.Agents), inventory ? $"created or owned by {scope.Label}, as the agent workbook names them" : "no agent workbook is loaded", Href: Link(null, "s"), Metric: "adhoc-agents"));
            Kpis.Add(new("Interactions", Num(t0.N), $"{Whose}, with these agents, {Scope.Dates}", Href: Link("s=n", "s"), Term: "agent-interaction", Metric: "adhoc-agent-interactions"));
        }
        else
        {
            Kpis.Add(new("Agents", Num(t0.Agents), $"created, owned or used by {scope.Label}", Href: Link(null, "rel", "s"), Metric: "adhoc-agents"));
            Kpis.Add(new("Created or owned", Num(t0.Owned), inventory ? $"by someone in {Who}, as the agent workbook names them" : "no agent workbook is loaded", Href: Open("rel=owned"), Metric: "adhoc-agents-owned"));
            Kpis.Add(new("Used", Num(t0.Used), $"by someone in {Who}, {Scope.Dates}", Href: Open("rel=used"), Term: "agents-in-use", Metric: "adhoc-agents-used"));
            Kpis.Add(new("Created or owned, and used", Num(t0.Both), $"{Whose} own agents that it used", Href: Open("rel=both"), Metric: "adhoc-agents-owned-used"));
            Kpis.Add(new("Created or owned, not used", Num(t0.Owned - t0.Both), $"{Whose} own agents nobody in it used {Scope.Dates}", t0.Owned > t0.Both ? "warn" : null, Open("rel=idle"), Term: "agent-not-used", Metric: "adhoc-agents-owned-unused"));
            Kpis.Add(new("Interactions", Num(t0.N), $"{Whose}, with these agents, {Scope.Dates}", Href: Link("rel=used&s=n", "rel", "s"), Term: "agent-interaction", Metric: "adhoc-agent-interactions"));
        }

        var owners = await NamesAsync(rows.SelectMany(r => new[] { r.Owner, r.Creator }));
        /* What each column counts, behind its information icon. */
        var outsideTip = OwnOrganization
            ? $" {Outside}: someone not in {Who}. This list names only the people in it, so a creator or owner elsewhere, of an agent your people used, is not named here."
            : "";
        var tips = new Dictionary<string, string>
        {
            ["Agent"] = "The agent's name, from the agent workbook where it lists the agent, else as the audit log names it.",
            ["Type"] = "SharePoint and Copilot Studio Lite (made in Microsoft 365 Copilot) agents by their id, then Microsoft's own and Copilot Studio's by the audit log's source.",
            ["Creator"] = "Who created the agent, as the agent workbook names them. Blank where the workbook does not say or does not list the agent." + outsideTip,
            ["Owner"] = "Who owns the agent, as the agent workbook names them." + outsideTip,
            ["Environment"] = "The Power Platform environment the agent is in, from the agent workbook.",
            ["Created"] = "The day the agent was created, from the agent workbook.",
            [$"Created or owned in {Who}"] = $"Yes: someone in {Who} created or owns the agent. No: they only used it.",
            [$"Users in {Who}"] = $"People in {Who} who used the agent between the dates, whatever their account today.",
            ["Interactions"] = $"Interactions with the agent by the people in {Who} between the dates.",
            ["First use"] = $"The first day between the dates someone in {Who} used the agent.",
            ["Last use"] = $"The last day between the dates someone in {Who} used the agent.",
        };
        var terms = new Dictionary<string, string> { ["Creator"] = "maker", ["Owner"] = "agent-owner", ["Interactions"] = "agent-interaction", [$"Users in {Who}"] = "active-user" };
        /* Created or owned in the scope: left out where every row is. */
        var t = OwnedOnly
            ? new Table
            {
                Headers = ["Agent", "Type", "Creator", "Owner", "Environment", "Created", $"Users in {Who}", "Interactions", "First use", "Last use"],
                Numeric = new HashSet<int> { 6, 7 },
                EmptyText = "No agent here matches.",
                Tips = tips,
                Terms = terms,
                Server = new(pg, Request, ["name", "type", null, "owner", "env", "created", "users", "n", "first", "last"], new HashSet<int> { 5, 6, 7, 9 }),
            }
            : new Table
            {
                Headers = ["Agent", "Type", "Creator", "Owner", "Environment", "Created", $"Created or owned in {Who}", $"Users in {Who}", "Interactions", "First use", "Last use"],
                Numeric = new HashSet<int> { 7, 8 },
                EmptyText = "No agent here matches.",
                Tips = tips,
                Terms = terms,
                Server = new(pg, Request, ["name", "type", null, "owner", "env", "created", null, "users", "n", "first", "last"], new HashSet<int> { 5, 7, 8, 10 }),
            };
        /* An agent's own page is in the Agents section: linked for those who have it. */
        var detail = !OwnOrganization || Viewer.Sees(Sections.Agents);
        foreach (var r in rows)
        {
            List<object?> cells = [detail ? AgentCell(r.AgentName, r.AgentKey, r.InventoryAgentId) : r.AgentName, r.AgentType,
                        r.CreatorOutside ? Outside : r.Creator is null ? null : PersonCell(owners(r.Creator), r.Creator),
                        r.OwnerOutside ? Outside : r.Owner is null ? null : PrivacyMode ? owners(r.Owner) : OwnerCell(owners(r.Owner), r.Owner), r.Environment, r.CreatedAt?.Date,
                        r.Owned ? "Yes" : "No", r.Users, r.N, Day(r.FirstKey), Day(r.LastKey)];
            if (OwnedOnly) cells.RemoveAt(6);
            t.Rows.Add([.. cells]);
        }
        CsvTable = t;
        Panels.Add(new($"Each agent: {scope.Label}", new HtmlString(pg.Controls(Request, new Dictionary<string, string> { ["n"] = "Most interactions", ["name"] = "Name", ["last"] = "Last used" }).Value + t.Render().Value),
            (OwnedOnly ? $"The agents someone in {Who} created or owns, as the agent workbook names them, with {Whose} use of each {Scope.Dates}. " : "") +
            $"Use {Scope.Dates}, from the audit log's interactions of the people in {Who}. Creator, owner, environment and created date come from the agent workbook" +
            (creatorCol is null ? " (its sheet names no creator, so the creator is left blank)" : "") + (OwnedOnly ? ". " : "; an agent the workbook does not list shows only its use. ") +
            (OwnedOnly ? "" : $"Used: someone in {Who} used the agent between the dates, wherever it was built and whoever owns it; created or owned: someone in {Who} created or owns it. ") +
            "Type: SharePoint agents and Copilot Studio Lite agents (made in Microsoft 365 Copilot) by their id, then Microsoft's own and Copilot Studio's by the audit log's source. " +
            $"Users counts everyone in {Who} who used the agent, whatever their account today.", "full", CsvUrl()));
    }
}
