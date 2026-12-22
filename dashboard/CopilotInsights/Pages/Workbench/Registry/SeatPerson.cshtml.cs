using CopilotInsights.Charts;
using CopilotInsights.Infrastructure;
using CopilotInsights.Pages;
using Governance.Application;
using Governance.Web.Infrastructure;
using Microsoft.AspNetCore.Html;

namespace Governance.Web.Pages.Registry;

/// <summary>
/// Seat holder details: one person who holds a Copilot seat in a line of business the viewer manages, or held one there
/// on a day of the period, opened from a name on the seat pages. What Compliance's Person record shows of them (the
/// directory and license record, days active, use over time, and each interaction with its app, agent and web search),
/// without the items for the Compliance role (security signals, labeled content, resources read, record ids), as
/// Leadership's Person details does for a manager's own people.
/// <para>
/// Who may open it: a line of business's business owner or seat admin (or a shared service's owner), for the people of
/// that line; a central seat role (the Platform Owner, FinOps, auditors) for any seat holder. The seat role is read from
/// the Workbench's own records for the signed-in person, never from the address; anyone without one is refused, and
/// privacy mode closes the page. Whom, and which days: for a line's own roles, the days the person held a seat in the
/// viewer's lines inside the period (<see cref="SeatPersonLinks.HeldSql"/>), and every figure, the chart, the list and the
/// download are kept to those days; for a central seat role, any seat holder over the period chosen
/// (<see cref="SeatPersonLinks.MaySql"/>). Both are keyed queries. Everyone else gets one refusal that says nothing of
/// whether the sign-in exists. Every look and download is in the audit log, with the sign-in in the address it keeps.
/// Not in the menu and not sent by email.
/// </para>
/// </summary>
public sealed class SeatPersonModel(PageServices s) : CopilotInsights.Pages.Compliance.PersonModel(s)
{
    public const string PagePath = SeatPersonLinks.PagePath;

    public override string Title => "Seat holder details";
    public override string Persona => "Copilot Seat Management";
    public override string Intro => "One person who holds a Copilot seat in a line of business you manage, or held one there in the period: their directory and license record, the days they used Copilot, their use over time, and each interaction with its app, its agent and whether it searched the web, on the days they held the seat there (the Platform Owner, FinOps and auditors see the whole period). Open it by choosing a name on your line of business's seats. Each look and download is in the audit log, with whose details they were.";
    public override string? RequiredRole => null;
    /* It names one person, but the gate is a seat role rather than a section of the dashboard: RefusalAsync applies it,
       and privacy mode with it. */
    public override bool NamesPeople => false;
    public override bool AllowedInPrivacyMode => false;
    public override CopilotInsights.Data.LookupKind Lookup => CopilotInsights.Data.LookupKind.None;
    protected override bool ComplianceItems => false;

    /// <summary>What someone without a seat role is told.</summary>
    public const string NoSeatRole = "Seat holder details is for a line of business's business owner and seat admins, and for the central seat roles (the Platform Owner, FinOps and auditors), and you hold none of these. The Platform Owner names a line's business owner, and its business owner or seat admins name its seat admins, on the line's page in Copilot seats.";

    /// <summary>What privacy mode says, as on every page that names people.</summary>
    public const string PrivacyClosed = "Privacy mode is on, so no page names anyone. An administrator sets it in Admin › Privacy and retention.";

    /// <summary>The signed-in person's Workbench roles; none where the Workbench is off.</summary>
    WebPrincipal Me => HttpContext.RequestServices.GetService<WebPrincipal>() ?? new WebPrincipal();

    /// <summary>
    /// A line's seat admins and business owner reach this page from their seat lists, which the Workbench's own roles open:
    /// a seat role admits them here too, without a dashboard grant or within its levels. Which holders and days they see is
    /// still the seat check's.
    /// </summary>
    protected override bool AdmitsOwnWay => SeatPersonLinks.HasSeatRole(Me);

    /// <summary>Privacy mode closes the page; without a seat role it is refused (page, download and name box alike).</summary>
    protected override Task<string?> RefusalAsync() =>
        Task.FromResult(PrivacyMode ? PrivacyClosed : !SeatPersonLinks.HasSeatRole(Me) ? NoSeatRole : null);

    /// <summary>No box: the person comes from the link on a seat page.</summary>
    protected override Panel? WhoseRecord(string? upn) => null;

    /// <summary>Set once the Workbench has said this viewer may open this person (<see cref="SeatPersonLinks.MayOpenAsync"/>).</summary>
    bool _may;

    /// <summary>The person's row, only once the seat check has passed; the viewer's part of the organization plays no part.</summary>
    protected override (string FromWhere, object Args)? WhoQuery(string upn) =>
        _may ? ("FROM bi.DimUser AS du WHERE du.UserPrincipalName = @upn", new { upn }) : null;

    /// <summary>A holder of the viewer's lines with no Copilot records is told so; anyone else gets the one refusal.</summary>
    protected override Task<string> NotFoundAsync(string upn) => Task.FromResult(_may
        ? $"{upn} holds or held a Copilot seat in a line of business you manage, and AI Insights has no Copilot records of them in its directory yet: there is nothing to show beyond the seat list."
        : Refusal(upn));

    /// <summary>What anyone but a holder of the viewer's lines is told: not whether the sign-in exists, nor where they hold a seat.</summary>
    public static string Refusal(string upn) =>
        $"{upn} held no Copilot seat in a line of business you manage on any day of the period shown, so their details are not shown. Seat holder details is only for the people who hold or held a seat in your line of business, and only for those days: open it from a name on its seats.";

    /// <summary>
    /// The days a past seat counts on: the dates the link carries (the seat list's weeks), read as Person record reads
    /// them (a blank From is open, a blank To is today, a To before the From is the From), else the period chosen.
    /// </summary>
    public (DateTime From, DateTime To) SeatDays()
    {
        if (OwnDates is { } od)
        {
            var from = od.From ?? new DateTime(2000, 1, 1);
            var to = od.To ?? DateTime.UtcNow.Date;
            return (from, to < from ? from : to);
        }
        return (Ctx.Start, Ctx.LastRecord ?? Ctx.End);
    }

    /// <summary>
    /// For a line's own roles, the days shown: those on which the person held a seat in the viewer's lines of business,
    /// within the period (<see cref="SeatPersonLinks.HeldAsync"/>). Null for a central seat role, which sees the period.
    /// </summary>
    IReadOnlyList<(DateTime From, DateTime To)>? _held;

    /// <summary>Beside the period, for a line's own roles: that only the days the person held a seat there are shown, and which.</summary>
    public override HtmlString? BesidePeriod => _held is { Count: > 0 } held
        ? new($"<span class=\"period own\">Shows only the days they held a Copilot seat in your line of business: {E(HeldDays(held))} " +
              "<help>A line of business's business owner and seat admins see a person's use only for the days the person held a Copilot seat in their line of business, inside the period chosen, as the seat reads recorded them; days before they joined, after they left and in between are left out of every figure, the chart, the list and the download. The Platform Owner, FinOps and auditors see the whole period.</help></span>")
        : null;

    /// <summary>The days in words: "2 Nov 2026 to 20 Nov 2026, 1 Dec 2026". Pure.</summary>
    public static string HeldDays(IReadOnlyList<(DateTime From, DateTime To)> held) =>
        string.Join(", ", held.Select(r => r.From == r.To ? r.From.ToString("d MMM yyyy", System.Globalization.CultureInfo.InvariantCulture)
            : $"{r.From.ToString("d MMM yyyy", System.Globalization.CultureInfo.InvariantCulture)} to {r.To.ToString("d MMM yyyy", System.Globalization.CultureInfo.InvariantCulture)}"));

    /// <summary>The days as bi.DimDate keys, for the queries: [{"k0":20261102,"k1":20261120}, ...]. Pure.</summary>
    public static string HeldKeys(IReadOnlyList<(DateTime From, DateTime To)> held) =>
        System.Text.Json.JsonSerializer.Serialize(held.Select(r => new { k0 = ReportContext.Key(r.From), k1 = ReportContext.Key(r.To) }));

    /// <summary>The days held, as a table the queries join on: each a range of date keys, none overlapping.</summary>
    const string HeldTable = """
        DECLARE @held TABLE (k0 int NOT NULL PRIMARY KEY, k1 int NOT NULL);
        INSERT INTO @held (k0, k1) SELECT j.k0, j.k1 FROM OPENJSON(@ranges) WITH (k0 int '$.k0', k1 int '$.k1') AS j;
        """;

    protected override async Task BuildAsync()
    {
        var upn = Request.Query["upn"].FirstOrDefault()?.Trim();
        if (string.IsNullOrEmpty(upn))
        {
            Panels.Add(new("Whose details", new HtmlString(
                $"<p>Choose a person on <a href=\"{E(WorkbenchScope.Home)}\">Copilot seats</a>: open your line of business, and each name in its list of people opens their details here, with the weeks chosen there.</p>"),
                "Seat holder details is only for the people who hold a seat in a line of business you manage, or held one there in the period.", "half"));
            return;
        }
        var (from, to) = SeatDays();
        var me = Me;
        try
        {
            if (HttpContext.RequestServices.GetService<Governance.Application.Data.Db>() is not { } workbench) _may = false;
            /* A central seat role: any seat holder, over the period chosen. */
            else if (SeatPersonLinks.Central(me)) _may = await SeatPersonLinks.MayOpenAsync(workbench, me, upn, from, to);
            else
            {
                /* A line's own roles: only the days the person held a seat in their lines, inside the period and the data. */
                var last = (Ctx.LastRecord ?? Ctx.End).Date;
                _held = SeatPersonLinks.Clip(await SeatPersonLinks.HeldAsync(workbench, me, upn, DateTime.UtcNow), from, to < last ? to : last);
                _may = _held.Count > 0;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _held = null;
            Notice = "Whose seat this is could not be checked, so their details are not shown. " + Failure(ex, "Checking the seats of your lines of business failed");
            return;
        }
        if (!_may)
        {
            _held = null;
            Notice = Refusal(upn);
            /* Refused looks are kept as refusals, the download's too (it is answered 404, with no View or Export row). */
            if (!Warming) await S.Audit.WriteAsync(Viewer, "Denied", Request.Path, Ctx.ScopeLabel, $"not a seat holder of the viewer's lines{Request.QueryString}");
            return;
        }
        if (_held is { } held) await BuildHeldAsync(upn, held);
        else await base.BuildAsync();
    }

    sealed class Who
    {
        public int UserKey { get; set; }
        public string UserPrincipalName { get; set; } = "";
        public string? DisplayName { get; set; }
        public string? Department { get; set; }
        public string? JobTitle { get; set; }
        public string? ManagerName { get; set; }
        public string? ManagerUpn { get; set; }
        public string? CompanyName { get; set; }
        public string? Country { get; set; }
        public string? DirectoryStatus { get; set; }
        public bool? AccountEnabled { get; set; }
        public DateTime? LicensedSinceUtc { get; set; }
        public string? CopilotLicenseToday { get; set; }
        public DateTime FirstSeenUtc { get; set; }
    }

    sealed class Rec
    {
        public DateTime CreatedUtc { get; set; }
        public string App { get; set; } = "";
        public string? Agent { get; set; }
        public int? AppKey { get; set; }
        public int? AgentKey { get; set; }
        public bool UsedWebSearch { get; set; }
        public int TotalRows { get; set; }
    }

    /// <summary>
    /// The page for a line's own roles: Person details' panels, each read only on the days held (<paramref name="held"/>,
    /// merged, in order). The person's rows are read by their key and the days' range (dash.UserDay, bi.FactInteraction),
    /// then kept to the days held by a join on a handful of key ranges. No directory history: it would tell of the
    /// person's other lines of business.
    /// </summary>
    async Task BuildHeldAsync(string upn, IReadOnlyList<(DateTime From, DateTime To)> held)
    {
        var who = (await Db.QueryAsync<Who>(@"
SELECT du.UserKey, du.UserPrincipalName, du.DisplayName, du.Department, du.JobTitle, du.ManagerName, du.ManagerUpn, du.CompanyName, du.Country, du.DirectoryStatus,
       du.AccountEnabled, du.LicensedSinceUtc, du.CopilotLicenseToday, du.FirstSeenUtc
FROM bi.DimUser AS du WHERE du.UserPrincipalName = @upn;", new { upn })).FirstOrDefault();
        if (who is null) { Notice = await NotFoundAsync(upn); return; }

        /* Read top-down as Person record: who the person is, then their use on the days held (the figures, the chart,
           the interactions), and the directory and license record folded at the foot. */
        var start = held[0].From;
        var end = held[^1].To;
        object Args() => new { key = who.UserKey, k0 = ReportContext.Key(start), k1 = ReportContext.Key(end), ranges = HeldKeys(held) };
        var lastUsed = (await Db.QueryAsync<DateTime?>($@"{HeldTable}
SELECT MAX(dd.[Date])
FROM dash.UserDay AS ud
JOIN bi.DimDate AS dd ON dd.DateKey = ud.DateKey
JOIN @held AS h ON ud.DateKey BETWEEN h.k0 AND h.k1
WHERE ud.UserKey = @key AND ud.DateKey BETWEEN @k0 AND @k1 AND ud.Interactions > 0;", Args())).FirstOrDefault();
        Panels.Add(new("Summary", HeldSummary(who, lastUsed),
            "Who the person is, from the directory as the nightly load last read it, with their Copilot license and the last day they used Copilot on the days they held a seat in your line of business. " +
            "Every field the directory and the license tool hold of them is in Directory and license at the foot of the page.", "full") { Id = "summary" });

        var d = new Table { Headers = ["Field", "Value"], Sortable = false };
        d.Rows.Add(["Name", who.DisplayName]); d.Rows.Add(["Sign-in", who.UserPrincipalName]); d.Rows.Add(["Department", who.Department]);
        d.Rows.Add(["Job title", who.JobTitle]); d.Rows.Add(["Manager", who.ManagerName is null ? null : PersonCell(who.ManagerName, who.ManagerUpn)]); d.Rows.Add(["Company", who.CompanyName]); d.Rows.Add(["Country", who.Country]);
        d.Rows.Add(["In the directory", who.DirectoryStatus]); d.Rows.Add(["Account enabled", who.AccountEnabled is null ? null : who.AccountEnabled.Value ? "Yes" : "No"]);
        d.Rows.Add(["Copilot license today", who.CopilotLicenseToday == "Unknown" ? "Not known" : who.CopilotLicenseToday]);
        d.Rows.Add(["Licensed since", CopilotInsights.Data.LicensedSince.Cell(who.CopilotLicenseToday, who.LicensedSinceUtc)]);
        var lic = (await Db.QueryAsync<(string? Sku, string? Status, DateTime? Updated)>(
            "SELECT SkuPartNumber, CapabilityStatus, UpdatedUtc FROM audit.CopilotLicense WHERE UserPrincipalName = @upn;", new { upn })).FirstOrDefault();
        if (lic.Updated is not null) { d.Rows.Add(["License (license tool)", $"{lic.Sku} {lic.Status}".Trim()]); d.Rows.Add(["License read", lic.Updated]); }
        var record = d.Render();

        var span = (end - start).Days + 1;
        var heldDays = held.Sum(r => (r.To - r.From).Days + 1);
        var words = HeldDays(held);
        var daily = span <= 30;
        var bucketSql = daily ? "dd.[Date]" : "dd.WeekEnding";

        var trend = await Db.QueryAsync<(DateTime Bucket, long Interactions, long Sessions, int Days)>($@"{HeldTable}
SELECT {bucketSql}, SUM(CAST(ud.Interactions AS BIGINT)), SUM(CAST(ud.Sessions AS BIGINT)), COUNT(CASE WHEN ud.Interactions > 0 THEN 1 END)
FROM dash.UserDay AS ud
JOIN bi.DimDate AS dd ON dd.DateKey = ud.DateKey
JOIN @held AS h ON ud.DateKey BETWEEN h.k0 AND h.k1
WHERE ud.UserKey = @key AND ud.DateKey BETWEEN @k0 AND @k1
GROUP BY {bucketSql};", Args());
        var buckets = ReportContext.Buckets(start, end, span, Ctx.DrawnTo);
        var axis = new Axis(buckets.Select(b => b.Label));
        for (var at = 0; at < buckets.Count; at++)
            if (buckets[at].Partial) axis.Partial.Add(at);
        long At(DateTime b, Func<(DateTime Bucket, long Interactions, long Sessions, int Days), long> f) => trend.Where(x => x.Bucket == b).Sum(f);
        var windows = string.Join(" · ", ReportContext.DayChoices.Select(n =>
            $"<a href=\"{E(Ctx.Url(Request.Path, days: n, extra: "upn=" + Uri.EscapeDataString(who.UserPrincipalName)))}\">{E(ReportContext.ChoiceLabel(n))}</a>"));
        var note = $"<p class=\"sub\">Only the days they held a Copilot seat in your line of business, inside the period: {E(words)}.</p>";
        var activeDays = trend.Sum(x => x.Days);
        Kpis.Add(new("Days active", Num(activeDays), $"of the {heldDays:#,0} days they held a seat in your line of business, in the period", Metric: "seat-days-active"));
        Kpis.Add(new("Interactions per active day", activeDays > 0 ? $"{trend.Sum(x => x.Interactions) / (double)activeDays:#,0.0}" : "\u2014", "on the days they used Copilot"));
        Panels.Add(new("Use over time",
            new HtmlString(note + $"<p class=\"sub\">Show: {windows}</p>" + Sized(Chart.Columns(axis, [
                new Series("Interactions", buckets.Select(b => (double?)At(b.Key, x => x.Interactions)).ToList(), 1),
                new Series("Sessions", buckets.Select(b => (double?)At(b.Key, x => x.Sessions)).ToList(), 3),
            ], Fmt.Count, $"{who.DisplayName ?? who.UserPrincipalName}: interactions and sessions", stacked: false))),
            "Interactions (a prompt and its answer) and sessions (a conversation) for this person, in every app and agent, on the days they held a seat in your line of business; other days count nothing. " +
            (daily ? "Each point is a day; the two newest days of records are not drawn."
                   : "Each point is a whole Saturday-to-Friday week, labeled by its Friday; a week the days cover only in part is not drawn."), "full"));

        var sorts = new Dictionary<string, string>
        {
            ["new"] = "f.CreatedUtc DESC, f.RecordId", ["old"] = "f.CreatedUtc, f.RecordId", ["app"] = "a.App, f.CreatedUtc DESC, f.RecordId",
            ["agent"] = "CASE WHEN ag.AgentSource = N'(no agent)' THEN NULL ELSE ag.AgentName END, f.CreatedUtc DESC, f.RecordId",
            ["web"] = "f.UsedWebSearch DESC, f.CreatedUtc DESC, f.RecordId",
        };
        var pg = new Paging(Request, sorts, "new");
        var recs = await Db.QueryAsync<Rec>($@"{HeldTable}
SELECT f.CreatedUtc, COALESCE(vn.Name, a.App) AS App, CASE WHEN ag.AgentSource = N'(no agent)' THEN NULL ELSE ag.AgentName END AS Agent,
       f.AppKey, CASE WHEN ag.AgentSource = N'(no agent)' THEN NULL ELSE f.AgentKey END AS AgentKey, f.UsedWebSearch, COUNT(*) OVER () AS TotalRows
FROM bi.FactInteraction AS f
JOIN @held AS h ON f.DateKey BETWEEN h.k0 AND h.k1
JOIN bi.DimApp AS a ON a.AppKey = f.AppKey
LEFT JOIN dash.ValueName AS vn ON vn.ColumnId = 2 AND vn.Value = a.App
JOIN dash.Agent AS ag ON ag.AgentKey = f.AgentKey
WHERE f.UserKey = @key AND f.DateKey BETWEEN @k0 AND @k1
{pg.OrderAndPage()};", Args(), timeout: 300);
        pg.Total = recs.FirstOrDefault()?.TotalRows ?? 0;
        Kpis.Add(new("Interactions on the days held", Num(pg.Total), "on the days they held a seat in your line of business", Term: "interaction"));
        var t = new Table
        {
            Zone = Zone, Headers = ["When (UTC)", "App", "Agent", "Web search"], EmptyText = "No interactions on the days they held a seat in your line of business.",
            Server = new(pg, Request, ["new", "app", "agent", "web"], new HashSet<int> { 0, 3 }),
        };
        foreach (var r in recs)
            t.Rows.Add([r.CreatedUtc, AppCell(r.App, r.AppKey), AgentCell(r.Agent, r.AgentKey), r.UsedWebSearch ? "Yes" : ""]);
        CsvTable = t;
        Panels.Add(new("Interactions", new HtmlString(pg.Controls(Request, new Dictionary<string, string> { ["new"] = "Newest", ["old"] = "Oldest" }).Value + t.Render().Value),
            $"The download holds every interaction on the days they held a seat in your line of business ({words}), not only this page.", "full", CsvUrl()));

        Panels.Add(new("Directory and license", FoldedRecord(record),
            "Every field the directory and the license tool hold of this person, as the nightly load last read them. Folded: select the line to open it. The directory's history is not shown here: it would tell of their time in other lines of business.", "full"));
    }

    /// <summary>The help for each of the summary's fields, by its label: Person record's, with the last use kept to the days held.</summary>
    static readonly (string Label, string Help)[] SummaryFields =
    [
        ("Name", "The person's name in the directory, with their sign-in under it."),
        ("Department", "As the nightly load last read it."),
        ("Manager", "Who they report to in the directory."),
        ("Job title", "Their job title in the directory."),
        (CopilotInsights.Data.LicensedSince.Field, CopilotInsights.Data.LicensedSince.Help),
        ("Last used on the days held", "The last day they used Copilot on the days they held a seat in your line of business, inside the period. None: no Copilot use on those days."),
    ];

    /// <summary>Who the person is, at the top: Person record's summary, the last use only on the days held.</summary>
    HtmlString HeldSummary(Who who, DateTime? lastUsed)
    {
        static string Value(object? v) => v switch
        {
            null => "<span class=\"muted\">\u2014</span>",
            Link l => $"<a href=\"{E(l.Href)}\">{E(l.Text)}</a>",
            DateTime t => E(t.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)),
            HtmlString h => h.Value ?? "",
            _ => E(v.ToString()),
        };
        var values = new object?[]
        {
            who.DisplayName ?? who.UserPrincipalName, who.Department,
            who.ManagerName is null ? null : PersonCell(who.ManagerName, who.ManagerUpn), who.JobTitle,
            CopilotInsights.Data.LicensedSince.Summary(who.CopilotLicenseToday, who.LicensedSinceUtc, who.AccountEnabled), lastUsed?.Date is { } last ? last : "None",
        };
        var sb = new System.Text.StringBuilder("<dl class=\"psum\">");
        for (var i = 0; i < SummaryFields.Length; i++)
        {
            var (label, help) = SummaryFields[i];
            var term = Glossary.For(null, label);
            sb.Append($"<div><dt>{InfoTip.After(label, Glossary.Tip(term, help), null, term?.Key)}</dt><dd>{Value(values[i])}");
            if (i == 0 && who.DisplayName is not null) sb.Append($"<span class=\"psub\">{E(who.UserPrincipalName)}</span>");
            sb.Append("</dd></div>");
        }
        return new(sb.Append("</dl>").ToString());
    }

    /// <summary>The directory and license record in one fold, closed to begin with, its line saying what is inside.</summary>
    static HtmlString FoldedRecord(IHtmlContent record)
    {
        using var w = new StringWriter();
        record.WriteTo(w, System.Text.Encodings.Web.HtmlEncoder.Default);
        return new($"<details class=\"fold\"><summary>{E("Show every field held of them: name, sign-in, department, job title, manager, company, country, account, license")}</summary>{w}</details>");
    }
}
