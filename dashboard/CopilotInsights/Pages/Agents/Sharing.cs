using System.Globalization;
using CopilotInsights.Infrastructure;
using Microsoft.AspNetCore.Html;

namespace CopilotInsights.Pages.Agents;

/// <summary>How many people and groups an agent is shared with in one month (dash.AgentSharingMonth); a count the workbook leaves out is null.</summary>
public readonly record struct SharingCounts(int? ViewerUsers, int? ViewerGroups, int? EditorUsers, int? EditorGroups)
{
    /// <summary>Whether it is shared with anyone, as <see cref="Workbook.SharedSql"/> counts it; null where its viewers are not recorded.</summary>
    public bool? Shared => ViewerUsers > 0 || ViewerGroups > 0 || EditorUsers > 0 || EditorGroups > 0 ? true
        : ViewerUsers is not null && ViewerGroups is not null ? false : null;
}

/// <summary>
/// Each month's sharing of the workbook's agents beside another month's, with each agent's interactions in both: the
/// baseline to compare a change in sharing against. tools\Import-AgentWorkbook.ps1 keeps a month's sharing at each load,
/// so a month holds its last load; the interactions are counted from the audit log's totals when the page is opened.
/// </summary>
public sealed class SharingModel(PageServices s) : InsightsPage(s)
{
    public override string Title => "Agent sharing by month";
    public override string Persona => "Agents";
    public override bool UsesPeriod => false;
    public override string Intro => "Who each agent was shared with in one month against another, and how much it was used in each: choose the month to measure from and the month to compare. " +
        "The nightly load of the agent workbook keeps each month's sharing, so a baseline taken now can be compared later.";

    const string HasSql = "SELECT CASE WHEN OBJECT_ID(N'dash.AgentSharingMonth', N'U') IS NULL THEN 0 ELSE 1 END;";

    /* What changed between the two months, the words the list says and filters by. */
    public const string NowShared = "Now shared", NoLongerShared = "No longer shared", More = "Shared with more", Fewer = "Shared with fewer", Differently = "Shared differently",
                        Same = "No change", NewAgent = "New agent", Gone = "No longer listed", Unknown = "Not recorded";
    public static readonly IReadOnlyList<(string Key, string Label)> Changes =
    [
        ("now", NowShared), ("more", More), ("fewer", Fewer), ("differently", Differently), ("stopped", NoLongerShared), ("same", Same), ("new", NewAgent), ("gone", Gone), ("unknown", Unknown),
    ];

    /// <summary>
    /// What changed for an agent: null for a month that does not list it. Shared with more is a count that rose with none
    /// that fell, shared with fewer the other way; both at once is shared differently (people moved into a group, say),
    /// since a group's count does not say how many people it holds. Pure, for the tests.
    /// </summary>
    public static string Change(SharingCounts? from, SharingCounts? to)
    {
        if (to is not { } b) return Gone;
        if (from is not { } a) return NewAgent;
        if (a.Shared is null || b.Shared is null) return Unknown;
        /* A count one month records and the other leaves out is not a change. */
        if (a.ViewerUsers is null != b.ViewerUsers is null || a.ViewerGroups is null != b.ViewerGroups is null || a.EditorUsers is null != b.EditorUsers is null || a.EditorGroups is null != b.EditorGroups is null) return Unknown;
        if (a.Shared != b.Shared) return b.Shared == true ? NowShared : NoLongerShared;
        int[] by = [(b.ViewerUsers ?? 0) - (a.ViewerUsers ?? 0), (b.ViewerGroups ?? 0) - (a.ViewerGroups ?? 0), (b.EditorUsers ?? 0) - (a.EditorUsers ?? 0), (b.EditorGroups ?? 0) - (a.EditorGroups ?? 0)];
        var (up, down) = (by.Any(x => x > 0), by.Any(x => x < 0));
        return up && down ? Differently : up ? More : down ? Fewer : Same;
    }

    sealed class MonthRow
    {
        public DateTime MonthStart { get; set; }
        public DateTime TakenUtc { get; set; }
        public int Agents { get; set; }
        public int Shared { get; set; }
        public int Unshared { get; set; }
        public int Production { get; set; }
    }

    sealed class Row
    {
        public string InventoryAgentId { get; set; } = "";
        public int? AgentKey { get; set; }
        public string AgentName { get; set; } = "";
        public string? Owner { get; set; }
        public string? Environment { get; set; }
        public bool ListedFrom { get; set; }
        public bool ListedTo { get; set; }
        public int? Vu0 { get; set; }
        public int? Vg0 { get; set; }
        public int? Eu0 { get; set; }
        public int? Eg0 { get; set; }
        public int? Vu1 { get; set; }
        public int? Vg1 { get; set; }
        public int? Eu1 { get; set; }
        public int? Eg1 { get; set; }
        public long N0 { get; set; }
        public long N1 { get; set; }

        public SharingCounts? From => ListedFrom ? new(Vu0, Vg0, Eu0, Eg0) : null;
        public SharingCounts? To => ListedTo ? new(Vu1, Vg1, Eu1, Eg1) : null;
        public string Change => SharingModel.Change(From, To);
    }

    static readonly Dictionary<string, string> Sorts = new[] { "most", "from", "name", "owner", "env", "change" }.ToDictionary(k => k, k => k);

    static string Iso(DateTime m) => m.ToString("yyyy-MM", CultureInfo.InvariantCulture);
    static string Named(DateTime m) => m.ToString("MMMM yyyy", CultureInfo.InvariantCulture);

    /// <summary>SQL: each agent's interactions over the days given, into a table of its own.</summary>
    string UseSql(string into, string from, string to) => $@"
SELECT u.Item AS AgentKey, SUM(CAST(u.Interactions AS BIGINT)) AS N INTO {into}
FROM {Ctx.PerItemRange('G', from, to)} AS u {Ctx.Scope("u.UserKey")} GROUP BY u.Item;";

    protected override async Task BuildAsync()
    {
        var months = await Db.ScalarAsync<int>(HasSql) == 1
            ? await Db.QueryAsync<MonthRow>($@"
SELECT i.MonthStart, MAX(i.TakenUtc) AS TakenUtc, COUNT(s.Mine) AS Agents, COUNT(CASE WHEN s.Mine = 1 AND {Workbook.SharedSql} = 1 THEN 1 END) AS Shared,
       COUNT(CASE WHEN s.Mine = 1 AND {Workbook.SharedSql} = 0 THEN 1 END) AS Unshared, COUNT(CASE WHEN s.Mine = 1 AND i.InProduction = 1 THEN 1 END) AS Production
FROM dash.AgentSharingMonth AS i
/* Every month kept is offered; a team's counts are of the agents owned in it. */
OUTER APPLY (SELECT 1 AS Mine WHERE @root IS NULL OR EXISTS (SELECT 1 FROM dash.OrgClosure AS osc WHERE osc.AncestorUpn = @root AND osc.DescendantUpn = i.OwnerUpn)) AS s
GROUP BY i.MonthStart ORDER BY i.MonthStart;", Ctx.Args()) : [];
        if (months.Count == 0)
        {
            Notice = "No month's sharing is kept yet. " +
                     "The nightly load of the agent workbook (tools\\Import-AgentWorkbook.ps1) keeps it from its next load on, one set of counts a month for every agent.";
            return;
        }

        /* From the first month kept to the last, unless the address says otherwise; a month not kept is dropped. */
        MonthRow? Asked(string key) => months.FirstOrDefault(m => Iso(m.MonthStart) == Request.Query[key].FirstOrDefault()?.Trim());
        /* On the first of a month the load has kept its sharing and no day of its use is in: the last month with use is the one to open with. */
        var to = Asked("to") ?? months.LastOrDefault(m => Span(m).Days > 0) ?? months[^1];
        var from = Asked("from") ?? months[0];
        if (from.MonthStart > to.MonthStart) (from, to) = (to, from);
        var one = from.MonthStart == to.MonthStart;
        /* The days of a month that have data: the latest complete day ends the month under way. */
        (int K0, int K1, int Days) Span(MonthRow m)
        {
            var last = m.MonthStart.AddMonths(1).AddDays(-1);
            if (last > Ctx.End.Date) last = Ctx.End.Date;
            return last < m.MonthStart ? (0, 0, 0) : (ReportContext.Key(m.MonthStart), ReportContext.Key(last), (last - m.MonthStart).Days + 1);
        }
        var (a, b) = (Span(from), Span(to));

        var args = Ctx.Args(new { m0 = from.MonthStart, m1 = to.MonthStart, a0 = a.K0, a1 = a.K1, b0 = b.K0, b1 = b.K1 });
        var rows = await Db.QueryAsync<Row>($@"{UseSql("#ua", "@a0", "@a1")}{UseSql("#ub", "@b0", "@b1")}
SELECT COALESCE(t.InventoryAgentId, f.InventoryAgentId) AS InventoryAgentId, k.AgentKey,
       COALESCE(NULLIF(t.AgentName, N''), NULLIF(f.AgentName, N''), al.FriendlyName, d.AgentName, t.InventoryAgentId, f.InventoryAgentId) AS AgentName,
       o.Owner, COALESCE(t.Environment, f.Environment) AS Environment,
       CAST(CASE WHEN f.InventoryAgentId IS NULL THEN 0 ELSE 1 END AS BIT) AS ListedFrom, CAST(CASE WHEN t.InventoryAgentId IS NULL THEN 0 ELSE 1 END AS BIT) AS ListedTo,
       f.ViewerUsers AS Vu0, f.ViewerGroups AS Vg0, f.EditorUsers AS Eu0, f.EditorGroups AS Eg0,
       t.ViewerUsers AS Vu1, t.ViewerGroups AS Vg1, t.EditorUsers AS Eu1, t.EditorGroups AS Eg1,
       ISNULL(ua.N, 0) AS N0, ISNULL(ub.N, 0) AS N1
FROM (SELECT * FROM dash.AgentSharingMonth WHERE MonthStart = @m1) AS t
FULL JOIN (SELECT * FROM dash.AgentSharingMonth WHERE MonthStart = @m0) AS f ON f.InventoryAgentId = t.InventoryAgentId
/* An agent first used after its month's last load is matched to the audit log by a later one: today's match comes first. */
LEFT JOIN dash.AgentInventory AS cur ON cur.InventoryAgentId = COALESCE(t.InventoryAgentId, f.InventoryAgentId)
/* The agent the audit log knows it by now: an agent it named two ways is one, under the identity its use is kept with. */
OUTER APPLY (SELECT TOP (1) COALESCE(x.MergedIntoKey, x.AgentKey) AS AgentKey FROM bi.DimAgent AS x WHERE x.AgentKey = COALESCE(cur.AgentKey, t.AgentKey, f.AgentKey)) AS k
LEFT JOIN bi.DimAgent AS d ON d.AgentKey = k.AgentKey
LEFT JOIN dash.AgentAlias AS al ON al.AgentKey = k.AgentKey
CROSS APPLY (SELECT COALESCE(t.OwnerUpn, f.OwnerUpn, al.Owner) AS Owner) AS o
LEFT JOIN #ua AS ua ON ua.AgentKey = k.AgentKey
LEFT JOIN #ub AS ub ON ub.AgentKey = k.AgentKey
WHERE @root IS NULL OR EXISTS (SELECT 1 FROM dash.OrgClosure AS osc WHERE osc.AncestorUpn = @root AND osc.DescendantUpn = o.Owner) OR ua.N > 0 OR ub.N > 0;", args);

        var (fromName, toName) = (Named(from.MonthStart), Named(to.MonthStart));
        int Count(string change) => rows.Count(r => r.Change == change);
        string Self(string extra) => Ctx.Url(Request.Path, extra: $"from={Iso(from.MonthStart)}&to={Iso(to.MonthStart)}&{extra}");
        Kpis.Add(new("Agents shared in " + toName, Num(rows.Count(r => r.To?.Shared == true)), one ? null : $"{rows.Count(r => r.From?.Shared == true):#,0} in {fromName}", Term: "shared-agent", Metric: "agents-shared-in-month"));
        Kpis.Add(new("Agents not shared in " + toName, Num(rows.Count(r => r.To?.Shared == false)), one ? null : $"{rows.Count(r => r.From?.Shared == false):#,0} in {fromName}", Term: "not-shared-agent", Metric: "agents-not-shared-in-month"));
        if (!one)
        {
            Kpis.Add(new(NowShared, Num(Count(NowShared)), $"not shared in {fromName}, shared in {toName}", Href: Self("change=now"), Metric: "now-shared"));
            Kpis.Add(new(NoLongerShared, Num(Count(NoLongerShared)), $"shared in {fromName}, not in {toName}", Href: Self("change=stopped"), Metric: "no-longer-shared"));
            /* Two agents of the workbook can be one of the audit log's, and each carries its use: counted once. */
            var turned = rows.Where(r => r.Change == NowShared && r.AgentKey is not null).DistinctBy(r => r.AgentKey).ToList();
            if (turned.Count > 0 && a.Days > 0 && b.Days > 0)
                Kpis.Add(new("Interactions a day, agents now shared", $"{turned.Sum(r => r.N1) / (double)b.Days:#,0.0}", $"{turned.Sum(r => r.N0) / (double)a.Days:#,0.0} a day in {fromName}, before they were shared", Metric: "interactions-a-day-now-shared"));
        }
        else Notice = months.Count == 1 ? $"Only {toName} is kept so far, so there is nothing to compare it with yet. Each month from now on is kept beside it."
            : Span(months[^1]).Days == 0 ? $"{Named(months[^1].MonthStart)} has no complete day of data yet, so {toName} is shown alone. Choose two months to compare them."
            : $"{toName} is chosen for both months. Choose two months to compare them.";

        var change = one ? (Key: null, Label: null) : Changes.Select(c => ((string?)c.Key, (string?)c.Label)).FirstOrDefault(c => c.Item1 == Request.Query["change"].FirstOrDefault()?.Trim());
        var pg = new Paging(Request, Sorts, "most");
        var shown = rows.Where(r => change.Item2 is null || r.Change == change.Item2);
        if (pg.Search is { } q)
            shown = shown.Where(r => r.AgentName.Contains(q, StringComparison.OrdinalIgnoreCase) || r.Environment?.Contains(q, StringComparison.OrdinalIgnoreCase) == true
                                  || !PrivacyMode && r.Owner?.Contains(q, StringComparison.OrdinalIgnoreCase) == true);
        var byName = StringComparer.OrdinalIgnoreCase;
        var ordered = (pg.SortKey switch
        {
            "from" => pg.Reversed ? shown.OrderBy(r => r.N0) : shown.OrderByDescending(r => r.N0),
            "name" => pg.Reversed ? shown.OrderByDescending(r => r.AgentName, byName) : shown.OrderBy(r => r.AgentName, byName),
            /* In privacy mode owners are not shown, so the list does not sort by them either. */
            "owner" when !PrivacyMode => pg.Reversed ? shown.OrderByDescending(r => r.Owner, byName) : shown.OrderBy(r => r.Owner, byName),
            "env" => pg.Reversed ? shown.OrderByDescending(r => r.Environment, byName) : shown.OrderBy(r => r.Environment, byName),
            "change" => pg.Reversed ? shown.OrderByDescending(r => r.Change, byName) : shown.OrderBy(r => r.Change, byName),
            _ => pg.Reversed ? shown.OrderBy(r => r.N1) : shown.OrderByDescending(r => r.N1),
        }).ThenBy(r => r.AgentName, byName).ThenBy(r => r.InventoryAgentId, StringComparer.Ordinal).ToList();
        pg.Total = ordered.Count;
        var page = pg.ForExport ? ordered : ordered.Skip((pg.Page - 1) * Paging.PageSize).Take(Paging.PageSize).ToList();

        /* Each count in both months side by side; one month only, where only one is kept. */
        var headers = new List<string> { "Agent", "Owner", "Environment" };
        var keys = new List<string?> { "name", "owner", "env" };
        void Pair(string label, string? key0 = null, string? key1 = null)
        {
            if (!one) { headers.Add($"{label}, {fromName}"); keys.Add(key0); }
            headers.Add($"{label}, {toName}"); keys.Add(key1);
        }
        if (!one) { headers.Add("What changed"); keys.Add("change"); }
        Pair("Shared");
        var firstNumber = headers.Count;
        Pair("Viewer users"); Pair("Viewer groups"); Pair("Editor users"); Pair("Editor groups"); Pair("Interactions", "from", "most");
        var t = new Table
        {
            Headers = headers, Numeric = Enumerable.Range(firstNumber, headers.Count - firstNumber).ToHashSet(), EmptyText = "No agent matches.",
            Server = new(pg, Request, keys, new HashSet<int>(keys.Select((k, i) => (k, i)).Where(x => x.k is "from" or "most").Select(x => x.i))),
        };
        var ownerName = await NamesAsync(page.Select(r => r.Owner));
        foreach (var r in page)
        {
            var cells = new List<object?> { AgentCell(r.AgentName, r.AgentKey, r.InventoryAgentId), PrivacyMode ? null : OwnerCell(ownerName(r.Owner), r.Owner), r.Environment };
            void Two(object? v0, object? v1) { if (!one) cells.Add(v0); cells.Add(v1); }
            if (!one) cells.Add(r.Change);
            Two(r.From is { } f ? Workbook.SharedText(f.Shared) : "Not listed", r.To is { } g ? Workbook.SharedText(g.Shared) : "Not listed");
            Two(r.Vu0, r.Vu1); Two(r.Vg0, r.Vg1); Two(r.Eu0, r.Eu1); Two(r.Eg0, r.Eg1);
            Two(r.N0, r.N1);
            t.Rows.Add([.. cells]);
        }
        CsvTable = t;

        string Box(string key, string label, IEnumerable<(string Value, string Label)> options, string? value) =>
            $"<label>{E(label)} <select name=\"{E(key)}\" data-autosubmit>" + string.Concat(options.Select(o => $"<option value=\"{E(o.Value)}\"{(o.Value == (value ?? "") ? " selected" : "")}>{E(o.Label)}</option>")) +
            $"</select>{FieldTip(key, label)}</label>";
        var choices = months.OrderByDescending(m => m.MonthStart).Select(m => (Iso(m.MonthStart), Named(m.MonthStart))).ToList();
        var hidden = string.Concat(Request.Query.Where(kv => kv.Key is not ("p" or "handler" or "from" or "to" or "change")).Select(kv => $"<input type=\"hidden\" name=\"{E(kv.Key)}\" value=\"{E(kv.Value.ToString())}\"/>"));
        var form = months.Count == 1 ? "" : $"<form class=\"pager\" method=\"get\">{hidden}{Box("from", "Measure from", choices, Iso(from.MonthStart))}{Box("to", "Compare with", choices, Iso(to.MonthStart))}" +
                              $"{(one ? "" : Box("change", "What changed", Changes.Select(c => (c.Key, c.Label)).Prepend(("", "All")), change.Item1))}<button class=\"btn quiet\" type=\"submit\">Show</button></form>";
        var partial = b.Days == 0 ? $" {toName} has no complete day of data yet, so its interactions are 0." : b.Days > 0 && b.Days < DateTime.DaysInMonth(to.MonthStart.Year, to.MonthStart.Month) ? $" {toName} has {b.Days:#,0} {(b.Days == 1 ? "day" : "days")} of data so far, so its interactions are not a whole month's." : "";
        Panels.Add(new(one ? $"Every agent in {toName}" : $"{fromName} against {toName}", new HtmlString(form + pg.Controls(Request, new Dictionary<string, string> { ["most"] = "Most interactions", ["name"] = "Name", ["change"] = "What changed" }).Value + t.Render().Value),
            "Sharing is as the agent workbook counted it at the last load of each month. Shared: at least one person or group who can view or edit the agent. Shared with more or fewer: a count rose or fell; shared differently: one rose and another fell, as when people are replaced by a group, whose size the workbook does not say. " +
            $"Interactions are {(Ctx.Root is null ? "everyone's" : "by people in your part of the organization,")} in the calendar month, from the audit log." + partial + (PrivacyMode ? " Privacy mode is on, so owners are not shown." : "") +
            (Ctx.Root is null ? "" : " For your part of the organization: the agents owned in it, or used by someone in it in either month."), "full", CsvUrl()));

        var mt = new Table { Zone = Zone, Headers = ["Month", "Last load kept (UTC)", "Agents", "Shared", "Not shared", "Not recorded", "In production"], Numeric = new HashSet<int> { 2, 3, 4, 5, 6 }, Sortable = false };
        foreach (var m in months.OrderByDescending(m => m.MonthStart))
            mt.Rows.Add([Named(m.MonthStart), m.TakenUtc, m.Agents, m.Shared, m.Unshared, m.Agents - m.Shared - m.Unshared, m.Production]);
        Panels.Add(new("Every month kept", mt.Render(), "The agents the workbook listed at each month's last load. The month under way is replaced by every load until it ends; a month that has ended stays as it was." +
            (Ctx.Root is null ? "" : " For your part of the organization: the agents owned in it.")));
        Ctx.Kept = (Request.Path, string.Join("&", new[] { $"from={Iso(from.MonthStart)}", $"to={Iso(to.MonthStart)}", change.Item1 is null ? null : "change=" + change.Item1 }.Where(x => x is not null)));
    }
}
