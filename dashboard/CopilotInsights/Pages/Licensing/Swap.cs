using System.Globalization;
using System.Net;
using CopilotInsights.Infrastructure;
using CopilotInsights.Pages.Forecasting;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc;

namespace CopilotInsights.Pages.Licensing;

/// <summary>
/// Idle licenses paired with the people who want one: each license the revoke rule would take back
/// goes to someone the upgrade rule would license, in the same department (or division, or anywhere in
/// scope), so the seat is reassigned rather than a new one bought. The rules are Upgrade, train or revoke's.
/// </summary>
public sealed class SwapModel(PageServices s) : InsightsPage(s)
{
    public override string Title => "Swap list";
    public override string Persona => "Licensing";
    public override string? RequiredRole => Roles.Licensing;
    public override string? OwnWindow => "the last 30 days; unused licenses by the unused-after days";
    public override string Intro => "Copilot licenses with no Premium use in the unused-after days, each paired with someone without a license who uses Copilot often, in the same part of the organization: take the license from the first, give it to the second, and no new license is bought.";

    internal static readonly Dictionary<string, (string Label, string Sql)> Within = new()
    {
        ["department"] = ("Same department", "ISNULL(NULLIF(du.Department, N''), N'(no department)')"),
        ["division"] = ("Same division", "ISNULL(NULLIF(du.Division, N''), N'(no division)')"),
        ["any"] = ("Anywhere", "N'(anywhere)'"),
    };

    sealed class Pair
    {
        public string Unit { get; set; } = "";
        public string? GiveName { get; set; }
        public string GiveUpn { get; set; } = "";
        public int GiveDays { get; set; }
        public DateTime? GiveLast { get; set; }
        public DateTime? GiveSince { get; set; }
        public string? TakeName { get; set; }
        public string? TakeUpn { get; set; }
        public int? TakeDays { get; set; }
        public int? TakeInteractions { get; set; }
        public string? TakeManager { get; set; }
        public string? TakeManagerUpn { get; set; }
    }

    sealed class Counts
    {
        public int Idle { get; set; }
        public int Wanting { get; set; }
        public int Swaps { get; set; }
    }

    /// <summary>Every idle license and every person wanting one, each numbered within their unit; pairs share a number.</summary>
    async Task<string> SidesSqlAsync(string within, int k30) => $@"
WITH {await ActionsModel.ActivitySqlAsync(Db, Ctx, k30)},
lic AS (SELECT UserKey FROM bi.FactLicensedDay WHERE DateKey = @k1),
g AS (SELECT {Within[within].Sql} AS Unit, du.UserKey, du.DisplayName, du.UserPrincipalName, du.LicensedSinceUtc, ISNULL(a.D, 0) AS D,
             ROW_NUMBER() OVER (PARTITION BY {Within[within].Sql} ORDER BY ISNULL(a.D, 0), ISNULL(a.I, 0), du.UserPrincipalName) AS N
      FROM bi.DimUser AS du {Ctx.Scope("du.UserKey")}
      JOIN lic ON lic.UserKey = du.UserKey
      LEFT JOIN a ON a.UserKey = du.UserKey
      WHERE {ActionsModel.Kinds["revoke"].Where} AND ISNULL(du.AccountEnabled, 1) = 1),
t AS (SELECT {Within[within].Sql} AS Unit, du.UserKey, du.DisplayName, du.UserPrincipalName, du.ManagerName, du.ManagerUpn, a.D, a.I,
             ROW_NUMBER() OVER (PARTITION BY {Within[within].Sql} ORDER BY a.D DESC, a.I DESC, du.UserPrincipalName) AS N
      FROM bi.DimUser AS du {Ctx.Scope("du.UserKey")}
      LEFT JOIN lic ON lic.UserKey = du.UserKey
      JOIN a ON a.UserKey = du.UserKey
      WHERE {ActionsModel.Kinds["upgrade"].Where} AND du.AccountEnabled = 1)";   // 3.1.3: given only to accounts enabled today

    /// <summary>
    /// Both sides in one read: the pairs, and each person on either side left over (a row with one side only),
    /// from which the figures are counted. Reading the sides a second time for the figures doubled the page's time.
    /// </summary>
    async Task<List<Pair>> SidesAsync(string within, int k30) => await Db.QueryAsync<Pair>($@"
{await SidesSqlAsync(within, k30)}
SELECT COALESCE(g.Unit, t.Unit) AS Unit, g.DisplayName AS GiveName, g.UserPrincipalName AS GiveUpn, g.D AS GiveDays, dl.[Date] AS GiveLast, g.LicensedSinceUtc AS GiveSince,
       t.DisplayName AS TakeName, t.UserPrincipalName AS TakeUpn, t.D AS TakeDays, t.I AS TakeInteractions, t.ManagerName AS TakeManager, t.ManagerUpn AS TakeManagerUpn
FROM g FULL JOIN t ON t.Unit = g.Unit AND t.N = g.N
OUTER APPLY ({(Ctx.Rollups
    ? "SELECT ua.LastActiveKey AS LastKey FROM dash.UserActivity AS ua WHERE g.UserKey IS NOT NULL AND t.UserKey IS NOT NULL AND ua.UserKey = g.UserKey"   // the last day of use, kept by the refresh
    : "SELECT MAX(ud.DateKey) AS LastKey FROM dash.UserDay AS ud WHERE g.UserKey IS NOT NULL AND t.UserKey IS NOT NULL AND ud.UserKey = g.UserKey AND ud.Interactions > 0")}) AS x
LEFT JOIN bi.DimDate AS dl ON dl.DateKey = x.LastKey
ORDER BY COALESCE(g.Unit, t.Unit), COALESCE(g.N, t.N);", Ctx.Args(new { k30 }), timeout: 300);

    static bool Gives(Pair p) => !string.IsNullOrEmpty(p.GiveUpn);
    static bool Takes(Pair p) => !string.IsNullOrEmpty(p.TakeUpn);

    async Task<List<Pair>> PairsAsync(string within, int k30) => (await SidesAsync(within, k30)).Where(p => Gives(p) && Takes(p)).ToList();

    string WithinOf() => Request.Query["within"].FirstOrDefault() is { } w && Within.ContainsKey(w) ? w : "department";

    protected override async Task BuildAsync()
    {
        var within = WithinOf();
        var k30 = ReportContext.Key(Ctx.End.AddDays(-29));
        var sides = await SidesAsync(within, k30);
        var pairs = sides.Where(p => Gives(p) && Takes(p)).ToList();
        var counts = new Counts { Idle = sides.Count(Gives), Wanting = sides.Count(Takes), Swaps = pairs.Count };

        var price = decimal.TryParse(await S.Settings.StringAsync("LicenseMonthlyCost"), NumberStyles.Number, CultureInfo.InvariantCulture, out var p) ? p : 30m;
        var cur = await S.Settings.StringAsync("LicenseCurrency") ?? "USD";
        /* Each swap is a row of the list below, for the same match. */
        Kpis.Add(new("Swaps possible", Num(counts.Swaps), $"matched within: {Within[within].Label.ToLowerInvariant()}",
            Href: counts.Swaps > 0 ? Ctx.Url(Request.Path, extra: $"within={within}") + "#p-pairs" : null, Metric: "swaps-possible"));
        Kpis.Add(new($"Possible saving a month ({cur})", Num((long)(counts.Swaps * price)), $"{counts.Swaps:#,0} licenses not bought, at {price:#,0.##} {cur} a month", Term: "possible-saving",
            Why: await WhyAsync($"Licenses with no Premium use handed to someone nearby who wants one ({counts.Swaps:#,0}) × the Copilot license price ({price:#,0.##} {cur}): licenses that need not be bought.", "LicenseMonthlyCost", "InactiveDays"), Metric: "swap-saving"));
        Kpis.Add(new("Licenses left with no taker", Num(counts.Idle - counts.Swaps), "nobody nearby wants one: revoke them (Upgrade, train or revoke)", Term: "revoke", Metric: "licenses-with-no-taker"));
        Kpis.Add(new("Still wanting a license", Num(counts.Wanting - counts.Swaps), "no license to take back nearby: a license to buy, or a wider match", Term: "give-a-copilot-license", Metric: "still-wanting-a-license"));

        var t = new Table
        {
            Tips = SinceTips, Headers = [within switch { "division" => "Division", "any" => "Scope", _ => "Department" },
                       "Take from", "Sign-in", "Licensed since", "Days used, last 30 days", "Last used",
                       "Give to", "Sign-in", "Manager", "Days used without a license, last 30 days", "Interactions, last 30 days"],
            Numeric = new HashSet<int> { 4, 9, 10 },
            Terms = new Dictionary<string, string>(Pages.Forecasting.ActionsModel.Last30Terms) { ["Take from"] = "revoke", ["Give to"] = "give-a-copilot-license", ["Days used without a license, last 30 days"] = "active-day" },
            EmptyText = "No license to take back and person wanting one share a unit: widen the match, or see Upgrade, train or revoke.",
        };
        foreach (var r in pairs)
            t.Rows.Add([r.Unit, PersonCell(r.GiveName, r.GiveUpn), r.GiveUpn, r.GiveSince?.Date, r.GiveDays, r.GiveLast is null ? "Never" : r.GiveLast.Value.Date,
                        PersonCell(r.TakeName, r.TakeUpn), r.TakeUpn, PersonCell(r.TakeManager, r.TakeManagerUpn), r.TakeDays, r.TakeInteractions]);
        CsvTable = t;

        var choices = string.Join(" · ", Within.Select(kv =>
            $"<a href=\"{WebUtility.HtmlEncode(Ctx.Url(Request.Path, extra: $"within={kv.Key}"))}\"{(kv.Key == within ? " class=\"on\"" : "")}>{kv.Value.Label}</a>"));
        string Link(string side, string handler, string text) =>
            CopilotInsights.Data.LicenseActions.Button(Ctx, Request.Path, $"within={within}&side={side}&handler={handler}", Token(), TenantQuery, text);
        var exports = pairs.Count == 0 ? "" :
            $"<div class=\"sub\">Apply it, in this order: 1. take the licenses back, {Link("take", "bulk", "Entra bulk remove members file")} · {Link("take", "script", "PowerShell script")}; " +
            $"2. give them out, {Link("give", "bulk", "Entra bulk add members file")} · {Link("give", "script", "PowerShell script")}. " +
            "Both are recorded, so License action outcomes shows whether each change happened.</div>";
        Panels.Add(new("Pairs", new HtmlString($"<p class=\"sub\">Match: {choices}</p>" + await ProtectedNoteAsync() + exports + t.Render().Value),
            $"Take from: a Copilot license held at least {Ctx.InactiveDays} days with no Premium use (Copilot in the apps, or over work content) in the last {Ctx.InactiveDays} days (the revoke rule, on the InactiveDays setting). " +
            $"Give to: no license, an account enabled today, and Copilot used on {Ctx.HeavyDays} or more of the last 30 days, all without a license (the Give a Copilot license rule: a heavy user). " +
            "Within each unit the least-used license goes to the keenest user; people on either side left over are in the figures above.", "full", CsvUrl(), Term: "swap"));
    }

    /* Posted, with the anti-forgery token (see LicenseActions.Button). */
    public Task<IActionResult> OnPostBulkAsync() => ExportAsync(false);
    public Task<IActionResult> OnPostScriptAsync() => ExportAsync(true);

    /* The files carry the matched pairs only: taking back a license with nobody to give it to is the revoke list's job. */
    async Task<IActionResult> ExportAsync(bool script)
    {
        if (!await PrepareAsync()) return Page();
        var take = Request.Query["side"].FirstOrDefault() != "give";
        var kind = take ? "revoke" : "upgrade";
        var pairs = await PairsAsync(WithinOf(), ReportContext.Key(Ctx.End.AddDays(-29)));
        var upns = pairs.Select(x => take ? x.GiveUpn : x.TakeUpn!).OrderBy(u => u, StringComparer.OrdinalIgnoreCase).ToList();
        var skuId = (await HttpContext.RequestServices.GetRequiredService<CopilotInsights.Data.OpsData>().PoolAsync()).FirstOrDefault(x => x.IsCopilot)?.SkuId.ToString();
        var text = script
            ? CopilotInsights.Data.LicenseExport.Script(kind, upns, await S.Settings.StringAsync("LicenseGroupId"), skuId, Viewer.Upn ?? Viewer.WindowsName, DateTime.UtcNow)
            : CopilotInsights.Data.LicenseExport.BulkMembersCsv(upns);
        await CopilotInsights.Data.LicenseActions.RecordAsync(Db, kind, upns, Viewer.Upn ?? Viewer.WindowsName);
        await S.Audit.WriteAsync(Viewer, "Export", Request.Path, Ctx.ScopeLabel, $"swap {(take ? "take back" : "give out")} {(script ? "script" : "bulk file")}: {upns.Count} people");
        var name = $"copilot-swap-{(take ? "take" : "give")}-{DateTime.UtcNow:yyyyMMdd}";
        return File(CopilotInsights.Data.LicenseExport.FileBytes(text, script), script ? "text/plain" : "text/csv", script ? name + ".ps1" : name + ".csv");
    }
}
