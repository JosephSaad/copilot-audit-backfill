using CopilotInsights.Infrastructure;
using Microsoft.AspNetCore.Html;

namespace CopilotInsights.Pages.Agents;

/// <summary>
/// The agent inventory workbook: tools\Import-AgentWorkbook.ps1 loads it each night into dash.AgentInventory
/// (the current agents, matched to the audit log's), dash.AgentChildLink and, as they come, the dbo tables of its sheets.
/// </summary>
static class Workbook
{
    /// <summary>1 when the inventory holds agents. A database without the table (before 2.5.6) answers 0.</summary>
    public const string HasSql = "IF OBJECT_ID(N'dash.AgentInventory', N'U') IS NULL SELECT 0 ELSE EXEC (N'SELECT CASE WHEN EXISTS (SELECT 1 FROM dash.AgentInventory) THEN 1 ELSE 0 END');";

    public const string Missing = "No agent workbook is loaded. tools\\Import-AgentWorkbook.ps1 loads it each night once the settings name it (AgentWorkbookSiteUrl or AgentWorkbookUrl).";

    public static async Task<bool> HasAsync(Db db) => await db.ScalarAsync<int>(HasSql) == 1;

    /// <summary>
    /// SQL over dash.AgentInventory AS i: whether the agent is shared with anyone, a person or a group, to view it or to
    /// edit it. 1 shared, 0 not shared, null where the workbook does not record its viewers: an agent whose sharing is
    /// unknown is never listed as not shared. (The table's own IsShared counts viewers alone.)
    /// </summary>
    public const string SharedSql = "CASE WHEN i.ViewerUsers > 0 OR i.ViewerGroups > 0 OR i.EditorUsers > 0 OR i.EditorGroups > 0 THEN 1 WHEN i.ViewerUsers IS NOT NULL AND i.ViewerGroups IS NOT NULL THEN 0 END";

    /// <summary>What a list says of <see cref="SharedSql"/>.</summary>
    public static string SharedText(bool? shared) => shared switch { true => "Yes", false => "No", _ => "Not recorded" };

    /// <summary>An agent's detail page: by its key where the audit log knows it, else by its workbook id.</summary>
    public static string DetailUrl(ReportContext ctx, int? agentKey, string inventoryAgentId) =>
        ctx.Url("/agents/detail", extra: agentKey is { } k ? $"agent={k}" : $"inv={Uri.EscapeDataString(inventoryAgentId)}");

    /// <summary>
    /// SQL: whether an agent belongs to the viewer's part of the organization, for a viewer without organization-level
    /// access (@root set): its owner is in it, a disabled owner included, or someone in it used the agent in the period
    /// (#u, from <see cref="AgentUseSql"/>). An owner who has left the directory leaves only the use. True for the whole
    /// organization.
    /// </summary>
    public static string InScope(ReportContext ctx, string ownerExpr, string agentKeyExpr) => ctx.Root is null ? "1 = 1" :
        $"(EXISTS (SELECT 1 FROM dash.OrgClosure AS osc WHERE osc.AncestorUpn = @root AND osc.DescendantUpn = {ownerExpr}) OR EXISTS (SELECT 1 FROM #u AS su WHERE su.AgentKey = {agentKeyExpr} AND su.N > 0))";

    /// <summary>
    /// SQL: each agent's use in the period into #u (AgentKey, N interactions, People, WebSearches), from each person's
    /// use of each agent the refresh keeps. People are accounts enabled today; interactions everyone's. The "(none)"
    /// agent has no row, which no list of agents shows. <paramref name="only"/>, when given, is a condition on the
    /// agent's key u.Item.
    /// </summary>
    public static string AgentUseSql(ReportContext ctx, string? only = null, bool month = false) => $@"
SELECT u.Item AS AgentKey, SUM(CAST(u.Interactions AS BIGINT)) AS N, COUNT(CASE WHEN {ReportContext.IsEnabled()} THEN 1 END) AS People,
       SUM(CAST(u.Web AS BIGINT)) AS WebSearches
INTO #u
FROM {(month ? ctx.PerItemRange('G', "@m0", "@m1") : ctx.PerItem('G'))} AS u {ctx.Scope("u.UserKey")} {ReportContext.EnabledJoin("u.UserKey", left: true)}
{(only is null ? "" : "WHERE " + only)}
GROUP BY u.Item;";
}

/// <summary>
/// A filter on a list of the workbook's agents: one column of the workbook's AgentInventory sheet, offered as a box of
/// the values the column holds. <paramref name="Key"/> is its name in the address (?createdin=...),
/// <paramref name="Label"/> what the box is called, <paramref name="Column"/> the sheet's column heading.
/// </summary>
public sealed record WorkbookFilter(string Key, string Label, string Column);

/// <summary>
/// A list of the workbook's agents with their use in the period from the audit log: the inventory, shared
/// agents and agents in production. The workbook is the list; an agent no one used in the period is flagged, unless it
/// runs on its own (triggers or flows: an autonomous agent, 2.5.8), which no interaction does not make unused.
/// </summary>
public abstract class AgentListPage(PageServices s) : InsightsPage(s)
{
    public override string Persona => "Agents";

    /// <summary>Which of the workbook's agents the page lists, over dash.AgentInventory AS i.</summary>
    protected abstract string Where { get; }
    protected virtual bool SharingColumns => false;
    protected virtual bool ChannelColumn => false;
    protected virtual string DefaultSort => "most";
    /// <summary>The view chosen (Agent inventory's shared, not shared or in-production view), kept on the page's own links.</summary>
    protected virtual string? ShowParam => null;
    /// <summary>The views to choose from, above the list.</summary>
    protected virtual string ShowTabs => "";

    /// <summary>
    /// The filters the page offers, none unless it says so. Each is a column of the sheet as the workbook load keeps it
    /// (dbo.AgentInventory, every column as text), so a new filter is one more line here and nothing else: no column to
    /// add to a table, no change to the load. A column the loaded workbook does not have is not offered.
    /// </summary>
    protected virtual IReadOnlyList<WorkbookFilter> Filters => [];

    /// <summary>Whether the page offers a calendar month beside the rolling period (Agent inventory).</summary>
    protected virtual bool OffersMonth => false;

    /// <summary>The calendar month chosen: its first day and its last day with data, capped at the latest complete day.</summary>
    public sealed record MonthChoice(string Value, DateTime First, DateTime Last, string Label);

    /// <summary>
    /// The month the address asks for (?month=2026-11), if it is one with data: from the first day with data to the
    /// latest complete day. A month outside them is dropped, so the page shows the rolling period rather than nothing.
    /// </summary>
    public static MonthChoice? ParseMonth(string? asked, DateTime firstData, DateTime lastComplete)
    {
        if (string.IsNullOrWhiteSpace(asked) || !DateTime.TryParseExact(asked.Trim(), "yyyy-MM", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var m)) return null;
        var first = new DateTime(m.Year, m.Month, 1);
        var last = first.AddMonths(1).AddDays(-1);
        if (first > lastComplete.Date || last < firstData.Date) return null;
        if (last > lastComplete.Date) last = lastComplete.Date;
        return new(first.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture), first, last,
                   first.ToString("MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>The months to choose from, newest first: every month with data, at most 36.</summary>
    public static IReadOnlyList<DateTime> MonthChoices(DateTime firstData, DateTime lastComplete)
    {
        var list = new List<DateTime>();
        for (var m = new DateTime(lastComplete.Year, lastComplete.Month, 1); m >= new DateTime(firstData.Year, firstData.Month, 1) && list.Count < 36; m = m.AddMonths(-1))
            list.Add(m);
        return list;
    }

    MonthChoice? _month;
    string _monthBox = "";
    public override HtmlString? BesidePeriod => OffersMonth && _monthBox.Length > 0 ? new(_monthBox) : null;
    public override string? BesidePeriodKey => OffersMonth ? "month" : null;

    /// <summary>A filter as this request has it: the values to choose from, and the one chosen (null: all).</summary>
    sealed record FilterState(WorkbookFilter Filter, IReadOnlyList<string> Choices, string? Value);

    /// <summary>
    /// Each filter's choices, read from the sheet, and what the address asks for. A value that is not one of the
    /// choices is dropped, so the page shows everything rather than nothing, and only a value the sheet holds reaches
    /// the query. The column names are the page's own, never input.
    /// </summary>
    async Task<List<FilterState>> LoadFiltersAsync()
    {
        var states = new List<FilterState>();
        foreach (var f in Filters)
        {
            if (!f.Column.All(ch => char.IsLetterOrDigit(ch) || ch is '_' or ' ')) continue;
            var choices = await Db.QueryAsync<string>($@"
IF COL_LENGTH(N'dbo.AgentInventory', N'{f.Column}') IS NULL SELECT CAST(NULL AS NVARCHAR(200)) WHERE 1 = 0;
ELSE EXEC (N'SELECT DISTINCT TOP (200) LTRIM(RTRIM(CAST([{f.Column}] AS NVARCHAR(200)))) AS V FROM dbo.AgentInventory
             WHERE NULLIF(LTRIM(RTRIM(CAST([{f.Column}] AS NVARCHAR(200)))), N'''') IS NOT NULL ORDER BY V;');");
            if (choices.Count == 0) continue;
            var asked = Request.Query[f.Key].FirstOrDefault()?.Trim();
            states.Add(new(f, choices, choices.FirstOrDefault(c => string.Equals(c, asked, StringComparison.OrdinalIgnoreCase))));
        }
        /* The choices made stay on the page's own links: the period, the way down the organization, All and Not used. */
        var kept = states.Where(x => x.Value is not null).Select(x => $"{Uri.EscapeDataString(x.Filter.Key)}={Uri.EscapeDataString(x.Value!)}").ToList();
        if (ShowParam is { } show) kept.Insert(0, show);
        if (_month is not null) kept.Add("month=" + _month.Value);
        if (kept.Count > 0) Ctx.Kept = (Request.Path, string.Join("&", kept));
        return states;
    }

    /// <summary>SQL that keeps dash.AgentInventory AS i to the agents whose sheet row has each value chosen; its parameters are @wf0, @wf1...</summary>
    static string FilterSql(List<FilterState> states) => string.Concat(states.Select((x, n) => x.Value is null ? "" : $@"
  AND EXISTS (SELECT 1 FROM dbo.AgentInventory AS w
              WHERE LEFT(LTRIM(RTRIM(CAST(w.AgentId AS NVARCHAR(4000)))), 100) = i.InventoryAgentId
                AND LTRIM(RTRIM(CAST(w.[{x.Filter.Column}] AS NVARCHAR(200)))) = @wf{n})"));

    /// <summary>The filters' boxes, All first; choosing one reloads the page, keeping the period, the organization, the search and the sort.</summary>
    string FilterBoxes(List<FilterState> states)
    {
        if (states.Count == 0) return "";
        var keys = states.Select(x => x.Filter.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var hidden = string.Concat(Request.Query.Where(kv => kv.Key is not ("p" or "handler") && !keys.Contains(kv.Key))
            .Select(kv => $"<input type=\"hidden\" name=\"{E(kv.Key)}\" value=\"{E(kv.Value.ToString())}\"/>"));
        var boxes = string.Concat(states.Select(x =>
            $"<label>{E(x.Filter.Label)} <select name=\"{E(x.Filter.Key)}\" data-autosubmit>" +
            $"<option value=\"\"{(x.Value is null ? " selected" : "")}>All</option>" +
            string.Concat(x.Choices.Select(c => $"<option value=\"{E(c)}\"{(c == x.Value ? " selected" : "")}>{E(c)}</option>")) + "</select></label>"));
        return $"<form class=\"pager\" method=\"get\">{hidden}{boxes}</form>";
    }

    static readonly Dictionary<string, string> Sorts = new()
    {
        ["name"] = "AgentName, InventoryAgentId", ["owner"] = "Owner, AgentName, InventoryAgentId", ["env"] = "Environment, AgentName, InventoryAgentId",
        ["created"] = "CreatedAt DESC, AgentName, InventoryAgentId", ["published"] = "LastPublishedAt DESC, AgentName, InventoryAgentId",
        ["last"] = "LastUsed DESC, AgentName, InventoryAgentId", ["people"] = "People DESC, AgentName, InventoryAgentId",
        ["most"] = "N DESC, People DESC, AgentName, InventoryAgentId", ["viewers"] = "Viewers DESC, AgentName, InventoryAgentId",
    };
    static readonly Dictionary<string, string> SortLabels = new()
    {
        ["most"] = "Most interactions", ["name"] = "Name", ["owner"] = "Owner", ["last"] = "Last used", ["published"] = "Last published",
    };

    sealed class Totals
    {
        public int Agents { get; set; }
        public int Used { get; set; }
        public int Autonomous { get; set; }
        public int Shared { get; set; }
        public int Unshared { get; set; }
        public int Production { get; set; }
        public int Matched { get; set; }
    }

    sealed class Row
    {
        public string InventoryAgentId { get; set; } = "";
        public int? AgentKey { get; set; }
        public string AgentName { get; set; } = "";
        public string? Owner { get; set; }
        public string? Environment { get; set; }
        public string? Channels { get; set; }
        public bool? Shared { get; set; }
        public bool InProduction { get; set; }
        public bool IsAutonomous { get; set; }
        public DateTime? CreatedAt { get; set; }
        public DateTime? LastPublishedAt { get; set; }
        public int? ViewerUsers { get; set; }
        public int? ViewerGroups { get; set; }
        public int? EditorUsers { get; set; }
        public int? EditorGroups { get; set; }
        public DateTime? LastUsed { get; set; }
        public long N { get; set; }
        public int People { get; set; }
        public int TotalRows { get; set; }
    }

    /// <summary>What the list says of an agent's use in the period (an autonomous agent with none is not "unused").</summary>
    public static string Use(long n, bool autonomous) => n > 0 ? "Used" : autonomous ? "Autonomous (no chat)" : "Not used";

    /// <summary>The page's KPIs, its "used or not" filter and its paged list. False when no workbook is loaded.</summary>
    protected async Task<bool> BuildListAsync(string listTitle, string listNote)
    {
        if (!await Workbook.HasAsync(Db)) return false;
        var pg = new Paging(Request, Sorts, DefaultSort);
        var unused = Request.Query["only"].FirstOrDefault() == "unused";
        if (OffersMonth)
        {
            /* The first day with data: one seek on the key's first row. */
            var firstKey = await Db.ScalarAsync<int?>("SELECT MIN(DateKey) FROM dash.UserDay;");
            var firstData = firstKey is int fk ? ReportContext.Day(fk) : Ctx.Start;
            _month = ParseMonth(Request.Query["month"].FirstOrDefault(), firstData, Ctx.End);
            var options = string.Concat(MonthChoices(firstData, Ctx.End).Select(m =>
            {
                var v = m.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture);
                return $"<option value=\"{v}\"{(v == _month?.Value ? " selected" : "")}>{m.ToString("MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture)}</option>";
            }));
            _monthBox = "<label>Month <help>A calendar month instead of the rolling period: the agents' use from its first day to its last, or to the latest complete day of data for the month under way. Rolling period goes back to the period box.</help> " +
                        $"<select name=\"month\" data-autosubmit><option value=\"\"{(_month is null ? " selected" : "")}>Rolling period</option>{options}</select></label>";
        }
        var inPeriod = _month is null ? "in the period" : "in " + _month.Label;
        var filters = await LoadFiltersAsync();
        var args = Ctx.Args(new { q = pg.Like, unused = unused ? 1 : 0 });
        if (_month is not null) { args.Add("m0", ReportContext.Key(_month.First)); args.Add("m1", ReportContext.Key(_month.Last)); }
        for (var n = 0; n < filters.Count; n++)
            if (filters[n].Value is { } chosen) args.Add($"wf{n}", chosen);
        var filterNote = string.Concat(filters.Where(x => x.Value is not null).Select(x => $" Filtered to {x.Filter.Label}: {x.Value}."));
        var (totals, rows) = await Db.QueryTwoAsync<Totals, Row>($@"{Workbook.AgentUseSql(Ctx, month: _month is not null)}
SELECT i.InventoryAgentId, i.AgentKey,
       COALESCE(NULLIF(i.AgentName, N''), al.FriendlyName, d.AgentName, d.AgentId, i.InventoryAgentId) AS AgentName,
       COALESCE(i.OwnerUpn, al.Owner) AS Owner, i.Environment, i.Channels, CAST({Workbook.SharedSql} AS BIT) AS Shared, i.InProduction, i.IsAutonomous, i.CreatedAt, i.LastPublishedAt,
       i.ViewerUsers, i.ViewerGroups, i.EditorUsers, i.EditorGroups,
       ISNULL(i.ViewerUsers, 0) + ISNULL(i.ViewerGroups, 0) AS Viewers,
       CAST(ld.[Date] AS DATETIME2(0)) AS LastUsed, ISNULL(u.N, 0) AS N, ISNULL(u.People, 0) AS People
INTO #x
FROM dash.AgentInventory AS i
LEFT JOIN bi.DimAgent AS d ON d.AgentKey = i.AgentKey
LEFT JOIN dash.AgentAlias AS al ON al.AgentKey = i.AgentKey
LEFT JOIN dash.AgentUse AS au ON au.AgentKey = i.AgentKey
LEFT JOIN bi.DimDate AS ld ON ld.DateKey = au.LastDateKey
LEFT JOIN #u AS u ON u.AgentKey = i.AgentKey
WHERE {Where}{FilterSql(filters)} AND {Workbook.InScope(Ctx, "COALESCE(i.OwnerUpn, al.Owner)", "i.AgentKey")};
SELECT COUNT(*) AS Agents, COUNT(CASE WHEN N > 0 THEN 1 END) AS Used, COUNT(CASE WHEN N = 0 AND IsAutonomous = 1 THEN 1 END) AS Autonomous,
       COUNT(CASE WHEN Shared = 1 THEN 1 END) AS Shared, COUNT(CASE WHEN Shared = 0 THEN 1 END) AS Unshared, ISNULL(SUM(CAST(InProduction AS INT)), 0) AS Production, COUNT(AgentKey) AS Matched
FROM #x;
SELECT *, COUNT(*) OVER () AS TotalRows
FROM #x
WHERE (@q IS NULL OR AgentName LIKE @q OR Owner LIKE @q OR Environment LIKE @q) AND (@unused = 0 OR (N = 0 AND IsAutonomous = 0))
{pg.OrderAndPage()};", args);
        var t0 = totals.Single();
        pg.Total = rows.FirstOrDefault()?.TotalRows ?? 0;
        var notUsed = t0.Agents - t0.Used - t0.Autonomous;

        Kpis.Add(new(Ctx.Root is null ? "Agents in the workbook" : "Your organization's agents", Num(t0.Agents),
            (Ctx.Root is null ? "" : "owned in it, or used by someone in it in the period; ") + $"{t0.Matched:#,0} of them seen in the audit log", Href: Open(Request.Path), Metric: "agents-in-inventory"));
        Kpis.Add(new("Used " + inPeriod, Num(t0.Used), Pct(Ratio(t0.Used, t0.Agents)) + " of them", Href: Open(Request.Path, extra: "s=n"), Metric: "agents-used"));
        Kpis.Add(new("Not used " + inPeriod, Num(notUsed), null, notUsed > 0 ? "warn" : null, Open(Request.Path, extra: "only=unused"), Term: "agent-not-used", Metric: "agents-not-used"));
        Kpis.Add(new("Autonomous", Num(t0.Autonomous), "with no interaction", Metric: "autonomous-agents"));
        /* Each opens its view from the full list alone: inside a view the figure counts that view's agents, which the other view does not. */
        string? ViewOf(string show) => ShowParam is null && ShowTabs.Contains("show=" + show, StringComparison.Ordinal) ? Ctx.Url(Request.Path, extra: "show=" + show) : null;
        var unknown = t0.Agents - t0.Shared - t0.Unshared;
        Kpis.Add(new("Shared with others", Num(t0.Shared), "who can view or edit", Href: ViewOf("shared"), Metric: "shared-agents"));
        Kpis.Add(new("Not shared", Num(t0.Unshared), unknown > 0 ? $"the workbook does not say for {unknown:#,0} more" : null, Href: ViewOf("unshared"), Metric: "agents-not-shared"));
        Kpis.Add(new("In production", Num(t0.Production), "its AgentsInProd sheet", Href: ViewOf("production"), Metric: "agents-in-production"));

        var headers = new List<string> { "Agent", "Owner", "Environment" };
        var keys = new List<string?> { "name", "owner", "env" };
        if (SharingColumns) { headers.AddRange(["Viewer users", "Viewer groups", "Editor users", "Editor groups"]); keys.AddRange(["viewers", null, null, null]); }
        headers.AddRange(["Shared", "In production"]); keys.AddRange([null, null]);
        if (ChannelColumn) { headers.Add("Channels"); keys.Add(null); }
        headers.AddRange(["Created", "Last published", "Last used", "People " + inPeriod, "Interactions " + inPeriod, "Use " + inPeriod]);
        keys.AddRange(["created", "published", "last", "people", "most", null]);
        var numeric = new HashSet<int>();
        for (var i = 0; i < headers.Count; i++)
            if (headers[i] is "Viewer users" or "Viewer groups" or "Editor users" or "Editor groups" || headers[i] == "People " + inPeriod || headers[i] == "Interactions " + inPeriod) numeric.Add(i);
        var t = new Table
        {
            Headers = headers, Numeric = numeric, EmptyText = unused ? $"Every agent here was used {inPeriod}, or runs on its own." : "No agents here.",
            Server = new(pg, Request, keys, new HashSet<int> { headers.IndexOf("Created"), headers.IndexOf("Last published"), headers.IndexOf("Last used"),
                                                             headers.IndexOf("People " + inPeriod), headers.IndexOf("Interactions " + inPeriod) }),
        };
        var ownerName = await NamesAsync(rows.Select(r => r.Owner));   // Owners by name
        foreach (var r in rows)
        {
            var cells = new List<object?> { AgentCell(r.AgentName, r.AgentKey, r.InventoryAgentId), PrivacyMode ? null : OwnerCell(ownerName(r.Owner), r.Owner), r.Environment };
            if (SharingColumns) cells.AddRange([r.ViewerUsers, r.ViewerGroups, r.EditorUsers, r.EditorGroups]);
            cells.AddRange([Workbook.SharedText(r.Shared), r.InProduction ? "Yes" : "No"]);
            if (ChannelColumn) cells.Add(r.Channels);
            cells.AddRange([r.CreatedAt?.Date, r.LastPublishedAt?.Date, r.LastUsed?.Date,
                            r.People == 0 ? 0 : AtLeastMin(r.People), r.N, Use(r.N, r.IsAutonomous)]);
            t.Rows.Add([.. cells]);
        }
        CsvTable = t;
        var tabs = ShowTabs + $"<p class=\"sub\"><a href=\"{E(Ctx.Url(Request.Path))}\"{(unused ? "" : " class=\"on\"")}>All</a> · " +
                   $"<a href=\"{E(Ctx.Url(Request.Path, extra: "only=unused"))}\"{(unused ? " class=\"on\"" : "")}>Not used {inPeriod}</a></p>";
        Panels.Add(new(listTitle, new HtmlString(tabs + FilterBoxes(filters) + pg.Controls(Request, SortLabels).Value + t.Render().Value),
            listNote + " Names and owners come from the agent workbook; where it leaves one out, from Admin › Reference data, then the audit log. Owners are shown by their name in the directory, or by sign-in where it does not have them. " +
            $"An autonomous agent (one with triggers or flows) can work with nobody chatting to it, so with no interaction it is \"Autonomous\", not \"Not used\". People are left out where fewer than {Ctx.MinGroupSize} used an agent." +
            (PrivacyMode ? " Privacy mode is on, so owners are not shown." : "") + filterNote +
            (_month is null ? "" : $" Use is for {_month.Label}, {_month.First:d MMM yyyy} to {_month.Last:d MMM yyyy}{(_month.Last < _month.First.AddMonths(1).AddDays(-1) ? " (the latest complete day of data)" : "")}; the period box does not apply while a month is chosen."), "full", CsvUrl()));
        return true;
    }
}

/// <summary>
/// Agents whose owner has gone: the workbook's owner looked up in the directory loaded from AD. An owner who
/// is not in it has most likely left; one whose account is disabled has, or is about to. Their agents still run, and
/// someone has to own them. Also each owner's department, for accountability by part of the business.
/// </summary>
public sealed class OwnersModel(PageServices s) : InsightsPage(s)
{
    public override string Title => "Agents without an owner";
    public override string Persona => "Agents";
    public override string Intro => "Agents from the agent workbook whose owner has left the directory, has a disabled account, or is not set, with their use in the period: the agents that need a new owner first. Below, every agent by its owner's department.";

    sealed class Row
    {
        public string InventoryAgentId { get; set; } = "";
        public int? AgentKey { get; set; }
        public string AgentName { get; set; } = "";
        public string? Owner { get; set; }
        public string OwnerState { get; set; } = "";
        public string? OwnerDepartment { get; set; }
        public string? OwnerManager { get; set; }
        /// <summary>The manager's sign-in, for the link to their record.</summary>
        public string? OwnerManagerUpn { get; set; }
        public string? Environment { get; set; }
        public bool IsAutonomous { get; set; }
        public DateTime? LastUsed { get; set; }
        public long N { get; set; }
        public int People { get; set; }
    }

    sealed class Dept
    {
        public string Department { get; set; } = "";
        public int Agents { get; set; }
        public int Used { get; set; }
        public long N { get; set; }
        public int Ownerless { get; set; }
    }

    protected override async Task BuildAsync()
    {
        if (!await Workbook.HasAsync(Db)) { Notice = Workbook.Missing; return; }
        if (await Db.ScalarAsync<int>("SELECT CASE WHEN OBJECT_ID(N'audit.UserDirectory', N'U') IS NULL THEN 0 ELSE 1 END;") != 1)
        {
            Notice = "The directory has not been loaded from Active Directory (tools\\Export-UsersWithHierarchy-ToSql.ps1), so owners cannot be checked.";
            return;
        }
        var (rows, depts) = await Db.QueryTwoAsync<Row, Dept>($@"{Workbook.AgentUseSql(Ctx)}
SELECT i.InventoryAgentId, i.AgentKey, COALESCE(NULLIF(i.AgentName, N''), al.FriendlyName, d.AgentName, i.InventoryAgentId) AS AgentName,
       o.Owner, CASE WHEN o.Owner IS NULL THEN N'No owner set' WHEN ud.UserPrincipalName IS NULL THEN N'Not in the directory (left?)'
                     WHEN ud.AccountEnabled = 0 THEN N'Account disabled' ELSE N'Active' END AS OwnerState,
       ud.Department AS OwnerDepartment, ud.ManagerName AS OwnerManager, NULLIF(ud.ManagerUPN, N'') AS OwnerManagerUpn, i.Environment, i.IsAutonomous,
       CAST(ld.[Date] AS DATETIME2(0)) AS LastUsed, ISNULL(u.N, 0) AS N, ISNULL(u.People, 0) AS People
INTO #x
FROM dash.AgentInventory AS i
LEFT JOIN bi.DimAgent AS d ON d.AgentKey = i.AgentKey
LEFT JOIN dash.AgentAlias AS al ON al.AgentKey = i.AgentKey
CROSS APPLY (SELECT NULLIF(LTRIM(RTRIM(COALESCE(i.OwnerUpn, al.Owner))), N'') AS Owner) AS o
LEFT JOIN audit.UserDirectory AS ud ON ud.UserPrincipalName = o.Owner
LEFT JOIN dash.AgentUse AS au ON au.AgentKey = i.AgentKey
LEFT JOIN bi.DimDate AS ld ON ld.DateKey = au.LastDateKey
LEFT JOIN #u AS u ON u.AgentKey = i.AgentKey
WHERE {Workbook.InScope(Ctx, "o.Owner", "i.AgentKey")};
SELECT * FROM #x WHERE OwnerState <> N'Active' ORDER BY N DESC, People DESC, AgentName;
SELECT ISNULL(NULLIF(OwnerDepartment, N''), N'(owner not in the directory)') AS Department, COUNT(*) AS Agents,
       COUNT(CASE WHEN N > 0 THEN 1 END) AS Used, SUM(N) AS N, COUNT(CASE WHEN OwnerState <> N'Active' THEN 1 END) AS Ownerless
FROM #x GROUP BY ISNULL(NULLIF(OwnerDepartment, N''), N'(owner not in the directory)') ORDER BY N DESC, Agents DESC;", Ctx.Args());

        var used = rows.Count(r => r.N > 0);
        Kpis.Add(new("Without an active owner", Num(rows.Count), "the owner left the directory, is disabled, or is not set", rows.Count > 0 ? "warn" : null, Metric: "agents-without-active-owner"));
        Kpis.Add(new("Of them used in the period", Num(used), "these need a new owner first", used > 0 ? "warn" : null, Metric: "ownerless-agents-used"));
        Kpis.Add(new("Left the directory", Num(rows.Count(r => r.OwnerState.StartsWith("Not in", StringComparison.Ordinal))), "the owner's account is no longer in the directory", Metric: "owner-left-directory"));
        Kpis.Add(new("Account disabled", Num(rows.Count(r => r.OwnerState == "Account disabled")), "the owner's account is disabled", Metric: "owner-account-disabled"));
        Kpis.Add(new("No owner set", Num(rows.Count(r => r.OwnerState == "No owner set")), "the workbook names no owner", Metric: "no-owner-set"));

        var ownerName = await NamesAsync(rows.Select(r => r.Owner));
        var t = new Table
        {
            Headers = ["Agent", "Owner", "Owner's status", "Owner's manager", "Owner's department", "Environment", "Last used", "People in the period", "Interactions in the period", "Use in the period"],
            Numeric = new HashSet<int> { 7, 8 }, EmptyText = "Every agent has an active owner.",
        };
        foreach (var r in rows)
            t.Rows.Add([AgentCell(r.AgentName, r.AgentKey, r.InventoryAgentId), PrivacyMode ? null : OwnerCell(ownerName(r.Owner), r.Owner), r.OwnerState,
                        PrivacyMode ? null : r.OwnerManager is null ? null : PersonCell(r.OwnerManager, r.OwnerManagerUpn), r.OwnerDepartment, r.Environment, r.LastUsed?.Date,
                        r.People == 0 ? 0 : AtLeastMin(r.People), r.N, AgentListPage.Use(r.N, r.IsAutonomous)]);
        CsvTable = t;
        Panels.Add(new("Agents that need a new owner", t.Render(),
            "Most used first. The owner is the one the agent workbook names (its OwnerIdUPN column), looked up in the directory loaded from Active Directory each night: not found most likely means they left. The owner's manager is who to ask for a new one." +
            (PrivacyMode ? " Privacy mode is on, so people are not named." : ""), "full", CsvUrl()));

        var dt = new Table { Headers = ["Owner's department", "Agents", "Used in the period", "Interactions in the period", "Without an active owner"], Numeric = new HashSet<int> { 1, 2, 3, 4 } };
        foreach (var d in depts) dt.Rows.Add([DepartmentCell(d.Department), d.Agents, d.Used, d.N, d.Ownerless]);
        Panels.Add(new("Agents by their owner's department", dt.Render(),
            "Every agent of the workbook, by the department of its owner in the directory: who is accountable for which agents, and their use."));
    }
}

/// <summary>
/// The agent workbook's settings against the agents' use: what the workbook says an agent is, set beside what the
/// audit log shows it doing. Each finding is a breach to act on or a matter to review.
/// </summary>
public sealed class ChecksModel(PageServices s) : InsightsPage(s)
{
    public override string Title => "Agent checks";
    public override string Persona => "Agents";
    public override string Intro => "Where an agent's settings in the agent workbook and its use in the audit log disagree: quarantined but used, web search off but searching the web, a developer environment with many users, production with none, no authentication, or an owner who has gone.";

    /// <summary>People in the period from which a developer-environment agent should move to production.</summary>
    const int DevPeople = 25;

    static readonly (string Key, string Label, string Kind, string Help)[] Checks =
    [
        ("quarantined", "Quarantined, but used", "Breach", "The workbook marks it quarantined, and people used it in the period."),
        ("websearch", "Web search off, but it searched the web", "Breach", "The workbook says web search is off; interactions in the period searched the web."),
        ("noauth", "No authentication, but used", "Review", "Anyone who can reach it can use it, and people did."),
        ("ownergone", "No active owner, still used", "Review", "No owner is set, or its owner is not in the directory or is disabled (the one rule Agents without an owner lists), and people used it in the period."),
        ("dev", $"Developer environment, {DevPeople} people or more", "Review", "Used like a production agent: move it to a production environment."),
        ("produnused", "In production, not used", "Review", "On the AgentsInProd sheet, with no interaction in the period (by the people you are showing), and not autonomous: the same rule as Agents not used."),
    ];

    sealed class Finding
    {
        public string Check { get; set; } = "";
        public string InventoryAgentId { get; set; } = "";
        public int? AgentKey { get; set; }
        public string AgentName { get; set; } = "";
        public string? Owner { get; set; }
        public string? Environment { get; set; }
        public long N { get; set; }
        public int People { get; set; }
        public long WebSearches { get; set; }
        public DateTime? LastUsed { get; set; }
    }

    protected override async Task BuildAsync()
    {
        if (!await Workbook.HasAsync(Db)) { Notice = Workbook.Missing; return; }
        if (await Db.ScalarAsync<int>("SELECT CASE WHEN COL_LENGTH(N'dash.AgentInventory', N'IsAutonomous') IS NULL THEN 0 ELSE 1 END;") != 1)
        {
            Notice = "The agent checks need the agent workbook's settings. An administrator sets this up by running Install-CopilotAudit.ps1 -Dashboard from 2.5.8 or later, then loading the workbook again.";
            return;
        }
        var dir = await Db.ScalarAsync<int>("SELECT CASE WHEN OBJECT_ID(N'audit.UserDirectory', N'U') IS NULL THEN 0 ELSE 1 END;") == 1;
        var rows = await Db.QueryAsync<Finding>($@"{Workbook.AgentUseSql(Ctx)}
SELECT i.*, COALESCE(NULLIF(i.AgentName, N''), al.FriendlyName, d.AgentName, i.InventoryAgentId) AS Name,
       NULLIF(LTRIM(RTRIM(COALESCE(i.OwnerUpn, al.Owner))), N'') AS Owner1,
       {(dir ? "CASE WHEN ud.UserPrincipalName IS NULL OR ud.AccountEnabled = 0 THEN 1 ELSE 0 END" : "0")} AS OwnerGone,
       ISNULL(u.N, 0) AS N, ISNULL(u.People, 0) AS People, ISNULL(u.WebSearches, 0) AS WebSearches, CAST(ld.[Date] AS DATETIME2(0)) AS LastUsed,
       au.LastDateKey AS LastKey
INTO #x
FROM dash.AgentInventory AS i
LEFT JOIN bi.DimAgent AS d ON d.AgentKey = i.AgentKey
LEFT JOIN dash.AgentAlias AS al ON al.AgentKey = i.AgentKey
{(dir ? "LEFT JOIN audit.UserDirectory AS ud ON ud.UserPrincipalName = NULLIF(LTRIM(RTRIM(COALESCE(i.OwnerUpn, al.Owner))), N'')" : "")}
LEFT JOIN dash.AgentUse AS au ON au.AgentKey = i.AgentKey
LEFT JOIN bi.DimDate AS ld ON ld.DateKey = au.LastDateKey
LEFT JOIN #u AS u ON u.AgentKey = i.AgentKey
WHERE {Workbook.InScope(Ctx, "NULLIF(LTRIM(RTRIM(COALESCE(i.OwnerUpn, al.Owner))), N'')", "i.AgentKey")};
SELECT c.[Check], x.InventoryAgentId, x.AgentKey, x.Name AS AgentName, x.Owner1 AS Owner, x.Environment, x.N, x.People, x.WebSearches, x.LastUsed
FROM #x AS x
CROSS APPLY (VALUES
    (CASE WHEN x.IsQuarantined = 1 AND x.N > 0 THEN N'quarantined' END),
    (CASE WHEN x.IsWebSearchEnabled = 0 AND x.WebSearches > 0 THEN N'websearch' END),
    (CASE WHEN x.N > 0 AND (x.Authentication LIKE N'%no auth%' OR x.Authentication IN (N'None', N'No authentication')) THEN N'noauth' END),
    (CASE WHEN (x.Owner1 IS NULL OR x.OwnerGone = 1) AND x.N > 0 THEN N'ownergone' END),
    (CASE WHEN x.EnvironmentSku IN (N'Developer', N'Trial', N'Sandbox') AND x.InProduction = 0 AND x.People >= @dev THEN N'dev' END),
    (CASE WHEN x.InProduction = 1 AND x.N = 0 AND x.IsAutonomous = 0 THEN N'produnused' END)) AS c([Check])
WHERE c.[Check] IS NOT NULL
ORDER BY x.N DESC, x.Name;", Ctx.Args(new { dev = DevPeople }));

        var chosen = Request.Query["check"].FirstOrDefault() is { } ck && Checks.Any(c => c.Key == ck) ? ck : null;
        foreach (var c in Checks)
        {
            var n = rows.Count(r => r.Check == c.Key);
            /* Each count opens the findings of its check: the list below, with as many rows. */
            Kpis.Add(new(c.Label, Num(n), c.Help, n > 0 ? "warn" : null, Open(Request.Path, "check=" + c.Key), Metric: "agent-check-findings"));
        }
        var tabs = $"<p class=\"sub\"><a href=\"{E(Ctx.Url(Request.Path))}\"{(chosen is null ? " class=\"on\"" : "")}>Every check</a>" +
                   string.Concat(Checks.Select(c => $" · <a href=\"{E(Ctx.Url(Request.Path, extra: "check=" + c.Key))}\"{(c.Key == chosen ? " class=\"on\"" : "")}>{E(c.Label)}</a>")) + "</p>";
        var shown = rows.Where(r => chosen is null || r.Check == chosen).ToList();
        var ownerName = await NamesAsync(shown.Select(r => r.Owner));
        var t = new Table
        {
            Headers = ["Check", "Kind", "Agent", "Owner", "Environment", "People in the period", "Interactions in the period", "Web searches", "Last used"],
            Numeric = new HashSet<int> { 5, 6, 7 }, EmptyText = "Nothing to act on: every agent's settings agree with its use.",
        };
        foreach (var r in shown)
        {
            var c = Checks.First(x => x.Key == r.Check);
            t.Rows.Add([c.Label, c.Kind, AgentCell(r.AgentName, r.AgentKey, r.InventoryAgentId), PrivacyMode ? null : OwnerCell(ownerName(r.Owner), r.Owner), r.Environment,
                        r.People == 0 ? 0 : AtLeastMin(r.People), r.N, r.WebSearches, r.LastUsed?.Date]);
        }
        CsvTable = t;
        Panels.Add(new("Findings", new HtmlString(tabs + t.Render().Value),
            "A breach is an agent doing what its settings say it should not; a review is one to look at. Settings come from the agent workbook, use from the audit log for the period chosen." +
            (dir ? "" : " The directory is not loaded, so owners are not checked."), "full", CsvUrl()));
    }
}
/// <summary>
/// Child and connected agents: each child, the parent agents that call it, and the parents' use. From 2.5.7 a
/// child is what it is, not its name: a child agent lives inside its one parent, a connected agent is an agent of its
/// own that several parents can call, and children that share a name are shown with their parent or environment.
/// </summary>
public sealed class ChildModel(PageServices s) : InsightsPage(s)
{
    public override string Title => "Child agent usage";
    public override string Persona => "Agents";
    public override string Intro => "Agents that other agents call, from the workbook's ParentChildAgent sheet: child agents, which live inside their one parent, and connected agents, agents of their own that several parents can call. How many parent agents call each and which, each parent's use in the period from the audit log, and each child's total across its parents.";

    sealed class Row
    {
        public string ChildKey { get; set; } = "";
        public string ChildAgentName { get; set; } = "";
        public string? ChildKind { get; set; }
        public string? ChildInventoryAgentId { get; set; }
        public string ParentName { get; set; } = "";
        public string? ParentEnvironment { get; set; }
        public string? ParentInventoryAgentId { get; set; }
        public int? ParentAgentKey { get; set; }
        public string? RelationshipType { get; set; }
        public bool? IsValid { get; set; }
        public long N { get; set; }
        public int People { get; set; }
    }

    static string Kind(string? k) => k == "Connected" ? "Connected agent" : "Child agent (inside its parent)";

    protected override async Task BuildAsync()
    {
        if (await Db.ScalarAsync<int>("IF COL_LENGTH(N'dash.AgentChildLink', N'ChildKey') IS NULL SELECT 0 ELSE EXEC (N'SELECT CASE WHEN EXISTS (SELECT 1 FROM dash.AgentChildLink) THEN 1 ELSE 0 END');") != 1)
        {
            Notice = "No parent and child agents are loaded. tools\\Import-AgentWorkbook.ps1 loads them each night from the agent workbook's ParentChildAgent sheet (after Install-CopilotAudit.ps1 -Dashboard from 2.5.7).";
            return;
        }
        var (rows, people) = await Db.QueryTwoAsync<Row, (string ChildKey, int People)>($@"{Workbook.AgentUseSql(Ctx, "u.Item IN (SELECT ParentAgentKey FROM dash.AgentChildLink WHERE ParentAgentKey IS NOT NULL)")}
/* One row for each child and parent: a parent can call its child from several topics. */
SELECT l.ChildKey, MAX(l.ChildAgentName) AS ChildAgentName, MAX(l.ChildKind) AS ChildKind, MAX(l.ChildInventoryAgentId) AS ChildInventoryAgentId,
       COALESCE(MAX(NULLIF(l.ParentAgentName, N'')), MAX(d.AgentName), l.ParentInventoryAgentId, N'(unknown parent)') AS ParentName,
       MAX(l.ParentEnvironment) AS ParentEnvironment, l.ParentInventoryAgentId, MAX(l.ParentAgentKey) AS ParentAgentKey,
       MAX(l.RelationshipType) AS RelationshipType, CAST(MAX(CAST(l.IsValid AS INT)) AS BIT) AS IsValid,
       ISNULL(MAX(u.N), 0) AS N, ISNULL(MAX(u.People), 0) AS People
FROM dash.AgentChildLink AS l
LEFT JOIN bi.DimAgent AS d ON d.AgentKey = l.ParentAgentKey
LEFT JOIN #u AS u ON u.AgentKey = l.ParentAgentKey
WHERE {Workbook.InScope(Ctx, "(SELECT TOP (1) pi.OwnerUpn FROM dash.AgentInventory AS pi WHERE pi.InventoryAgentId = l.ParentInventoryAgentId)", "l.ParentAgentKey")}
GROUP BY l.ChildKey, l.ParentInventoryAgentId;
/* The people behind each child, counted once though they used several of its parents. */
SELECT c.ChildKey, COUNT(DISTINCT u.UserKey) AS People
FROM {Ctx.PerItem('G')} AS u {Ctx.Scope("u.UserKey")} {ReportContext.EnabledJoin("u.UserKey")}
JOIN (SELECT DISTINCT ChildKey, ParentAgentKey FROM dash.AgentChildLink WHERE ParentAgentKey IS NOT NULL) AS c ON c.ParentAgentKey = u.Item
GROUP BY c.ChildKey;", Ctx.Args());

        var peopleOf = people.ToDictionary(p => p.ChildKey, p => p.People, StringComparer.OrdinalIgnoreCase);
        var children = rows.GroupBy(r => r.ChildKey, StringComparer.OrdinalIgnoreCase)
            .Select(g => (Key: g.Key, Name: g.First().ChildAgentName, Kind: g.First().ChildKind, Inv: g.First().ChildInventoryAgentId,
                          Parents: g.ToList(), N: g.Sum(r => r.N), People: peopleOf.GetValueOrDefault(g.Key)))
            .OrderByDescending(c => c.N).ThenBy(c => c.Name).ToList();
        var chosen = Request.Query["child"].FirstOrDefault() is { Length: > 0 } ch && children.Any(c => string.Equals(c.Key, ch, StringComparison.OrdinalIgnoreCase)) ? ch : null;
        string? chosenName = chosen is null ? null : children.First(c => string.Equals(c.Key, chosen, StringComparison.OrdinalIgnoreCase)).Name;
        string Pick(string key) => Ctx.Url(Request.Path, extra: $"child={Uri.EscapeDataString(key)}");

        Kpis.Add(new("Child and connected agents", Num(children.Count), $"{children.Count(c => c.Kind == "Connected"):#,0} connected, {children.Count(c => c.Kind != "Connected"):#,0} inside their parent", Metric: "child-agents"));
        Kpis.Add(new("Parent agents", Num(rows.Select(r => r.ParentInventoryAgentId ?? r.ParentName).Distinct(StringComparer.OrdinalIgnoreCase).Count()), "agents that call a child or connected agent", Metric: "parent-agents"));
        Kpis.Add(new("Parents used in the period", Num(rows.Where(r => r.N > 0).Select(r => r.ParentInventoryAgentId ?? r.ParentName).Distinct(StringComparer.OrdinalIgnoreCase).Count()), "with at least one interaction in the period", Metric: "parents-used"));
        Kpis.Add(new("Interactions through parents", Num(rows.Sum(r => r.N)), "each parent counted once for each child it calls", Metric: "interactions-through-parents"));

        var options = string.Concat(children.OrderBy(c => c.Name).Select(c =>
            $"<option value=\"{E(Pick(c.Key))}\"{(string.Equals(c.Key, chosen, StringComparison.OrdinalIgnoreCase) ? " selected" : "")}>{E(c.Name)} ({c.Parents.Count})</option>"));
        Panels.Add(new("Choose a child agent", new HtmlString(
            $"<select class=\"pick\" aria-label=\"Child agent\" data-navigate><option value=\"{E(Ctx.Url(Request.Path))}\">Every child agent</option>{options}</select>")));

        var ct = new Table { Headers = ["Child agent", "Kind", "Parent agents", "Called by", "People through its parents", "Interactions through its parents"], Numeric = new HashSet<int> { 2, 4, 5 } };
        /* Each parent's name opens its Agent detail, where the viewer may open it; else the name alone, as before. */
        string Parent(Row p) => AgentCell(p.ParentName, p.ParentAgentKey, p.ParentInventoryAgentId) is Link l ? $"<a href=\"{E(l.Href)}\">{E(l.Text)}</a>" : E(p.ParentName);
        foreach (var c in children.Where(c => chosen is null || string.Equals(c.Key, chosen, StringComparison.OrdinalIgnoreCase)))
            ct.Rows.Add([new Link(c.Name, Pick(c.Key)), Kind(c.Kind), c.Parents.Count,
                         new HtmlString(string.Join("; ", c.Parents.OrderBy(p => p.ParentName).Select(Parent))), c.People == 0 ? 0 : AtLeastMin(c.People), c.N]);
        Panels.Add(new("Each child agent", ct.Render(),
            "A child agent is counted once for its parent: Copilot Studio names every new one \"Agent\", so children of one name are told apart by their parent, and connected agents by their environment. " +
            $"The totals are the parent agents' use in the period, from the audit log: a child's interactions add up its parents', and its people count each person once. People are left out where fewer than {Ctx.MinGroupSize}."));

        var pt = new Table
        {
            Headers = ["Child agent", "Kind", "Parent agent", "Parent's environment", "Relationship", "Valid", "People", "Interactions", "Use in the period"],
            Numeric = new HashSet<int> { 6, 7 }, EmptyText = "No parent agents.",
        };
        foreach (var r in rows.Where(r => chosen is null || string.Equals(r.ChildKey, chosen, StringComparison.OrdinalIgnoreCase))
                              .OrderBy(r => r.ChildAgentName).ThenByDescending(r => r.N).ThenBy(r => r.ParentName))
            pt.Rows.Add([AgentCell(r.ChildAgentName, null, r.ChildInventoryAgentId),
                         Kind(r.ChildKind),
                         AgentCell(r.ParentName, r.ParentAgentKey, r.ParentInventoryAgentId),
                         r.ParentEnvironment, r.RelationshipType, r.IsValid switch { true => "Yes", false => "No", _ => null },
                         r.People == 0 ? 0 : AtLeastMin(r.People), r.N, r.N > 0 ? "Used" : "Not used"]);
        CsvTable = pt;
        Panels.Add(new(chosenName is null ? "Each parent agent" : $"Parent agents calling {chosenName}", pt.Render(),
            "A parent's use is its own, from the audit log: the audit log does not say which of its interactions reached the child.", "full", CsvUrl()));
    }
}
