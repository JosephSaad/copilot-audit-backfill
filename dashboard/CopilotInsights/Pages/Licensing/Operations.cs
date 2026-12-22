using System.Globalization;
using System.Net;
using System.Text;
using CopilotInsights.Charts;
using CopilotInsights.Data;
using CopilotInsights.Infrastructure;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc;

namespace CopilotInsights.Pages.Licensing;

/// <summary>The license price and currency, from Admin › Targets and assumptions.</summary>
public static class Price
{
    public static async Task<(decimal Monthly, string Currency)> GetAsync(Settings s) =>
        (decimal.TryParse(await s.StringAsync("LicenseMonthlyCost"), NumberStyles.Number, CultureInfo.InvariantCulture, out var p) ? p : 30m,
         await s.StringAsync("LicenseCurrency") ?? "USD");

    /// <summary>
    /// What licenses cost for the days they were held (OpsReports.LicenseDaysAsync, a person a day), at a price a month: a
    /// month is a twelfth of a year (Value and time saved took a month for 30.4 days and the Board pack for 30, so the
    /// same licenses cost two amounts). It was today's licenses times the period's days, so a rollout during the
    /// period, or a period reaching back before the licenses, was charged in full: the return halved from 180 days to 365
    /// on the same value.
    /// </summary>
    public static decimal ForLicenseDays(long licenseDays, decimal monthly) => licenseDays * monthly * 12m / 365m;

    /// <summary>
    /// What licenses cost for the calendar months they were held (OpsReports.LicenseMonthsAsync, a person a month):
    /// each month at the monthly price, whole. It was the days held, each a 365th of a year, so a 30-day period cost 17.75
    /// a license at 18 and a 31-day one 18.35. A license held one day of a month now costs that month.
    /// </summary>
    public static decimal ForLicenseMonths(long licenseMonths, decimal monthly) => licenseMonths * monthly;

    /// <summary>
    /// The calendar months a period charges, as yyyymm: those whose last day falls inside it, so the last 30 days charge
    /// one month, not the two they touch, and the last 90 days three. A period with no month end in it (the last 7 days)
    /// charges none: a whole month against a week's value would cut the return fourfold. Pure, for the tests.
    /// </summary>
    public static List<int> MonthsCharged(DateTime start, DateTime end)
    {
        var months = new List<int>();
        for (var m = new DateTime(start.Year, start.Month, 1); m <= end; m = m.AddMonths(1))
        {
            var last = m.AddMonths(1).AddDays(-1);
            if (last >= start.Date && last <= end.Date) months.Add(m.Year * 100 + m.Month);
        }
        return months;
    }
}

/// <summary>Seats bought against seats assigned against seats used: the renewal question.</summary>
public sealed class PoolModel(PageServices s, OpsData ops, Metrics metrics) : InsightsPage(s)
{
    /* The whole tenant's figures: only for a viewer who sees the whole organization (levels 1 and 2, the Organization or Ad hoc reporting role, or Licensing granted for the whole company). */
    public override bool NeedsWholeOrganization => true;
    public override string Title => "License pool";
    public override string Persona => "Licensing";
    /// <summary>The tenant's seats, whatever part of the organization is picked: the use beside them is the tenant's too.</summary>
    public override bool UsesTeam => false;
    /// <summary>No filter bar: the seats are the tenant's as they stand, which no period or part of the organization changes.</summary>
    public override bool UsesFilters => false;
    public override string Intro => "Copilot add-on licenses bought, from the tenant's subscriptions, read from Microsoft 365 each night: how many are bought, assigned and used. A license bought but not assigned is paid for and used by nobody; a license assigned but not used is on Unused licenses.";

    protected override async Task BuildAsync()
    {
        var pool = await ops.PoolAsync();
        if (pool.Count == 0)
        {
            Notice = "No license pool has been loaded yet. The license tool writes it each night; an administrator can run it now (tools\\Update-CopilotAuditEnrichment.ps1).";
            return;
        }
        var (price, cur) = await Price.GetAsync(S.Settings);
        var copilot = pool.Where(p => p.IsCopilot).ToList();
        int bought = copilot.Sum(p => p.Bought), assigned = copilot.Sum(p => p.Consumed);
        /* The use set against the tenant's seats is the tenant's (see OpsReports.Tenant). */
        var tc = OpsReports.Tenant(Ctx);
        /* Those who hold Copilot only inside a suite (E7) are not the add-on's seats: their use is left out too. Their
           licensed use in the 30 days is read from each person's sums where the refresh keeps them for this day. */
        var licensedUse = tc.RolledDays.Contains(tc.Choice)
            ? $"EXISTS (SELECT 1 FROM {tc.PerPerson()} AS p WHERE p.UserKey = ld.UserKey AND p.LicensedUse > 0)"
            : "EXISTS (SELECT 1 FROM dash.UserDay AS ud WHERE ud.UserKey = ld.UserKey AND ud.DateKey BETWEEN @k0 AND @k1 AND ud.LicensedUse > 0)";
        /* The two reads do not depend on each other, each on its own connection: started together. */
        var (t, inSuite) = await Queries(metrics.TotalsAsync(tc), Db.ScalarAsync<int>($@"
SELECT COUNT(*) FROM bi.FactLicensedDay AS ld JOIN bi.DimUser AS du ON du.UserKey = ld.UserKey
WHERE ld.DateKey = @k1 AND du.AccountEnabled = 1   -- as Totals.ActiveLicensed counts them
  AND {CopilotInsights.Data.CopilotSuites.OnlyInSuite("du.UserPrincipalName")}
  AND {licensedUse};", tc.Args()));
        t.ActiveLicensed = Math.Max(0, t.ActiveLicensed - inSuite);
        Kpis.Add(new("Copilot licenses bought", Num(bought), $"{copilot.Sum(p => p.Warning):#,0} expired, still usable", Metric: "copilot-licenses-bought"));
        Kpis.Add(new("Licenses assigned", Num(assigned), bought > 0 ? $"{Pct(Ratio(assigned, bought))} of those bought" : null,
            bought > 0 && assigned >= bought * (await S.Settings.IntAsync("PoolWarnPercent", 95)) / 100.0 ? "warn" : null, Metric: "licenses-assigned"));
        /* The seats kept unassigned on purpose, for joiners and moves, are not idle money. */
        var sparePct = decimal.TryParse(await S.Settings.StringAsync("SpareSeatPercent"), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var sp) ? sp : 10m;
        var spare = CopilotInsights.Data.CostRules.Spare(bought, sparePct);
        var beyond = Math.Max(0, bought - assigned - spare);
        Kpis.Add(new("Bought, not assigned", Num(bought - assigned), beyond > 0 ? $"{beyond * price:#,0} {cur} a month beyond the {spare:#,0} kept spare" : $"within the {spare:#,0} kept spare ({sparePct:0.##}%)",
            Why: await WhyAsync($"Licenses bought less licenses assigned ({bought:#,0} − {assigned:#,0}); of them, {spare:#,0} ({sparePct:0.##}% of those bought) are kept spare on purpose. Beyond that, each at the Copilot license price ({price:#,0.##} {cur} a month).", "LicenseMonthlyCost", "SpareSeatPercent"), Metric: "bought-not-assigned"));
        Kpis.Add(new("Used in the last 30 days", Num(t.ActiveLicensed), assigned > 0 ? $"{Pct(Ratio(t.ActiveLicensed, assigned))} of those assigned; enabled accounts only" : "enabled accounts only", Term: "fixed-window", Metric: "holders-used-last-30-days"));

        Panels.Add(new("Where the licenses are", Chart.Bars(
        [
            new("Assigned and used (30 days)", t.ActiveLicensed, Slot: 3),
            new("Assigned, not used", Math.Max(0, assigned - t.ActiveLicensed), Href: Viewer.Has(Roles.Licensing) ? "/licensing/unused" : null, Slot: 5),
            new("Bought, not assigned", Math.Max(0, bought - assigned), Slot: 1),
        ], Fmt.Count, "Copilot licenses by state"), Term: "assigned", Size: "half", Sub: "Used: the holder's account is enabled today, they held a license on the last of the 30 days, and they used Copilot while licensed. A license on a disabled account counts as not used. People who have Copilot only through a suite take no add-on license and are left out."));

        var days = await Db.QueryAsync<(DateTime Day, int Bought, int Assigned)>(@"
SELECT SnapshotDate, SUM(Enabled + Warning), SUM(Consumed) FROM audit.LicenseSkuDay
WHERE IsCopilot = 1 AND SnapshotDate BETWEEN @d0 AND @d1
  AND SkuId NOT IN (SELECT SkuId FROM @suites)   -- 2.6.6: a suite with Copilot inside (E7) is not the add-on's seats
GROUP BY SnapshotDate ORDER BY SnapshotDate;".Replace("@suites", pool.Any(p => p.IsSuite) ? $"(VALUES {string.Join(", ", pool.Where(p => p.IsSuite).Select(p => $"(CAST('{p.SkuId}' AS UNIQUEIDENTIFIER))"))}) AS st (SkuId)" : "(SELECT CAST(NULL AS UNIQUEIDENTIFIER)) AS st (SkuId) WHERE 1 = 0"), Ctx.Args());
        if (days.Count > 1)
            Panels.Add(new("Bought and assigned over time", Chart.Line(days.Select(d => d.Day.ToString("d MMM")).ToList(),
                [new Series("Bought", days.Select(d => (double?)d.Bought).ToList(), 1), new Series("Assigned", days.Select(d => (double?)d.Assigned).ToList(), 3)],
                Fmt.Count, "Copilot licenses bought and assigned"), "One point per night the license tool ran.", "half", Term: "bought"));

        var names = await SkuNames.LoadAsync(Db);   // Product names, the part number beside them
        var tb = new Table { Zone = Zone, Headers = ["License", "Part number", "Copilot", "Bought", "Assigned", "Available", "Expired, still usable", "Suspended", "Last read (UTC)"], Numeric = new HashSet<int> { 3, 4, 5, 6, 7 },
            Terms = new Dictionary<string, string> { ["Bought"] = Glossary.None, ["Assigned"] = Glossary.None } };   // every product, not only Copilot
        foreach (var p in pool) tb.Rows.Add([names.Name(p.SkuPartNumber), p.SkuPartNumber, p.IsCopilot ? "Yes" : p.IsSuite ? "Inside the suite" : "", p.Bought, p.Consumed, p.Available, p.Warning, p.Suspended, p.CapturedUtc]);
        CsvTable = tb;
        Panels.Add(new("Every subscription in the tenant", tb.Render(), $"Copilot products' part numbers and ids, which the license export script uses: {string.Join(", ", copilot.Select(p => $"{p.SkuPartNumber} {p.SkuId}"))}.", "full", CsvUrl()));
    }
}

/// <summary>What Copilot costs each department, and how much of it is unused.</summary>
public sealed class ChargebackModel(PageServices s, Metrics metrics) : InsightsPage(s)
{
    public override string Title => "Chargeback";
    public override string Persona => "Licensing";
    public override string Intro => "A group here is a value of a directory attribute (department, division, company, country, office or employee type), not a line of business: that is Copilot Seat Management's funding owner and its tracking group. The monthly cost of the Copilot licenses each group holds, how much of it is on licenses used in the period, and the cost per person using Copilot: for allocating the licenses' monthly run rate to budgets.";

    static readonly string[] By = ["Department", "Division", "Company", "Country", "Office", "EmployeeType"];
    /* The attribute's name in words, not the directory's column name. */
    static string Said(string by) => by == "EmployeeType" ? "Employee type" : by;

    protected override async Task BuildAsync()
    {
        var by = Request.Query["by"].FirstOrDefault() is { } b && By.Contains(b) ? b : "Department";
        var (price, cur) = await Price.GetAsync(S.Settings);
        var heldTask = Db.ScalarAsync<int>($"SELECT COUNT(*) FROM bi.FactLicensedDay AS ld {Ctx.Scope("ld.UserKey")} WHERE ld.DateKey = @k1;", Ctx.Args());
        var rows = Groups.Fold(this, await metrics.ByAttributeAsync(Ctx, by), Ctx.MinGroupSize, out var folded);
        var licensed = rows.Sum(r => r.Licensed);
        var used = rows.Sum(r => r.ActiveLicensed);
        /* The groups are the accounts enabled today; a license on a disabled or missing account is paid
           for and charged to no group (61 of 2,718 on the demo data). It is shown, not lost. */
        var unallocated = Math.Max(0, await heldTask - licensed);
        /* Named for what it counts; License optimization's Licenses held counts every license, these only the groups'. */
        Kpis.Add(new("Licenses charged to groups", Num(licensed), $"{licensed * price:#,0} {cur} a month", Href: Open("/adoption/by-license"), Term: "licensed",
            Why: await WhyAsync($"Licenses held by the accounts enabled today, which the groups below are made of ({licensed:#,0}) × the Copilot license price ({price:#,0.##} {cur}) = {licensed * price:#,0} {cur} a month.", "LicenseMonthlyCost", "LicenseCurrency"), Metric: "licenses-charged-to-groups"));
        /* Named for what it counts; the agent pages' Used in the period counts agents. */
        Kpis.Add(new("Licenses used in the period", Num(used), licensed > 0 ? $"{Pct(Ratio(used, licensed))} of those charged to groups" : null, Metric: "licenses-used-in-period"));
        Kpis.Add(new("Spend on licenses not used in the period", $"{(licensed - used) * price:#,0} {cur}", "a month", licensed - used > 0 ? "warn" : null,
            Why: await WhyAsync($"(Licenses charged to groups − holders who used Copilot in the period) × price: ({licensed:#,0} − {used:#,0}) × {price:#,0.##} {cur}.", "LicenseMonthlyCost"), Metric: "spend-on-unused-licenses"));
        Kpis.Add(new("Cost per person using it", used > 0 ? $"{licensed * price / used:#,0.##} {cur}" : "—", "a month",
            Why: await WhyAsync($"The licenses' monthly cost over the holders who used Copilot in the period: {licensed * price:#,0} {cur} ÷ {used:#,0}.", "LicenseMonthlyCost"), Metric: "cost-per-person-using-it"));
        if (unallocated > 0)
            Kpis.Add(new("Charged to no group", Num(unallocated), $"{unallocated * price:#,0} {cur} a month, on disabled or missing accounts", "warn",
                Why: await WhyAsync($"Copilot licenses held at the period's end ({unallocated + licensed:#,0}) less those held by the accounts enabled today, which the groups below are made of ({licensed:#,0}). Reclaim them: Licensing › Licenses on disabled accounts lists them.", "LicenseMonthlyCost"), Metric: "charged-to-no-group"));

        var choices = string.Join(" · ", By.Select(x => $"<a href=\"{WebUtility.HtmlEncode(Ctx.Url(Request.Path, extra: "by=" + x))}\"{(x == by ? " class=\"on\"" : "")}>{Said(x)}</a>"));
        var t = new Table
        {
            Headers = [Said(by), "People", "Licenses", $"Monthly run rate ({cur})", "Used", "Unused", $"Spend on unused licenses ({cur})", $"Cost per person using it ({cur})"],
            Numeric = new HashSet<int> { 1, 2, 3, 4, 5, 6, 7 },
            Terms = new Dictionary<string, string>
            {
                ["Licenses"] = "licensed", [$"Monthly run rate ({cur})"] = "monthly-run-rate", [$"Spend on unused licenses ({cur})"] = "spend-on-unused-licenses",
                [$"Cost per person using it ({cur})"] = "cost-per-person",
            },
        };
        foreach (var r in rows.OrderByDescending(r => r.Licensed))
            t.Rows.Add([by == "Department" ? DepartmentCell(r.Name) : r.Name, r.People, r.Licensed, r.Licensed * price, r.ActiveLicensed, r.Licensed - r.ActiveLicensed, (r.Licensed - r.ActiveLicensed) * price,
                        r.ActiveLicensed > 0 ? Math.Round(r.Licensed * price / r.ActiveLicensed, 2) : null]);
        CsvTable = t;
        Panels.Add(new("Spend on unused licenses, by group", Chart.Bars(rows.Where(r => r.Licensed > r.ActiveLicensed).OrderByDescending(r => r.Licensed - r.ActiveLicensed).Take(15)
            .Select(r => new Bar(r.Name, (double)((r.Licensed - r.ActiveLicensed) * price), Note: $"{r.Licensed - r.ActiveLicensed:#,0} of {r.Licensed:#,0} licenses unused")).ToList(), Fmt.Count, "Spend on unused licenses, by group"),
            $"In {cur} a month, at {price:#,0.##} a license (set in Admin › Targets and assumptions).", "half", Term: "spend-on-unused-licenses"));
        Panels.Add(new("By " + Said(by).ToLowerInvariant(), new HtmlString($"<p class=\"sub\">Group by: {choices}</p>" + t.Render().Value),
            (folded > 0 ? FoldNote(folded, "group") + " " : "") + "People: accounts enabled today. Used: holds a license at the end of the period and used Copilot while licensed. Unused: holds a license and did not.",
            "full", CsvUrl()));
    }
}

/// <summary>Copilot licenses on accounts that can no longer use them: straight savings, and a security loose end.</summary>
public sealed class LeaversModel(PageServices s, OpsData ops) : InsightsPage(s)
{
    public override string? OwnWindow => "today";
    public override string Title => "Licenses on disabled accounts";
    public override string Persona => "Licensing";
    public override string? RequiredRole => Roles.Licensing;
    public override bool UsesFilters => true;
    public override string Intro => "People holding a Copilot license on the latest license day whose account is disabled in AD or Entra, or who have left the directory. Nobody can use these licenses: reclaim them, " +
        "once a disabled account's grace period has passed since its last use (Admin › Targets and assumptions, default 90 days), so someone on leave keeps theirs meanwhile.";

    static readonly Dictionary<string, string> Sorts = new()
    {
        ["name"] = "u.DisplayName", ["dept"] = "u.Department, u.DisplayName", ["since"] = SinceOrder("u.LicensedSinceUtc", "u.DisplayName"),
        /* Reason and LastUsed are columns of OpsData.LeaversAsync's select list, which its ORDER BY may name. */
        ["upn"] = "u.UserPrincipalName", ["manager"] = "u.ManagerName, u.DisplayName", ["why"] = "Reason, u.DisplayName", ["recent"] = "LastUsed DESC, u.DisplayName, u.UserPrincipalName",
    };

    protected override async Task BuildAsync()
    {
        var (price, cur) = await Price.GetAsync(S.Settings);
        var pg = new Paging(Request, Sorts, "name");
        var grace = await ops.GraceDaysAsync();
        /* Every disabled or departed account, those still in their grace period marked; the headline and the files are
           the reclaimable ones only, as every other page counts them. */
        var rows = await ops.LeaversAsync(Ctx.Root, pg.Like, pg.OrderAndPage(), withGrace: true);
        pg.Total = rows.FirstOrDefault()?.TotalRows ?? 0;
        var inGrace = pg.Like is null && pg.Total == rows.Count ? rows.Count(r => r.InGrace) : (await ops.LeaversAsync(Ctx.Root, withGrace: true)).Count(r => r.InGrace);
        var reclaim = (await ops.LeaversAsync(Ctx.Root)).Count;
        Kpis.Add(new("Licenses to reclaim on disabled or departed accounts", Num(reclaim), $"{reclaim * price:#,0} {cur} a month", reclaim > 0 ? "crit" : null,
            Why: await WhyAsync($"Licenses on disabled or departed accounts past the grace period ({reclaim:#,0}) × the Copilot license price ({price:#,0.##} {cur}).", "LicenseMonthlyCost", "DisabledGraceDays"), Metric: "licenses-on-disabled-accounts"));
        Kpis.Add(new("In the grace period", Num(inGrace), grace == 0 ? "no grace period is set" : $"disabled, last used less than {grace} days ago: kept for now",
            Why: await WhyAsync($"Disabled accounts whose last Copilot use was under {grace} days ago ({inGrace:#,0}): not reclaimable until {grace} days after it.", "DisabledGraceDays"), Metric: "in-grace-period"));
        var t = new Table
        {
            Tips = SinceTips, Headers = ["Name", "Sign-in", "Department", "Manager", "Why", "Licensed since", "Last used", "Reclaimable from"], EmptyText = "No licenses on disabled accounts.",
            Server = new(pg, Request, ["name", "upn", "dept", "manager", "why", "since", "recent", "recent"], new HashSet<int> { 6 }),
        };
        foreach (var r in rows) t.Rows.Add([PersonCell(r.DisplayName, r.UserPrincipalName), r.UserPrincipalName, r.Department, PersonCell(r.ManagerName, r.ManagerUpn), r.Reason, r.LicensedSinceUtc?.Date, r.LastUsed, r.InGrace ? r.GraceEnds : "Now"]);
        CsvTable = t;
        /* The files are for the part of the organization shown: built from the bare address, they carried no org=,
           so a division's five accounts on the page became the whole organization's twenty-seven in the file and the record. */
        var exports = reclaim == 0 ? "" :
            $"<div class=\"sub\">To reclaim them: {LicenseActions.Button(Ctx, Request.Path, "handler=bulk", Token(), TenantQuery, "Entra bulk remove members file")} · " +
            $"{LicenseActions.Button(Ctx, Request.Path, "handler=script", Token(), TenantQuery, "PowerShell script")} (run by a license administrator; the dashboard changes nothing).</div>";
        Panels.Add(new("People", new HtmlString(exports + pg.Controls(Request, new Dictionary<string, string> { ["name"] = "Name", ["dept"] = "Department", ["since"] = "Licensed longest" }).Value + t.Render().Value), Term: "license-on-disabled-account", Csv: CsvUrl(), Sub:
            $"Why: disabled in AD, in Entra or in both, or gone from the directory. AD's account state comes from the nightly directory load, Entra's from the license tool. Last used: the last day with a Copilot interaction. Reclaimable from: a disabled account's last use plus the grace period ({grace} days); never used, or gone from the directory, at once. The files hold the reclaimable ones only."));
    }

    /* Posted, with the anti-forgery token (see LicenseActions.Button). */
    public async Task<IActionResult> OnPostBulkAsync() => await ExportAsync(false);
    public async Task<IActionResult> OnPostScriptAsync() => await ExportAsync(true);

    async Task<IActionResult> ExportAsync(bool script)
    {
        if (!await PrepareAsync()) return Page();
        var upns = (await ops.LeaversAsync(Ctx.Root)).Select(r => r.UserPrincipalName).ToList();
        var skuId = (await ops.PoolAsync()).FirstOrDefault(p => p.IsCopilot)?.SkuId.ToString();
        var text = script
            ? LicenseExport.Script("revoke", upns, await S.Settings.StringAsync("LicenseGroupId"), skuId, Viewer.Upn ?? Viewer.WindowsName, DateTime.UtcNow)
            : LicenseExport.BulkMembersCsv(upns);
        await LicenseActions.RecordAsync(Db, "leaver", upns, Viewer.Upn ?? Viewer.WindowsName);
        await S.Audit.WriteAsync(Viewer, "Export", Request.Path, Ctx.ScopeLabel, $"{(script ? "script" : "bulk file")}: {upns.Count} licenses on disabled accounts");
        return File(CopilotInsights.Data.LicenseExport.FileBytes(text, script), script ? "text/plain" : "text/csv", script ? $"reclaim-copilot-licenses-{DateTime.UtcNow:yyyyMMdd}.ps1" : $"reclaim-copilot-licenses-{DateTime.UtcNow:yyyyMMdd}.csv");
    }
}
