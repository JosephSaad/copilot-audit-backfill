using System.Net;
using CopilotInsights.Charts;
using CopilotInsights.Data;
using Microsoft.AspNetCore.Html;

namespace CopilotInsights.Pages.Apps;

public sealed class IndexModel(PageServices s) : InsightsPage(s)
{
    public override string Title => "Apps";
    public override string Persona => "App owners";
    public override string Intro => "Copilot in each Microsoft 365 app: how many people, how deeply, and whether they come back. Select an app for its detail.";

    sealed class Row
    {
        public int AppKey { get; set; }
        public string App { get; set; } = "";
        public string AppCategory { get; set; } = "";
        public int People { get; set; }
        public int Returning { get; set; }
        public long N { get; set; }
        public long Prompts { get; set; }
        public long Resources { get; set; }
    }

    protected override async Task BuildAsync()
    {
        /* Each person's use of each app, and each trend point's people, from the totals the refresh keeps per person and
           app; names joined rather than looked up by dash.fnValueName, which kept the whole statement to one thread. */
        /* The reads are independent: started together, awaited where used. */
        var rowsTask = Db.QueryAsync<Row>($@"
/* People are accounts enabled today; interactions, prompts and resources are everyone's. */
SELECT a.AppKey, COALESCE(vn.Name, a.App) AS App, a.AppCategory, COUNT(CASE WHEN {CopilotInsights.Infrastructure.ReportContext.IsEnabled()} THEN 1 END) AS People,
       COUNT(CASE WHEN u.ActiveDays > 1 AND {CopilotInsights.Infrastructure.ReportContext.IsEnabled()} THEN 1 END) AS Returning,
       SUM(CAST(u.Interactions AS BIGINT)) AS N, SUM(CAST(u.Prompts AS BIGINT)) AS Prompts, SUM(CAST(u.Resources AS BIGINT)) AS Resources
FROM {Ctx.PerItem('A')} AS u {Ctx.Scope("u.UserKey")}
JOIN bi.DimApp AS a ON a.AppKey = u.Item
{CopilotInsights.Infrastructure.ReportContext.EnabledJoin("u.UserKey", left: true)}
LEFT JOIN dash.ValueName AS vn ON vn.ColumnId = 2 AND vn.Value = a.App
GROUP BY a.AppKey, a.App, vn.Name, a.AppCategory;", Ctx.Args());
        var trendTask = Db.QueryAsync<(int AppKey, DateTime Bucket, int People)>($@"
SELECT u.Item, u.Bucket, COUNT(*)
FROM {Ctx.PerItemPoint('A')} AS u {Ctx.Scope("u.UserKey")} {CopilotInsights.Infrastructure.ReportContext.EnabledJoin("u.UserKey")}
GROUP BY u.Item, u.Bucket;", Ctx.Args());
        var peopleTask = Db.ScalarAsync<int>($"SELECT COUNT(*) FROM {Ctx.PerPerson()} AS p {Ctx.Scope("p.UserKey")} {CopilotInsights.Infrastructure.ReportContext.EnabledJoin("p.UserKey")} WHERE p.Interactions > 0;", Ctx.Args());
        var activityTask = Db.ScalarAsync<int>("SELECT CASE WHEN OBJECT_ID(N'audit.ActivityUserDay', N'U') IS NOT NULL AND EXISTS (SELECT 1 FROM audit.ActivityUserDay) THEN 1 ELSE 0 END;");
        await Task.WhenAll(rowsTask, trendTask, peopleTask, activityTask);
        var rows = await rowsTask;
        var trendAt = (await trendTask).ToDictionary(x => (x.AppKey, x.Bucket), x => x.People);
        var people = await peopleTask;
        var buckets = Buckets();
        var axis = Labels();
        Kpis.Add(new("Apps in use", Num(rows.Count), "in the period", Metric: "apps-in-use"));
        var widest = rows.OrderByDescending(r => r.People).FirstOrDefault();
        if (widest is not null) Kpis.Add(new("Widest reach", widest.App, $"used by {Pct(Ratio(widest.People, people))} of people using Copilot in the period", Metric: "app-people"));
        var stickiest = rows.Where(r => r.People >= Ctx.MinGroupSize).OrderByDescending(r => r.Returning / (double)r.People).FirstOrDefault();
        if (stickiest is not null) Kpis.Add(new("Most return visits", stickiest.App, $"{Pct(Ratio(stickiest.Returning, stickiest.People))} of its people came back", Metric: "came-back"));

        Panels.Add(new("Reach: share of people using Copilot who used it in each app",
            Chart.Bars(rows.OrderByDescending(r => r.People).Select(r => new Bar(r.App, Ratio(r.People, people), Open("/apps/detail", $"app={r.AppKey}"), $"{r.People:#,0} people")).ToList(), Fmt.Percent, "Reach by app", 1),
            "People who used Copilot in the period, by the apps they used it in. Select an app for its detail.", "half", Term: "active-user"));
        Panels.Add(new("Depth: prompts per person",
            Chart.Bars(rows.Where(r => r.People >= Ctx.MinGroupSize).OrderByDescending(r => r.Prompts / (double)r.People).Select(r => new Bar(r.App, r.Prompts / (double)r.People, Open("/apps/detail", $"app={r.AppKey}"), $"{r.Prompts:#,0} prompts")).ToList(), Fmt.Decimal1, "Prompts per person by app"),
            $"Prompts sent in each app, per person who used Copilot in it in the period. Apps with fewer than {Ctx.MinGroupSize} people are left out.", "half", Term: "prompt"));
        var t = new Table
        {
            Headers = ["App", "Category", "People", "Came back", "Interactions", "Prompts per person", "Resources read per interaction", "Trend (people)"],
            Numeric = new HashSet<int> { 2, 3, 4, 5, 6 },
            Terms = new Dictionary<string, string> { ["Prompts per person"] = "prompt", ["Resources read per interaction"] = "interaction" },
        };
        foreach (var r in rows.OrderByDescending(r => r.People))
            t.Rows.Add([AppCell(r.App, r.AppKey), r.AppCategory, r.People, Pct(Ratio(r.Returning, r.People)), r.N,
                        Math.Round(r.Prompts / (double)Math.Max(1, r.People), 1), Math.Round(r.Resources / (double)Math.Max(1, r.N), 2),
                        Chart.Sparkline(axis, buckets.Select(b => (double?)trendAt.GetValueOrDefault((r.AppKey, b.Key))).ToList(), r.App)]);
        CsvTable = t;
        Panels.Add(new("Every app", WithTrendNote(t.Render()), "People: used Copilot in the app in the period. Interactions and prompts count all use, including by people since disabled.", "full", CsvUrl()));

        /* Beside Copilot, from the activity database where it is set up: Teams meeting AI notes (Facilitator), Power BI
           and Power Apps, by the people who used each, in the same period and part of the organization. */
        if (await activityTask == 1)
        {
            var otherTask = Db.QueryAsync<(DateTime Bucket, string Product, int People, long Events)>($@"
SELECT {Ctx.BucketSql("d")}, a.Product, COUNT(DISTINCT CASE WHEN u.AccountEnabled = 1 THEN a.Upn END), SUM(CAST(a.Events AS BIGINT))
FROM audit.ActivityUserDay AS a JOIN bi.DimUser AS u ON u.UserPrincipalName = a.Upn {Ctx.Scope("u.UserKey")}
JOIN bi.DimDate AS d ON d.[Date] = a.[Day]
WHERE a.[Day] BETWEEN @d0 AND @d1
GROUP BY {Ctx.BucketSql("d")}, a.Product;", Ctx.Args());
            var totalsTask = Db.QueryAsync<(string Product, int People, long Events)>($@"
SELECT a.Product, COUNT(DISTINCT CASE WHEN u.AccountEnabled = 1 THEN a.Upn END), SUM(CAST(a.Events AS BIGINT))
FROM audit.ActivityUserDay AS a JOIN bi.DimUser AS u ON u.UserPrincipalName = a.Upn {Ctx.Scope("u.UserKey")}
WHERE a.[Day] BETWEEN @d0 AND @d1 GROUP BY a.Product;", Ctx.Args());
            await Task.WhenAll(otherTask, totalsTask);
            var other = await otherTask;
            var totals = await totalsTask;
            var products = totals.OrderByDescending(x => x.People).Select(x => x.Product).ToList();
            if (totals.FirstOrDefault(x => x.Product == "Teams AI notes") is { People: > 0 } notes)
                Kpis.Add(new("Teams meeting AI notes", Num(notes.People), $"people, {Pct(Ratio(notes.People, people))} of those using Copilot; {notes.Events:#,0} meeting AI events", Metric: "teams-meeting-ai-notes"));
            Panels.Add(new("Teams meeting AI notes, Power BI and Power Apps",
                Chart.Line(axis, products.Select((p, i) => new Series(p, buckets.Select(b => (double?)other.Where(x => x.Bucket == b.Key && x.Product == p).Sum(x => x.People)).ToList(), i + 1)).ToList(), Fmt.Count, "People using each, beside Copilot"),
                $"People who used each in every {(Ctx.Daily ? "day" : "week")}, from the audit log's own records of them (the activity database): Teams meeting AI notes " +
                "(Facilitator's notes and live notes in meetings), Power BI and Power Apps. " + TrendNote, "full"));
        }
    }
}

public sealed class DetailModel(PageServices s) : InsightsPage(s)
{
    public override string Title => AppName ?? "App detail";
    public override string Persona => "App owners";
    public override string Intro => "One app: who uses Copilot in it, what they read with it, which agents run there, and how it is changing.";
    string? AppName { get; set; }

    protected override async Task BuildAsync()
    {
        var apps = await Db.QueryAsync<(int AppKey, string App)>("SELECT AppKey, App FROM bi.DimApp ORDER BY App;");
        var key = int.TryParse(Request.Query["app"], out var k) && apps.Any(a => a.AppKey == k) ? k : (int?)null;
        var options = string.Concat(apps.Select(a =>
            $"<option value=\"{WebUtility.HtmlEncode(Ctx.Url(Request.Path, extra: $"app={a.AppKey}"))}\"{(a.AppKey == key ? " selected" : "")}>{WebUtility.HtmlEncode(a.App)}</option>"));
        Panels.Add(new(key is null ? "Choose an app" : "App", new HtmlString(
            $"<select class=\"pick\" aria-label=\"App\" data-navigate><option value=\"\">Choose an app</option>{options}</select>" +
            (key is null ? $"<p class=\"sub\">Or select an app's name on <a href=\"{WebUtility.HtmlEncode(Ctx.Url("/apps"))}\">Apps</a>.</p>" : ""))));
        if (key is null) return;
        AppName = apps.First(a => a.AppKey == key).App;
        var args = Ctx.Args(new { app = key });

        /* The five reads are independent: run side by side. The app's people over the period and by department come from
           each person's use of each app the refresh keeps; so does its trend where the refresh keeps each person's use
           cases (kind U: the app times 4, plus 2 for web search, plus 1 for an agent), which give its web searches. A use
           case below 4 was never set: then, as before the totals, the trend is read from the fact. */
        var en = CopilotInsights.Infrastructure.ReportContext.IsEnabled();
        var useCases = Ctx.Rollups && Ctx.ItemKinds.Contains('U');
        var (tr, people, types, depts, agents) = await Queries(Db.QueryAsync<(DateTime Bucket, int People, long N, long Web)>($@"
{(useCases ? $@"IF NOT EXISTS (SELECT 1 FROM {Ctx.PerItem('U')} AS uc WHERE uc.Item < 4)
SELECT a.Bucket, a.People, a.N, ISNULL(w.Web, 0)
FROM (SELECT u.Bucket, COUNT(CASE WHEN {en} THEN 1 END) AS People, SUM(CAST(u.Interactions AS BIGINT)) AS N
      FROM {Ctx.PerItemPoint('A')} AS u {Ctx.Scope("u.UserKey")} {CopilotInsights.Infrastructure.ReportContext.EnabledJoin("u.UserKey", left: true)}
      WHERE u.Item = @app GROUP BY u.Bucket) AS a
LEFT JOIN (SELECT u.Bucket, SUM(CAST(u.Interactions AS BIGINT)) AS Web
           FROM {Ctx.PerItemPoint('U')} AS u {Ctx.Scope("u.UserKey")}
           WHERE u.Item IN (@app * 4 + 2, @app * 4 + 3) GROUP BY u.Bucket) AS w ON w.Bucket = a.Bucket;
ELSE
" : "")}SELECT {Ctx.BucketSql("d")}, COUNT(DISTINCT CASE WHEN {CopilotInsights.Infrastructure.ReportContext.IsEnabled()} THEN f.UserKey END), COUNT_BIG(*), SUM(CAST(f.UsedWebSearch AS INT))
FROM bi.FactInteraction AS f {Ctx.Scope("f.UserKey")} JOIN bi.DimDate AS d ON d.DateKey = f.DateKey
{CopilotInsights.Infrastructure.ReportContext.EnabledJoin("f.UserKey", left: true)}
WHERE f.AppKey = @app AND f.DateKey BETWEEN @k0 AND @k1 GROUP BY {Ctx.BucketSql("d")};", args),
            Db.ScalarAsync<int>($"SELECT COUNT(*) FROM {Ctx.PerItem('A')} AS u {Ctx.Scope("u.UserKey")} {CopilotInsights.Infrastructure.ReportContext.EnabledJoin("u.UserKey")} WHERE u.Item = @app;", args),
            Db.QueryAsync<(string Type, long N)>($@"
SELECT COALESCE(vn.Name, t.ResourceType), COUNT_BIG(*) FROM bi.FactAccessedResource AS f {Ctx.Scope("f.UserKey")}
JOIN bi.DimResourceType AS t ON t.ResourceTypeKey = f.ResourceTypeKey
LEFT JOIN dash.ValueName AS vn ON vn.ColumnId = 31 AND vn.Value = t.ResourceType
WHERE f.AppKey = @app AND f.DateKey BETWEEN @k0 AND @k1 GROUP BY t.ResourceType, vn.Name;", args),
            Db.QueryAsync<(string Dept, int People)>($@"
SELECT ISNULL(NULLIF(du.Department, N''), N'(no department)'), COUNT(*)
FROM {Ctx.PerItem('A')} AS u {Ctx.Scope("u.UserKey")} JOIN bi.DimUser AS du ON du.UserKey = u.UserKey
WHERE u.Item = @app AND du.AccountEnabled = 1 GROUP BY ISNULL(NULLIF(du.Department, N''), N'(no department)');", args),
            Db.QueryAsync<(string Agent, long N, int? AgentKey)>($@"
SELECT ag.AgentName, COUNT_BIG(*), CASE WHEN MIN(ag.AgentKey) = MAX(ag.AgentKey) THEN MIN(ag.AgentKey) END FROM bi.FactInteraction AS f {Ctx.Scope("f.UserKey")} JOIN dash.Agent AS ag ON ag.AgentKey = f.AgentKey
WHERE f.AppKey = @app AND f.DateKey BETWEEN @k0 AND @k1 AND ag.AgentSource <> N'(no agent)' GROUP BY ag.AgentName;", args));
        var buckets = Buckets();
        long n = tr.Sum(x => x.N);
        Kpis.Add(new("People who used it", Num(people), "in this app", Metric: "app-people"));
        Kpis.Add(new("Interactions", Num(n), people > 0 ? $"{n / (double)people:0.0} per person who used it; includes use by accounts since disabled" : null, Metric: "app-interactions"));
        Kpis.Add(new("Web searches", Pct(Ratio(tr.Sum(x => x.Web), n)), "of this app's interactions", Metric: "app-web-search-share"));
        Panels.Add(new("People using Copilot in it", Chart.Line(Labels(), [new Series("People", buckets.Select(b => (double?)tr.Where(x => x.Bucket == b.Key).Sum(x => x.People)).ToList(), 1)], Fmt.Count, "People by period"), TrendNote, "half", Term: "active-user"));

        Panels.Add(new("What Copilot read in it", Chart.Bars(types.OrderByDescending(t => t.N).Take(10).Select(t => new Bar(t.Type, t.N)).ToList(), Fmt.Count, "Resources by type"), "The resources Copilot read to answer in this app in the period, by type: the ten most read.", "half"));

        var shown = FoldSmall(depts, d => d.People, small => ("Smaller departments", small.Sum(x => x.People)), out _);
        Panels.Add(new("By department", Chart.Bars(shown.OrderByDescending(d => d.People).Take(15).Select(d => new Bar(d.Dept, d.People, (DepartmentCell(d.Dept) as Link)?.Href)).ToList(), Fmt.Count, "People by department"),
            $"Departments with fewer than {Ctx.MinGroupSize} people using it are combined.", "half", Term: "department"));
        Panels.Add(new("Agents used in it", Chart.Bars(agents.OrderByDescending(a => a.N).Take(10).Select(a => new Bar(a.Agent, a.N, a.AgentKey is { } ak ? Open(AgentDetailPath, $"agent={ak}") : null)).ToList(), Fmt.Count, "Agents in the app"),
            agents.Count == 0 ? "No agents ran in this app in the period." : "Interactions with each agent in this app in the period: the ten busiest.", "half", Term: "agents-in-use"));
    }
}
