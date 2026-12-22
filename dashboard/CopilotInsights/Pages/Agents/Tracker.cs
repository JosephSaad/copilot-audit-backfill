using System.Globalization;
using CopilotInsights.Data;
using CopilotInsights.Infrastructure;
using Microsoft.AspNetCore.Html;

namespace CopilotInsights.Pages.Agents;

/// <summary>
/// The agent onboarding tracker's reads: one batch for a page, the tracker, its links to the inventory, its review
/// answers, its column map, the reuse catalog's statuses and the inventory's agents, kept by the query cache like any
/// report's reads. A load of the tracker adds a row to dash.AgentTrackerLoad, whose version the batch is kept under.
/// </summary>
public static class TrackerSql
{
    /// <summary>1 when the tracker's tables and the inventory are in the database.</summary>
    public const string HasSql = @"SELECT CASE WHEN OBJECT_ID(N'dash.AgentTracker', N'U') IS NULL OR OBJECT_ID(N'dash.AgentTrackerLoad', N'U') IS NULL
    OR OBJECT_ID(N'dash.AgentTrackerAgent', N'U') IS NULL OR OBJECT_ID(N'dash.AgentTrackerControl', N'U') IS NULL
    OR OBJECT_ID(N'dash.AgentTrackerControlColumn', N'U') IS NULL OR OBJECT_ID(N'dash.AgentTrackerColumn', N'U') IS NULL
    OR OBJECT_ID(N'dash.AgentReuseAsset', N'U') IS NULL OR OBJECT_ID(N'dash.AgentInventory', N'U') IS NULL THEN 0 ELSE 1 END;";

    public const string DirectorySql = "SELECT CASE WHEN OBJECT_ID(N'audit.UserDirectory', N'U') IS NULL THEN 0 ELSE 1 END;";

    /// <summary>SQL: whether a sign-in is in the viewer's part of the organization (always, for the whole organization).</summary>
    static string Under(string upnExpr) =>
        $"EXISTS (SELECT 1 FROM dash.OrgClosure AS osc WHERE osc.AncestorUpn = @root AND osc.DescendantUpn = {upnExpr})";

    /// <summary>SQL: an owner in the directory with an enabled account (1), not (0), or no owner (null).</summary>
    static string Active(string ownerExpr, string alias) =>
        $"CAST(CASE WHEN NULLIF(LTRIM(RTRIM({ownerExpr})), N'') IS NULL THEN NULL WHEN {alias}.UserPrincipalName IS NULL OR {alias}.AccountEnabled = 0 THEN 0 ELSE 1 END AS BIT)";

    static string Lookup(string ownerExpr, string alias) =>
        $"OUTER APPLY (SELECT TOP (1) ud.UserPrincipalName, ud.AccountEnabled FROM audit.UserDirectory AS ud WHERE ud.UserPrincipalName = NULLIF(LTRIM(RTRIM({ownerExpr})), N'')) AS {alias}";

    /// <summary>
    /// The batch. A viewer without organization-level access (@root set) has the rows of their part of the organization:
    /// a tracker row whose technical or business owner is in it, or whose agent's owner is; an agent whose owner is.
    /// <paramref name="use"/> adds each agent's people and interactions in the period (Agent inventory's use).
    /// </summary>
    public static string Batch(ReportContext ctx, bool directory, bool use) => $@"{(use ? Workbook.AgentUseSql(ctx) : "")}
SELECT i.InventoryAgentId, i.AgentKey, COALESCE(NULLIF(i.AgentName, N''), al.FriendlyName, d.AgentName, i.InventoryAgentId) AS AgentName,
       o.Owner, {(directory ? "ud.FullName" : "CAST(NULL AS NVARCHAR(256))")} AS OwnerName,
       {(directory ? "CASE WHEN o.Owner IS NULL THEN N'None' WHEN ud.UserPrincipalName IS NULL THEN N'Left' WHEN ud.AccountEnabled = 0 THEN N'Disabled' ELSE N'Active' END"
                   : "CASE WHEN o.Owner IS NULL THEN N'None' ELSE N'Unknown' END")} AS OwnerState,
       i.Environment, ISNULL(i.ViewerUsers, 0) AS ViewerUsers, ISNULL(i.ViewerGroups, 0) AS ViewerGroups, ISNULL(i.IsShared, 0) AS IsShared, ISNULL(i.InProduction, 0) AS InProduction,
       ISNULL(i.IsQuarantined, 0) AS IsQuarantined, {(use ? "ISNULL(u.People, 0)" : "0")} AS People,
       {(use ? "ISNULL(u.N, 0)" : "CAST(0 AS BIGINT)")} AS Interactions, i.EditorUsers, i.EditorGroups,
       CAST({Workbook.SharedSql} AS BIT) AS Shared,
       CAST(CASE WHEN @root IS NULL OR {Under("o.Owner")} THEN 1 ELSE 0 END AS BIT) AS InScope
INTO #inv
FROM dash.AgentInventory AS i
LEFT JOIN bi.DimAgent AS d ON d.AgentKey = i.AgentKey
LEFT JOIN dash.AgentAlias AS al ON al.AgentKey = i.AgentKey
CROSS APPLY (SELECT NULLIF(LTRIM(RTRIM(COALESCE(i.OwnerUpn, al.Owner))), N'') AS Owner) AS o
{(directory ? "OUTER APPLY (SELECT TOP (1) x.UserPrincipalName, x.FullName, x.AccountEnabled FROM audit.UserDirectory AS x WHERE x.UserPrincipalName = o.Owner) AS ud" : "")}
{(use ? "LEFT JOIN #u AS u ON u.AgentKey = i.AgentKey" : "")};
SELECT TOP (1) LoadId, LoadedUtc, Source, LoadedBy, FileName, RowsRead, RowsSkipped, MatchedById, MatchedByName, Ambiguous, Unmatched, Copies, Assets, ColumnsMissing
FROM dash.AgentTrackerLoad ORDER BY LoadId DESC;
SELECT t.ItemId, t.AgentName, t.TrackerAgentId, t.Environment, t.TechnicalOwner, t.BusinessOwner, t.BusinessArea, t.UseCase, t.Category, t.LifecycleStage,
       t.Wave, t.AssignedTo, t.SharedUsers, t.QualifiedIntakeDate, t.ProductionDate, t.ExpectedHours, t.ValueMeasure, t.ValidatedHours, t.ValidatedAmount,
       t.BenefitType, t.ValidatedBy, t.ValidatedDate, t.ReusedAsset, t.EstimatedBuildHours, t.ActualBuildHours, t.LastReviewDate, t.NextReviewDate,
       t.NextAction, t.ActionOwner, t.DueDate, t.GovernanceStatus, t.ExceptionApproved, t.ExceptionApprover, t.ExceptionReason, t.ExceptionExpires,
       t.InventoryAgentId, t.MatchKind,
       {(directory ? Active("t.BusinessOwner", "bo") : "CAST(NULL AS BIT)")} AS BusinessOwnerActive,
       {(directory ? Active("t.TechnicalOwner", "tco") : "CAST(NULL AS BIT)")} AS TechnicalOwnerActive,
       CAST(CASE WHEN @root IS NULL THEN 1
                 WHEN {Under("NULLIF(LTRIM(RTRIM(t.TechnicalOwner)), N'')")} OR {Under("NULLIF(LTRIM(RTRIM(t.BusinessOwner)), N'')")} THEN 1
                 WHEN EXISTS (SELECT 1 FROM #inv AS si WHERE si.InScope = 1 AND (si.InventoryAgentId = t.InventoryAgentId
                              OR si.InventoryAgentId IN (SELECT sl.InventoryAgentId FROM dash.AgentTrackerAgent AS sl WHERE sl.ItemId = t.ItemId))) THEN 1
                 ELSE 0 END AS BIT) AS InScope
FROM dash.AgentTracker AS t
{(directory ? Lookup("t.BusinessOwner", "bo") + "\n" + Lookup("t.TechnicalOwner", "tco") : "")};
SELECT ItemId, InventoryAgentId, Environment, IsProduction, MatchKind FROM dash.AgentTrackerAgent;
SELECT ItemId, ControlName, Value FROM dash.AgentTrackerControl;
SELECT ColumnName, Required FROM dash.AgentTrackerControlColumn;
SELECT Field, SortOrder, ColumnName, UpdatedBy, UpdatedUtc FROM dash.AgentTrackerColumn ORDER BY SortOrder, Field;
SELECT Status FROM dash.AgentReuseAsset;
SELECT * FROM #inv;";
}

/// <summary>What the tracker's pages say about the tracker itself.</summary>
public static class TrackerText
{
    public const string AdminPath = "/admin/agent-tracker";

    public const string NotInstalled = "The agent onboarding tracker's tables are not in this database yet. An administrator adds them by running Install-CopilotAudit.ps1 -Dashboard; " +
        "then the nightly read loads the tracker once the settings file names its list, and Admin › Agent tracker sets which list column each field is read from.";

    public const string NeverLoaded = "The agent onboarding tracker has not been loaded yet. The nightly read loads it once the settings file names the tracker's list " +
        "(AgentTrackerSiteUrl and AgentTrackerList); Admin › Agent tracker sets which list column each field is read from, the review columns and the rules.";

    /// <summary>The last load in a sentence: when, how, what it read and matched, and the columns the list does not have.</summary>
    public static string LoadSentence(TrackerLoad l, string when, bool privacy)
    {
        var how = l.Source == "File" ? $"from the list's file{(string.IsNullOrWhiteSpace(l.FileName) ? "" : " " + l.FileName.Trim())}" : "read from SharePoint";
        var by = privacy || string.IsNullOrWhiteSpace(l.LoadedBy) ? "" : " by " + l.LoadedBy.Trim();
        var missing = l.MissingColumns();
        return $"Last load of the tracker: {when}, {how}{by}. {l.RowsRead:#,0} rows read" + (l.RowsSkipped > 0 ? $" ({l.RowsSkipped:#,0} skipped)" : "") +
               $": {l.MatchedById:#,0} matched by agent ID, {l.MatchedByName:#,0} by name, {l.Ambiguous:#,0} with a name several agents share, {l.Unmatched:#,0} with no agent found; " +
               $"{l.Copies:#,0} {(l.Copies == 1 ? "copy" : "copies")} of agents linked." +
               (l.Assets is { } a ? $" Reuse catalog: {a:#,0} {(a == 1 ? "asset" : "assets")}." : " The reuse catalog was not read.") +
               (missing.Count == 0 ? " The list has every column mapped." : $" Columns the list does not have: {string.Join(", ", missing)}.");
    }
}

/// <summary>
/// A page of the agent onboarding tracker: in the Agent onboarding section, open to those granted it (which brings Agents),
/// owners hidden in privacy mode. It reads the tracker and the inventory once and works everything out in memory
/// (<see cref="TrackerBook"/>).
/// </summary>
public abstract class TrackerPage(PageServices s) : InsightsPage(s)
{
    public override string Persona => "Agent onboarding";

    /// <summary>Whether the page shows each agent's people in the period.</summary>
    protected virtual bool ReadsUse => false;

    protected TrackerBook Book { get; private set; } = null!;

    /// <summary>A measure's figure as its card shows it.</summary>
    protected static string Shown(TrackerMeasure m) => m.Value is not { } v ? "—" : m.Kind switch
    {
        MeasureKind.Percent => Pct(v),
        MeasureKind.Days => v.ToString("#,0.#", CultureInfo.InvariantCulture) + (v == 1 ? " day" : " days"),
        MeasureKind.Hours or MeasureKind.Amount => Num(Math.Round(v)),
        _ => Num(v),
    };

    /// <summary>How a measure's figure is worked out, with its counts: what the card's "how it is worked out" and the registry's line say.</summary>
    protected static string Working(TrackerMeasure m) => m.Kind == MeasureKind.Percent
        ? $"{m.Numerator:#,0} {m.NumeratorText} / {m.Denominator:#,0} {m.DenominatorText}{(m.Value is { } p ? " = " + Pct(p) : "")}"
        : m.Kind == MeasureKind.Days ? $"The median of {m.Numerator:#,0} {m.NumeratorText}: {Shown(m)}"
        : $"{Shown(m)} {m.NumeratorText}{(m.Linked ? $", from {m.Rows:#,0} {(m.Rows == 1 ? "row" : "rows")}" : "")}";

    /// <summary>The tracker joined to the inventory; false, with the page's notice, when the tracker is not there or never loaded.</summary>
    protected async Task<bool> LoadBookAsync()
    {
        if (await Db.ScalarAsync<int>(TrackerSql.HasSql) != 1) { Notice = TrackerText.NotInstalled; return false; }
        var dir = await Db.ScalarAsync<int>(TrackerSql.DirectorySql) == 1;
        var data = await Db.ReadAsync(TrackerSql.Batch(Ctx, dir, ReadsUse), Ctx.Args(), async r => new TrackerData
        {
            Load = (await r.ReadAsync<TrackerLoad>()).FirstOrDefault(),
            Items = [.. await r.ReadAsync<TrackerItem>()],
            Links = [.. await r.ReadAsync<TrackerLink>()],
            Answers = [.. await r.ReadAsync<TrackerAnswer>()],
            ControlColumns = [.. await r.ReadAsync<TrackerControlColumn>()],
            Columns = [.. await r.ReadAsync<TrackerColumn>()],
            AssetStatuses = [.. await r.ReadAsync<string?>()],
            Inventory = [.. await r.ReadAsync<TrackerAgent>()],
            Directory = dir,
        });
        if (data.Load is null) { Notice = TrackerText.NeverLoaded; return false; }
        Book = new TrackerBook(data, TrackerRules.From(await S.Settings.AllAsync()), DateTime.Today);
        return true;
    }

    /// <summary>The names to show for sign-ins: the directory's, or none in privacy mode.</summary>
    protected async Task<Func<string?, string?>> PeopleAsync(IEnumerable<string?> signIns) =>
        PrivacyMode ? _ => null : await NamesAsync(signIns);

    /// <summary>An agent's name, opening Agent detail for the inventory's agent where there is one and the viewer may open it.</summary>
    protected object? AgentCell(string name, TrackerAgent? agent) =>
        agent is null ? name : AgentCell(name.Length > 0 ? name : agent.AgentName, agent.AgentKey, agent.InventoryAgentId);

    /// <summary>
    /// A person the tracker names, by the name the directory gives: opening their Person record where the list holds a
    /// sign-in (the list also takes a name typed by hand, which opens nothing). Nothing in privacy mode.
    /// </summary>
    protected object? TrackerPerson(Func<string?, string?> names, string? value) =>
        PrivacyMode ? null : value is not null && value.Contains('@') ? PersonCell(names(value), value.Trim()) : names(value);

    /// <summary>The address of this page's CSV of another list than its main one (?list=).</summary>
    protected string CsvOf(string list)
    {
        var q = Request.Query.Where(kv => kv.Key is not ("p" or "handler" or "list")).Select(kv => $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value.ToString())}");
        return Request.Path + "?" + string.Join("&", q.Append("list=" + Uri.EscapeDataString(list)).Append("handler=csv"));
    }

    protected static string Environments(TrackerLine l) =>
        l.Copies.Count > 0 ? string.Join(", ", l.Copies.Select(c => c.Link.Environment ?? c.Agent?.Environment ?? "no environment").Distinct(StringComparer.OrdinalIgnoreCase))
        : l.Agent?.Environment ?? l.Item?.Environment ?? "";
}

/// <summary>
/// Agent registry: one line per onboarded agent and per agent of the tenant that matters, the tracker joined to the
/// inventory through the copy that counts. A tracker row with no agent found still shows; an agent no row links to shows
/// when it is a production copy or shared with enough people (<see cref="TrackerRules.Matters"/>).
/// </summary>
public sealed class RegistryModel(PageServices s) : TrackerPage(s)
{
    public override string Title => "Agent registry";
    public override string Intro => "The center of excellence's agent onboarding tracker joined to the agents in the tenant: each onboarded agent with its owners, stage, value and reviews beside the copy that counts " +
        "(the production copy where there is one), and the agents in production or shared with enough people that the tracker does not list. Filter by stage, category, business area, status or how the row was matched; COE Measures opens it filtered to the rows behind a measure. Onboarded agents, most used first, ranks the tracker's agents by their interactions in the period.";
    protected override bool ReadsUse => true;

    static readonly string[] Keys = ["name", "id", "env", "area", "stage", "status", "qualified", "production", "expected", "validated", "amount", "last", "next", "due", "copies", "viewers", "people", "most", "mostall", "match"];
    static readonly Dictionary<string, string> Sorts = Keys.ToDictionary(k => k, k => k);
    static readonly Dictionary<string, string> SortLabels = new()
    {
        ["name"] = "Name", ["status"] = "Status", ["stage"] = "Lifecycle stage", ["next"] = "Next review due", ["most"] = "Most interactions", ["mostall"] = "Most interactions, all copies", ["people"] = "Most people", ["viewers"] = "Shared with most", ["expected"] = "Most expected value",
    };
    /* The columns whose own order descends: most first. */
    static readonly HashSet<string> Descends = ["expected", "validated", "amount", "copies", "viewers", "people", "most", "mostall"];

    static IComparable? SortValue(TrackerLine l, string key) => key switch
    {
        "id" => l.Agent?.InventoryAgentId,
        "env" => Environments(l),
        "area" => l.Item?.BusinessArea,
        "stage" => l.Item?.LifecycleStage,
        "status" => TrackerBook.Statuses.ToList().IndexOf(l.Status),
        "qualified" => l.Item?.QualifiedIntakeDate,
        "production" => l.Item?.ProductionDate,
        "expected" => l.Item?.ExpectedHours,
        "validated" => l.Item?.ValidatedHours,
        "amount" => l.Item?.ValidatedAmount,
        "last" => l.Item?.LastReviewDate,
        "next" => l.ReviewDue,
        "due" => l.Item?.DueDate,
        "copies" => l.Copies.Count,
        "viewers" => l.Agent?.Shared is null ? null : l.Agent.ViewerUsers + l.Agent.ViewerGroups,
        "people" => l.Agent?.People,
        "most" => l.Agent?.Interactions,
        "mostall" => l.InteractionsAllCopies,
        "match" => TrackerBook.MatchLabel(l.MatchKind),
        _ => l.Name,
    };

    /// <summary>The lines in the order asked: empty values last whichever way, then by name.</summary>
    static List<TrackerLine> Sort(IEnumerable<TrackerLine> lines, string key, bool reversed)
    {
        var desc = Descends.Contains(key) ^ reversed;
        int Compare(TrackerLine a, TrackerLine b)
        {
            var (x, y) = (SortValue(a, key), SortValue(b, key));
            if (x is string xs && string.IsNullOrWhiteSpace(xs)) x = null;
            if (y is string ys && string.IsNullOrWhiteSpace(ys)) y = null;
            var c = x is null ? (y is null ? 0 : 1) : y is null ? -1
                : (x is string sx && y is string sy ? string.Compare(sx, sy, StringComparison.OrdinalIgnoreCase) : x.CompareTo(y)) * (desc ? -1 : 1);
            return c != 0 ? c : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase) is var n && n != 0 ? n
                : string.Compare(a.Agent?.InventoryAgentId ?? a.Item?.ItemId.ToString(CultureInfo.InvariantCulture), b.Agent?.InventoryAgentId ?? b.Item?.ItemId.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
        }
        var list = lines.ToList();
        list.Sort(Compare);
        return list;
    }

    static bool Holds(string? text, string q) => text is not null && text.Contains(q, StringComparison.OrdinalIgnoreCase);

    /// <summary>Which agents no tracker row links to the registry lists, in words, by the rules. Pure, for the tests.</summary>
    public static string ListedWhen(TrackerRules r) =>
        $"in a production environment or shared with at least {r.MinShared:#,0} {(r.MinShared == 1 ? "person" : "people")}{(r.GroupShares ? " or a group" : "")}";

    /// <summary>
    /// What the page says of the production environments: with none named, that the agent workbook's flag decides; with names
    /// no agent is in, which, so a misspelled name is found. Null when every name is an agent's environment. Pure, for the tests.
    /// </summary>
    public static string? RulesNote(TrackerRules r, IReadOnlyList<string> notFound) =>
        r.ProductionEnvironments.Count == 0
            ? "Production environments is not set on Admin › Agent tracker, so an agent counts as in production where the agent workbook lists it as in production. " +
              "Name the environments onboarded agents end in, so only those count."
        : notFound.Count > 0
            ? $"No agent in the tenant is in {string.Join(", ", notFound)}, {(notFound.Count == 1 ? "a production environment" : "production environments")} the rules name on Admin › Agent tracker. " +
              "Check the name against the environments the agents are in: it must match the whole name, whatever the case."
        : null;

    protected override async Task BuildAsync()
    {
        if (!await LoadBookAsync()) return;
        var all = Book.Lines;
        string Self(string? extra = null) => Ctx.Url(Request.Path, extra: extra);
        var onTracker = all.Count(l => l.OnTracker);
        var listedWhen = ListedWhen(Book.Rules);
        Notice = RulesNote(Book.Rules, Book.Rules.EnvironmentsNotFound(Book.Data.Inventory));
        Kpis.Add(new(Ctx.Root is null ? "Agents in the registry" : "Your organization's agents in the registry", Num(all.Count), "on the tracker, or " + listedWhen, Href: Self(), Metric: "registry-agents"));
        Kpis.Add(new("On the tracker", Num(onTracker), "rows of the center of excellence's onboarding tracker", Href: Self("on=tracker"), Metric: "on-the-tracker"));
        Kpis.Add(new("Not on the tracker", Num(all.Count - onTracker), "agents " + listedWhen + " that no tracker row links to", all.Count - onTracker > 0 ? "warn" : null, Self("on=not"), Metric: "not-on-the-tracker"));
        foreach (var st in new[] { "In production", "In build", "Not found" })
        {
            var n = all.Count(l => l.Status == st);
            Kpis.Add(new(st, Num(n), st switch
            {
                "In production" => "a copy of the agent is in a production environment",
                "In build" => "found in the tenant, no copy in production yet",
                _ => "tracker rows with no agent found in the tenant",
            }, st == "Not found" && n > 0 ? "warn" : null, Self("status=" + Uri.EscapeDataString(st)), Metric: "registry-status"));
        }

        /* The filters: each value one of the choices the lines hold, or a fixed list; anything else is dropped, so the page
           shows every line rather than none. */
        string? Asked(string key) => Request.Query[key].FirstOrDefault()?.Trim();
        static List<string> Choices(IEnumerable<string?> values) =>
            [.. values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)];
        var filters = new List<(string Key, string Label, IReadOnlyList<(string Value, string Label)> Options, string? Value)>();
        void Filter(string key, string label, IReadOnlyList<(string Value, string Label)> options) =>
            filters.Add((key, label, options, options.Select(o => o.Value).FirstOrDefault(v => string.Equals(v, Asked(key), StringComparison.OrdinalIgnoreCase))));
        Filter("on", "On the tracker", [("tracker", "On the tracker"), ("not", "Not on the tracker")]);
        Filter("stage", "Lifecycle stage", [.. Choices(all.Select(l => l.Item?.LifecycleStage)).Select(c => (c, c))]);
        Filter("category", "Category", [.. Choices(all.Select(l => l.Item?.Category)).Select(c => (c, c))]);
        Filter("area", "Business area", [.. Choices(all.Select(l => l.Item?.BusinessArea)).Select(c => (c, c))]);
        Filter("status", "Status", [.. TrackerBook.Statuses.Select(x => (x, x))]);
        Filter("match", "How it was matched", [.. TrackerBook.MatchKinds]);
        var measure = TrackerBook.MeasureFilters.FirstOrDefault(m => string.Equals(m.Key, Asked("measure"), StringComparison.OrdinalIgnoreCase));
        string? V(string key) => filters.First(f => f.Key == key).Value;

        IEnumerable<TrackerLine> shown = all;
        if (V("on") is { } on) shown = shown.Where(l => l.OnTracker == (on == "tracker"));
        if (V("stage") is { } stage) shown = shown.Where(l => string.Equals(l.Item?.LifecycleStage?.Trim(), stage, StringComparison.OrdinalIgnoreCase));
        if (V("category") is { } cat) shown = shown.Where(l => string.Equals(l.Item?.Category?.Trim(), cat, StringComparison.OrdinalIgnoreCase));
        if (V("area") is { } area) shown = shown.Where(l => string.Equals(l.Item?.BusinessArea?.Trim(), area, StringComparison.OrdinalIgnoreCase));
        if (V("status") is { } status) shown = shown.Where(l => l.Status == status);
        if (V("match") is { } match) shown = shown.Where(l => l.MatchKind == match);
        if (measure.Key is not null) shown = shown.Where(l => l.Measures.Contains(measure.Key));
        var pg = new Paging(Request, Sorts, "name");
        if (pg.Search is { } q)
            shown = shown.Where(l => Holds(l.Name, q) || Holds(l.Agent?.InventoryAgentId, q) || Holds(Environments(l), q) || Holds(l.Item?.BusinessArea, q)
                                  || Holds(l.Item?.UseCase, q) || Holds(l.Item?.Category, q) || Holds(l.Item?.LifecycleStage, q) || Holds(l.Status, q)
                                  || !PrivacyMode && (Holds(l.Item?.BusinessOwner, q) || Holds(l.Item?.TechnicalOwner, q) || Holds(l.Agent?.Owner, q)));
        var rows = Sort(shown, pg.SortKey, pg.Reversed);
        pg.Total = rows.Count;
        var page = pg.ForExport ? rows : rows.Skip((pg.Page - 1) * Paging.PageSize).Take(Paging.PageSize).ToList();

        var names = await PeopleAsync(page.SelectMany(l => new[] { l.Item?.BusinessOwner, l.Item?.TechnicalOwner, l.Item?.ActionOwner, l.Agent?.Owner }));
        string inPeriod = "in the period";
        var headers = new List<string>
        {
            "Agent", "Agent ID (the copy that counts)", "Platform or environment", "Business area", "Business owner", "Technical owner", "Use case", "Category",
            "Lifecycle stage", "Status", "Qualified intake date", "Production date", "Governance status", "Expected value (hours a year)", "Validated value (hours a year)",
            "Validated financial value", "Asset reused", "Last review", "Next review due", "Next action", "Action owner", "Due date", "Copies linked", "Shared", "Viewer users", "Viewer groups", "Editor users", "Editor groups",
            "People using it " + inPeriod, "Interactions " + inPeriod, "Interactions, all copies " + inPeriod, "How it was matched",
        };
        var keys = new List<string?> { "name", "id", "env", "area", null, null, null, null, "stage", "status", "qualified", "production", null, "expected", "validated", "amount", null, "last", "next", null, null, "due", "copies", null, "viewers", null, null, null, "people", "most", "mostall", "match" };
        var t = new Table
        {
            Headers = headers, Numeric = new HashSet<int> { 13, 14, 15, 24, 25, 26, 27, 28, 29, 30 },
            EmptyText = measure.Key is not null ? "No row is behind this measure." : "No agent matches these filters.",
            Server = new(pg, Request, keys, new HashSet<int>(keys.Select((k, i) => (k, i)).Where(x => x.k is not null && Descends.Contains(x.k)).Select(x => x.i))),
        };
        foreach (var l in page)
        {
            var i = l.Item;
            var a = l.Agent;
            object? tech = null;
            if (!PrivacyMode)
            {
                var listed = string.IsNullOrWhiteSpace(i?.TechnicalOwner) ? null : names(i!.TechnicalOwner);
                var owner = string.IsNullOrWhiteSpace(a?.Owner) ? null : names(a!.Owner);
                /* One name alone opens its detail: the agent's owner their agents, the list's technical owner their record. */
                tech = i is null ? (owner is null ? null : OwnerCell(owner, a!.Owner))
                    : listed is null ? (owner is null ? null : $"The list names none; the agent's owner: {owner}")
                    : owner is not null && !TrackerBook.SameOwner(i.TechnicalOwner, a!) ? $"{listed} (the agent's owner: {owner})" : TrackerPerson(names, i.TechnicalOwner);
            }
            var copies = l.OnTracker
                ? l.Copies.Count == 0 ? "None" : $"{l.Copies.Count:#,0}: " + string.Join(", ", l.Copies.Select(c => (c.Link.Environment ?? c.Agent?.Environment ?? "no environment") + (c.Production ? " (production)" : "")))
                : null;
            t.Rows.Add([AgentCell(l.Name, a), a?.InventoryAgentId, Environments(l), i?.BusinessArea, PrivacyMode ? null : TrackerPerson(names, i?.BusinessOwner), tech, i?.UseCase, i?.Category,
                        i?.LifecycleStage, l.Status, i?.QualifiedIntakeDate?.Date, i?.ProductionDate?.Date, i?.GovernanceStatus, i?.ExpectedHours, i?.ValidatedHours,
                        i?.ValidatedAmount, i?.ReusedAsset, i?.LastReviewDate?.Date, l.ReviewDue, i?.NextAction, PrivacyMode ? null : TrackerPerson(names, i?.ActionOwner), i?.DueDate?.Date,
                        copies, a is null ? null : Workbook.SharedText(a.Shared), a?.Shared is null ? null : a.ViewerUsers, a?.Shared is null ? null : a.ViewerGroups,
                        a?.EditorUsers, a?.EditorGroups,
                        a is null ? null : a.People == 0 ? 0 : AtLeastMin(a.People), a?.Interactions, l.InteractionsAllCopies, TrackerBook.MatchLabel(l.MatchKind)]);
        }
        CsvTable = t;

        /* The boxes: choosing one reloads the page, keeping the search, the sort, the period and the measure. */
        var filterKeys = filters.Select(f => f.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var hidden = string.Concat(Request.Query.Where(kv => kv.Key is not ("p" or "handler") && !filterKeys.Contains(kv.Key))
            .Select(kv => $"<input type=\"hidden\" name=\"{E(kv.Key)}\" value=\"{E(kv.Value.ToString())}\"/>"));
        var boxes = string.Concat(filters.Where(f => f.Options.Count > 0).Select(f =>
            $"<label>{E(f.Label)} <select name=\"{E(f.Key)}\" data-autosubmit><option value=\"\"{(f.Value is null ? " selected" : "")}>All</option>" +
            string.Concat(f.Options.Select(o => $"<option value=\"{E(o.Value)}\"{(o.Value == f.Value ? " selected" : "")}>{E(o.Label)}</option>")) +
            $"</select>{FieldTip(f.Key, f.Label)}</label>"));
        var form = $"<form class=\"pager\" method=\"get\">{hidden}{boxes}<button class=\"btn quiet\" type=\"submit\">Show</button></form>";
        /* Opened from a measure, the list repeats the measure's own figure: a share, a sum or a median is not the count of its rows. */
        var behind = measure.Key is null ? null : Book.Measures.FirstOrDefault(m => m.Linked && m.NotRecorded is null && m.Key == measure.Key);
        var chip = measure.Key is null ? ""
            : $"<p class=\"sub\">The rows behind a measure on COE Measures: <b>{E(measure.Label)}</b>, {pg.Total:#,0} {(pg.Total == 1 ? "row" : "rows")}. " +
              (behind is null ? "" : $"{E(behind.Label)}: <b>{E(Shown(behind))}</b> ({E(Working(behind))}). ") +
              $"<a href=\"{E(Self())}\">Show every agent</a></p>";
        var filterNote = string.Concat(filters.Where(f => f.Value is not null).Select(f => $" Filtered to {f.Label}: {f.Options.First(o => o.Value == f.Value).Label}."));
        var ranked = V("on") == "tracker" && pg.SortKey == "most" && !pg.Reversed;
        var views = $"<p class=\"sub\">Show: <a href=\"{E(Self())}\"{(ranked || filters.Any(f => f.Value is not null) || measure.Key is not null ? "" : " class=\"on\"")}>Every agent</a> · " +
                    $"<a href=\"{E(Self("on=tracker&s=most"))}\"{(ranked ? " class=\"on\"" : "")}>Onboarded agents, most used first</a></p>";
        Panels.Add(new("The registry", new HtmlString(chip + views + form + pg.Controls(Request, SortLabels).Value + t.Render().Value),
            $"One line for each row of the onboarding tracker, and for each agent {listedWhen} that no row links to (Admin › Agent tracker sets how many people). Onboarding copies an agent from one environment to the next, each copy with its own ID: " +
            "a row's agent ID is the copy that counts (the production copy where there is one), its environment the copies' environments, and its people, interactions and sharing those of the copy that counts; Interactions, all copies, adds the other copies'. " +
            "Shared: the agent workbook counts at least one person or group who can view or edit it. " +
            "Status: Not found (no agent matched), Quarantined (the agent workbook says so), No owner (the workbook names none, or the one it names is not in the directory or is disabled), In production (a copy is in a production environment), else In build. " +
            "The technical owner is the list's; where the agent's owner differs, both are shown. Next review due: the list's next review date, else the review interval after the last review, else after the production date. " +
            $"People are left out where fewer than {Ctx.MinGroupSize} used an agent." +
            (Ctx.Root is null ? "" : " For your part of the organization: the rows whose technical or business owner is in it, or whose agent's owner is.") +
            (PrivacyMode ? " Privacy mode is on, so owners are not shown." : "") + filterNote, "full", CsvUrl()));

        /* The choices made stay on the page's own links (the period, the part of the organization). */
        var kept = filters.Where(f => f.Value is not null).Select(f => $"{f.Key}={Uri.EscapeDataString(f.Value!)}").ToList();
        if (measure.Key is not null) kept.Add("measure=" + measure.Key);
        if (kept.Count > 0) Ctx.Kept = (Request.Path, string.Join("&", kept));
    }
}

/// <summary>
/// Onboarding tracker check: the tracker against the inventory, each disagreement a headline figure that opens its list
/// on the page, and the agent IDs the list should hold, for the center of excellence to paste into it.
/// </summary>
public sealed class TrackerCheckModel(PageServices s) : TrackerPage(s)
{
    public override string Title => "Onboarding tracker check";
    public override string Intro => "The center of excellence's agent onboarding tracker checked against the agents in the tenant: rows with no agent found, names several agents share, rows linked by name only, " +
        "agents in production the tracker does not list, stages that disagree with where the agent is, owners who differ or left, sharing wider than the list says, and agents on several rows. Below, every agent ID to put on the list.";
    public override bool UsesPeriod => false;

    protected override async Task BuildAsync()
    {
        if (!await LoadBookAsync()) return;
        Notice = TrackerText.LoadSentence(Book.Data.Load!, When(Book.Data.Load!.LoadedUtc), PrivacyMode);
        var chosen = TrackerBook.Checks.FirstOrDefault(c => c.Key == Request.Query["check"].FirstOrDefault()).Key;
        const string Findings = "Findings";
        var at = "#" + PanelLinks.Slug(Findings);
        foreach (var c in TrackerBook.Checks)
        {
            var n = Book.Findings.Count(f => f.Check == c.Key);
            Kpis.Add(new(c.Label, Num(n), c.Help, n > 0 ? "warn" : null, Ctx.Url(Request.Path, extra: "check=" + c.Key) + at, Metric: "tracker-check-findings"));
        }

        var shown = Book.Findings.Where(f => chosen is null || f.Check == chosen).ToList();
        var names = await PeopleAsync(shown.SelectMany(f => new[] { f.Line?.Item?.TechnicalOwner, f.Agent?.Owner }));
        var t = new Table
        {
            Headers = ["Check", "Agent", "Tracker item", "Lifecycle stage", "Environment", "Technical owner on the tracker", "The agent's owner", "What disagrees"],
            EmptyText = chosen is null ? "Nothing to act on: the tracker and the tenant agree." : "Nothing here: the tracker and the tenant agree on this.",
        };
        foreach (var f in shown)
        {
            var label = TrackerBook.Checks.First(c => c.Key == f.Check).Label;
            var l = f.Line;
            t.Rows.Add([label, AgentCell(l?.Name ?? f.Agent?.AgentName ?? f.AgentId, f.Agent ?? l?.Agent), l?.Item?.ItemId, l?.Item?.LifecycleStage,
                        l is null ? f.Agent?.Environment : Environments(l), PrivacyMode ? null : TrackerPerson(names, l?.Item?.TechnicalOwner), PrivacyMode ? null : OwnerCell(names(f.Agent?.Owner), f.Agent?.Owner), f.Detail]);
        }
        var tabs = $"<p class=\"sub\"><a href=\"{E(Ctx.Url(Request.Path) + at)}\"{(chosen is null ? " class=\"on\"" : "")}>Every check</a>" +
                   string.Concat(TrackerBook.Checks.Select(c => $" · <a href=\"{E(Ctx.Url(Request.Path, extra: "check=" + c.Key) + at)}\"{(c.Key == chosen ? " class=\"on\"" : "")}>{E(c.Label)}</a>")) + "</p>";
        Panels.Add(new(Findings, new HtmlString(tabs + t.Render().Value),
            "Each figure above opens its list here. The tracker is the list the center of excellence keeps; the tenant is the agent workbook's inventory, matched to the list by the nightly read. " +
            "Closed rows (the stages Admin › Agent tracker names as closing a row) are left out, but for a production copy whose stage is not a production one. " +
            (Book.Data.Directory ? "" : "The directory is not loaded, so owners who left are not checked. ") +
            (Ctx.Root is null ? "" : "For your part of the organization: the rows whose technical or business owner is in it, or whose agent's owner is. ") +
            (PrivacyMode ? "Privacy mode is on, so owners are not shown." : ""), "full", CsvUrl()) { Id = PanelLinks.Slug(Findings) });

        /* Every ID the list should hold: one line for each copy of each row's agent, for the agent ID column. */
        var ids = new Table
        {
            Headers = ["Tracker item", "Agent name on the tracker", "Lifecycle stage", "Agent ID on the list now", "Agent ID of the copy", "Environment of the copy",
                       "How it was matched", "Production copy", "The copy that counts", "Every ID to put on the list"],
            EmptyText = "No rows on the tracker.",
        };
        foreach (var l in Book.Lines.Where(l => l.OnTracker))
        {
            var i = l.Item!;
            var every = string.Join("; ", l.Copies.Select(c => c.Link.InventoryAgentId));
            if (l.Copies.Count == 0)
                ids.Rows.Add([i.ItemId, i.AgentName, i.LifecycleStage, i.TrackerAgentId, null, null, TrackerBook.MatchLabel(i.MatchKind), null, null, null]);
            foreach (var c in l.Copies)
                ids.Rows.Add([i.ItemId, i.AgentName, i.LifecycleStage, i.TrackerAgentId, c.Link.InventoryAgentId, c.Link.Environment ?? c.Agent?.Environment,
                              TrackerBook.MatchLabel(c.Link.MatchKind), c.Production ? "Yes" : "No",
                              string.Equals(c.Link.InventoryAgentId, i.InventoryAgentId, StringComparison.OrdinalIgnoreCase) ? "Yes" : "No", every]);
        }
        Panels.Add(new("Agent IDs to put on the tracker", ids.Render(),
            "Every row of the tracker with every copy of its agent the nightly read linked: the ID, its environment, how it was matched and whether it is a production copy. " +
            "Download the CSV and paste the last column into the list's agent ID column (IDs separated by semicolons), so the next read links each row by ID rather than by name. " +
            "A row with no copy found has a line with its own ID, if the list gives one.", "full", CsvOf("ids")));
        CsvTable = Request.Query["list"] == "ids" ? ids : t;
    }
}

/// <summary>
/// COE Measures: the center of excellence's thirteen measures from the onboarding tracker, each with its definition, its
/// numerator and denominator, and the registry's rows behind it; "Not recorded yet" where the list has no such column.
/// </summary>
public sealed class CoeModel(PageServices s) : TrackerPage(s)
{
    public override string Title => "COE Measures";
    public override string Intro => "The center of excellence's (COE) measures of its agent program, from its onboarding tracker: demand, production, time to production, value, reuse, governance, reviews and ownership. " +
        "Each figure opens the Agent registry filtered to the rows behind it. A measure the list cannot answer yet says Not recorded yet, and which field is missing.";
    public override bool UsesPeriod => false;

    /// <summary>The rules each measure rests on, by its number.</summary>
    static readonly Dictionary<int, string[]> RestsOn = new()
    {
        [1] = [TrackerRules.QualifiedControlSetting, TrackerRules.ClosedStagesSetting],
        [2] = [TrackerRules.ProductionStagesSetting, TrackerRules.ClosedStagesSetting, TrackerRules.ProductionEnvironmentsSetting],
        [3] = [TrackerRules.ClosedStagesSetting],
        [4] = [TrackerRules.QualifiedControlSetting, TrackerRules.ClosedStagesSetting, TrackerRules.ExemptCategoriesSetting],
        [5] = [TrackerRules.ClosedStagesSetting], [6] = [TrackerRules.ClosedStagesSetting],
        [7] = [TrackerRules.QualifiedControlSetting, TrackerRules.ClosedStagesSetting, TrackerRules.ExemptCategoriesSetting],
        [8] = [TrackerRules.ReuseApprovedSetting],
        [9] = [TrackerRules.ClosedStagesSetting],
        [10] = [TrackerRules.ProductionStagesSetting, TrackerRules.PassValuesSetting, TrackerRules.ReviewMonthsSetting],
        [11] = [TrackerRules.ClosedStagesSetting],
        [12] = [TrackerRules.ProductionStagesSetting, TrackerRules.ReviewMonthsSetting],
        [13] = [TrackerRules.QualifiedControlSetting, TrackerRules.ClosedStagesSetting, TrackerRules.ExemptCategoriesSetting],
    };

    protected override async Task BuildAsync()
    {
        if (!await LoadBookAsync()) return;
        var settings = await S.Settings.AllAsync();
        var change = !Warming && !ForEmail && Viewer.CanAdmin(TrackerText.AdminPath) ? TrackerText.AdminPath : null;
        string? Rows(string? key) => string.IsNullOrEmpty(key) ? null : Open("/agents/registry", "measure=" + key);
        var t = new Table
        {
            Headers = ["Measure", "Result", "Counted", "Out of", "Rows behind it", "Beside it", "What it is"],
            Sortable = false,
        };
        foreach (var m in Book.Measures)
        {
            var recorded = m.NotRecorded is null;
            var value = recorded ? Shown(m) : "Not recorded yet";
            var note = recorded ? m.Note ?? (m.Beside is null ? null : m.Beside) : "Missing: " + m.NotRecorded;
            if (recorded && m.Note is not null && m.Beside is not null && m.Kind != MeasureKind.Percent) note += "; " + m.Beside;
            var inputs = (RestsOn.GetValueOrDefault(m.Number) ?? []).Select(n => new WhyInput(TrackerSettings.Label(n),
                string.IsNullOrWhiteSpace(settings.GetValueOrDefault(n)) ? "(none)" : settings[n]!, change is null ? null : change + "?focus=" + n)).ToList();
            var formula = Working(m);
            Kpis.Add(new(m.Label, value, note, null, recorded && m.Linked ? Rows(m.Key) : null,
                         new KpiWhy(recorded ? formula : $"Not recorded yet: {m.NotRecorded}.", inputs), m.Definition, Metric: "tracker-measure"));
            var rows = recorded && m.Linked && Rows(m.Key) is { } href ? (object)new Link($"{m.Rows:#,0} {(m.Rows == 1 ? "row" : "rows")}", href) : m.Linked ? null : $"{m.Rows:#,0} catalog {(m.Rows == 1 ? "asset" : "assets")}";
            var beside = recorded && m.BesideKey is { } bk && m.Beside is { } bt && Rows(bk) is { } bh ? (object)new Link(bt, bh) : recorded ? m.Beside : null;
            t.Rows.Add([m.Label, value, recorded ? m.Numerator : null, recorded ? m.Denominator : null, rows, beside, m.Definition]);
        }
        CsvTable = t;
        var qualified = Book.QualifiedBy == "every row"
            ? " The list has no qualified intake date and no qualifying review column is set (Admin › Agent tracker), so every row not closed counts as qualified."
            : "";
        Panels.Add(new("Each measure", t.Render(),
            "Closed rows (the lifecycle stages Admin › Agent tracker names as closing a row) are out of every measure. Applicable rows: qualified, not closed, and not in a category the value and reuse measures leave out. " +
            "A review column is met when its answer is one of the answers set as passing; governance compliance needs every review column set as required. " +
            "A measure the list cannot answer says Not recorded yet, and why: no column is set for the field, the list has no such column, or every row's value is empty. It is never shown as zero." + qualified +
            (Ctx.Root is null ? "" : " For your part of the organization: the rows whose technical or business owner is in it, or whose agent's owner is."), "full", CsvUrl()));
    }
}
