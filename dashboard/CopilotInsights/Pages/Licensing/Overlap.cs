using CopilotInsights.Data;
using System.Net;
using CopilotInsights.Infrastructure;
using Microsoft.AspNetCore.Html;

namespace CopilotInsights.Pages.Licensing;

/// <summary>
/// People holding the Copilot license together with another Copilot-family SKU: a second Copilot
/// SKU, Copilot Studio (or its trial), Copilot for Sales or Service and the like, from every SKU the
/// license tool now keeps per person (audit.UserLicenseSku). Each pairing is one to review, and to drop
/// where the Microsoft 365 Copilot license already covers the use.
/// </summary>
public sealed class OverlapModel(PageServices s) : InsightsPage(s)
{
    public override string Title => "Overlapping licenses";
    public override string Persona => "Licensing";
    public override string? RequiredRole => Roles.Licensing;
    public override string? OwnWindow => "today's licenses";
    public override string Intro => "People who hold the Copilot license and another Copilot-family license as well: a second Copilot product, Copilot Studio, or Copilot for a role such as Sales or Service. Where the first covers what the second is used for, drop the second.";

    /* Part-number patterns of SKUs that overlap Copilot. The Copilot SKUs themselves are audit.LicenseSku.IsCopilot;
       VIRTUAL_AGENT and CCIBOTS are Copilot Studio's names (it was Power Virtual Agents), trial included. */
    internal static readonly string[] Family = ["%COPILOT%", "%VIRTUAL[_]AGENT%", "%CCIBOTS%"];

    /* Licenses that cost nothing a user, left out as if not held: removing one saves nothing. The Copilot
       Studio user license (VIRTUAL_AGENT_USL, and its GCC and GCC High forms) is free, its cost being the tenant's
       Copilot Credits; viral sign-ups and trials are free by definition. */
    internal static readonly string[] NoCost = ["VIRTUAL[_]AGENT[_]USL%", "%VIRAL%", "%TRIAL%"];

    sealed class Row
    {
        public string? DisplayName { get; set; }
        public string UserPrincipalName { get; set; } = "";
        public string? Department { get; set; }
        public DateTime? LicensedSinceUtc { get; set; }
        public string? CopilotSkus { get; set; }
        public string? Others { get; set; }
        public DateTime? LastUsed { get; set; }
        public int TotalRows { get; set; }
    }

    static readonly Dictionary<string, string> Sorts = new()
    {
        ["name"] = "x.DisplayName, x.UserPrincipalName", ["dept"] = "x.Department, x.DisplayName", ["idle"] = "x.LastKey, x.DisplayName",
        ["upn"] = "x.UserPrincipalName", ["copilot"] = "x.CopilotSkus, x.DisplayName", ["others"] = "x.Others, x.DisplayName",
        ["since"] = SinceOrder("x.LicensedSinceUtc", "x.DisplayName, x.UserPrincipalName"),
    };
    static readonly Dictionary<string, string> SortLabels = new() { ["name"] = "Name", ["dept"] = "Department", ["idle"] = "Idle longest" };

    protected override async Task BuildAsync()
    {
        if (await Db.ScalarAsync<int>("SELECT CASE WHEN OBJECT_ID(N'audit.UserLicenseSku', N'U') IS NULL OR NOT EXISTS (SELECT 1 FROM audit.UserLicenseSku) THEN 0 ELSE 1 END") == 0)
        {
            Notice = "This report needs the full list of licenses each person holds, which has not been loaded yet. It fills on the next nightly run; an administrator can load it now with tools\\Update-CopilotAuditEnrichment.ps1.";
            return;
        }
        var sku = Guid.TryParse(Request.Query["sku"], out var g) ? g : (Guid?)null;
        var pg = new Paging(Request, Sorts, "name");
        var args = Ctx.Args(new { q = pg.Like, sku });
        for (var i = 0; i < Family.Length; i++) args.Add($"f{i}", Family[i]);
        for (var i = 0; i < NoCost.Length; i++) args.Add($"n{i}", NoCost[i]);
        var family = string.Join(" OR ", Family.Select((_, i) => $"s.SkuPartNumber LIKE @f{i}"));
        var free = string.Join(" OR ", NoCost.Select((_, i) => $"s.SkuPartNumber LIKE @n{i}"));

        /* h: each person in scope holding a Copilot SKU, with their overlapping SKUs; o: the overlapping ones, one row each. */
        var cte = $@"
WITH held AS (SELECT u.UserPrincipalName, s.SkuId, s.SkuPartNumber, s.IsCopilot,
                     CAST(CASE WHEN s.IsCopilot = 0 AND ({family}) THEN 1 ELSE 0 END AS BIT) AS Other
              FROM audit.UserLicenseSku AS u JOIN audit.LicenseSku AS s ON s.SkuId = u.SkuId
              WHERE NOT ({free})),
/* Each person's Copilot licenses and whether they hold another Copilot-family one, counted in one pass: counted
   person by person in subqueries, the licenses were read three times over for each of them. */
per AS (SELECT held.UserPrincipalName, SUM(CASE WHEN held.IsCopilot = 1 THEN 1 ELSE 0 END) AS Copilots,
               MAX(CASE WHEN held.Other = 1 THEN 1 ELSE 0 END) AS AnyOther
        FROM held GROUP BY held.UserPrincipalName),
h AS (SELECT du.UserKey, du.DisplayName, du.UserPrincipalName, du.Department, du.LicensedSinceUtc, per.Copilots
      FROM bi.DimUser AS du {Ctx.Scope("du.UserKey")}
      JOIN per ON per.UserPrincipalName = du.UserPrincipalName
      WHERE per.Copilots >= 1 AND (per.Copilots > 1 OR per.AnyOther = 1)),
o AS (SELECT h.UserKey, held.SkuId, held.SkuPartNumber FROM h JOIN held ON held.UserPrincipalName = h.UserPrincipalName
      WHERE held.Other = 1 OR (held.IsCopilot = 1 AND h.Copilots > 1))";

        /* The three reads share nothing but their arguments: started together. */
        var bySkuTask = Db.QueryAsync<(Guid SkuId, string Part, int People, int Bought, int Assigned)>($@"{cte}
SELECT o.SkuId, o.SkuPartNumber, COUNT(*), MAX(ls.Enabled + ls.Warning), MAX(ls.Consumed)
FROM o JOIN audit.LicenseSku AS ls ON ls.SkuId = o.SkuId
GROUP BY o.SkuId, o.SkuPartNumber ORDER BY COUNT(*) DESC;", args);
        var rowsTask = Db.QueryAsync<Row>($@"{cte},
x AS (SELECT h.DisplayName, h.UserPrincipalName, h.Department, h.LicensedSinceUtc,
             (SELECT STRING_AGG(held.SkuPartNumber, N', ') FROM held WHERE held.UserPrincipalName = h.UserPrincipalName AND held.IsCopilot = 1) AS CopilotSkus,
             (SELECT STRING_AGG(held.SkuPartNumber, N', ') FROM held WHERE held.UserPrincipalName = h.UserPrincipalName AND held.Other = 1) AS Others,
             ({(Ctx.Rollups ? "SELECT ua.LastActiveKey FROM dash.UserActivity AS ua WHERE ua.UserKey = h.UserKey"   // the last day of use, as the refresh keeps it
                            : "SELECT MAX(ud.DateKey) FROM dash.UserDay AS ud WHERE ud.UserKey = h.UserKey AND ud.Interactions > 0")}) AS LastKey
      FROM h WHERE @sku IS NULL OR EXISTS (SELECT 1 FROM o WHERE o.UserKey = h.UserKey AND o.SkuId = @sku))
SELECT x.DisplayName, x.UserPrincipalName, x.Department, x.LicensedSinceUtc, x.CopilotSkus, x.Others, dl.[Date] AS LastUsed, COUNT(*) OVER () AS TotalRows
FROM x LEFT JOIN bi.DimDate AS dl ON dl.DateKey = x.LastKey
WHERE (@q IS NULL OR x.DisplayName LIKE @q OR x.UserPrincipalName LIKE @q OR x.Department LIKE @q)
{pg.OrderAndPage()};", args);
        var peopleTask = sku is null ? null : Db.ScalarAsync<int>($"{cte} SELECT COUNT(*) FROM h;", args);
        await Task.WhenAll(new Task?[] { bySkuTask, rowsTask, peopleTask }.OfType<Task>());
        var bySku = await bySkuTask;
        var rows = await rowsTask;
        pg.Total = rows.FirstOrDefault()?.TotalRows ?? 0;
        var people = peopleTask is null ? pg.Total : await peopleTask;

        /* Everyone with an overlap is the list below with no license chosen and no search. */
        Kpis.Add(new("People with an overlap", Num(people), "a Copilot license and another Copilot-family one", people > 0 ? "warn" : null,
            Href: people > 0 && pg.Search is null ? Ctx.Url(Request.Path) + "#p-people" : null, Metric: "people-with-an-overlap"));
        Kpis.Add(new("Overlapping products", Num(bySku.Count), "kinds of license held beside Copilot that may repeat what it gives", Metric: "overlapping-products"));

        var names = await SkuNames.LoadAsync(Db);   // Product names, not part numbers
        var st = new Table
        {
            Headers = ["License held as well", "People", "Licenses bought", "Licenses assigned"], Numeric = new HashSet<int> { 1, 2, 3 }, EmptyText = "No overlap.",
            /* The other product's licenses, not Copilot's: the Copilot pool's words do not apply. */
            Terms = new Dictionary<string, string> { ["License held as well"] = "overlapping-license", ["Licenses bought"] = "-", ["Licenses assigned"] = "-" },
        };
        foreach (var b in bySku)
            st.Rows.Add([new HtmlString($"<a href=\"{WebUtility.HtmlEncode(Ctx.Url(Request.Path, extra: $"sku={b.SkuId}"))}\"{(b.SkuId == sku ? " class=\"on\"" : "")}>{WebUtility.HtmlEncode(names.Name(b.Part))}</a>"),
                         b.People, b.Bought, b.Assigned]);
        Panels.Add(new("By license", st.Render(), "Each license held alongside the Copilot license, with how many of the tenant's licenses of it are bought and assigned. Open one to list its holders.", "half", Term: "overlapping-license"));

        var t = new Table
        {
            Tips = SinceTips, Headers = ["Name", "Sign-in", "Department", "Licensed since", "Copilot license", "Also holds", "Last used Copilot"],
            EmptyText = "Nobody holds the Copilot license with another Copilot-family license.",
            Terms = new Dictionary<string, string> { ["Also holds"] = "overlapping-license", ["Last used Copilot"] = "last-use" },
            /* Last used: Idle longest, the oldest first. */
            Server = new(pg, Request, ["name", "upn", "dept", "since", "copilot", "others", "idle"]),
        };
        foreach (var r in rows)
            t.Rows.Add([PersonCell(r.DisplayName, r.UserPrincipalName), r.UserPrincipalName, r.Department, r.LicensedSinceUtc?.Date, names.Name(r.CopilotSkus), r.Others is null ? "a second Copilot license" : names.Name(r.Others), r.LastUsed is null ? "Never" : r.LastUsed.Value.Date]);
        CsvTable = t;
        var all = sku is null ? "" : $"<p class=\"sub\"><a href=\"{WebUtility.HtmlEncode(Ctx.Url(Request.Path))}\">All licenses</a></p>";
        Panels.Add(new(sku is null ? "People" : $"People holding {names.Name(bySku.FirstOrDefault(b => b.SkuId == sku).Part)}",
            new HtmlString(all + pg.Controls(Request, SortLabels).Value + t.Render().Value),
            "From every license the license tool read for each person at its last run. Copilot-family: a license whose part number (SKU) contains COPILOT, or Copilot Studio's (VIRTUAL_AGENT, CCIBOTS). " +
            "Licenses that cost nothing a user are left out: the Copilot Studio user license (VIRTUAL_AGENT_USL), viral sign-ups and trials. " +
            "Whether the Copilot license covers the other depends on what the person uses it for: check with them or their manager before removing it.", "full", CsvUrl(), Term: "overlapping-license") { Id = "p-people" });
    }
}
