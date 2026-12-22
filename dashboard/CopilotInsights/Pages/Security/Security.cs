using CopilotInsights.Charts;
using CopilotInsights.Data;
using CopilotInsights.Infrastructure;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc;

namespace CopilotInsights.Pages.Security;

public sealed class IndexModel(PageServices s, Metrics m) : InsightsPage(s)
{
    public override string Title => "Security signals";
    public override string Persona => "Security";
    public override string Intro => "Flagged interactions are interactions (one prompt and Copilot's answer) with a jailbreak attempt, a prompt injection in content Copilot read, or a blocked file. This page shows how many, when, in which apps, which policies blocked content, and in which parts of the organization, with web searches beside them as use, deferred data loss checks and the model providers that answered. Content signals and Agent signals show the rest of what the audit records carry. Totals only: no one is named. The panel at the end says which Purview signals are here, which are on Compliance, and which the audit log does not carry.";

    protected override async Task BuildAsync()
    {
        /* The refresh's own list of the flagged interactions holds every interaction with a signal, with its hour and
           app: the hours and the apps are read from it, a few rows in every thousand interactions, where the fact was read
           for the whole period to find them. Before the first refresh that writes it, the fact is read as before. */
        var flagged = await Db.ScalarAsync<int>("SELECT CASE WHEN OBJECT_ID(N'dash.FlaggedInteraction', N'U') IS NOT NULL AND EXISTS (SELECT 1 FROM dash.FlaggedInteraction) THEN 1 ELSE 0 END;") == 1;
        var (signals, hour) = flagged ? ("dash.FlaggedInteraction", "DATEPART(HOUR, f.ActivityHour)") : ("bi.FactInteraction", "f.HourOfDay");
        /* Six independent reads, each on its own connection: started together, awaited where they are used. */
        /* The chart and the figures are sums of use at each point: not the people and license holders TrendAsync adds. */
        var trTask = m.SumsTrendAsync(Ctx);
        /* Each person's signals over the period, summed once by the refresh. */
        var peopleTask = Db.ScalarAsync<int>($@"
SELECT COUNT(*) FROM {Ctx.PerPerson()} AS p {Ctx.Scope("p.UserKey")}
WHERE p.Jailbreak > 0 OR p.PromptInjection > 0;", Ctx.Args());
        var hoursTask = Db.QueryAsync<(int Dow, int Hour, int N)>($@"
SELECT d.DayOfWeekNumber, {hour}, COUNT(*)
FROM {signals} AS f {Ctx.Scope("f.UserKey")}
JOIN bi.DimDate AS d ON d.DateKey = f.DateKey
WHERE f.DateKey BETWEEN @k0 AND @k1 AND (f.JailbreakDetected = 1 OR f.PromptInjectionDetected = 1)
GROUP BY d.DayOfWeekNumber, {hour};", Ctx.Args());
        var appsTask = Db.QueryAsync<(string App, int Jb, int Inj, int Blk, int? AppKey)>($@"
SELECT a.App, SUM(CAST(f.JailbreakDetected AS INT)), SUM(CAST(f.PromptInjectionDetected AS INT)), SUM(CAST(f.HasBlockedResource AS INT)),
       CASE WHEN MIN(a.AppKey) = MAX(a.AppKey) THEN MIN(a.AppKey) END
FROM {signals} AS f {Ctx.Scope("f.UserKey")}
JOIN bi.DimApp AS a ON a.AppKey = f.AppKey
WHERE f.DateKey BETWEEN @k0 AND @k1 AND (f.JailbreakDetected = 1 OR f.PromptInjectionDetected = 1 OR f.HasBlockedResource = 1)
GROUP BY a.App;", Ctx.Args());
        /* The units' interactions and signals are their points added up: only their people are read beside them, not
           every member's period a second time. */
        var unitsTask = m.UnitPeopleAsync(Ctx);
        var seriesTask = m.UnitSeriesAsync(Ctx);
        /* 3.9.8: the policies behind the blocked files, from the refresh's list of them (dash.FlaggedItem), each
           interaction once under each policy; those with no policy kept (a record purged from the audit tables) under
           none. The same rows and the same test Flagged interactions lists, so each bar opens a list of its count. */
        var policies = flagged && await HttpContext.RequestServices.GetRequiredService<OpsData>().HasAsync("dash.FlaggedItem");
        var policyTask = policies ? Db.QueryAsync<(string? Policy, int N)>($@"
SELECT p.Item, COUNT(*)
FROM dash.FlaggedInteraction AS f {Ctx.Scope("f.UserKey")}
LEFT JOIN dash.FlaggedItem AS p ON p.DateKey = f.DateKey AND p.UserKey = f.UserKey AND p.RecordId = f.RecordId AND p.Kind = 'P'
WHERE f.DateKey BETWEEN @k0 AND @k1 AND f.HasBlockedResource = 1
GROUP BY p.Item;", Ctx.Args()) : Task.FromResult(new List<(string? Policy, int N)>());
        /* Deferred data loss prevention checks (the refresh's flag 3, as Models and controls reads it) and the
           providers of the models that answered (kind M), from each person's rollups: no fact is read. */
        var deferredTask = Db.ScalarAsync<long>($@"
SELECT ISNULL(SUM(CAST(u.Interactions AS BIGINT)), 0) FROM {Ctx.PerItemPoint('F')} AS u {Ctx.Scope("u.UserKey")} WHERE u.Item = 3;", Ctx.Args());
        var providersTask = Db.QueryAsync<(string Provider, long N)>($@"
WITH g AS (SELECT u.Item AS ModelKey, SUM(CAST(u.Interactions AS BIGINT)) AS N
           FROM {Ctx.PerItemPoint('M')} AS u {Ctx.Scope("u.UserKey")}
           GROUP BY u.Item)
SELECT CASE WHEN mo.ModelName IS NULL OR mo.ModelName IN (N'', N'(not reported)') THEN N'(not recorded)' ELSE mo.ModelProvider END, SUM(g.N)
FROM g LEFT JOIN bi.DimModel AS mo ON mo.ModelKey = g.ModelKey
GROUP BY CASE WHEN mo.ModelName IS NULL OR mo.ModelName IN (N'', N'(not reported)') THEN N'(not recorded)' ELSE mo.ModelProvider END;", Ctx.Args());
        await Task.WhenAll(trTask, peopleTask, hoursTask, appsTask, unitsTask, seriesTask, policyTask, deferredTask, providersTask);
        var unitRows = Metrics.WithUse(await unitsTask, await seriesTask);
        var tr = await trTask;
        long jb = tr.Sum(w => w.Jailbreak), inj = tr.Sum(w => w.Injection), blk = tr.Sum(w => w.Blocked), web = tr.Sum(w => w.Web), all = tr.Sum(w => w.Interactions);
        var people = await peopleTask;
        Kpis.Add(new("Jailbreak attempts", Num(jb), all > 0 ? $"{jb * 1000.0 / all:0.00} per 1,000 interactions" : null, jb > 0 ? "crit" : null, Href: Open("/security/flags", extra: "kind=jailbreak&status=any"), Metric: "jailbreak-attempts"));
        Kpis.Add(new("Prompt injections", Num(inj), all > 0 ? $"{inj * 1000.0 / all:0.00} per 1,000 interactions" : null, inj > 0 ? "crit" : null, Href: Open("/security/flags", extra: "kind=injection&status=any"), Metric: "prompt-injections"));
        Kpis.Add(new("Blocked interactions", Num(blk), "in the period. Content signals counts the items: Blocked files", Metric: "blocked-interactions"));
        Kpis.Add(new("People involved", Num(people), "with a flag in the period", Metric: "people-involved"));
        var deferred = await deferredTask;
        Kpis.Add(new("Data loss checks deferred", Num(deferred), (all > 0 ? $"{Pct(Ratio(deferred, all))} of interactions; " : "") + "Purview could not check the prompt, answer or grounding for data loss prevention before Copilot answered", deferred > 0 ? "warn" : null, Metric: "data-loss-checks-deferred"));
        /* Use, not a threat: apart from the three signals, never added to them. */
        Kpis.Add(new("Web searches", Num(web), (all > 0 ? $"{Pct(Ratio(web, all))} of interactions; " : "") + "not counted in the flags above", Metric: "web-searches"));

        Panels.Add(new("Flags over time",
            Chart.Columns(Labels(), [
                new Series("Jailbreak", tr.Select(w => (double?)w.Jailbreak).ToList(), 8),
                new Series("Prompt injection", tr.Select(w => (double?)w.Injection).ToList(), 2),
                new Series("Blocked interaction", tr.Select(w => (double?)w.Blocked).ToList(), 7),
            ], Fmt.Count, "Flags", stacked: false),
            "Each kind of flag on its own: an interaction with two flags is in two columns. Jailbreak: a prompt written to make Copilot ignore its rules. Prompt injection: instructions hidden in something Copilot read (a file, an email, a web page) that try to steer it. " +
            $"Blocked interaction: one where a Purview policy stopped Copilot from reading (an outcome other than None in the audit record). Content that only failed to load is not counted. {TrendNote}", Term: "flag"));

        var blockedBy = await policyTask;
        if (policies)
            Panels.Add(new("Blocked interactions by policy",
                Chart.Bars(blockedBy.OrderByDescending(p => p.N).ThenBy(p => p.Policy ?? "\uffff").Take(12)
                    .Select(p => new Bar(p.Policy ?? NoPolicy, p.N, Open("/security/flags", extra: "kind=blocked&status=any&policy=" + Uri.EscapeDataString(p.Policy ?? "-")), Slot: 7)).ToList(),
                    Fmt.Count, "Blocked interactions by policy"),
                "The Purview policies that stopped Copilot reading content, by the interactions they blocked, from each blocked file's policy details in the audit record: " +
                "the policy's name, or its id or type where the record names none. An interaction blocked by two policies counts under each. " +
                $"{NoPolicy}: the record's resources are no longer in the audit tables (purged), so its policy cannot be read. The 12 policies with the most blocks.", "half", Term: "blocked-interaction"));

        Panels.Add(new("Web searches over time",
            Chart.Columns(Labels(), [new Series("Web search", tr.Select(w => (double?)w.Web).ToList(), 4)], Fmt.Count, "Interactions grounded in a web search"),
            "Searches of the public web (Bing). Shown as use beside the flags, not as one: a web search is allowed unless an administrator turns it off. " +
            $"Kept apart from the chart above and from every flag total on this page. The Apps page shows the same count by app. {TrendNote}", policies ? "half" : "full", Term: "web-search"));

        var providers = await providersTask;
        Panels.Add(new("Answers by model provider",
            Chart.Bars(providers.OrderByDescending(p => p.N).Select(p => new Bar(p.Provider, p.N, Slot: 5)).ToList(), Fmt.Count, "Interactions by model provider"),
            "Who provided the model that answered (ModelTransparencyDetails in the audit record). A provider other than the one your data protection review covers handles your content as a subprocessor. " +
            "Models and controls names each model. Not recorded: the audit record names no model.", "full"));

        var hours = await hoursTask;
        var days = new[] { "Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun" };
        var grid = new double?[7, 24];
        foreach (var h in hours) grid[h.Dow - 1, h.Hour] = h.N;
        Panels.Add(new("When jailbreak attempts and prompt injections happen",
            Chart.Heatmap(days, Enumerable.Range(0, 24).Select(h => h.ToString("00")).ToList(), grid, Fmt.Count, "Jailbreak attempts and prompt injections by weekday and hour",
                unit: "flagged interactions", unitOne: "flagged interaction", column: h => $"{h}:00 to {h}:59"),
            $"Interactions with a jailbreak attempt or prompt injection, by weekday and hour, in {DataZone}. Blocked interactions are not included. A cluster outside working hours is worth a look.", Term: "flagged-interaction"));

        var apps = await appsTask;
        Panels.Add(new("By app",
            Chart.Bars(apps.OrderByDescending(a => a.Jb + a.Inj + a.Blk).Take(12)
                .Select(a => new Bar(a.App, a.Jb + a.Inj + a.Blk, (AppCell(a.App, a.AppKey) as Link)?.Href, $"jailbreak {a.Jb:#,0}, injection {a.Inj:#,0}, blocked {a.Blk:#,0}", 7)).ToList(), Fmt.Count, "Flags by app"),
            "The 12 apps with the most flags in the period. Hover for each kind.", "half", Term: "flag"));

        var units = FoldSmall(unitRows, u => u.People, r => Metrics.Combine(r, "Smaller groups"), out var folded)
            .Where(u => u.Interactions > 0).OrderByDescending(u => u.Flags * 1000.0 / u.Interactions).Take(15).ToList();
        Panels.Add(new("By unit, per 1,000 interactions",
            Chart.Bars(units.Select(u => new Bar(u.Name, u.Flags * 1000.0 / u.Interactions, u.Drillable ? Ctx.Url(Request.Path, org: u.Unit) : null,
                $"{u.Flags:#,0} flags in {u.Interactions:#,0} interactions", 7)).ToList(), Fmt.Decimal1, "Flags per 1,000 interactions, by unit"),
            "All three kinds of flag together, per 1,000 interactions, so large and small units compare fairly. An interaction with two flags counts twice." + (folded > 0 ? " " + FoldNote(folded, "unit") : ""), "half", Term: "flag"));

        /* The same rate at each point, unit by unit: Security › Security signals by unit was a page of its own for this one chart. */
        var shown = SmallGroups.Shown(unitRows, u => u.People, Ctx.MinGroupSize).Where(u => u.Interactions > 0).ToList();
        var series = (await seriesTask).ToDictionary(x => (x.Unit, x.Bucket));
        var buckets = Buckets();
        var rates = new double?[shown.Count, buckets.Count];
        for (var r = 0; r < shown.Count; r++)
            for (var c = 0; c < buckets.Count; c++)
                rates[r, c] = series.TryGetValue((shown[r].Unit, buckets[c].Key), out var p) && p.Interactions > 0 ? p.Flags * 1000.0 / p.Interactions : null;
        Panels.Add(new("By unit over time, per 1,000 interactions",
            Chart.Heatmap(shown.Select(u => u.Name).ToList(), Labels(), rates, Fmt.Decimal1, "Flags per 1,000 interactions, by unit over time", unit: "flags per 1,000 interactions"),
            $"Jailbreak attempts, prompt injections and blocked interactions together, per 1,000 interactions, for each part of the organization one level below. Darker is a higher rate. Units under {Ctx.MinGroupSize} people are left out. {TrendNote}", Term: "flag"));

        Panels.Add(new("Which Purview signals this page covers", Coverage(),
            "Microsoft Purview reports more about AI use than Copilot's audit records carry. This is where each signal is in the dashboard, what it takes where it is not, and what is not loaded. docs/SECURITY-COVERAGE.md has the detail."));
    }

    /// <summary>What a blocked interaction's policy is called when the audit tables no longer hold its resources.</summary>
    public const string NoPolicy = "Policy not recorded";

    /// <summary>The Purview AI signals and where each is, for the panel at the end of the page (3.9.8).</summary>
    public static readonly (string Signal, string Where, string Needs)[] Signals =
    [
        ("Jailbreak attempts", "This page; Flagged interactions", "Nothing more: in Copilot's audit records"),
        ("Prompt injections in content Copilot read", "This page; Flagged interactions", "Nothing more: in Copilot's audit records"),
        ("Files a policy blocked, with the policy and rule", "This page; Flagged interactions", "Nothing more: in Copilot's audit records. A record purged from the audit tables keeps its block, not its policy"),
        ("Sensitivity label on flagged interactions", "Flagged interactions (most sensitive label, and a filter)", "Labels named and ranked on Admin › Reference data"),
        ("Web search", "This page and Apps, as use", "Nothing more: in Copilot's audit records"),
        ("Data loss checks deferred", "This page; Models and controls", "Nothing more: in Copilot's audit records (DLPEvaluationDeferred)"),
        ("Model provider of each answer", "This page; Models and controls", "Nothing more: in Copilot's audit records (ModelTransparencyDetails)"),
        ("Labeled answers (the interaction's own label)", "Content signals", "Nothing more: in Copilot's audit records"),
        ("Web search with labeled content in hand", "Content signals", "Nothing more: in Copilot's audit records. The record does not carry the query"),
        ("Injected and blocked content by type and site", "Content signals", "Nothing more: in Copilot's audit records"),
        ("Agent sign-in settings changed; agents shared and published; agents changed by guests or disabled accounts", "Agent signals", "Nothing more: Copilot Studio's audit records, loaded with the license events"),
        ("Agents unblocked, deployed or blocked by an administrator; tenant agent settings changed", "Agent signals; Agents › Build and publish", "Nothing more: the admin center's audit records (CopilotAgentManagement), loaded with the license events"),
        ("Flags by agent", "Agent signals; Flagged interactions", "Nothing more: in Copilot's audit records"),
        ("Labeled content Copilot read; sites it was blocked from", "Compliance › Sensitive content, Access to labeled content", "Nothing more"),
        ("Data loss prevention rule matches", "Compliance › Sensitive content", "A setting: ComplianceDLPSharePoint, ComplianceDLPExchange and DLPEndpoint named in ActivityRecordTypes"),
        ("Connected AI apps; Teams meeting AI notes; administrators' actions on agents", "AI apps beyond Copilot; Apps; Agents › Build and publish, Agent policies", "The activity database, where it is set up"),
        ("Non-Microsoft AI apps (AIAppInteraction)", "Not covered", "Pay-as-you-go billing for Purview audit, and the record type added to the load"),
        ("Admin changes to Copilot settings, plugins and promptbooks", "Not covered", "The record types (UpdateCopilotSettings, the CopilotPlugin and CopilotPromptBook types) added to the load"),
        ("Sensitive info types in prompts and responses", "Not covered", "DSPM for AI; read in Activity explorer, exported only by the Export-ActivityExplorerData cmdlet (no Graph API), so a new loader"),
        ("Risky AI usage (Insider Risk Management)", "Not covered", "The policy enabled, its alerts shared with Defender XDR, read through Graph security alerts with SecurityAlert.Read.All, and a new loader"),
        ("Unethical or inappropriate AI interactions (Communication Compliance)", "Not covered", "The policy enabled; no API exports its matches: the portal's report export, or a new loader for its audit records"),
    ];

    static IHtmlContent Coverage()
    {
        var t = new Table { Headers = ["Purview signal", "Where in the dashboard", "What it takes"], Sortable = false };
        foreach (var x in Signals) t.Rows.Add([x.Signal, x.Where, x.Needs]);
        return t.Render();
    }
}

public sealed class FlagsModel(PageServices s) : InsightsPage(s)
{
    public override string Title => "Flagged interactions";
    public override string Persona => "Security";
    public override string? RequiredRole => Roles.Security;
    public override string Intro => "Each flagged interaction (a jailbreak attempt, a prompt injection or a blocked file), who had it and in which app, the policy that blocked content, the most sensitive label on what Copilot read, and its triage: New, Investigating, Closed or FalsePositive (not a real threat). Everyone is listed, accounts since disabled included, so an incident is not hidden when someone leaves. The record id finds the interaction in Purview Audit.";

    public static readonly string[] Statuses = ["New", "Investigating", "Closed", "FalsePositive"];
    static readonly Dictionary<string, (string Label, string Sql)> Triage = new()
    {
        ["open"] = ("Open", "ISNULL(fc.Status, 'New') IN ('New', 'Investigating')"),
        ["new"] = ("New", "ISNULL(fc.Status, 'New') = 'New'"),
        ["investigating"] = ("Investigating", "fc.Status = 'Investigating'"),
        ["done"] = ("Closed or false positive", "fc.Status IN ('Closed', 'FalsePositive')"),
        ["any"] = ("Any", "1 = 1"),
    };

    static readonly Dictionary<string, string> Sorts = new()
    {
        ["new"] = "f.ActivityHour DESC, f.RecordId", ["old"] = "f.ActivityHour, f.RecordId", ["name"] = "du.DisplayName, f.ActivityHour DESC",
        ["dept"] = "du.Department, f.ActivityHour DESC",
        ["upn"] = "du.UserPrincipalName, f.ActivityHour DESC, f.RecordId", ["app"] = "a.App, f.ActivityHour DESC, f.RecordId",
        ["agent"] = "CASE WHEN ag.AgentSource = N'(no agent)' THEN 1 ELSE 0 END, ag.AgentName, f.ActivityHour DESC, f.RecordId",
        ["signals"] = "f.JailbreakDetected DESC, f.PromptInjectionDetected DESC, f.HasBlockedResource DESC, f.ActivityHour DESC, f.RecordId",
        ["record"] = "f.RecordId",
        /* The select list's Owner: fc.Owner, or NULL before the triage table exists. */
        ["owner"] = "Owner, f.ActivityHour DESC, f.RecordId",
    };
    static readonly Dictionary<string, string> SortLabels = new() { ["new"] = "Newest", ["old"] = "Oldest", ["name"] = "Name", ["dept"] = "Department" };
    /* Each kind's label, the glossary term its figure is, and its test. */
    static readonly Dictionary<string, (string Label, string Term, string Sql)> Kinds = new()
    {
        ["all"] = ("Flagged interactions", "flagged-interaction", "(f.JailbreakDetected = 1 OR f.PromptInjectionDetected = 1 OR f.HasBlockedResource = 1)"),
        ["jailbreak"] = ("Jailbreak", "jailbreak", "f.JailbreakDetected = 1"),
        ["injection"] = ("Prompt injection", "prompt-injection", "f.PromptInjectionDetected = 1"),
        ["blocked"] = ("Blocked interaction", "blocked-interaction", "f.HasBlockedResource = 1"),
    };

    sealed class Row
    {
        public DateTime ActivityHour { get; set; }
        public string? DisplayName { get; set; }
        public string UserPrincipalName { get; set; } = "";
        public string? Department { get; set; }
        public string App { get; set; } = "";
        public string? AgentName { get; set; }
        /// <summary>The app's and the agent's keys, for the links to App detail and Agent detail.</summary>
        public int? AppKey { get; set; }
        public int? AgentKey { get; set; }
        public bool JailbreakDetected { get; set; }
        public bool PromptInjectionDetected { get; set; }
        public bool HasBlockedResource { get; set; }
        public string RecordId { get; set; } = "";
        public string? Status { get; set; }
        public string? Owner { get; set; }
        public string? Note { get; set; }
        public string? BlockedBy { get; set; }
        public string? TopLabel { get; set; }
        public int TotalRows { get; set; }
    }

    protected override async Task BuildAsync()
    {
        ShowDone();
        var kind = Request.Query["kind"].FirstOrDefault() is { } k && Kinds.ContainsKey(k) ? k : "all";
        var cases = await HttpContext.RequestServices.GetRequiredService<CopilotInsights.Data.OpsData>().HasAsync("dash.FlagCase");
        var triage = cases && Request.Query["status"].FirstOrDefault() is { } st && Triage.ContainsKey(st) ? st : cases ? "open" : "any";
        var pg = new Paging(Request, Sorts, "new");
        /* 3.9.8: the policy behind each blocked file and the labels on what was read, kept by the refresh
           (dash.FlaggedItem). Filtered by policy (a bar on Security signals opens this list with it; "-" is a block
           whose policy is not recorded) and by the most sensitive label ("-": no labeled content). */
        var items = await HttpContext.RequestServices.GetRequiredService<CopilotInsights.Data.OpsData>().HasAsync("dash.FlaggedItem");
        var policy = items && Request.Query["policy"].FirstOrDefault() is { Length: > 0 and <= 400 } po ? po : null;
        var label = items && Request.Query["label"].FirstOrDefault() is { Length: > 0 and <= 64 } la ? la : null;
        const string sameFlag = "pi.DateKey = f.DateKey AND pi.UserKey = f.UserKey AND pi.RecordId = f.RecordId";
        var filter = (policy is null ? "" : policy == "-"
                ? $" AND f.HasBlockedResource = 1 AND NOT EXISTS (SELECT 1 FROM dash.FlaggedItem AS pi WHERE {sameFlag} AND pi.Kind = 'P')"
                : $" AND EXISTS (SELECT 1 FROM dash.FlaggedItem AS pi WHERE {sameFlag} AND pi.Kind = 'P' AND pi.Item = @policy)")
            + (label is null ? "" : label == "-" ? " AND f.TopLabel IS NULL" : " AND f.TopLabel = @label");
        /* Each policy with the rule that matched where the record names one, else the policy alone: for the rows shown. */
        var blockedBy = !items ? "CAST(NULL AS NVARCHAR(MAX))" : @"CASE WHEN f.HasBlockedResource = 1 THEN
           (SELECT STRING_AGG(CAST(x.Item AS NVARCHAR(MAX)), N'; ') WITHIN GROUP (ORDER BY x.Item)
            FROM dash.FlaggedItem AS x
            WHERE x.DateKey = f.DateKey AND x.UserKey = f.UserKey AND x.RecordId = f.RecordId
              AND (x.Kind = 'R' OR (x.Kind = 'P' AND NOT EXISTS (SELECT 1 FROM dash.FlaggedItem AS y
                   WHERE y.DateKey = x.DateKey AND y.UserKey = x.UserKey AND y.RecordId = x.RecordId AND y.Kind = 'R' AND LEFT(y.Item, LEN(x.Item) + 2) = x.Item + N': ')))) END";
        var labelName = "COALESCE(tsl.Name, N'Label ' + LEFT(f.TopLabel, 8))";
        /* The flagged interactions once into #f, for the list and the open count both, from the refresh's own
           list of them: reading RecordId out of the fact costs a pass over its whole column, 4 seconds for a
           year of 40 million. Before the first refresh with 2.4.7 that list does not exist, and the fact is read. */
        var flagged = await HttpContext.RequestServices.GetRequiredService<CopilotInsights.Data.OpsData>().HasAsync("dash.FlaggedInteraction")
            && await Db.ScalarAsync<int>("SELECT CASE WHEN EXISTS (SELECT 1 FROM dash.FlaggedInteraction) THEN 1 ELSE 0 END") == 1;
        /* Sorted by something the flag itself holds, with nothing searched for (the page as it opens): the page's 50 rows
           are picked first, and only they are joined to the people, apps and agents. Joining every flag of a
           year to them before picking 50 took 1.5 seconds at 120 million interactions. Sorted or searched by a name,
           every flag needs its names first, as before. */
        var late = pg.Like is null && pg.SortKey is "new" or "old" or "signals" or "record";
        var list = late
            ? $@"
WITH pick AS (
    SELECT f.RecordId, f.DateKey, f.ActivityHour, f.UserKey, f.AppKey, f.AgentKey, f.JailbreakDetected, f.PromptInjectionDetected, f.HasBlockedResource, f.TopLabel,
           {(cases ? "fc.Status, fc.Owner, fc.Note" : "CAST(NULL AS VARCHAR(20)) AS Status, CAST(NULL AS NVARCHAR(256)) AS Owner, CAST(NULL AS NVARCHAR(2000)) AS Note")}, COUNT(*) OVER () AS TotalRows
    FROM #f AS f
    {(cases ? "LEFT JOIN dash.FlagCase AS fc ON fc.RecordId = f.RecordId" : "")}
    WHERE {Kinds[kind].Sql} AND {(cases ? Triage[triage].Sql : "1 = 1")}{filter}
    {pg.OrderAndPage()})
SELECT f.ActivityHour, du.DisplayName, du.UserPrincipalName, du.Department, a.App,
       CASE WHEN ag.AgentSource = N'(no agent)' THEN NULL ELSE ag.AgentName END AS AgentName, a.AppKey, ag.AgentKey,
       f.JailbreakDetected, f.PromptInjectionDetected, f.HasBlockedResource, f.RecordId, f.Status, f.Owner, f.Note,
       {blockedBy} AS BlockedBy, {labelName} AS TopLabel, f.TotalRows
FROM pick AS f
JOIN bi.DimUser AS du ON du.UserKey = f.UserKey
JOIN bi.DimApp AS a ON a.AppKey = f.AppKey
JOIN dash.Agent AS ag ON ag.AgentKey = f.AgentKey
LEFT JOIN dash.SensitivityLabel AS tsl ON tsl.LabelId = f.TopLabel
ORDER BY {pg.OrderBy};"
            : $@"
SELECT f.ActivityHour, du.DisplayName, du.UserPrincipalName, du.Department, a.App,
       CASE WHEN ag.AgentSource = N'(no agent)' THEN NULL ELSE ag.AgentName END AS AgentName, a.AppKey, ag.AgentKey,
       f.JailbreakDetected, f.PromptInjectionDetected, f.HasBlockedResource, f.RecordId,
       {(cases ? "fc.Status, fc.Owner, fc.Note" : "NULL AS Status, NULL AS Owner, NULL AS Note")},
       {blockedBy} AS BlockedBy, {labelName} AS TopLabel, COUNT(*) OVER () AS TotalRows
FROM #f AS f
JOIN bi.DimUser AS du ON du.UserKey = f.UserKey
JOIN bi.DimApp AS a ON a.AppKey = f.AppKey
JOIN dash.Agent AS ag ON ag.AgentKey = f.AgentKey
LEFT JOIN dash.SensitivityLabel AS tsl ON tsl.LabelId = f.TopLabel
{(cases ? "LEFT JOIN dash.FlagCase AS fc ON fc.RecordId = f.RecordId" : "")}
WHERE {Kinds[kind].Sql} AND {(cases ? Triage[triage].Sql : "1 = 1")}{filter}
  AND (@q IS NULL OR du.DisplayName LIKE @q OR du.UserPrincipalName LIKE @q OR du.Department LIKE @q)
{pg.OrderAndPage()};";
        /* Each flag's most sensitive label, ranked as Admin › Reference data ranks labels now. Then the list, the open
           count, and the labels and policies the period's flags have, to choose from. */
        var (rows, openCount, choices) = await Db.ReadAsync<(List<Row>, List<int>, List<(string Kind, string Item, string Name)>)>($@"
SELECT f.RecordId, f.DateKey, f.ActivityHour, f.UserKey, f.AppKey, f.AgentKey, f.JailbreakDetected, f.PromptInjectionDetected, f.HasBlockedResource,
       {(items ? "tl.Item" : "CAST(NULL AS NVARCHAR(400))")} AS TopLabel
INTO #f
FROM {(flagged ? "dash.FlaggedInteraction" : "bi.FactInteraction")} AS f {Ctx.Scope("f.UserKey")}
{(items ? @"OUTER APPLY (SELECT TOP (1) i.Item FROM dash.FlaggedItem AS i LEFT JOIN dash.SensitivityLabel AS sl ON sl.LabelId = i.Item
             WHERE i.DateKey = f.DateKey AND i.UserKey = f.UserKey AND i.RecordId = f.RecordId AND i.Kind = 'L'
             ORDER BY ISNULL(sl.Rank, 0) DESC, i.Item) AS tl" : "")}
WHERE f.DateKey BETWEEN @k0 AND @k1 AND {Kinds["all"].Sql};{list}
{(cases ? $"SELECT COUNT(*) FROM #f AS f LEFT JOIN dash.FlagCase AS fc ON fc.RecordId = f.RecordId WHERE {Triage["open"].Sql};" : "SELECT 0;")}
{(items ? @"SELECT DISTINCT 'L' AS Kind, f.TopLabel AS Item, COALESCE(sl.Name, N'Label ' + LEFT(f.TopLabel, 8)) AS Name
FROM #f AS f LEFT JOIN dash.SensitivityLabel AS sl ON sl.LabelId = f.TopLabel WHERE f.TopLabel IS NOT NULL
UNION
SELECT DISTINCT 'P', i.Item, i.Item FROM #f AS f JOIN dash.FlaggedItem AS i ON i.DateKey = f.DateKey AND i.UserKey = f.UserKey AND i.RecordId = f.RecordId AND i.Kind = 'P';"
       : "SELECT CAST(NULL AS CHAR(1)) AS Kind, CAST(NULL AS NVARCHAR(400)) AS Item, CAST(NULL AS NVARCHAR(400)) AS Name WHERE 1 = 0;")}",
            Ctx.Args(new { q = pg.Like, policy, label }), async r => (
                (await r.ReadAsync<Row>()).ToList(), (await r.ReadAsync<int>()).ToList(), (await r.ReadAsync<(string Kind, string Item, string Name)>()).ToList()));
        pg.Total = rows.FirstOrDefault()?.TotalRows ?? 0;
        var t = new Table
        {
            Headers = ["When (hour)", "Name", "Sign-in", "Department", "App", "Agent", "Flags", "Blocked by policy", "Most sensitive label", "Record id", "Triage", "Owner", "Note"],
            EmptyText = "No flagged interactions in the period.",
            /* Triage and Note are the inline form. */
            Server = new(pg, Request, ["new", "name", "upn", "dept", "app", "agent", "signals", null, null, "record", null, "owner", null], new HashSet<int> { 0 }),
        };
        var ownerName = await NamesAsync(rows.Select(r => r.Owner));   // Who triaged, by name
        foreach (var r in rows)
        {
            var flags = string.Join(", ", new[] { r.JailbreakDetected ? "Jailbreak" : null, r.PromptInjectionDetected ? "Injection" : null, r.HasBlockedResource ? "Blocked" : null }.Where(x => x is not null));
            var status = r.Status ?? "New";
            object? triageCell = !cases ? null : pg.ForExport ? status : new HtmlString(InlineForm("triage", Hidden("recordId", r.RecordId) +
                $"<select name=\"status\" aria-label=\"Triage\">{string.Concat(Statuses.Select(x => $"<option{(x == status ? " selected" : "")}>{x}</option>"))}</select>" +
                $"<input type=\"text\" name=\"note\" value=\"{E(r.Note)}\" size=\"14\" maxlength=\"2000\" aria-label=\"Note\"/>" + Button("Save", quiet: true)));
            t.Rows.Add([r.ActivityHour, PersonRecordCell(r.DisplayName, r.UserPrincipalName), r.UserPrincipalName, r.Department, AppCell(r.App, r.AppKey), AgentCell(r.AgentName, r.AgentKey),
                        new HtmlString($"<span class=\"flag\">{System.Net.WebUtility.HtmlEncode(flags)}</span>"),
                        r.HasBlockedResource && items ? r.BlockedBy ?? IndexModel.NoPolicy : null, r.TopLabel, r.RecordId, triageCell, ownerName(r.Owner), pg.ForExport ? r.Note : null]);
        }
        CsvTable = t;
        var policyShown = policy == "-" ? IndexModel.NoPolicy : policy;
        var labelShown = label == "-" ? "no labeled content" : choices.FirstOrDefault(c => c.Kind == "L" && c.Item == label).Name ?? label;
        Kpis.Add(new(Kinds[kind].Label, Num(pg.Total), (kind == "all" ? "in the period" : "flagged interactions in the period") + (policyShown is null ? "" : $", blocked by {policyShown}") + (labelShown is null ? "" : $", most sensitive label {labelShown}"), pg.Total > 0 ? "crit" : null,
            Term: Kinds[kind].Term, Metric: kind switch { "jailbreak" => "jailbreak-attempts", "injection" => "prompt-injections", "blocked" => "blocked-interactions", _ => "flagged-interactions" }));
        /* The kind and the triage chosen are kept by each other's links; the policy and label filters by every link but their own. */
        string Keep(params string[] skip) => string.Concat(new[] { ("status", cases ? triage : null), ("policy", policy), ("label", label) }
            .Where(x => x.Item2 is not null && !skip.Contains(x.Item1)).Select(x => $"&{x.Item1}={Uri.EscapeDataString(x.Item2!)}"));
        string Link(string extra, string text, bool on) =>
            $"<a href=\"{System.Net.WebUtility.HtmlEncode(Ctx.Url(Request.Path, extra: extra))}\"{(on ? " class=\"on\"" : "")}>{System.Net.WebUtility.HtmlEncode(text)}</a>";
        var tabs = string.Join(" · ", Kinds.Select(kv => Link("kind=" + kv.Key + Keep(), kv.Value.Label, kv.Key == kind)));
        var tri = !cases ? "" : "<p class=\"sub\">Triage: " + string.Join(" · ", Triage.Select(kv =>
            Link($"kind={kind}&status={kv.Key}" + Keep("status"), kv.Value.Label, kv.Key == triage))) + "</p>";
        if (items)
        {
            var labs = choices.Where(c => c.Kind == "L").OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase);
            tri += "<p class=\"sub\">Most sensitive label: " + string.Join(" · ", new[] { Link($"kind={kind}" + Keep("label"), "All", label is null) }
                .Concat(labs.Select(c => Link($"kind={kind}" + Keep("label") + "&label=" + Uri.EscapeDataString(c.Item), c.Name, c.Item == label)))
                .Append(Link($"kind={kind}" + Keep("label") + "&label=-", "No labeled content", label == "-"))) + "</p>";
            var pols = choices.Where(c => c.Kind == "P").OrderBy(c => c.Item, StringComparer.OrdinalIgnoreCase).ToList();
            if (pols.Count > 0 || policy is not null)
                tri += "<p class=\"sub\">Blocked by policy: " + string.Join(" · ", new[] { Link($"kind={kind}" + Keep("policy"), "Any", policy is null) }
                    .Concat(pols.Select(c => Link($"kind=blocked" + Keep("policy") + "&policy=" + Uri.EscapeDataString(c.Item), c.Item, c.Item == policy)))
                    .Append(Link("kind=blocked" + Keep("policy") + "&policy=-", IndexModel.NoPolicy, policy == "-"))) + "</p>";
        }
        if (cases)
        {
            var open = openCount.Single();
            Kpis.Add(new("Open flags", Num(open), "triage New or Investigating, in the period", open > 0 ? "warn" : null, Metric: "open-flags"));
        }
        Panels.Add(new("Interactions", new HtmlString($"<p class=\"sub\">Show: {tabs}</p>" + tri + pg.Controls(Request, SortLabels).Value + t.Render().Value),
            $"When: the hour of the interaction, in {DataZone}. Blocked by policy: the Purview policy, and the rule where the record names one, behind each blocked file; {IndexModel.NoPolicy} where the audit tables no longer hold the record's resources. " +
            "Most sensitive label: of the labels on content the interaction read, the one ranked most sensitive on Admin › Reference data. Open is New and Investigating together. Saving a triage makes you its owner and records the change, with the time, in the audit log. A name opens the person's record for the period, where you may open Person record (the Compliance or Ad hoc reporting role).", "full", CsvUrl(), Term: "flagged-interaction"));
    }

    /// <summary>Security's triage of one flagged interaction: status and a note, owned by whoever saved it.</summary>
    public Task<IActionResult> OnPostTriageAsync(string? recordId, string? status, string? note) => RoleChangeAsync(Roles.Security, async () =>
    {
        if (status is null || !Statuses.Contains(status)) throw new ArgumentException("choose a status.");
        if (string.IsNullOrEmpty(recordId) || recordId.Length > 64) throw new ArgumentException("no record.");
        if (await Db.ScalarAsync<int>($@"SELECT COUNT(*) FROM bi.FactInteraction AS f {Ctx.Scope("f.UserKey")}
WHERE f.RecordId = @recordId AND (f.JailbreakDetected = 1 OR f.PromptInjectionDetected = 1 OR f.HasBlockedResource = 1);", Ctx.Args(new { recordId })) == 0)
            throw new ArgumentException("that record is not a flagged interaction among the people you can see.");
        note = string.IsNullOrWhiteSpace(note) ? null : note.Trim()[..Math.Min(2000, note.Trim().Length)];
        var by = Viewer.Upn ?? Viewer.WindowsName;
        await Db.ExecuteAsync(@"
UPDATE dash.FlagCase SET Status = @status, Note = @note, Owner = @by, UpdatedBy = @by, UpdatedUtc = SYSUTCDATETIME() WHERE RecordId = @recordId;
IF @@ROWCOUNT = 0 INSERT INTO dash.FlagCase (RecordId, Status, Owner, Note, UpdatedBy) VALUES (@recordId, @status, @by, @note, @by);", new { recordId, status, note, by });
        return $"Record {recordId}: {status}.";
    });
}
