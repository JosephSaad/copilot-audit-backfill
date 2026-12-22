using System.Net;
using CopilotInsights.Infrastructure;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc;

namespace CopilotInsights.Pages.Forecasting;

/// <summary>The recommendations, person by person: who to give a Copilot license, who to train, whose license to take back.</summary>
public sealed class ActionsModel(PageServices s) : InsightsPage(s)
{
    public override string Title => "Upgrade, train or revoke";
    public override string Persona => "Forecasting";
    public override string? RequiredRole => Roles.Licensing;
    public override string Intro => "Named recommendations: people without a license who used Copilot often in the last 30 days, to give a Copilot license; "
        + "license holders who barely used what the license gives in the last 30 days, to train; and licenses with no Premium use in the unused-after days (28 unless changed), to revoke.";

    public override string? OwnWindow => "the last 30 days; unused licenses by the unused-after days";
    public const int LightMax = 2;      // days of use in 30 with a license: train

    /*
        No use that needs the license in the unused window: the days from @inactiveKey (set in Admin › Targets and assumptions, Unused after; the same
        days Unused licenses counts) to @k1. Read from a.U, each person's Premium days over that window, which the
        activity CTE below carries beside the last 30 days' D, P and I.
    */
    public const string NoPremiumUse = "ISNULL(a.U, 0) = 0";
    /* Its opposite, for the train rule: a light user is one the revoke rule does not take, so nobody is on both lists. */
    public const string PremiumUse = "a.U > 0";

    /*
        a.D: days with any Copilot use in the last 30. a.P: days with use that needs the Premium license
        (Copilot inside an app, Copilot Chat in work mode, or work content read; dash.UserDay.PremiumUse, whose
        rule is bi.FactInteraction.UseKind's). Train and revoke look at a.P: a license used only for web Copilot
        Chat or agents, which need none, is a license not used.
    */
    public static readonly Dictionary<string, (string Label, string Where, string Action)> Kinds = new()
    {
        ["upgrade"] = ("Give a Copilot license", "lic.UserKey IS NULL AND a.D >= @heavyMin", "Give a Copilot license"),
        /* Train and revoke leave out the protected levels: everyone who reads Kinds, the page, its files, Swap, the counts, the digest and the API, does too. */
        ["train"] = ("Train", $"lic.UserKey IS NOT NULL AND a.P BETWEEN 1 AND {LightMax} AND {PremiumUse} AND {Data.ProtectedLevels.Not("du.UserPrincipalName")} AND {Data.CopilotSuites.NotOnlyInSuite("du.UserPrincipalName")}", "Train, then review"),
        /* Nor a Copilot held only through a suite (E7): it cannot be taken off alone. */
        ["revoke"] = ("Revoke", $"lic.UserKey IS NOT NULL AND {NoPremiumUse} AND (du.LicensedSinceUtc IS NULL OR du.LicensedSinceUtc <= DATEADD(DAY, -@unusedDays, @d1)) AND {Data.ProtectedLevels.Not("du.UserPrincipalName")} AND {Data.CopilotSuites.NotOnlyInSuite("du.UserPrincipalName")}", "Revoke"),
    };

    /// <summary>
    /// The 30-day activity CTE the rules read. Premium days come from dash.UserDay.PremiumUse once the rollups have
    /// been rebuilt with 2.3.0; before that (no premium use recorded at all) they fall back to any use, the 2.2 rule,
    /// so an upgrade never turns every license into a revocation.
    /// </summary>
    internal static async Task<string> ActivitySqlAsync(Db db, int k30, int k1)
    {
        var ready = await db.ScalarAsync<int>(@"SELECT CASE WHEN COL_LENGTH(N'dash.UserDay', N'PremiumUse') IS NOT NULL
    AND EXISTS (SELECT 1 FROM dash.UserDay WHERE DateKey BETWEEN @k30 AND @k1 AND PremiumUse > 0) THEN 1 ELSE 0 END;", new { k30, k1 }) == 1;
        var p = ready ? "COUNT(CASE WHEN ud.PremiumUse > 0 THEN 1 END)" : "COUNT(CASE WHEN ud.Interactions > 0 THEN 1 END)";
        return $@"a30 AS (SELECT ud.UserKey, COUNT(CASE WHEN ud.Interactions > 0 THEN 1 END) AS D, {p} AS P, SUM(ud.Interactions) AS I
           FROM dash.UserDay AS ud WHERE ud.DateKey BETWEEN @k30 AND @k1 GROUP BY ud.UserKey),
un AS (SELECT ud.UserKey, {p} AS P FROM dash.UserDay AS ud WHERE ud.DateKey BETWEEN @inactiveKey AND @k1 GROUP BY ud.UserKey),
a AS (SELECT COALESCE(a30.UserKey, un.UserKey) AS UserKey, ISNULL(a30.D, 0) AS D, ISNULL(a30.P, 0) AS P, ISNULL(a30.I, 0) AS I, ISNULL(un.P, 0) AS U
      FROM a30 FULL JOIN un ON un.UserKey = a30.UserKey)";
    }

    /// <summary>
    /// The same CTE for a context: each person's sums over the last 30 days as ReportContext.PerPerson reads them, from
    /// the totals the refresh keeps when it has them. The same days, Premium days and interactions, without summing every
    /// person's last 30 days on each visit. The query passes @k30 (the 30 days' first key) and @k1, as for the other.
    /// </summary>
    internal static async Task<string> ActivitySqlAsync(Db db, ReportContext c, int k30)
    {
        var k1 = c.EndKey;
        var ready = await db.ScalarAsync<int>(@"SELECT CASE WHEN COL_LENGTH(N'dash.UserDay', N'PremiumUse') IS NOT NULL
    AND EXISTS (SELECT 1 FROM dash.UserDay WHERE DateKey BETWEEN @k30 AND @k1 AND PremiumUse > 0) THEN 1 ELSE 0 END;", new { k30, k1 }) == 1;
        return $@"a30 AS (SELECT p.UserKey, p.ActiveDays AS D, {(ready ? "p.PremiumDays" : "p.ActiveDays")} AS P, p.Interactions AS I
           FROM {c.PerPerson(30, "@k30")} AS p),
un AS (SELECT p.UserKey, {(ready ? "p.PremiumDays" : "p.ActiveDays")} AS P FROM {c.PerPerson(c.InactiveDays, "@inactiveKey")} AS p),
a AS (SELECT COALESCE(a30.UserKey, un.UserKey) AS UserKey, ISNULL(a30.D, 0) AS D, ISNULL(a30.P, 0) AS P, ISNULL(a30.I, 0) AS I, ISNULL(un.P, 0) AS U
      FROM a30 FULL JOIN un ON un.UserKey = a30.UserKey)";
    }

    /// <summary>
    /// Whose account a list may name (3.1.3): upgrade and train are for people, so accounts enabled today only (a departed
    /// person has no AccountEnabled and is left out). Revoke reclaims a license, so it keeps everyone but the disabled, who
    /// are on Licenses on disabled accounts, as before.
    /// </summary>
    public static string Enabled(string kind) => kind == "revoke" ? "ISNULL(du.AccountEnabled, 1) = 1" : "du.AccountEnabled = 1";

    /*
        A page's people, their last day of use and the license type Copilot wrote into their latest record that names
        one. The last day is each person's from dash.UserActivity. The latest typed record is looked for on that day or
        after it first (for someone with no use on record, after the last day dash.UserDay holds), which the columnstore
        reads only those days of; only the people whose records there name no license type have their earlier records
        read. Read over every record of the page's people, it took 1 to 13 seconds at 160 million interactions.
    */
    const string DetailSql = @"
SELECT CAST(j.[value] AS INT) AS UserKey INTO #keys FROM OPENJSON(@keys) AS j;
SELECT k.UserKey, ua.LastActiveKey INTO #used FROM #keys AS k JOIN dash.UserActivity AS ua ON ua.UserKey = k.UserKey WHERE ua.LastActiveKey IS NOT NULL;
DECLARE @after INT = (SELECT MAX(DateKey) + 1 FROM dash.UserDay);
DECLARE @from INT = (SELECT ISNULL(MIN(LastActiveKey), @after) FROM #used);
SELECT f.UserKey, f.DateKey, f.LicenseTypeKey INTO #rec
FROM bi.FactInteraction AS f
JOIN (SELECT k.UserKey, ISNULL(u.LastActiveKey, @after) AS FromKey FROM #keys AS k LEFT JOIN #used AS u ON u.UserKey = k.UserKey) AS k
  ON k.UserKey = f.UserKey AND f.DateKey >= k.FromKey
WHERE f.LicenseTypeKey <> 1 AND f.DateKey >= @from
OPTION (RECOMPILE);
IF EXISTS (SELECT 1 FROM #used AS u WHERE NOT EXISTS (SELECT 1 FROM #rec AS r WHERE r.UserKey = u.UserKey))
    INSERT INTO #rec (UserKey, DateKey, LicenseTypeKey)
    SELECT f.UserKey, f.DateKey, f.LicenseTypeKey
    FROM bi.FactInteraction AS f
    JOIN #used AS u ON u.UserKey = f.UserKey AND f.DateKey < u.LastActiveKey
    WHERE f.LicenseTypeKey <> 1 AND NOT EXISTS (SELECT 1 FROM #rec AS r WHERE r.UserKey = u.UserKey);
SELECT k.UserKey, dl.[Date], dash.fnValueName(10, t.LicenseType)
FROM #keys AS k
LEFT JOIN #used AS u ON u.UserKey = k.UserKey
LEFT JOIN bi.DimDate AS dl ON dl.DateKey = u.LastActiveKey
OUTER APPLY (SELECT TOP (1) r.LicenseTypeKey FROM #rec AS r WHERE r.UserKey = k.UserKey ORDER BY r.DateKey DESC) AS rec
LEFT JOIN bi.DimLicenseType AS t ON t.LicenseTypeKey = rec.LicenseTypeKey;";

    /// <summary>
    /// The plan hint for a statement that writes a page's people into a temporary table from the totals the refresh
    /// keeps: PlanHints' own (built for a typical range for the whole organization, for the people asked for inside a
    /// part of it), and on one thread. Read from the totals, the people are a few hundred thousand rows; written into the
    /// table by several threads at once, they waited on each other: 9 to 23 seconds for under half a second of work.
    /// Summing the days instead (no totals for the window), the statement keeps PlanHints' hint alone.
    /// </summary>
    internal static string IntoHint(ReportContext c, int? choice = 30) =>
        !c.RolledDays.Contains(choice ?? c.Choice) ? "" : c.Root is null ? "OPTION (OPTIMIZE FOR UNKNOWN, MAXDOP 1)" : "OPTION (RECOMPILE, MAXDOP 1)";

    internal static async Task<bool> PremiumReadyAsync(Db db, int k30, int k1) => (await ActivitySqlAsync(db, k30, k1)).Contains("PremiumUse");

    static readonly Dictionary<string, string> Sorts = new()
    {
        ["strength"] = "Strength DESC, DisplayName", ["name"] = "DisplayName", ["dept"] = "Department, DisplayName", ["manager"] = "ManagerName, DisplayName",
        /* Bare column names: the page is read in this order from the people the rule picked (#b). */
        ["upn"] = "UserPrincipalName", ["days"] = "Days DESC, DisplayName, UserPrincipalName", ["premium"] = "PremiumDays DESC, DisplayName, UserPrincipalName",
        ["inter"] = "Interactions DESC, DisplayName, UserPrincipalName", ["since"] = SinceOrder("LicensedSinceUtc", "DisplayName, UserPrincipalName"),
    };
    /// <summary>The glossary terms of the columns counted over the last 30 days, whose headings say the days (Table.Terms).</summary>
    internal static readonly Dictionary<string, string> Last30Terms = new()
    {
        ["Days used, last 30 days"] = "active-day", ["Days of use, last 30 days"] = "active-day", ["Days with Premium use, last 30 days"] = "premium-use",
        ["Interactions, last 30 days"] = "interaction", ["Days on Copilot Chat, last 30 days"] = "copilot-chat", ["Days on free Copilot Chat, last 30 days"] = "copilot-chat",
    };
    static readonly Dictionary<string, string> SortLabels = new() { ["strength"] = "Strongest case first", ["name"] = "Name", ["dept"] = "Department", ["manager"] = "Manager" };

    sealed class Row
    {
        public int UserKey { get; set; }
        public string? DisplayName { get; set; }
        public string UserPrincipalName { get; set; } = "";
        public string? Department { get; set; }
        public string? ManagerName { get; set; }
        public string? ManagerUpn { get; set; }
        public int Days { get; set; }
        public int PremiumDays { get; set; }
        public int Interactions { get; set; }
        public DateTime? LastUsed { get; set; }
        public DateTime? LicensedSinceUtc { get; set; }
        public string? RecordedLicense { get; set; }
        public int Strength { get; set; }
    }

    /* Posted, with the anti-forgery token (see LicenseActions.Button): as links, any page a Licensing role holder
       opened could make an export, record it in their name and write it to the audit log. */
    public Task<IActionResult> OnPostBulkAsync() => ExportAsync(false);
    public Task<IActionResult> OnPostScriptAsync() => ExportAsync(true);

    async Task<IActionResult> ExportAsync(bool script)
    {
        if (!await PrepareAsync()) return Page();
        var kind = Request.Query["kind"].FirstOrDefault() is "revoke" ? "revoke" : "upgrade";
        var k30 = ReportContext.Key(Ctx.End.AddDays(-29));
        var upns = await Db.QueryAsync<string>($@"
WITH {await ActivitySqlAsync(Db, Ctx, k30)},
lic AS (SELECT UserKey FROM bi.FactLicensedDay WHERE DateKey = @k1)
SELECT du.UserPrincipalName
FROM bi.DimUser AS du {Ctx.Scope("du.UserKey")}
LEFT JOIN a ON a.UserKey = du.UserKey
LEFT JOIN lic ON lic.UserKey = du.UserKey
WHERE {Kinds[kind].Where} AND {Enabled(kind)}
ORDER BY du.UserPrincipalName;", Ctx.Args(new { k30 }));
        var skuId = (await HttpContext.RequestServices.GetRequiredService<CopilotInsights.Data.OpsData>().PoolAsync()).FirstOrDefault(p => p.IsCopilot)?.SkuId.ToString();
        var text = script
            ? CopilotInsights.Data.LicenseExport.Script(kind, upns, await S.Settings.StringAsync("LicenseGroupId"), skuId, Viewer.Upn ?? Viewer.WindowsName, DateTime.UtcNow)
            : CopilotInsights.Data.LicenseExport.BulkMembersCsv(upns);
        await CopilotInsights.Data.LicenseActions.RecordAsync(Db, kind, upns, Viewer.Upn ?? Viewer.WindowsName);
        await S.Audit.WriteAsync(Viewer, "Export", Request.Path, Ctx.ScopeLabel, $"{kind} {(script ? "script" : "bulk file")}: {upns.Count} people");
        var name = $"copilot-{(kind == "upgrade" ? "give-license" : kind)}-{DateTime.UtcNow:yyyyMMdd}";
        return File(CopilotInsights.Data.LicenseExport.FileBytes(text, script), script ? "text/plain" : "text/csv", script ? name + ".ps1" : name + ".csv");
    }

    protected override async Task BuildAsync()
    {
        var kind = Request.Query["kind"].FirstOrDefault() is { } k && Kinds.ContainsKey(k) ? k : "upgrade";
        var price = decimal.TryParse(await S.Settings.StringAsync("LicenseMonthlyCost"), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var p) ? p : 30m;
        var currency = await S.Settings.StringAsync("LicenseCurrency") ?? "USD";
        var pg = new Paging(Request, Sorts, "strength");
        var k30 = ReportContext.Key(Ctx.End.AddDays(-29));
        var premiumReady = await PremiumReadyAsync(Db, k30, Ctx.EndKey);
        /* The count is read on its own: taken from the page's first row, a page past the end (a stale link, a list
           that shrank) said 0 people at a cost of 0, with the empty-list text and no files to apply it. */
        var (count, rows) = await Db.QueryTwoAsync<int, Row>($@"
WITH {await ActivitySqlAsync(Db, Ctx, k30)},
lic AS (SELECT UserKey FROM bi.FactLicensedDay WHERE DateKey = @k1)
SELECT du.UserKey, du.DisplayName, du.UserPrincipalName, du.Department, du.ManagerName, du.ManagerUpn, ISNULL(a.D, 0) AS Days, ISNULL(a.P, 0) AS PremiumDays, ISNULL(a.I, 0) AS Interactions,
       du.LicensedSinceUtc,
       CASE WHEN @kind = 'upgrade' THEN ISNULL(a.D, 0) * 100000 + ISNULL(a.I, 0)
            WHEN @kind = 'train' THEN 100000 - ISNULL(a.I, 0)
            ELSE DATEDIFF(DAY, ISNULL(du.LicensedSinceUtc, @d1), @d1) END AS Strength
INTO #b
FROM bi.DimUser AS du {Ctx.Scope("du.UserKey")}
LEFT JOIN a ON a.UserKey = du.UserKey
LEFT JOIN lic ON lic.UserKey = du.UserKey
WHERE {Kinds[kind].Where}
  AND {Enabled(kind)}
  AND (@q IS NULL OR du.DisplayName LIKE @q OR du.UserPrincipalName LIKE @q OR du.Department LIKE @q)
{IntoHint(Ctx)};
SELECT COUNT(*) FROM #b;
SELECT b.* FROM #b AS b {pg.OrderAndPage()};", Ctx.Args(new { k30, kind, q = pg.Like }));
        pg.Total = count.Single();

        /* The detail only for the page shown, in one pass for all of them: last use, and the
           license the latest record reports. Looked up person by person, the interaction fact
           (a columnstore) was scanned once per row: 100 seconds a page at 40M interactions. */
        if (rows.Count > 0)
        {
            /* The people as one parameter, a JSON list. One parameter each was SQL Server's limit of 2,100 at
               about 1,050 people, twice named here: a page of 50 was fine, and the CSV of a longer list failed. */
            var keys = System.Text.Json.JsonSerializer.Serialize(rows.Select(r => r.UserKey));
            var detail = (await Db.QueryAsync<(int UserKey, DateTime? LastUsed, string? RecordedLicense)>(Ctx.Rollups ? DetailSql : @"
SELECT CAST(j.[value] AS INT) AS UserKey INTO #keys FROM OPENJSON(@keys) AS j;
WITH used AS (SELECT x.UserKey, MAX(x.DateKey) AS DateKey FROM dash.UserDay AS x WHERE x.UserKey IN (SELECT UserKey FROM #keys) AND x.Interactions > 0 GROUP BY x.UserKey),
rec AS (SELECT f.UserKey, f.LicenseTypeKey, ROW_NUMBER() OVER (PARTITION BY f.UserKey ORDER BY f.DateKey DESC) AS n
        FROM bi.FactInteraction AS f WHERE f.UserKey IN (SELECT UserKey FROM #keys) AND f.LicenseTypeKey <> 1)
SELECT k.UserKey, dl.[Date], dash.fnValueName(10, t.LicenseType)
FROM (SELECT DISTINCT UserKey FROM (SELECT UserKey FROM used UNION ALL SELECT UserKey FROM rec WHERE n = 1) AS u) AS k
LEFT JOIN used ON used.UserKey = k.UserKey
LEFT JOIN bi.DimDate AS dl ON dl.DateKey = used.DateKey
LEFT JOIN rec ON rec.UserKey = k.UserKey AND rec.n = 1
LEFT JOIN bi.DimLicenseType AS t ON t.LicenseTypeKey = rec.LicenseTypeKey;", new { keys })).ToDictionary(d => d.UserKey);
            foreach (var r in rows)
                if (detail.TryGetValue(r.UserKey, out var d)) { r.LastUsed = d.LastUsed; r.RecordedLicense = d.RecordedLicense; }
        }

        var t = new Table
        {
            Tips = SinceTips, Headers = ["Name", "Sign-in", "Department", "Manager", "Recommendation", "Days used, last 30 days", "Days with Premium use, last 30 days", "Interactions, last 30 days", "Last used", "Licensed since", "License type Copilot recorded", "Why"],
            Terms = Last30Terms,
            Numeric = new HashSet<int> { 5, 6, 7 },
            EmptyText = pg.Total == 0 ? "No one fits this recommendation." : $"Nobody on this page: the list ends on page {pg.Pages:#,0}.",
            /* Last used and the recorded license are looked up after the page query, so they do not sort. */
            Server = new(pg, Request, ["name", "upn", "dept", "manager", null, "days", "premium", "inter", null, "since", null, null], new HashSet<int> { 5, 6, 7 }),
        };
        foreach (var r in rows)
        {
            var why = kind switch
            {
                "upgrade" => $"Used Copilot on {r.Days} of the last 30 days, all without a license",
                "train" => r.Days > r.PremiumDays
                    ? $"Licensed; used Premium features on {r.PremiumDays} day{(r.PremiumDays == 1 ? "" : "s")} in 30 (Copilot Chat on {r.Days - r.PremiumDays} more)"
                    : $"Licensed, but used Copilot on {r.Days} day{(r.Days == 1 ? "" : "s")} in 30",
                _ => r.Days > 0
                    ? $"No licensed use in the records: {r.Days} day{(r.Days == 1 ? "" : "s")} in 30 of web Copilot Chat or agents only"
                    : r.LastUsed is null
                    ? "Licensed" + (r.LicensedSinceUtc is null ? "" : $" {(Ctx.End - r.LicensedSinceUtc.Value.Date).Days} days ago") + " and never used"
                    : $"No use for {(Ctx.End - r.LastUsed.Value.Date).Days} days",
            };
            t.Rows.Add([PersonCell(r.DisplayName, r.UserPrincipalName), r.UserPrincipalName, r.Department, r.ManagerName is null ? null : PersonCell(r.ManagerName, r.ManagerUpn), Kinds[kind].Action, r.Days, r.PremiumDays, r.Interactions, r.LastUsed, r.LicensedSinceUtc?.Date, r.RecordedLicense, why]);
        }
        CsvTable = t;

        var effect = kind switch
        {
            "upgrade" => $"a cost of {pg.Total * price:#,0} {currency} a month as new licenses; none for those given licenses reclaimed from others",
            "revoke" => $"a possible saving of {pg.Total * price:#,0} {currency} a month: no Premium use in {Ctx.InactiveDays} days",
            _ => "no change in cost; review again in 30 days",
        };
        Kpis.Add(new(Kinds[kind].Label, Num(pg.Total), $"people: {effect}", kind == "revoke" && pg.Total > 0 ? "crit" : null, Metric: kind switch { "revoke" => "licenses-to-revoke", "upgrade" => "heavy-users-without-license", _ => "license-holders-to-train" }));
        var tabs = string.Join(" · ", Kinds.Select(kv =>
            $"<a href=\"{WebUtility.HtmlEncode(Ctx.Url(Request.Path, extra: "kind=" + kv.Key))}\"{(kv.Key == kind ? " class=\"on\"" : "")}>{kv.Value.Label}</a>"));
        var rule = kind switch
        {
            "upgrade" => $"A heavy user with no license: no Copilot license held on {Ctx.End:d MMM yyyy}, an account enabled today, and Copilot used on {Ctx.HeavyDays} or more of the last 30 days, all of it without a license (set in Admin › Targets and assumptions, Heavy user; the same rule as Demand for licenses and the renewal figure).",
            "train" => $"A Copilot license whose Premium features (Copilot in Word, Excel, PowerPoint, Outlook or Teams, Copilot Chat in work mode, or work content read) were used on only 1 to {LightMax} days in the last 30: a short session or a champion usually changes that. Review again after 30 days.",
            _ => $"A Copilot license held for at least {Ctx.InactiveDays} days with no Premium use in the last {Ctx.InactiveDays} (set in Admin › Targets and assumptions, Unused after; the same days Unused licenses counts): no record shows Copilot in an app, Copilot Chat in work mode, or work content read. Web Copilot Chat and agents need no license, so they do not count. Offer training first if the role needs Copilot; otherwise revoke and reassign.",
        };
        /* Upgrade and revoke change a license: offer them as files an administrator applies. The dashboard changes nothing. */
        var exports = kind == "train" || pg.Total == 0 ? "" :
            $"<div class=\"sub\">Apply it: {CopilotInsights.Data.LicenseActions.Button(Ctx, Request.Path, $"kind={kind}&handler=bulk", Token(), TenantQuery, $"Entra bulk {(kind == "upgrade" ? "add" : "remove")} members file")} · " +
            $"{CopilotInsights.Data.LicenseActions.Button(Ctx, Request.Path, $"kind={kind}&handler=script", Token(), TenantQuery, "PowerShell script")} for a license administrator to review and run " +
            $"({(await S.Settings.StringAsync("LicenseGroupId") is null ? "assigns the license directly; set a licensing group in Admin › Targets and assumptions to use group membership instead" : "through the licensing group")}).</div>";
        if (!premiumReady && kind != "upgrade")
            Notice = "Use of Premium features is not yet told apart from free Copilot Chat here, so the train and revoke lists count any use. An administrator separates them by rebuilding the dashboard once (Admin › Health, Rebuild every day).";
        Panels.Add(new("People", new HtmlString($"<p class=\"sub\">Recommendation: {tabs}</p><p class=\"sub\">{WebUtility.HtmlEncode(rule)}</p>" + (kind == "upgrade" ? "" : await ProtectedNoteAsync()) + exports + pg.Controls(Request, SortLabels).Value + t.Render().Value),
            "License type Copilot recorded: what Copilot itself wrote into the person's latest interaction record (Premium for a Copilot license, or Starter for Copilot Chat without a license). " +
            "Give a Copilot license and train list accounts enabled today only; revoke also lists accounts gone from the directory, whose licenses are still paid for. Disabled accounts are on Licenses on disabled accounts.", "full", CsvUrl()));
    }
}
