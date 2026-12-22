using System.Net;
using CopilotInsights.Charts;
using CopilotInsights.Data;
using CopilotInsights.Infrastructure;
using Microsoft.AspNetCore.Html;

namespace CopilotInsights.Pages.Adoption
{
    /// <summary>Progress against the adoption targets an administrator set (Admin › Targets and assumptions).</summary>
    public sealed class TargetsModel(PageServices s, OpsReports reports) : InsightsPage(s)
    {
        public override string Title => "Targets";
        public override string Persona => "Adoption";
        public override bool UsesFilters => false;
        public override string Intro => "Each target against where it stood before it started, where it stands now (the last 30 days) and where a straight line to the target says it should be by now.";

        protected override async Task BuildAsync()
        {
            /* A target for part of the organization is shown to people who may see that part: the rule is in TargetsAsync
               which the Board pack, the data API and the digests share; it used to be here alone. */
            var mine = await reports.TargetsAsync(Ctx);
            if (mine.Count == 0)
            {
                Notice = await Db.ScalarAsync<int>("SELECT COUNT(*) FROM dash.Target;") == 0
                    ? "No targets yet. An administrator sets them in Admin › Targets and assumptions." : "No target covers the part of the organization you see.";
                return;
            }
            Kpis.Add(new("Targets set", Num(mine.Count), "for the part of the organization you see", Metric: "targets-set"));
            Kpis.Add(new("Met or on track", Num(mine.Count(t => t.Status is "Met" or "On track")), "at or ahead of where a straight line to the target says they should be", Metric: "targets-on-track"));
            Kpis.Add(new("Targets behind", Num(mine.Count(t => t.Status == "Behind")), null, mine.Any(t => t.Status == "Behind") ? "warn" : null, Term: "target", Metric: "targets-behind"));
            Kpis.Add(new("Targets missed", Num(mine.Count(t => t.Status == "Missed")), null, mine.Any(t => t.Status == "Missed") ? "crit" : null, Term: "target", Metric: "targets-missed"));
            string Unit(TargetRow t) => t.Metric == "ActivePeople" ? "" : "%";
            Panels.Add(new("Progress", Chart.Bars(mine.Select(t => new Bar($"{Label(t.Metric)}: {t.RootName ?? "Whole organization"}",
                t.TargetValue > 0 && t.Current is not null ? t.Current / (double)t.TargetValue : null,
                Note: $"{t.Current:#,0.#}{Unit(t)} of {t.TargetValue:#,0.#}{Unit(t)} by {t.DueDate:d MMM yyyy}; {t.Status}",
                Slot: t.Status switch { "Met" or "On track" => 3, "Behind" => 5, "Missed" => 6, _ => 1 })).ToList(), Fmt.Percent, "Progress to each target", 1),
                "How far each target has come: where it stands now, over its goal.", Term: "target"));
            var tb = new Table { Headers = ["Target", "For", "Before it started", "Now", "Should be by now", "Goal", "Due", "Status", "Note"], Numeric = new HashSet<int> { 2, 3, 4, 5 } };
            foreach (var t in mine)
                tb.Rows.Add([Label(t.Metric), For(t.RootName, t.RootUpn), Round(t.Baseline), Round(t.Current), Round(t.Expected), (double)t.TargetValue,
                             t.DueDate, new HtmlString($"<span class=\"status-{(t.Status is "Met" or "On track" ? "ok" : t.Status == "Behind" ? "warn" : t.Status == "Missed" ? "bad" : "warn")}\">{E(t.Status)}</span>"), t.Note]);
            CsvTable = tb;
            Panels.Add(new("Every target", tb.Render(), "People are accounts enabled today. Before it started: where the measure stood when the target was set. Should be by now: where a straight line from there to the goal would be today.", "full", CsvUrl()));
        }

        /// <summary>Whose part of the organization a target is for: the manager at its head, by name, opening their record; in privacy mode as text.</summary>
        object? For(string? name, string? upn) => upn is null ? name ?? "Whole organization" : PrivacyMode ? name ?? upn : PersonCell(name, upn);

        static double? Round(double? v) => v is null ? null : Math.Round(v.Value, 1);
        public static string Label(string metric) => metric switch { "Adoption" => "Adoption", "ActiveShare" => "Share of people active", _ => "People active" };
    }

    /// <summary>New license holders: how long from getting a license (or joining) to first using Copilot.</summary>
    public sealed class OnboardingModel(PageServices s) : InsightsPage(s)
    {
        public override string Title => "New license holders";
        public override string Persona => "Adoption";
        public override string Intro => "People licensed in the period, and people hired in it where Entra has a hire date: how many days until they first used Copilot, and how many have not yet.";

        static readonly string[] DeptHeaders = ["Department", "Licensed in the period", "Have used it", "Median days to first use"];

        static readonly (string Label, int Lo, int Hi)[] Bands = [("Within a week", 0, 7), ("8 to 30 days", 8, 30), ("31 to 90 days", 31, 90), ("Over 90 days", 91, int.MaxValue)];

        sealed class Row
        {
            public string Dept { get; set; } = "";
            public int? Days { get; set; }
        }

        protected override async Task BuildAsync()
        {
            /* The licensed and the hired are read side by side. */
            var hasHire = await Db.ScalarAsync<int>("SELECT CASE WHEN COL_LENGTH(N'audit.CopilotLicense', N'EmployeeHireDate') IS NULL THEN 0 ELSE 1 END") == 1;
            var licensedTask = Db.QueryAsync<Row>($@"
SELECT ISNULL(NULLIF(du.Department, N''), N'(no department)') AS Dept, CAST(du.LicensedSinceUtc AS DATE) AS Since, du.UserKey
INTO #c
FROM bi.DimUser AS du {Ctx.Scope("du.UserKey")}
WHERE EXISTS (SELECT 1 FROM bi.FactLicensedDay AS hl WHERE hl.UserKey = du.UserKey AND hl.DateKey = @k1) AND du.LicensedSinceUtc >= @d0 AND du.LicensedSinceUtc < DATEADD(DAY, 1, @d1) AND du.AccountEnabled = 1;   -- enabled today (3.1.3): not departed either
SELECT c.Dept, DATEDIFF(DAY, c.Since, MIN(d.[Date])) AS Days
FROM #c AS c
LEFT JOIN dash.UserDay AS ud ON ud.UserKey = c.UserKey AND ud.Interactions > 0 AND ud.DateKey >= CONVERT(INT, CONVERT(CHAR(8), c.Since, 112))
LEFT JOIN bi.DimDate AS d ON d.DateKey = ud.DateKey
GROUP BY c.UserKey, c.Dept, c.Since;", Ctx.Args());
            var hiredTask = !hasHire ? Task.FromResult(new List<Row>()) : Db.QueryAsync<Row>($@"
SELECT ISNULL(NULLIF(du.Department, N''), N'(no department)') AS Dept, cl.EmployeeHireDate AS Since, du.UserKey
INTO #h
FROM bi.DimUser AS du {Ctx.Scope("du.UserKey")}
JOIN audit.CopilotLicense AS cl ON cl.UserPrincipalName = du.UserPrincipalName
WHERE cl.EmployeeHireDate BETWEEN @d0 AND @d1 AND du.AccountEnabled = 1;
SELECT h.Dept, DATEDIFF(DAY, h.Since, MIN(d.[Date])) AS Days
FROM #h AS h
LEFT JOIN dash.UserDay AS ud ON ud.UserKey = h.UserKey AND ud.Interactions > 0 AND ud.DateKey >= CONVERT(INT, CONVERT(CHAR(8), h.Since, 112))
LEFT JOIN bi.DimDate AS d ON d.DateKey = ud.DateKey
GROUP BY h.UserKey, h.Dept, h.Since;", Ctx.Args());
            var (licensed, hired) = await Queries(licensedTask, hiredTask);

            if (licensed.Count == 0 && hired.Count == 0)
            {
                Notice = "Nobody was licensed or hired in the period.";
                /* The download still answers, with the headers and no rows: it was a 404 for a period with nobody in it. */
                CsvTable = new Table { Headers = DeptHeaders, Numeric = new HashSet<int> { 1, 2, 3 } };
                return;
            }
            var started = licensed.Where(r => r.Days is not null).Select(r => r.Days!.Value).OrderBy(d => d).ToList();
            Kpis.Add(new("Licensed in the period", Num(licensed.Count), null, Metric: "new-license-holders"));
            Kpis.Add(new("Have used it", Num(started.Count), licensed.Count > 0 ? Pct(Ratio(started.Count, licensed.Count)) : null, Metric: "new-holders-have-used-it"));
            Kpis.Add(new("Median days to first use", started.Count >= Ctx.MinGroupSize ? $"{started[started.Count / 2]}" : "—", "from the license", Metric: "median-days-to-first-use"));
            Kpis.Add(new("Not used yet", Num(licensed.Count - started.Count), null, licensed.Count - started.Count > 0 ? "warn" : null, Metric: "not-used-yet"));

            List<Bar> Dist(List<Row> rows) => Bands.Select(b => new Bar(b.Label, rows.Count(r => r.Days is int d && d >= b.Lo && d <= b.Hi), Slot: 3))
                .Append(new Bar("Not yet", rows.Count(r => r.Days is null), Slot: 5)).ToList();
            Panels.Add(new("From license to first use", Chart.Bars(Dist(licensed), Fmt.Count, "Days from license to first use"),
                "People licensed in the period, by how soon they first used Copilot. The Adoption role sees who has not started (Adoption › Not started).", "half", Term: "first-use"));
            if (hired.Count > 0)
                Panels.Add(new("From hire to first use", Chart.Bars(Dist(hired), Fmt.Count, "Days from hire to first use"),
                    "People whose hire date in Entra falls in the period. Entra's hire date is filled in by HR systems; where it is empty, nobody is counted here.", "half", Term: "first-use"));

            var depts = licensed.GroupBy(r => r.Dept).Select(g => (Name: g.Key, People: g.Count(), Started: g.Count(r => r.Days is not null),
                    Median: g.Where(r => r.Days is not null).Select(r => r.Days!.Value).OrderBy(d => d).ToList())).ToList();
            var shown = FoldSmall(depts.OrderByDescending(d => d.People), d => d.People,
                small => ("Smaller groups", small.Sum(d => d.People), small.Sum(d => d.Started), new List<int>()), out var folded);
            var tb = new Table { Headers = DeptHeaders, Numeric = new HashSet<int> { 1, 2, 3 } };
            foreach (var d in shown) tb.Rows.Add([DepartmentCell(d.Name), d.People, d.Started, d.Median.Count >= Ctx.MinGroupSize ? d.Median[d.Median.Count / 2] : null]);
            tb.KeepLast = folded > 0 ? 1 : 0;
            CsvTable = tb;
            Panels.Add(new("By department", tb.Render(), folded > 0 ? FoldNote(folded, "department") : null, "full", CsvUrl(), Term: "department"));
        }
    }

    /// <summary>Days when a department's use dropped or jumped against the same weekday in the weeks before.</summary>
    public sealed class AnomaliesModel(PageServices s, OpsData ops) : InsightsPage(s)
    {
        public override string Title => "Drops and spikes";
        public override string Persona => "Adoption";
        public override bool UsesFilters => false;
        public override string Intro => "Days in the last two weeks when a department's Copilot use was far from its usual level for that weekday (the average of the four weeks before). A drop often means an outage, a policy change or a holiday; a spike, a launch or a training session.";

        protected override async Task BuildAsync()
        {
            var drop = await S.Settings.IntAsync("AnomalyDropPercent", 50);
            var spike = await S.Settings.IntAsync("AnomalySpikePercent", 200);
            var series = await ops.DepartmentDaysAsync(Ctx.End.AddDays(-41), Ctx.End, Ctx.MinGroupSize, Ctx.Root);
            var found = Anomalies.Find(series, Ctx.End.AddDays(-13), drop, spike);
            Kpis.Add(new("Departments watched", Num(series.Count), $"with at least {Ctx.MinGroupSize} people", Term: "department", Metric: "departments-watched"));
            Kpis.Add(new("Drops in use", Num(found.Count(a => a.Kind == "Drop")), $"{drop}% or more below usual", found.Any(a => a.Kind == "Drop") ? "warn" : null, Metric: "drops-in-use"));
            Kpis.Add(new("Spikes in use", Num(found.Count(a => a.Kind == "Spike")), $"{spike}% or more above usual", Metric: "spikes-in-use"));
            var tb = new Table { Headers = ["Day", "Department", "Drop or spike", "Interactions", "Usual for the weekday", "Change"], Numeric = new HashSet<int> { 3, 4 }, EmptyText = "Nothing stood out in the last two weeks.", Terms = new Dictionary<string, string> { ["Drop or spike"] = "drop-or-spike" } };
            foreach (var a in found) tb.Rows.Add([a.Day, DepartmentCell(a.Unit), a.Kind, a.Value, Math.Round(a.Baseline), $"{a.Change:+0%;-0%}"]);
            CsvTable = tb;
            Panels.Add(new("Days that stood out", tb.Render(), $"The thresholds are set in Admin › Alerts and digests, which can also email them. Up to {Ctx.End:d MMM yyyy}.", "full", CsvUrl(), Term: "drop-or-spike"));
            var top = found.Select(a => a.Unit).Distinct().Take(8).ToList();
            if (top.Count > 0)
            {
                var days = Enumerable.Range(0, 42).Select(i => Ctx.End.AddDays(-41 + i)).ToList();
                var cells = new double?[top.Count, days.Count];
                for (var i = 0; i < top.Count; i++)
                    for (var j = 0; j < days.Count; j++)
                        cells[i, j] = series[top[i]].TryGetValue(days[j], out var v) ? v : null;
                Panels.Add(new("Six weeks of the departments that stood out", Chart.Heatmap(top, days.Select(d => d.ToString("d/M")).ToList(), cells, Fmt.Count, "Daily interactions by department", unit: "interactions", unitOne: "interaction"),
                    "Darker is busier. Weekends are usually light.", Term: "drop-or-spike"));
            }
        }
    }
}

namespace CopilotInsights.Pages.Leadership
{
    /// <summary>Estimated time saved and what it is worth, from the administrators' assumptions.</summary>
    public sealed class ValueModel(PageServices s, OpsReports reports) : InsightsPage(s)
    {
        public override string Title => "Value and time saved";
        public override string Persona => "Leadership";
        public override string Intro => "An estimate: interactions in each app times the minutes one saves, valued at an hourly cost. The minutes and the hourly cost are your organization's assumptions (Admin › Targets and assumptions); change them and every figure here follows.";

        protected override async Task BuildAsync()
        {
            var (v, t, months) = await Queries(reports.ValueAsync(Ctx), HttpContext.RequestServices.GetRequiredService<Metrics>().TotalsAsync(Ctx), reports.LicenseMonthsAsync(Ctx));
            var cur = await S.Settings.StringAsync("LicenseCurrency") ?? "USD";
            var price = decimal.TryParse(await S.Settings.StringAsync("LicenseMonthlyCost"), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var p) ? p : 30m;
            var hours = v.ByApp.Sum(x => x.Hours);
            var value = v.ByApp.Sum(x => x.Value);
            var whole = Licensing.Price.MonthsCharged(Ctx.Start, Ctx.End).Count > 0;
            var licenseCost = Licensing.Price.ForLicenseMonths(months, price);
            Kpis.Add(new("Time saved (estimate)", Num(hours), $"hours, at {v.DefaultMinutes:0.#} minutes an interaction unless set per app",
                Why: await WhyAsync($"Each app's interactions × the minutes one saves there ({v.DefaultMinutes:0.#} unless set for the app) ÷ 60.", "MinutesSavedDefault", "AppMinutes"), Metric: "time-saved"));
            Kpis.Add(new($"Estimated value ({cur})", Num((double)value), $"at {v.HourlyCost:#,0.##} {cur} an hour",
                Why: await WhyAsync($"Time saved ({hours:#,0} hours) × what an hour is worth ({v.HourlyCost:#,0.##} {cur}).", "MinutesSavedDefault", "AppMinutes", "HourlyCost"), Term: "estimated-value", Metric: "estimated-value"));
            Kpis.Add(new("Per person using Copilot", t.Active > 0 ? $"{hours / t.Active:0.#} h" : "—", "time saved in the period, per person with an account enabled today who used Copilot", Term: "time-saved", Metric: "time-saved-per-person"));
            Kpis.Add(new("Return on license cost", licenseCost > 0 ? $"{value / licenseCost:0.0}×" : "—", whole ? $"license cost in the period: {licenseCost:#,0} {cur}" : "choose 30 days or more",
                Why: await WhyAsync($"Estimated value ({value:#,0} {cur}) ÷ the license cost of the period: each calendar month the period charges, for everyone who held a license on at least one day of it, at the Copilot license price ({months:#,0} license-months × {price:#,0.##} {cur} = {licenseCost:#,0} {cur}). {(whole ? $"The period charges the calendar months whose last day falls inside it ({string.Join(", ", Licensing.Price.MonthsCharged(Ctx.Start, Ctx.End).Select(m => new DateTime(m / 100, m % 100, 1).ToString("MMM yyyy")))}), each whole." : "No month ends inside a period this short, so none is charged and no return is shown: choose 30 days or more.")}", "HourlyCost", "MinutesSavedDefault", "LicenseMonthlyCost"), Metric: "return-on-license-cost"));
            Panels.Add(new("Time saved by app", Chart.Bars(v.ByApp.Take(12).Select(a => new Bar(a.Name, a.Hours, Note: $"{a.Interactions:#,0} interactions")).ToList(), Fmt.Count, "Time saved by app, in hours"),
                "In hours. Set the minutes each app saves in Admin › Targets and assumptions.", "half", Term: "time-saved"));
            var shown = FoldSmall(v.ByDepartment, d => d.People, OpsReports.CombineValue, out var folded);
            var tb = new Table
            {
                Headers = ["Department", "People using Copilot", "Interactions", "Time saved (hours)", $"Estimated value ({cur})", "Time saved per person (hours)"], Numeric = new HashSet<int> { 1, 2, 3, 4, 5 },
                Terms = new Dictionary<string, string> { ["Time saved (hours)"] = "time-saved", [$"Estimated value ({cur})"] = "estimated-value", ["Time saved per person (hours)"] = "time-saved" },
            };
            foreach (var d in shown) tb.Rows.Add([DepartmentCell(d.Name), d.People, d.Interactions, Math.Round(d.Hours), Math.Round(d.Value), d.People > 0 ? Math.Round(d.Hours / d.People, 1) : null]);
            tb.KeepLast = folded > 0 ? 1 : 0;
            CsvTable = tb;
            Panels.Add(new("By department", tb.Render(), folded > 0 ? FoldNote(folded, "department") : null, "half", CsvUrl(), Term: "department"));
        }
    }
}

namespace CopilotInsights.Pages.Compliance
{
    /// <summary>The SharePoint and OneDrive sites Copilot draws answers from most, and how well they are labeled.</summary>
    public sealed class SitesModel(PageServices s) : InsightsPage(s)
    {
        public override string Title => "Oversharing hotspots";
        public override string Persona => "Compliance";
        public override string Intro => "Oversharing is content shared more widely than it should be, which Copilot then finds for anyone who has access. This page lists the SharePoint and OneDrive sites Copilot read from most, by how many people reached them through it, with how much of what it read carried a sensitivity label. A widely reached site with little labeled, or with confidential content, is where to check permissions first.";

        sealed class Row
        {
            public string Site { get; set; } = "";
            public bool IsPersonal { get; set; }
            public long Reads { get; set; }
            public int People { get; set; }
            public long Labeled { get; set; }
            public long Blocked { get; set; }
            public int? TopRank { get; set; }
            public string? TopLabel { get; set; }
        }

        protected override async Task BuildAsync()
        {
            /* People per site on their own, then the rest per site and label: a distinct count
               next to the other totals in one statement took 11 seconds for a year of 70 million reads. The people from the
               refresh's list of each person's last two days at each site (dash.SiteReader), one comparison a person: the
               distinct count over every resource read of the period took 15 seconds of processor for two years at 70,000
               people and asked for gigabytes of memory. */
            var rows = await Db.QueryAsync<Row>($@"
{(Ctx.ResourceTotals ? $@"SELECT r.SiteKey, COUNT(*) AS People
INTO #p
FROM dash.SiteReader AS r {Ctx.Scope("r.UserKey")}
WHERE {ReportContext.SiteRead("r")}
GROUP BY r.SiteKey;" : $@"SELECT f.SiteKey, COUNT(DISTINCT f.UserKey) AS People
INTO #p
FROM bi.FactAccessedResource AS f {Ctx.Scope("f.UserKey")}
WHERE f.DateKey BETWEEN @k0 AND @k1 AND f.SiteKey > 1
GROUP BY f.SiteKey;")}
WITH g AS (SELECT f.SiteKey, f.SensitivityLabelKey, COUNT_BIG(*) AS N, SUM(CAST(f.IsBlocked AS INT)) AS B
           FROM bi.FactAccessedResource AS f {Ctx.Scope("f.UserKey")}
           WHERE f.DateKey BETWEEN @k0 AND @k1 AND f.SiteKey > 1
           GROUP BY f.SiteKey, f.SensitivityLabelKey)
SELECT g.SiteKey, SUM(g.N) AS Reads, MAX(p.People) AS People,
       SUM(CASE WHEN g.SensitivityLabelKey > 1 THEN g.N ELSE 0 END) AS Labeled, SUM(g.B) AS Blocked,
       MAX(ISNULL(sl.Rank, CASE WHEN g.SensitivityLabelKey > 1 THEN 0 END)) AS TopRank
INTO #s
FROM g JOIN #p AS p ON p.SiteKey = g.SiteKey
LEFT JOIN bi.DimSensitivityLabel AS l ON l.SensitivityLabelKey = g.SensitivityLabelKey
LEFT JOIN dash.SensitivityLabel AS sl ON sl.LabelId = l.LabelId
GROUP BY g.SiteKey;
SELECT TOP (200) st.Site, st.IsPersonal, s.Reads, s.People, s.Labeled, s.Blocked, s.TopRank,
       (SELECT TOP (1) sl.Name FROM dash.SensitivityLabel AS sl WHERE sl.Rank = s.TopRank ORDER BY sl.Name) AS TopLabel
FROM #s AS s JOIN bi.DimSite AS st ON st.SiteKey = s.SiteKey
ORDER BY s.People DESC, s.Reads DESC;", Ctx.Args());
            if (rows.Count == 0) { Notice = "No site was read by Copilot in the period."; return; }
            var wide = rows.Where(r => r.People >= Ctx.MinGroupSize).ToList();
            Kpis.Add(new("Sites Copilot read from", Num(rows.Count), "SharePoint and OneDrive sites, the 200 reached by most people", Metric: "sites-copilot-read-from"));
            Kpis.Add(new("Reached by many people", Num(wide.Count), $"sites {Ctx.MinGroupSize} or more people reached through Copilot", Metric: "sites-reached-by-many"));
            Kpis.Add(new("Of those, mostly unlabeled", Num(wide.Count(r => r.Reads > 0 && r.Labeled < r.Reads * 0.1)), "under 10% of what was read carried a label",
                wide.Any(r => r.Reads > 0 && r.Labeled < r.Reads * 0.1) ? "warn" : null, Term: "sensitivity-label", Metric: "sites-mostly-unlabeled"));
            Kpis.Add(new("With blocked content", Num(rows.Count(r => r.Blocked > 0)), "sites with at least one blocked file", Term: "blocked-file", Metric: "sites-with-blocked-content"));
            /* A personal OneDrive's address names its owner: in privacy mode it is not shown. */
            string Site(Row r) => r.IsPersonal && PrivacyMode ? "OneDrive (personal site)" : r.Site;
            Panels.Add(new("The widest-reaching sites", Chart.Bars(wide.Take(15).Select(r => new Bar(Short(Site(r)), r.People,
                Note: $"{r.Reads:#,0} reads, {Pct(Ratio(r.Labeled, r.Reads))} labeled{(r.TopLabel is null ? "" : $", up to {r.TopLabel}")}", Slot: r.Labeled < r.Reads * 0.1 ? 5 : 1)).ToList(),
                Fmt.Count, "People reaching each site through Copilot"), "Orange: under 10% of what Copilot read there carried a label.", "half", Term: "site-reach"));
            var tb = new Table
            {
                Headers = ["Site", "A person's OneDrive", "People who reached it", "Times read", "Share labeled", "Most sensitive label", "Times blocked"], Numeric = new HashSet<int> { 2, 3, 5 },
                Terms = new Dictionary<string, string> { ["People who reached it"] = "site-reach", ["Share labeled"] = "sensitivity-label", ["Most sensitive label"] = "sensitivity-label", ["Times blocked"] = "blocked-file" },
            };
            foreach (var r in rows)
                tb.Rows.Add([Site(r), r.IsPersonal ? "Yes" : "", r.People < Ctx.MinGroupSize ? null : r.People, r.Reads, Pct(Ratio(r.Labeled, r.Reads)),
                             r.TopLabel ?? (r.TopRank is not null ? "(unnamed label)" : null), r.Blocked]);
            CsvTable = tb;
            Panels.Add(new("Every site (the 200 most reached)", tb.Render(),
                $"People are shown only where {Ctx.MinGroupSize} or more reached the site, and include accounts since disabled. Times read: resources Copilot read from the site. Name labels and set their order in Admin › Reference data." +
                (PrivacyMode ? " Privacy mode is on, so a personal OneDrive is not shown by its address, which names its owner." : ""), "full", CsvUrl(), Term: "site-reach"));
        }

        static string Short(string url) => url.Replace("https://", "");
    }
}

namespace CopilotInsights.Pages.Agents
{
    /// <summary>
    /// Every current agent, from the agent workbook, with its use in the period and a flag on those no one used.
    /// Without a workbook, every agent seen in the audit log: when first and last used, by how many people, named and owned or not.
    /// </summary>
    public sealed class InventoryModel(PageServices s) : AgentListPage(s)
    {
        public override string Title => "Agent inventory";
        public override bool UsesFilters => true;
        public override string Intro => "Every current agent, from the agent workbook, with its owner and whether it is shared or in production, and its use in the period from the audit log: an agent no one used is flagged. Show the shared agents, those not shared or those in production alone, the most used first. Without a workbook, every agent the audit log has shown. New agents raise an alert when that is switched on.";

        /* Agents not shared is the shared view's other half. Shared agents and Agents in production were pages of their own, the same list filtered: they are views of this
           one, and their old addresses arrive here (Program.cs). */
        string Show => Request.Query["show"].FirstOrDefault() switch { "shared" => "shared", "unshared" => "unshared", "production" => "production", _ => "all" } is var v && v != "all" && Off(v) ? "all" : v;
        /* A view turned off in Admin › Reports shown, by its address before 2.7.6 (HiddenReports.Parts). */
        bool Off(string view) => CopilotInsights.Pages.HiddenReports.Is(HiddenReports, "/agents/" + view);
        protected override string Where => Show switch { "shared" => Workbook.SharedSql + " = 1", "unshared" => Workbook.SharedSql + " = 0", "production" => "i.InProduction = 1", _ => "1 = 1" };
        protected override bool SharingColumns => Show == "shared";
        protected override bool ChannelColumn => Show == "production";
        protected override bool OffersMonth => true;
        protected override string? ShowParam => Show == "all" ? null : "show=" + Show;
        protected override string ShowTabs
        {
            get
            {
                /* The page's kept values hold the view chosen: each tab sets its own, the filters chosen stay. */
                var saved = Ctx.Kept;
                if (saved is { } k)
                {
                    var rest = string.Join("&", k.Query.Split('&').Where(p => !p.StartsWith("show=", StringComparison.Ordinal)));
                    Ctx.Kept = rest.Length > 0 ? (k.Path, rest) : null;
                }
                try
                {
                    return "<p class=\"sub\">Show: " + string.Join(" · ", new[] { ("all", "Every agent"), ("shared", "Shared agents"), ("unshared", "Agents not shared"), ("production", "In production") }.Where(x => x.Item1 == "all" || !Off(x.Item1)).Select(x =>
                        $"<a href=\"{E(Ctx.Url(Request.Path, extra: x.Item1 == "all" ? null : "show=" + x.Item1))}\"{(x.Item1 == Show ? " class=\"on\"" : "")}>{x.Item2}</a>")) + "</p>";
                }
                finally { Ctx.Kept = saved; }
            }
        }
        /// <summary>The page's filters, each a column of the workbook's sheet. To add one, add a line: new("env", "Environment type", "EnvironmentSku").</summary>
        protected override IReadOnlyList<WorkbookFilter> Filters =>
        [
            new("createdin", "Created in", "CreatedIn"),
        ];

        sealed class Row
        {
            public int AgentKey { get; set; }
            public string AgentName { get; set; } = "";
            public string AgentSource { get; set; } = "";
            public string? Owner { get; set; }
            public bool Named { get; set; }
            public DateTime FirstSeenUtc { get; set; }
            public DateTime? LastUsed { get; set; }
            public long Interactions { get; set; }
            public int People { get; set; }
        }

        protected override async Task BuildAsync()
        {
            var (title, note) = Show switch
            {
                "shared" => ("Shared agents", "Shared: the workbook counts at least one person or group who can view or edit the agent (ViewerUsers, ViewerGroups, EditorUsers, EditorGroups). The most used first."),
                "unshared" => ("Agents not shared", "Not shared: the workbook counts no viewer and no editor beyond the owner. The most used first. One that several people use is open to them another way, such as to everyone in the organization, which the workbook's counts do not say. " +
                                                    "Agents whose sharing the workbook does not record are left out."),
                "production" => ("Agents in production", "In production: listed on the workbook's AgentsInProd sheet."),
                _ => ("Every agent", "The agents the workbook lists: the current ones. An agent since deleted is on Agents in use, under the audit log's name."),
            };
            if (Show == "unshared" && await Workbook.HasAsync(Db))
            {
                /* Whether a workbook counts an agent's owner among its editors, it does not say: these are the ones it would hide. */
                var one = await Db.ScalarAsync<int>(@"
SELECT COUNT(*) FROM dash.AgentInventory AS i LEFT JOIN dash.AgentAlias AS al ON al.AgentKey = i.AgentKey
WHERE i.ViewerUsers = 0 AND i.ViewerGroups = 0 AND i.EditorUsers = 1 AND ISNULL(i.EditorGroups, 0) = 0
  AND (@root IS NULL OR EXISTS (SELECT 1 FROM dash.OrgClosure AS osc WHERE osc.AncestorUpn = @root AND osc.DescendantUpn = COALESCE(i.OwnerUpn, al.Owner)));", Ctx.Args());
                if (one > 0) note += $" {one:#,0} more {(one == 1 ? "agent has" : "agents have")} no viewer and one editor, who may be the owner if the workbook counts owners as editors: {(one == 1 ? "it is" : "they are")} under Shared agents.";
            }
            if (await BuildListAsync(title, note)) return;
            /* Each agent's use in the period from the totals the refresh keeps, as the workbook's list reads it
               (Workbook.AgentUseSql): it leaves out the "(none)" agent, which this list does not show either. */
            var rows = await Db.QueryAsync<Row>($@"{Workbook.AgentUseSql(Ctx)}
SELECT a.AgentKey, a.AgentName, a.AgentSource, a.Owner, CAST(CASE WHEN al.AgentKey IS NULL THEN 0 ELSE 1 END AS BIT) AS Named, a.FirstSeenUtc,
       (SELECT d.[Date] FROM bi.DimDate AS d WHERE d.DateKey = au.LastDateKey) AS LastUsed,
       ISNULL(u.N, 0) AS Interactions, ISNULL(u.People, 0) AS People
FROM dash.Agent AS a
LEFT JOIN dash.AgentAlias AS al ON al.AgentKey = a.AgentKey
LEFT JOIN dash.AgentUse AS au ON au.AgentKey = a.AgentKey
LEFT JOIN #u AS u ON u.AgentKey = a.AgentKey
WHERE a.AgentSource <> N'(no agent)' AND {Workbook.InScope(Ctx, "a.Owner", "a.AgentKey")}
ORDER BY a.FirstSeenUtc DESC;", Ctx.Args());
            Kpis.Add(new("Agents seen", Num(rows.Count), "every agent the audit log has shown in your part of the organization", Metric: "agents-seen"));
            Kpis.Add(new("New in the period", Num(rows.Count(r => r.FirstSeenUtc >= Ctx.Start)), "first seen in the audit log in the period", Metric: "new-agents"));
            Kpis.Add(new("Used in the period", Num(rows.Count(r => r.Interactions > 0)), "with at least one interaction in the period", Term: "agents-in-use", Metric: "agents-used"));
            Kpis.Add(new("Without an owner", Num(rows.Count(r => r.Owner is null)), "set one in Admin › Reference data", rows.Any(r => r.Owner is null) ? "warn" : null, Metric: "agents-without-reference-owner"));
            var bySource = rows.GroupBy(r => r.AgentSource).Select(g => new Bar(g.Key, g.Count(), Note: $"{g.Count(r => r.Interactions > 0)} used in the period")).OrderByDescending(b => b.Value).ToList();
            Panels.Add(new("By where they were built", Chart.Bars(bySource, Fmt.Count, "Agents by source"), null, "half"));
            var tb = new Table { Headers = ["Agent", "Built in", "Owner", "First used", "Last used", "People in the period", "Interactions in the period"], Numeric = new HashSet<int> { 5, 6 }, Terms = new Dictionary<string, string> { ["Owner"] = "agent-owner" } };
            var ownerName = await NamesAsync(rows.Select(r => r.Owner));   // Owners by name
            foreach (var r in rows)
                /* The name opens Agent detail, as on every other list of agents. */
                tb.Rows.Add([new Link(r.AgentName + (r.Named ? "" : " (unnamed)"), Ctx.Url("/agents/detail", extra: $"agent={r.AgentKey}")), r.AgentSource, OwnerCell(ownerName(r.Owner), r.Owner), r.FirstSeenUtc.Date, r.LastUsed,
                             r.People == 0 ? 0 : AtLeastMin(r.People), r.Interactions]);
            CsvTable = tb;
            Panels.Add(new("Every agent", tb.Render(), $"People are left out where fewer than {Ctx.MinGroupSize} used an agent; named users are on Agents › Agent detail for the Agents role.", "full", CsvUrl(), Term: "agents-in-use"));
        }
    }
}

namespace CopilotInsights.Pages.Enablement
{
    /// <summary>Whether training changed anything: attendees' use before and after, against colleagues who did not attend.</summary>
    public sealed class TrainingModel(PageServices s) : InsightsPage(s)
    {
        public override string Title => "Training effect";
        public override string Persona => "Enablement";
        public override bool UsesFilters => false;
        public override string Intro => "For each training session (Admin › Training records): attendees' active days and interactions in the 28 days before and the 28 days after, against people in the same departments who did not attend, over the same weeks. The difference between the two changes is the likely effect of the training.";

        sealed class Row
        {
            public string Session { get; set; } = "";
            public DateTime AttendedOn { get; set; }
            public int Attendees { get; set; }
            public double DaysBefore { get; set; }
            public double DaysAfter { get; set; }
            public double OthersBefore { get; set; }
            public double OthersAfter { get; set; }
            public int Others { get; set; }
        }

        protected override async Task BuildAsync()
        {
            var rows = await Db.QueryAsync<Row>($@"
/* Attendees and the sessions' dates, in the viewer's scope: accounts enabled today, as the colleagues are (3.1.3). */
SELECT t.Session, t.AttendedOn, u.UserKey, ISNULL(NULLIF(u.Department, N''), N'(no department)') AS Dept
INTO #a
FROM dash.TrainingAttendance AS t
JOIN bi.DimUser AS u ON u.UserPrincipalName = t.Upn AND u.AccountEnabled = 1 {Ctx.Scope("u.UserKey")}
WHERE t.AttendedOn <= DATEADD(DAY, -28, @d1);
/* Colleagues who did not attend that session: the same departments. */
SELECT DISTINCT s.Session, s.AttendedOn, u.UserKey
INTO #o
FROM (SELECT DISTINCT Session, AttendedOn, Dept FROM #a) AS s
JOIN bi.DimUser AS u ON ISNULL(NULLIF(u.Department, N''), N'(no department)') = s.Dept AND u.AccountEnabled = 1 {Ctx.Scope("u.UserKey")}
WHERE NOT EXISTS (SELECT 1 FROM #a AS x WHERE x.Session = s.Session AND x.AttendedOn = s.AttendedOn AND x.UserKey = u.UserKey);
/* Each person's active days in the 28 before and the 28 after, in one range join on the day's key (2.7.3): two
   subqueries a person, each turning every day's key into a date, took ten times as long for the same figures. */
WITH g AS (SELECT ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS Id, Session, AttendedOn, UserKey, Grp,
                  CONVERT(INT, CONVERT(CHAR(8), DATEADD(DAY, -28, AttendedOn), 112)) AS K0,
                  CONVERT(INT, CONVERT(CHAR(8), AttendedOn, 112)) AS K,
                  CONVERT(INT, CONVERT(CHAR(8), DATEADD(DAY, 28, AttendedOn), 112)) AS K1
           FROM (SELECT Session, AttendedOn, UserKey, 'a' AS Grp FROM #a UNION ALL SELECT Session, AttendedOn, UserKey, 'o' FROM #o) AS x),
win AS (SELECT g.Id, g.Session, g.AttendedOn, g.Grp,
               COUNT(CASE WHEN ud.DateKey < g.K THEN 1 END) AS B, COUNT(CASE WHEN ud.DateKey > g.K THEN 1 END) AS A
        FROM g LEFT JOIN dash.UserDay AS ud ON ud.UserKey = g.UserKey AND ud.Interactions > 0 AND ud.DateKey BETWEEN g.K0 AND g.K1
        GROUP BY g.Id, g.Session, g.AttendedOn, g.Grp)
SELECT Session, AttendedOn,
       COUNT(CASE WHEN Grp = 'a' THEN 1 END) AS Attendees,
       ISNULL(AVG(CASE WHEN Grp = 'a' THEN CAST(B AS FLOAT) END), 0) AS DaysBefore, ISNULL(AVG(CASE WHEN Grp = 'a' THEN CAST(A AS FLOAT) END), 0) AS DaysAfter,
       ISNULL(AVG(CASE WHEN Grp = 'o' THEN CAST(B AS FLOAT) END), 0) AS OthersBefore, ISNULL(AVG(CASE WHEN Grp = 'o' THEN CAST(A AS FLOAT) END), 0) AS OthersAfter,
       COUNT(CASE WHEN Grp = 'o' THEN 1 END) AS Others
FROM win
GROUP BY Session, AttendedOn
ORDER BY AttendedOn DESC;", Ctx.Args(), timeout: 300);
            var shown = rows.Where(r => r.Attendees >= Ctx.MinGroupSize).ToList();
            if (shown.Count == 0)
            {
                Notice = rows.Count == 0
                    ? "No training records yet with 28 days after them. An administrator uploads attendance in Admin › Training records."
                    : $"No training session had {Ctx.MinGroupSize} or more attendees you may see, so none is shown.";
                return;
            }
            var effect = shown.Select(r => (r.DaysAfter - r.DaysBefore) - (r.OthersAfter - r.OthersBefore)).ToList();
            Kpis.Add(new("Sessions measured", Num(shown.Count), "with 28 days after them and enough attendees you may see", Metric: "training-sessions-measured"));
            Kpis.Add(new("People trained", Num(shown.Sum(r => r.Attendees)), "attendees of the training sessions measured", Metric: "people-trained"));
            Kpis.Add(new("Average effect", $"{effect.Average():+0.0;-0.0} days", $"over the {shown.Count:#,0} training sessions measured", effect.Average() < 0 ? "warn" : null, Metric: "training-effect"));
            Panels.Add(new("Effect by training session", Chart.Bars(shown.Zip(effect).Select(x => new Bar($"{x.First.Session} ({x.First.AttendedOn:d MMM})", x.Second, Slot: x.Second >= 0 ? 3 : 5)).ToList(),
                Fmt.Decimal1, "Change in active days against colleagues"), "Colleagues: people in the same departments who did not attend.", "half", Term: "training-effect"));
            var tb = new Table
            {
                Headers = ["Training session", "Date", "Attendees", "Attendees' active days before", "Attendees' active days after", "Colleagues' active days before", "Colleagues' active days after", "Colleagues compared", "Effect (days)"],
                Numeric = new HashSet<int> { 2, 3, 4, 5, 6, 7, 8 },
                Terms = new Dictionary<string, string>
                {
                    ["Attendees' active days before"] = "active-day", ["Attendees' active days after"] = "active-day", ["Colleagues' active days before"] = "active-day",
                    ["Colleagues' active days after"] = "active-day", ["Effect (days)"] = "training-effect", ["Attendees"] = "people-trained",
                },
            };
            foreach (var (r, e) in shown.Zip(effect))
                tb.Rows.Add([r.Session, r.AttendedOn, r.Attendees, Math.Round(r.DaysBefore, 1), Math.Round(r.DaysAfter, 1), Math.Round(r.OthersBefore, 1), Math.Round(r.OthersAfter, 1), r.Others, Math.Round(e, 1)]);
            CsvTable = tb;
            Panels.Add(new("Every training session", tb.Render(), $"Active days before and after: the average active days per person in the 28 days before the training session and the 28 days after it, for the attendees and for colleagues in the same departments who did not attend. Colleagues compared: how many colleagues that is. People are accounts enabled today. Training sessions with fewer than {Ctx.MinGroupSize} attendees you may see are left out.", "full", CsvUrl(), Term: "training-session"));
        }
    }

    /// <summary>Suggested champions: each department's broadest, most regular users.</summary>
    public sealed class ChampionsModel(PageServices s) : InsightsPage(s)
    {
        public override string Title => "Champions";
        public override string Persona => "Enablement";
        public override string? RequiredRole => Roles.Enablement;
        public override string Intro => "The people in each department who use Copilot most regularly and most broadly, as candidates for a champions network: days active, apps used and sessions with a follow-up. Ask them; this only suggests.";

        sealed class Row
        {
            public string Dept { get; set; } = "";
            public string? DisplayName { get; set; }
            public string UserPrincipalName { get; set; } = "";
            public string? JobTitle { get; set; }
            public DateTime? LicensedSinceUtc { get; set; }
            public int Days { get; set; }
            public int Apps { get; set; }
            public long Interactions { get; set; }
            public double MultiTurnShare { get; set; }
            public int Rank { get; set; }
        }

        protected override async Task BuildAsync()
        {
            var per = Math.Clamp(await S.Settings.IntAsync("ChampionsPerDepartment", 3), 1, 20);
            var rows = await Db.QueryAsync<Row>($@"
SELECT pp.UserKey, pp.ActiveDays AS Days, CAST(pp.Interactions AS BIGINT) AS Interactions,
       pp.MostApps AS Apps, pp.MultiTurnSessions AS MT, pp.Sessions AS S
INTO #p
FROM {Ctx.PerPerson()} AS pp {Ctx.Scope("pp.UserKey")};   -- each person's sums over the period, from the totals the refresh keeps
WITH scored AS
(
    SELECT ISNULL(NULLIF(u.Department, N''), N'(no department)') AS Dept, u.DisplayName, u.UserPrincipalName, u.JobTitle, u.LicensedSinceUtc,
           p.Days, p.Apps, p.Interactions, CASE WHEN p.S > 0 THEN CAST(p.MT AS FLOAT) / p.S ELSE 0 END AS MultiTurnShare,
           ROW_NUMBER() OVER (PARTITION BY ISNULL(NULLIF(u.Department, N''), N'(no department)')
                              ORDER BY p.Days DESC, p.Apps DESC, CASE WHEN p.S > 0 THEN CAST(p.MT AS FLOAT) / p.S ELSE 0 END DESC, p.Interactions DESC) AS Rank
    FROM #p AS p JOIN bi.DimUser AS u ON u.UserKey = p.UserKey
    WHERE p.Days > 0 AND u.AccountEnabled = 1
)
SELECT * FROM scored WHERE Rank <= @per ORDER BY Dept, Rank;", Ctx.Args(new { per }));
            /* One department's candidates, or every department's (the default). */
            var (dept, picker) = DepartmentFilter(rows.Select(r => r.Dept));
            Panels.Add(new("Choose a department", picker, Term: "department"));
            if (dept is not null) rows = rows.Where(r => r.Dept == dept).ToList();
            Kpis.Add(new("Departments with candidates", Num(rows.Select(r => r.Dept).Distinct().Count()), "with at least one person who used Copilot in the period", Term: "champion", Metric: "departments-with-candidates"));
            Kpis.Add(new("Champion candidates", Num(rows.Count), $"up to {per} per department (Admin › Targets and assumptions)", Metric: "champion-candidates"));
            var tb = new Table { Tips = SinceTips, Headers = ["Department", "Rank", "Name", "Sign-in", "Job title", "Licensed since", "Days active", "Apps used (most in a day)", "Share of sessions with a follow-up", "Interactions"], Numeric = new HashSet<int> { 6, 7, 9 }, Terms = new Dictionary<string, string> { ["Apps used (most in a day)"] = "app" } };
            foreach (var r in rows) tb.Rows.Add([DepartmentCell(r.Dept), r.Rank, PersonCell(r.DisplayName, r.UserPrincipalName), r.UserPrincipalName, r.JobTitle, r.LicensedSinceUtc?.Date, r.Days, r.Apps, Pct(r.MultiTurnShare), r.Interactions]);
            CsvTable = tb;
            Panels.Add(new("Candidates by department", tb.Render(), "Ranked within each department by days active, then by apps used, then by the share of their sessions with a follow-up. Only accounts enabled today are suggested.", "full", CsvUrl(), Term: "champion"));
        }
    }
}
