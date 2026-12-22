using System.Net;
using System.Text;
using CopilotInsights.Charts;
using CopilotInsights.Infrastructure;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace CopilotInsights.Pages;

/// <summary>A headline figure; Href is the report with the detail behind it, which the figure links to.</summary>
/// <param name="Tip">
/// What the figure is, behind its information icon, where the note must stay on the card beside it (a measure's
/// definition, and its numerator and denominator on the card). Null: the note goes behind the icon when it is words.
/// </param>
/// <param name="Term">
/// The glossary term the figure is (<see cref="Glossary"/>): its icon shows the term's meaning, then the figure's own
/// tip. Null: the term whose word the label is, if any; <see cref="Glossary.None"/>: none.
/// </param>
/// <param name="Metric">
/// The metric the figure is (the metric directory, <see cref="Glossary"/>): the card offers how it is calculated, who is
/// counted, over which days and from which data. Null: the metric whose word the label is, if any.
/// </param>
public sealed record Kpi(string Label, string Value, string? Note = null, string? Tone = null, string? Href = null, KpiWhy? Why = null, string? Tip = null, string? Term = null, string? Metric = null);

/// <summary>
/// How a figure is worked out: its formula with the values in it, and the assumptions it rests on, each with its
/// value now and, for an administrator who may change it, a link to the field it is set in. Shown under the figure.
/// </summary>
public sealed record KpiWhy(string Formula, IReadOnlyList<WhyInput> Inputs);

/// <summary>
/// One assumption behind a figure: its name, its value now, and where to change it (null for anyone who may not); since
/// 3.1.3 also the value it is installed with and why, with the public page it rests on (<see cref="CopilotInsights.Data.AssumptionReferences"/>).
/// </summary>
public sealed record WhyInput(string Label, string Value, string? Href, string? Default = null, CopilotInsights.Data.AssumptionReference? Ref = null)
{
    /// <summary>"Default 6 minutes. Microsoft counts ..." for under the value; empty when there is nothing to say.</summary>
    public string Basis => string.Join(" ", new[] { Default is null ? null : $"Default {Default}.", Ref?.Why }.Where(x => !string.IsNullOrEmpty(x)));
}

/// <summary>A report panel: a chart or a table, with a title and an optional explanation.</summary>
/// <param name="Email">
/// A panel of a few sentences that names no one (3.4.0): sent in a subscription's email as its text, without its
/// links. Tables and lists of people are never sent, whatever this says; only the page that writes the sentences sets it.
/// </param>
public sealed record Panel(string Title, IHtmlContent Body, string? Sub = null, string Size = "full", string? Csv = null, bool Email = false, string? Term = null)
{
    /// <summary>
    /// The panel's id on the page, where its title is not a steady name for it (a title with a count in it); else the
    /// id is the title's (<see cref="PanelLinks.Slug"/>). A save, a search or a page of a list made inside the panel
    /// comes back to it.
    /// </summary>
    public string? Id { get; init; }
}

/// <summary>One of the tabs a long page is cut into: its key in the address (?tab=), and its name.</summary>
public sealed record PageTab(string Key, string Label);

public sealed record Link(string Text, string Href);

/// <summary>
/// A table: cells are strings, numbers (formatted), Link, or IHtmlContent. Its column headers sort it
/// a list paged on the server through its Paging keys (ServerSort), any other table in the
/// browser (site.js), by the cells' values rather than their text. Columns of buttons don't sort, nor does
/// a table whose order is its meaning (Sortable = false), and the last KeepLast rows (a total, "Smaller
/// groups") stay at the bottom.
/// </summary>
public sealed class Table
{
    public required IReadOnlyList<string> Headers { get; init; }
    public IReadOnlySet<int> Numeric { get; init; } = new HashSet<int>();
    public List<object?[]> Rows { get; } = [];
    public string? EmptyText { get; init; }
    /// <summary>False where the rows' order is the point: steps, a time series, levels, a single row.</summary>
    public bool Sortable { get; init; } = true;
    /// <summary>The number of rows at the end that stay there whatever the sort: a total, or "Smaller groups".</summary>
    public int KeepLast { get; set; }
    /// <summary>For a list paged on the server: each column's Paging key (null: not sortable), and whether the key's own order descends.</summary>
    public ServerSort? Server { get; init; }
    /// <summary>
    /// The zone to show times in: a column whose header ends "(UTC)" holds UTC times, and with a zone set they are
    /// shown in it, the header saying which ("When (Eastern Time)"). Without one they stay UTC, as the header says.
    /// </summary>
    public TimeZoneInfo? Zone { get; init; }

    /// <summary>
    /// What a column counts, by its heading: shown behind an information icon beside the heading (after its sort link,
    /// never inside it). A heading with none has no icon. The CSV has the headings alone.
    /// </summary>
    public IReadOnlyDictionary<string, string>? Tips { get; init; }

    /// <summary>
    /// The glossary term a column is, by its heading, where the heading is not itself one of the term's words
    /// (<see cref="Glossary.For"/>). Its icon shows the term's meaning first, then the column's own tip.
    /// </summary>
    public IReadOnlyDictionary<string, string>? Terms { get; init; }

    /// <summary>
    /// A wide list of people: its first column (the name) stays in view while the table scrolls sideways, on a phone
    /// above all, so each row's figures can still be told apart.
    /// </summary>
    public bool KeepFirstColumn { get; init; }

    string Tip(int i)
    {
        var term = Glossary.For(Terms is { } terms && terms.TryGetValue(Headers[i], out var key) ? key : null, Headers[i]);
        var text = Glossary.Tip(term, Tips is { } tips && tips.TryGetValue(Headers[i], out var tip) ? tip : null);
        return ((HtmlString)InfoTip.Column(text, Header(i), term?.Key)).Value ?? "";
    }

    bool InZone(int i) => Zone is not null && i < Headers.Count && Headers[i].EndsWith("(UTC)", StringComparison.Ordinal);
    string Header(int i) => InZone(i) ? Headers[i][..^"(UTC)".Length] + $"({CopilotInsights.Data.Zones.Label(Zone!)})" : Headers[i];
    object? Shown(int i, object? v) => v is DateTime d && InZone(i) ? CopilotInsights.Data.Zones.FromUtc(d, Zone!) : v;

    public sealed record ServerSort(Paging Pager, HttpRequest Request, IReadOnlyList<string?> Keys, IReadOnlySet<int>? Descending = null);

    /// <summary>A column sorts when it has a header and no cell in it is a control (a form or a button) or a chart (a sparkline).</summary>
    bool ColumnSorts(int i) =>
        !string.IsNullOrWhiteSpace(Headers[i])
        && !Rows.Any(r => i < r.Length && r[i] is IHtmlContent h && Html(h) is var x
                          && (x.Contains("<form", StringComparison.OrdinalIgnoreCase) || x.Contains("<button", StringComparison.OrdinalIgnoreCase) || x.Contains("<svg", StringComparison.OrdinalIgnoreCase)));

    static string Html(IHtmlContent h) => h is HtmlString hs ? hs.Value ?? "" : h.ToString() ?? "";

    public HtmlString Render()
    {
        if (Rows.Count == 0) return new($"<p class=\"muted\">{WebUtility.HtmlEncode(EmptyText ?? "Nothing to list here.")}</p>");
        var client = Server is null && Sortable && Rows.Count - KeepLast > 1;
        /* A table sent whole (not paged on the server) with more than a page of rows shows a page at a time in the
           browser (site.js), as the server's lists do; a sort orders every row and starts again from the first page. */
        var paged = Server is null && Rows.Count - KeepLast > Paging.PageSize;
        var classes = string.Join(" ", new[] { client ? "sortable" : null, KeepFirstColumn ? "keep-first" : null }.Where(c => c is not null));
        var sb = new StringBuilder($"<div class=\"table-wrap\"><table{(classes.Length > 0 ? $" class=\"{classes}\"" : "")}{(paged ? $" data-page-size=\"{Paging.PageSize}\"" : "")}><thead><tr>");
        for (var i = 0; i < Headers.Count; i++)
        {
            /* scope: a screen reader reads each cell with its column's heading. */
            var cls = " scope=\"col\"" + (Numeric.Contains(i) ? " class=\"num\"" : "")
                /* A heading that reads like a glossary word but is not it (Glossary.None) says so, for the UI audit. */
                + (Terms is { } named && named.TryGetValue(Headers[i], out var none) && none == Glossary.None ? " data-noterm" : "");
            var text = WebUtility.HtmlEncode(Header(i));
            if (Server is { } sv && i < sv.Keys.Count && sv.Keys[i] is { } key && sv.Pager.Has(key))
            {
                var aria = sv.Pager.AriaSort(key, sv.Descending?.Contains(i) ?? false);
                sb.Append($"<th{cls}{(aria is null ? "" : $" aria-sort=\"{aria}\"")}><a class=\"sort\" href=\"{WebUtility.HtmlEncode(sv.Pager.SortLink(sv.Request, key))}\">{text}</a>{Tip(i)}</th>");
            }
            else if (client && ColumnSorts(i))
                sb.Append($"<th{cls}><button type=\"button\" class=\"sort\">{text}</button>{Tip(i)}</th>");
            else
                sb.Append($"<th{cls}>{text}{Tip(i)}</th>");
        }
        sb.Append("</tr></thead><tbody>");
        for (var n = 0; n < Rows.Count; n++)
        {
            var r = Rows[n];
            sb.Append(n >= Rows.Count - KeepLast ? "<tr data-keep=\"1\">" : "<tr>");
            for (var i = 0; i < Headers.Count; i++)
            {
                var v = Shown(i, i < r.Length ? r[i] : null);
                var cls = Numeric.Contains(i) ? " class=\"num\"" : "";
                var sortValue = client ? SortValue(v) : null;
                sb.Append($"<td{cls}{(sortValue is null ? "" : $" data-v=\"{sortValue}\"")}>{Cell(v)}</td>");
            }
            sb.Append("</tr>");
        }
        sb.Append("</tbody></table></div>");
        /* A list paged on the server has its page links under it, as a table paged in the browser does. */
        if (Server is { } onServer && !onServer.Pager.ForExport) sb.Append(onServer.Pager.Nav(onServer.Request).Value);
        return new(sb.ToString());
    }

    /// <summary>What a cell sorts by, where its text would mislead: a number's value, a date as yyyyMMddHHmm.</summary>
    static string? SortValue(object? v) => v switch
    {
        int or long or short or byte => Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture),
        double d => double.IsFinite(d) ? d.ToString("R", System.Globalization.CultureInfo.InvariantCulture) : null,
        decimal m => m.ToString(System.Globalization.CultureInfo.InvariantCulture),
        float f => float.IsFinite(f) ? f.ToString("R", System.Globalization.CultureInfo.InvariantCulture) : null,
        DateTime d => d.ToString("yyyyMMddHHmm", System.Globalization.CultureInfo.InvariantCulture),
        _ => null,
    };

    static string Cell(object? v) => v switch
    {
        null => "<span class=\"muted\">—</span>",
        Link l => $"<a href=\"{WebUtility.HtmlEncode(l.Href)}\">{WebUtility.HtmlEncode(l.Text)}</a>",
        IHtmlContent h => Html(h),
        DateTime d => d.TimeOfDay == TimeSpan.Zero ? d.ToString("yyyy-MM-dd") : d.ToString("yyyy-MM-dd HH:mm"),
        double x => x.ToString("#,0.#"),
        decimal x => x.ToString("#,0.#"),
        int or long => $"{v:#,0}",
        _ => WebUtility.HtmlEncode(v.ToString() ?? ""),
    };

    public string ToCsv()
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",", Headers.Select((_, i) => Q(Header(i)))));
        foreach (var r in Rows)
            sb.AppendLine(string.Join(",", r.Take(Headers.Count).Select((x, i) => Shown(i, x)).Select(Field)));
        return sb.ToString();
    }

    /// <summary>
    /// One cell as a CSV field. A cell the page builds as HTML gives its text: the CSV left it empty, so the
    /// flagged interactions came without their signals, the agents costing credits without their names and the
    /// contracts without their days to renewal. A control or a chart in a cell still gives nothing. A number is
    /// written as a number: the formula guard is for text, and it made every negative figure the text '-28.68,
    /// which a spreadsheet does not add up.
    /// </summary>
    static string Field(object? v) => v switch
    {
        null => Q(""),
        Link l => Q(l.Text),
        IHtmlContent h => Q(Text(h)),
        DateTime d => Q(d.TimeOfDay == TimeSpan.Zero ? d.ToString("yyyy-MM-dd") : d.ToString("yyyy-MM-dd HH:mm:ss")),
        double x when !double.IsFinite(x) => Q(x.ToString(System.Globalization.CultureInfo.InvariantCulture)),
        float x when !float.IsFinite(x) => Q(x.ToString(System.Globalization.CultureInfo.InvariantCulture)),
        sbyte or byte or short or ushort or int or uint or long or ulong or float or double or decimal =>
            Quote(Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? ""),
        _ => Q(Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? ""),
    };

    /// <summary>A cell that holds a form, a button or a chart, as <see cref="ColumnSorts"/> tells them: nothing to export.</summary>
    static bool IsControl(string html) =>
        html.Contains("<form", StringComparison.OrdinalIgnoreCase) || html.Contains("<button", StringComparison.OrdinalIgnoreCase) || html.Contains("<svg", StringComparison.OrdinalIgnoreCase);

    /// <summary>What an HTML cell says, as a reader sees it: its tags dropped, its entities decoded, its spaces collapsed.</summary>
    static string Text(IHtmlContent h)
    {
        var html = Html(h);
        if (IsControl(html)) return "";
        var text = WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Replace(html, "<[^>]*>", " "));
        return System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " ").Trim();
    }

    static string Q(string s)
    {
        /* Neutralise spreadsheet formulas, then quote. */
        if (s.Length > 0 && "=+-@".Contains(s[0])) s = "'" + s;
        return Quote(s);
    }

    static string Quote(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";
}

public sealed class PageServices(Db db, ViewerService viewers, ReportContextFactory contexts, AuditLog audit, Settings settings, Freshness freshness, DataStamp stamp)
{
    public DataStamp Stamp { get; } = stamp;
    public Freshness Freshness { get; } = freshness;
    public Db Db { get; } = db;
    public ViewerService Viewers { get; } = viewers;
    public ReportContextFactory Contexts { get; } = contexts;
    public AuditLog Audit { get; } = audit;
    public Settings Settings { get; } = settings;
}

/// <summary>
/// Every report page: resolves the viewer and their scope, refuses what they
/// may not see, builds its panels, and writes the audit log. A page names the
/// persona role its named detail needs (RequiredRole); aggregate pages need none.
/// </summary>
public abstract class InsightsPage(PageServices s) : PageModel
{
    protected PageServices S { get; } = s;
    protected Db Db => S.Db;

    public Viewer Viewer { get; private set; } = null!;
    public ReportContext Ctx { get; private set; } = null!;
    public abstract string Title { get; }
    public abstract string Persona { get; }

    public const string Product = "AI Insights";

    /// <summary>The browser tab's title: the page, then the product, and the product once where the page is named after it.</summary>
    public static string BrowserTitle(string? title) =>
        string.IsNullOrWhiteSpace(title) || title.Trim() == Product ? Product : $"{title.Trim()} · {Product}";
    public virtual string? Intro => null;
    public virtual string? RequiredRole => null;
    /// <summary>
    /// A list that names people though it needs no role: a manager's own people, by the reporting line. Privacy mode
    /// closes it, as it closes every list a role opens.
    /// </summary>
    public virtual bool NamesPeople => false;
    /// <summary>
    /// The report is its list: a subscription's email shows the headline figures and the list's first rows, and carries
    /// the whole list as a file (<see cref="ListForEmail"/>), where other reports send their figures and charts only.
    /// </summary>
    public virtual bool EmailsList => false;
    /// <summary>The list an email carries, once the page is built for it: the one its CSV export gives.</summary>
    internal Table? ListForEmail => EmailsList ? CsvTable : null;
    /// <summary>The columns of the list an email's body shows, by heading (the file has them all); none named, the first ones.</summary>
    public virtual IReadOnlyList<string> EmailColumns => [];
    public virtual bool AdminOnly => false;

    /// <summary>Whether the viewer may open this Admin page: a full administrator, or one whose Admin grant names its address. A page that holds the parts of two addresses says so itself.</summary>
    protected virtual bool MayOpenAdmin => Viewer.CanAdmin(Request.Path);

    /// <summary>Whether the viewer may make the change being posted: as <see cref="MayOpenAdmin"/>, unless the page's parts have rights of their own.</summary>
    protected virtual bool MayChangeAdmin => Viewer.CanAdmin(Request.Path);
    /// <summary>A page that shows no usage data and that an administrator outside the dashboard's levels may still open (the start page).</summary>
    public virtual bool OpenToAdmins => false;
    /// <summary>A page that admits, by a rule of its own, someone the dashboard's levels and grants do not (Seat holder details: a seat role). Its own refusal still applies.</summary>
    protected virtual bool AdmitsOwnWay => false;
    /// <summary>A page for anyone with an Admin page, and no one else (not a page of the Admin section itself).</summary>
    public virtual bool AdminsOnly => false;
    public virtual bool UsesFilters => true;
    /// <summary>
    /// A page whose figures do not follow the period filter says what window they use instead,
    /// shown in the filter bar where the period's dates usually are.
    /// </summary>
    public virtual string? OwnWindow => null;
    /// <summary>
    /// Whether the period chosen changes this page's figures. False for a page whose figures do not follow it
    /// and that has no window worth naming (a list as it stands today): the period box and its dates are left out. A
    /// page with a window of its own says it in <see cref="OwnWindow"/> instead.
    /// </summary>
    public virtual bool UsesPeriod => true;
    /// <summary>A box shown beside the period box (Agent inventory's calendar month), built with the page; null for none.</summary>
    public virtual HtmlString? BesidePeriod => null;
    /// <summary>The address value <see cref="BesidePeriod"/>'s box sets, which the filter bar then does not also carry as a hidden value.</summary>
    public virtual string? BesidePeriodKey => null;
    /// <summary>
    /// Whether the part of the organization chosen (Look inside a team) changes this page's figures. False for a
    /// page that is the whole tenant's whatever is picked, such as the license pool: the team box, and the links down
    /// the organization beside it, are left out.
    /// </summary>
    public virtual bool UsesTeam => true;
    /// <summary>The page counts the whole organization whoever opens it (3.4.0): its email says so, not the viewer's part.</summary>
    public virtual bool CountsWholeOrganization => false;
    /// <summary>
    /// The page's figures are the whole organization's and cannot be cut to a part of it (the Azure bill, every unit's
    /// tokens): it opens only to a viewer with organization-level access looking at the whole organization.
    /// </summary>
    public virtual bool NeedsWholeOrganization => false;
    /// <summary>Whether the viewer sees the whole organization: organization-level access, and no team chosen inside it.</summary>
    protected bool WholeOrganizationView => Ctx.Root is null;

    /// <summary>A role page that privacy mode still allows: it is about one person, on request (a data-subject request).</summary>
    public virtual bool AllowedInPrivacyMode => false;

    /* ---- A view of a leader's organization shared with the viewer (see Delegation) --------------------------------- */

    /// <summary>
    /// Whether a view of a leader's organization shared with the viewer opens this page: My people's usage, My people's
    /// agents and Person details, and no other. Elsewhere the address's leader (?for=) is not read at all.
    /// </summary>
    public virtual bool Delegable => false;

    /// <summary>
    /// The grant this request shows a leader's organization by, checked against the database on this request; null for the
    /// viewer's own. Set only on a <see cref="Delegable"/> page.
    /// </summary>
    public OrgGrant? ViewingFor { get; private set; }

    /// <summary>The views of other leaders' organizations shared with the viewer and in force now: on the pages a view opens, the start page, and a page that refused them.</summary>
    public IReadOnlyList<OrgGrant> SharedWithYou { get; protected set; } = [];

    /// <summary>Whether the viewer may open this page for their own organization, whatever the address asked for.</summary>
    public bool MayOpenOwn { get; private set; } = true;

    /// <summary>
    /// The organization root for this request: the leader of a grant checked on this request, else the viewer. The one
    /// place a page that a view opens takes whose organization it shows; never a value from the address.
    /// </summary>
    protected string? OrgRoot => ViewingFor?.LeaderUpn ?? Viewer.Upn;

    /// <summary>"&amp;for=leader" while viewing a leader's organization, for the links and forms that stay on the pages a view opens; else empty.</summary>
    protected string ForQuery => ViewingFor is { } g ? "&" + Delegation.Key + "=" + Uri.EscapeDataString(g.LeaderUpn) : "";

    /// <summary>The scope a view, an export or a refusal is audited under: whose organization a shared view showed, and by which grant.</summary>
    protected string AuditScope => ViewingFor is { } g ? Delegation.AuditScope(g) : Ctx.ScopeLabel;

    /// <summary>The views shared with the viewer, read where a page shows them; a database without the table shares none.</summary>
    protected async Task LoadSharedAsync()
    {
        if (Viewer.Upn is null) return;
        try { SharedWithYou = await Delegation.SharedWithAsync(Db, HttpContext.RequestServices, Viewer); }
        catch (Microsoft.Data.SqlClient.SqlException ex) { Failure(ex, "The views shared with you"); SharedWithYou = []; }
    }

    /// <summary>A link to one of the pages a view opens, for a leader's organization (null: the viewer's own), keeping the period.</summary>
    string SharedHref(string path, string? leaderUpn) => Ctx.Url(path, keepOrg: false, extra: leaderUpn is null ? null : Delegation.Key + "=" + Uri.EscapeDataString(leaderUpn));

    /// <summary>
    /// The views shared with the viewer as links to My people's usage for each leader, with their end: under a refusal,
    /// on the start page and on the pages a view opens. Empty where there are none.
    /// </summary>
    public HtmlString SharedLinks()
    {
        if (SharedWithYou.Count == 0 || PrivacyMode) return new("");
        var items = SharedWithYou.Where(g => ViewingFor is null || !string.Equals(g.LeaderUpn, ViewingFor.LeaderUpn, StringComparison.OrdinalIgnoreCase))
            .Select(g => $"<a href=\"{E(SharedHref("/leadership/my-people", g.LeaderUpn))}\">{E(g.Leader)}'s organization</a> <span class=\"muted\">(until {E(When(g.EndsUtc))})</span>").ToList();
        if (items.Count == 0) return new("");
        return new($"<p class=\"shared-links\"><b>{(ViewingFor is null ? "Organizations shared with you" : "Other organizations shared with you")}:</b> {string.Join(" · ", items)}</p>");
    }

    /// <summary>
    /// The line at the top of a page a view opens: whose organization it shows, who shared it and until when, the three
    /// pages for it, the way back to the viewer's own, and the other organizations shared with them. On the viewer's own
    /// page, only the organizations shared with them, where there are any. Null where there is nothing to say.
    /// </summary>
    public HtmlString? SharedViewBanner()
    {
        if (!Delegable || Denied is not null || PrivacyMode) return null;
        if (ViewingFor is not { } g) return SharedWithYou.Count == 0 ? null : new($"<div class=\"notice shared-view\">{SharedLinks().Value}</div>");
        var path = Request.Path.Value?.TrimEnd('/') ?? "";
        var pages = new[] { ("/leadership/my-people", "My people's usage"), ("/leadership/my-agents", "My people's agents") }
            .Where(p => !Pages.HiddenReports.IsOff(HiddenReports, p.Item1, Viewer))
            .Select(p => string.Equals(p.Item1, path, StringComparison.OrdinalIgnoreCase) ? $"<b>{E(p.Item2)}</b>" : $"<a href=\"{E(SharedHref(p.Item1, g.LeaderUpn))}\">{E(p.Item2)}</a>");
        var by = g.GivenAs == Delegation.AsAdmin ? $"by an administrator, {E(g.GivenByName ?? g.GivenByUpn)}" : $"by {E(g.Leader)}";
        var back = MayOpenOwn ? $"<a href=\"{E(SharedHref(path, null))}\">Back to your own organization</a>" : "<a href=\"/?home=1\">Back to the start page</a>";
        return new($"<div class=\"notice shared-view\" role=\"status\"><p><b>Viewing {E(g.Leader)}'s organization.</b> Shared with you {by}, until {E(When(g.EndsUtc))}. " +
            "It shows their people as they see them on these pages, and nothing else of theirs; it is not sent by email and cannot be passed on. Every page you open here is in the audit log.</p>" +
            $"<p>{string.Join(" · ", pages)} · Person details opens from a name. {back}</p>{SharedLinks().Value}</div>");
    }

    public List<Kpi> Kpis { get; } = [];
    public List<Panel> Panels { get; } = [];
    public string? Denied { get; private set; }
    public string? Notice { get; protected set; }
    /// <summary>The id of the panel the change behind <see cref="Notice"/> was made in: the message is shown there, where the page returns to.</summary>
    public string? NoticeAt { get; private set; }

    /// <summary>
    /// The tabs a long page is cut into, in order; none for a page shown whole. One tab's panels show at a time: each
    /// tab is a link to the page with ?tab=, so it works without script, and a form sent from a tab comes back to it.
    /// </summary>
    public virtual IReadOnlyList<PageTab> Tabs => [];

    /// <summary>The tab shown: the one the address names, else the first. Null for a page without tabs.</summary>
    public string? Tab => Tabs.Count == 0 ? null
        : Tabs.FirstOrDefault(t => string.Equals(t.Key, Request.Query["tab"].ToString(), StringComparison.OrdinalIgnoreCase))?.Key ?? Tabs[0].Key;

    /// <summary>
    /// Every tab's panels at once: an address that opens the page at a field (?focus=) without naming a tab, since the
    /// field may be on any of them, and a CSV export, which takes the page's list whichever tab holds it.
    /// </summary>
    public bool AllTabs => Tabs.Count > 0 && !Request.Query.ContainsKey("tab") && (Request.Query.ContainsKey("focus") || Request.Query["handler"] == "csv");

    /// <summary>Whether to build this tab's panels: it is the one shown, or the page has no tabs, or all are shown.</summary>
    protected bool OnTab(string key) => Tabs.Count == 0 || AllTabs || string.Equals(Tab, key, StringComparison.OrdinalIgnoreCase);

    /// <summary>The address of one of this page's tabs: the page, the tab, and the tenant where there are several.</summary>
    public string TabHref(string key) => Request.Path + "?tab=" + Uri.EscapeDataString(key) + TenantQuery;

    /// <summary>
    /// The panels with their ids, and their HTML carrying the id where it loads this page again (<see cref="PanelLinks"/>).
    /// A chart stays a chart: the view draws it at its panel's width first, then asks for the same (<see cref="AnchoredAt"/>).
    /// </summary>
    public IReadOnlyList<(Panel Panel, string Id, IHtmlContent Body)> PanelsShown()
    {
        var ids = PanelLinks.Ids(Panels.Select(p => (p.Id, p.Title)));
        return Panels.Select((p, i) => (p, ids[i], p.Body is HtmlString { Value: { } html } and not Charts.ChartSvg
            ? new HtmlString(AnchoredAt(html, ids[i])) : p.Body)).ToList();
    }

    /// <summary>HTML of the panel with this id, carrying the id where it loads this page again.</summary>
    public string AnchoredAt(string html, string id) => PanelLinks.Anchor(html, id, Request.Path, Request.PathBase);
    /// <summary>Privacy mode: pages that name people are refused (see Settings.PrivacyModeAsync).</summary>
    public bool PrivacyMode { get; private set; }
    /// <summary>Set when the data is older than the freshness limit: a banner on every page.</summary>
    public string? Stale { get; protected set; }

    /// <summary>Set by pages whose main table can be downloaded (named lists).</summary>
    protected Table? CsvTable { get; set; }

    protected abstract Task BuildAsync();

    /// <summary>
    /// Builds a report page with its queries answered from memory where the data has not changed since they last ran
    /// Who the viewer is and what they may see were settled before this, from the database; admin pages, the
    /// CSV and file exports and every form always read the database. A page that reads a list edited through the day
    /// is kept under that list's version, read for every page (see <see cref="Db"/>).
    /// </summary>
    /// <summary>
    /// Builds the page for the warm-up (PageWarmer): the same queries a viewer of the whole organization runs, with
    /// nothing rendered, logged or sent. Pages that name people are left out in privacy mode, as they are for everyone.
    /// </summary>
    internal async Task WarmAsync(Viewer viewer, int days)
    {
        Warming = true;
        Viewer = viewer;
        Ctx = await S.Contexts.CreateAsync(viewer, days, null);
        PrivacyMode = await S.Settings.PrivacyModeAsync();
        Zone = await S.Settings.ZoneAsync();
        if ((RequiredRole is not null || NamesPeople) && PrivacyMode && !AllowedInPrivacyMode) return;
        /* A beta report is not warmed: the warm-up's viewer is given no preview. */
        BetaReports = await Pages.HiddenReports.BetaAsync(S.Settings);
        HiddenReports = Pages.HiddenReports.ForViewer(await Pages.HiddenReports.GetAsync(S.Settings), BetaReports, viewer);
        if (Pages.HiddenReports.IsOff(HiddenReports, Request.Path, viewer)) return;
        await S.Stamp.EnsureAsync();
        using (QueryCache.Use()) await BuildAsync();
    }

    /// <summary>True while the warm-up builds the page: there is no request behind it, so no message from a redirect.</summary>
    protected bool Warming { get; private set; }

    /// <summary>
    /// True while the page is built for a report subscription's email (SubscriptionSender): a request made for the person,
    /// with their filters, but no one at a browser, so no message from a redirect.
    /// </summary>
    protected bool ForEmail { get; private set; }

    /// <summary>
    /// Builds the page for a report subscription's email, as the person would see it now: the same checks as their visit
    /// (their roles, sections, the report turned off or in beta, privacy mode), the same queries, from memory where they
    /// can be, and a line in the audit log, Email. Returns why not, as the page would say it, or null when it is built.
    /// </summary>
    internal async Task<string?> BuildForEmailAsync()
    {
        ForEmail = true;
        if (!await PrepareAsync()) return Denied;
        /* A list is built whole, as its export is, and not kept: one person's list of some tens of thousands of rows is no use to the next request. */
        if (EmailsList) await BuildAsync(); else await BuildCachedAsync();
        await S.Audit.WriteAsync(Viewer, "Email", Request.Path, AuditScope, $"days={Ctx.Days}{Request.QueryString}");
        return null;
    }

    /// <summary>Whether this report may be sent by email on a schedule (<see cref="CopilotInsights.Data.Subscriptions.Report"/>), for the link on its page.</summary>
    public bool Subscribable => ViewingFor is null && CopilotInsights.Data.Subscriptions.Report(Request.Path) is not null;

    async Task BuildCachedAsync()
    {
        if (AdminOnly) { await BuildAsync(); return; }
        await S.Stamp.EnsureAsync();
        using (QueryCache.Use()) await BuildAsync();
    }

    /// <summary>The zone times are shown in: Admin › Targets and assumptions, else the data's own, else the server's.</summary>
    public TimeZoneInfo Zone { get; private set; } = TimeZoneInfo.Utc;

    /// <summary>
    /// The zone the data's days and hours were cut in when it was loaded, by name ("Eastern Time"): for the reports that
    /// show an hour of the day or a weekday. The pages said "the reporting time zone", which named nothing.
    /// </summary>
    public string DataZone { get; private set; } = "the server's time zone";

    /// <summary>
    /// A chart a page puts inside its own HTML, drawn for where it will sit: on a phone (the narrow cookie
    /// theme.js sets) at the phone's width, else at <paramref name="width"/>, or as drawn when that is null. A chart a
    /// panel holds on its own is sized by the page layout; this is for the ones it cannot see.
    /// </summary>
    protected string Sized(Microsoft.AspNetCore.Html.HtmlString chart, int? width = null)
    {
        var narrow = !Warming && Request.Cookies["narrow"] == "1";
        return chart is CopilotInsights.Charts.ChartSvg c && (narrow || width is not null) ? c.Render(narrow ? 320 : width!.Value) : chart.Value ?? "";
    }

    /// <summary>A UTC time in that zone, with its name: "2026-10-02 08:45 Eastern Time".</summary>
    /// <summary>
    /// The age of a license count (3.1.3): the day it is for, and when the license tool last read who holds one. Was
    /// "Premium licenses today", which it is not: it is the holders on the period's last day, as the last read left them.
    /// </summary>
    protected string LicensesAsOf(CopilotInsights.Data.Totals t) =>
        $"held on {Ctx.End:d MMM yyyy}, license list read {When(t.LicensesReadUtc, "never")}";

    protected string When(DateTime? utc, string none = "not yet") => utc is null ? none : CopilotInsights.Data.Zones.Stamp(utc, Zone);

    /// <summary>
    /// Who to ask, on a page that was refused: up to three people granted the Admin role by name, so "an
    /// administrator can grant it" names someone. Nobody is named in privacy mode, and a group grant names no one.
    /// </summary>
    public IReadOnlyList<string> Administrators { get; protected set; } = [];

    protected async Task<IReadOnlyList<string>> AdministratorsAsync()
    {
        if (PrivacyMode) return [];
        try
        {
            /* Full administrators only: one limited to some Admin pages may not have Access among them. */
            return await Db.QueryAsync<string>(@"
DECLARE @full NVARCHAR(100) = CASE WHEN COL_LENGTH(N'dash.RoleGrant', N'Pages') IS NULL THEN N'' ELSE N' AND NULLIF(LTRIM(RTRIM(g.Pages)), N'''') IS NULL' END;
DECLARE @sql NVARCHAR(MAX) = N'
SELECT TOP (3) COALESCE(p.DisplayName, g.Principal)
FROM dash.RoleGrant AS g LEFT JOIN dash.Person AS p ON p.Upn = g.Principal
WHERE g.Role = N''Admin'' AND g.PrincipalType = N''User''' + @full + N'
ORDER BY CASE WHEN p.AccountEnabled = 1 THEN 0 ELSE 1 END, g.GrantedUtc;';
EXEC sys.sp_executesql @sql;");
        }
        catch (Microsoft.Data.SqlClient.SqlException) { return []; }
    }

    /// <summary>
    /// Where to ask for a page that was refused: the access profiles that give the role it needs (for an Admin page, ones
    /// whose Admin pages include it) and say where to request them, such as an Entra access package in My Access.
    /// </summary>
    public IReadOnlyList<(string Name, string Url)> RequestAccess { get; private set; } = [];

    /// <summary>Whether a profile that gives a section shows the whole company in it: by that row's own choice, or by any role of the profile that widens every section.</summary>
    public static bool OpensCompanyWide(bool rowForWholeCompany, IEnumerable<string> profileRoles) =>
        rowForWholeCompany || AccessRules.SeesWholeOrganization(null, new HashSet<string>(profileRoles, StringComparer.OrdinalIgnoreCase));

    async Task<IReadOnlyList<(string Name, string Url)>> RequestLinksAsync(string? role, string? section = null, bool named = false, bool wide = false)
    {
        if (role is null && section is null) return [];
        try
        {
            /* A profile gives the page when it holds the role, or a Sections row that opens the section (with named
               people, where the page names people: by the role its section's named lists need, or, for a list that
               has no role of its own, by the tick alone). */
            var rows = await Db.QueryAsync<(string Name, string Url, string Role, string? Pages, string? Sections, bool NamedPeople, bool OrgWide)>(@"
IF OBJECT_ID(N'dash.AccessProfile', N'U') IS NOT NULL
BEGIN
    DECLARE @sql NVARCHAR(MAX) = N'SELECT p.Name, p.RequestUrl, r.Role, r.Pages, '
        + CASE WHEN COL_LENGTH(N'dash.AccessProfileRole', N'Sections') IS NULL THEN N'CAST(NULL AS NVARCHAR(1000)), CAST(0 AS BIT)' ELSE N'r.Sections, r.NamedPeople' END + N', r.OrgWide
        FROM dash.AccessProfile AS p JOIN dash.AccessProfileRole AS r ON r.ProfileId = p.ProfileId
        WHERE p.RequestUrl LIKE N''https://%'' ORDER BY p.Name;';
    EXEC sys.sp_executesql @sql;
END");
            bool Gives((string Name, string Url, string Role, string? Pages, string? Sections, bool NamedPeople, bool OrgWide) r) =>
                string.Equals(r.Role, Roles.Sections, StringComparison.OrdinalIgnoreCase)
                    ? section is not null && Sections.Parse(r.Sections).Contains(section) && (role is null ? !named || r.NamedPeople : r.NamedPeople && Sections.Find(section)?.NamedRole == role)
                : string.Equals(r.Role, role, StringComparison.OrdinalIgnoreCase)
                    ? role != Roles.Admin || !CopilotInsights.Data.AdminPages.Limits(r.Pages) || CopilotInsights.Data.AdminPages.Parse(r.Pages).Contains(CopilotInsights.Data.AdminPages.Normalize(Request.Path))
                : role is null && section is not null && Sections.OfRole(r.Role).Contains(section);
            /* Refused for showing the whole company's figures: a profile that gives the section for a team alone would not open it,
               unless another role in it shows the whole company everywhere. */
            return rows.Where(r => Gives(r) && (!wide || OpensCompanyWide(r.OrgWide, rows.Where(x => x.Name == r.Name).Select(x => x.Role))))
                       .Select(r => (r.Name, r.Url)).Distinct().Take(3).ToList();
        }
        catch (Microsoft.Data.SqlClient.SqlException) { return []; }
    }

    /// <summary>The reports this viewer opens most, by path, most opened first; see <see cref="MostUsed"/>.</summary>
    public IReadOnlyList<string> MostUsedPaths { get; private set; } = [];

    /// <summary>The reports turned off in Admin › Reports shown, by path.</summary>
    public IReadOnlySet<string> HiddenReports { get; private set; } = new HashSet<string>();

    /// <summary>The reports in beta (Admin › Reports shown), by key: the ones this viewer may open show a Beta badge.</summary>
    public IReadOnlySet<string> BetaReports { get; private set; } = new HashSet<string>();

    /// <summary>Whether this page is a beta report the viewer sees (its badge).</summary>
    public bool IsBeta => BetaReports.Count > 0 && Nav.SectionsOf(Request.Path).Any(g => Pages.HiddenReports.Is(BetaReports, Nav.Key(g, g.Pages.First(p => string.Equals(p.Path, Request.Path.Value?.TrimEnd('/'), StringComparison.OrdinalIgnoreCase)))));

    protected async Task<bool> PrepareAsync()
    {
        /* A section granted across the whole organization widens that section's own pages, and no others. */
        WebNodes.Beat(HttpContext.RequestServices.GetRequiredService<TenantAccessor>(), HttpContext.RequestServices.GetRequiredService<ILogger<InsightsPage>>());
        var signedIn = await S.Viewers.GetAsync();
        Viewer = signedIn.ForSection(Nav.SectionFor(Request.Path, signedIn)?.Key);
        Ctx = await S.Contexts.CreateAsync(Viewer, Request, forPage: true);
        PrivacyMode = await S.Settings.PrivacyModeAsync();
        Zone = await S.Settings.ZoneAsync();
        DataZone = CopilotInsights.Data.Zones.Label(CopilotInsights.Data.Zones.Resolve(null, await S.Settings.ReportingTimeZoneAsync()));
        var off = await Pages.HiddenReports.GetAsync(S.Settings);
        BetaReports = await Pages.HiddenReports.BetaAsync(S.Settings);
        /* A beta report is gone, as one turned off is, for anyone not given a preview of it. */
        HiddenReports = Pages.HiddenReports.ForViewer(off, BetaReports, Viewer);
        if (HttpContext.RequestServices.GetService<MostUsed>() is { } most) MostUsedPaths = await most.PathsAsync(Viewer);
        /* A report an administrator turned off is not there, for anyone: its page, its files and its forms. */
        var turnedOff = !AdminOnly && Pages.HiddenReports.IsOff(HiddenReports, Request.Path, Viewer);
        /* A view of a leader's organization shared with the viewer: only on the pages it opens, named in the address and
           checked against a grant in force on this request. Anything else in the address (a leader who does not exist, one
           who shared nothing, a view that ran out or was ended, two leaders at once) is refused in the same words. */
        string? viewRefused = null;
        if (Delegable && Request.Query.TryGetValue(Delegation.Key, out var asked) && asked.Any(a => !string.IsNullOrWhiteSpace(a)))
        {
            var leader = asked.Count == 1 ? asked[0]!.Trim() : null;
            if (leader is not null && Viewer.Upn is { } me && string.Equals(leader, me, StringComparison.OrdinalIgnoreCase)) { /* their own organization: as if not named */ }
            else if (ForEmail) viewRefused = Delegation.NotByEmail;
            else if (leader is null || await Delegation.ValidAsync(Db, HttpContext.RequestServices, Viewer, leader) is not { } grant) viewRefused = Delegation.NotShared(leader ?? asked.ToString());
            else ViewingFor = grant;
        }
        /* What the page refuses, for the viewer's own organization or through a shared view. A view lets its holder past
           the level limit and the Leadership section's grant, for the pages it opens only: a report turned off, privacy
           mode and every other rule apply as they do to anyone. */
        string? Refusal(bool shared)
        {
            if (turnedOff && !Pages.HiddenReports.IsOff(off, Request.Path, Viewer)) return "This report is not open to you. An administrator can give you a preview of it in Admin › Access.";
            if (turnedOff) return "This report is turned off. An administrator can turn it back on in Admin › Reports shown.";
            if (!shared && !Viewer.Admitted && !AdmitsOwnWay && !(AdminOnly ? MayOpenAdmin : OpenToAdmins && Viewer.AnyAdmin)) return LimitRefusal(Viewer);
            if (NeedsWholeOrganization && Ctx.Root is not null)
                return Viewer.OrgWide ? "This page counts the whole organization. Choose the whole organization rather than a team inside it."
                    : "This page counts the whole organization, so it needs this section for the whole company. An administrator can give it in Admin › Access.";
            if (AdminsOnly && !Viewer.AnyAdmin) return "This page is for dashboard administrators.";
            if (AdminOnly && !MayOpenAdmin)
                return Viewer.AnyAdmin ? "This Admin page is not one of those your Admin role covers. A full administrator can add it in Admin › Access." : "This page is for dashboard administrators.";
            if (!shared && !Nav.SectionOpen(Request.Path, Viewer, HiddenReports) && Nav.SectionOf(Request.Path) is { Key: not null } g)
                return $"The {g.Persona} section is not among those granted to you. An administrator can grant it in Admin › Access.";
            if ((RequiredRole is not null || NamesPeople) && PrivacyMode && !AllowedInPrivacyMode)
                return "Privacy mode is on, so no page names anyone. An administrator sets it in Admin › Privacy and retention.";
            if (!shared && NamesPeople && RequiredRole is null && !Viewer.NamesIn(Nav.SectionOf(Request.Path)?.Key))
                return $"This page lists named people, so it needs the {Nav.SectionOf(Request.Path)?.Persona} section granted with the lists that name people. An administrator can tick that for you in Admin › Access.";
            if (RequiredRole is not null && !Viewer.Has(RequiredRole))
                return $"This page lists named people, so it needs the {Roles.Title(RequiredRole)} role. {Roles.Describe[RequiredRole]} An administrator can grant it.";
            return null;
        }
        var ownRefusal = Refusal(false);
        MayOpenOwn = ownRefusal is null;
        Denied = ViewingFor is not null ? Refusal(true) : viewRefused is not null && !turnedOff ? viewRefused : ownRefusal;
        /* A page's own rule, last: who it may show (Seat holder details, the holders of the viewer's lines of business). */
        if (Denied is null && await RefusalAsync() is { } own) Denied = own;
        Stale = await S.Freshness.BannerAsync();
        if (UsesFilters) await LoadMarkersAsync();
        /* An information icon on every field of the forms this page writes (see FieldTips). */
        try { _fieldTips = FieldTips.For(Request.Path, await Db.QueryAsync<(string Name, string? Description)>("SELECT Name, Description FROM dash.Setting;")); }
        catch (Microsoft.Data.SqlClient.SqlException) { _fieldTips = FieldTips.For(Request.Path, []); }
        /* The views shared with the viewer, where a page shows them: under a refusal (a way in for someone a view lets in
           to these pages only), and at the top of the pages a view opens. Not for an email, a download or a form. */
        var shows = !ForEmail && !Warming && HttpMethods.IsGet(Request.Method) && Request.Query["handler"].Count == 0;
        if (shows && (Denied is not null || Delegable)) await LoadSharedAsync();
        if (Denied is not null)
        {
            Administrators = await AdministratorsAsync();
            if (!turnedOff) RequestAccess = await RequestLinksAsync(AdminOnly ? Roles.Admin : RequiredRole, AdminOnly ? null : Nav.SectionOf(Request.Path)?.Key, NamesPeople && RequiredRole is null, NeedsWholeOrganization && !Viewer.OrgWide);
            await S.Audit.WriteAsync(Viewer, "Denied", Request.Path, AuditScope, Denied);
            Response.StatusCode = turnedOff ? 404 : 403;
            return false;
        }
        return true;
    }

    /// <summary>
    /// A page's own access rule, checked after every one above, on the page, its export, its name box and its email
    /// alike: the reason it is refused, or null to open it. Refused, it is answered and audited as the others are.
    /// </summary>
    protected virtual Task<string?> RefusalAsync() => Task.FromResult<string?>(null);

    /// <summary>What a viewer outside the dashboard's levels is told, on every page, export and form.</summary>
    public static string LimitRefusal(Viewer viewer) =>
        $"This dashboard is for leaders at levels 1 to {viewer.MaxLevel} of the organization" +
        (viewer.Level is { } l ? $"; you are at level {l}." : ", and your account is not placed in the org chart.") +
        (viewer.IsAdmin ? " As an administrator, you can open the Admin pages." : viewer.AnyAdmin ? " You can open the Admin pages your Admin role covers." : " An administrator can grant access in Admin › Access.");

    public virtual async Task<IActionResult> OnGetAsync()
    {
        if (!await PrepareAsync()) return Page();
        await BuildCachedAsync();
        await S.Audit.WriteAsync(Viewer, "View", Request.Path, AuditScope, $"days={Ctx.Days}{Request.QueryString}");
        return Page();
    }

    /// <summary>Whose names this page's name boxes may offer (see <see cref="CopilotInsights.Data.PersonLookup"/>); none unless the page says.</summary>
    public virtual CopilotInsights.Data.LookupKind Lookup => CopilotInsights.Data.LookupKind.None;

    /// <summary>
    /// The names a name box offers for what has been typed, as JSON: nothing under three letters, at most twenty, a
    /// first or a last name, sign-in or email address beginning with them. The page's own checks come first (its role, its section, privacy
    /// mode), and its scope decides who can be found. Each search is in the audit log, as a page view is.
    /// </summary>
    public async Task<IActionResult> OnGetPeopleAsync(string? q)
    {
        if (!await PrepareAsync()) return new JsonResult(Array.Empty<object>()) { StatusCode = Response.StatusCode };
        if (Lookup == CopilotInsights.Data.LookupKind.None) return NotFound();
        /* A name box is the viewer's own: nothing is looked up through a view of someone else's organization. */
        if (ViewingFor is not null)
        {
            await S.Audit.WriteAsync(Viewer, "Denied", Request.Path, AuditScope, "name lookup refused: " + Delegation.NotPassedOn);
            return new JsonResult(Array.Empty<object>()) { StatusCode = 403 };
        }
        /* In privacy mode nobody is offered by name, but on a page privacy mode leaves open (a person's own record, on request). */
        var none = PrivacyMode && !AllowedInPrivacyMode;
        var found = none ? [] : await CopilotInsights.Data.PersonLookup.FindAsync(Db, Ctx, Lookup, q);
        if (CopilotInsights.Data.PersonLookup.Term(q) is { } term)
            await S.Audit.WriteAsync(Viewer, "Lookup", Request.Path, AdminOnly ? null : Ctx.ScopeLabel, $"\"{term}\": {found.Count} offered");
        Response.Headers.CacheControl = "no-store";
        var team = CopilotInsights.Data.PersonLookup.OffersManagers(Lookup);
        return new JsonResult(found.Select(p => new
        {
            value = p.Upn, label = CopilotInsights.Data.PersonLookup.Label(p, team),
            name = p.Name ?? p.Upn, detail = CopilotInsights.Data.PersonLookup.Detail(p, team),
        }));
    }

    /// <summary>
    /// A box that takes a person: as three letters of a first name, a last name or an email address are typed, the
    /// people who match are offered (site.js asks <see cref="OnGetPeopleAsync"/>) in the box's own list, each with
    /// their department and address, and choosing one fills in the sign-in. The list is the page's, not the browser's
    /// (a datalist), which kept only the names that begin with what was typed, so a last name or an address found
    /// nothing. A sign-in typed in full is taken as it is, with or without script. <paramref name="list"/> names the
    /// list; each box has its own.
    /// </summary>
    protected string PersonBox(string name, string label, string? value, int size = 34, string? tip = null, string list = "people-found")
    {
        var lookup = E(Request.Path + "?handler=people" + TenantQuery);
        var text = tip is null ? E(label) : Beside(label, tip);
        var id = $"{list}-{++_boxes}";
        return $"<label>{text}<span class=\"lookup\"><input type=\"text\" name=\"{name}\" value=\"{E(value)}\" size=\"{size}\" autocomplete=\"off\" " +
               $"role=\"combobox\" aria-autocomplete=\"list\" aria-expanded=\"false\" aria-controls=\"{id}\" " +
               $"data-lookup=\"{lookup}\" data-min=\"{CopilotInsights.Data.PersonLookup.MinLetters}\" placeholder=\"3 letters of a name or email\"/>" +
               $"<span class=\"lookup-list\" id=\"{id}\" role=\"listbox\" hidden></span></span></label>";
    }

    int _boxes;

    public async Task<IActionResult> OnGetCsvAsync()
    {
        if (!await PrepareAsync()) return Page();
        await BuildAsync();
        if (CsvTable is null) return NotFound();
        await S.Audit.WriteAsync(Viewer, "Export", Request.Path, AuditScope, $"{CsvTable.Rows.Count} rows{Request.QueryString}");
        var name = Title.ToLowerInvariant().Replace(' ', '-') + $"-{Ctx.End:yyyyMMdd}.csv";
        return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(CsvTable.ToCsv())).ToArray(), "text/csv", name);
    }

    /// <summary>
    /// An admin change: only for administrators, always audited, then back to the page
    /// with a message. The action returns what it did, for the audit log and the message.
    /// </summary>
    protected Task<IActionResult> AdminChangeAsync(Func<Task<string>> change) => AdminChangeAsync(true, change);

    /// <summary>What a person is told of a failure: <paramref name="what"/> and a reference; the error goes to the web server's log under it.</summary>
    protected string Failure(Exception ex, string what) => Incident.Note(HttpContext.RequestServices.GetRequiredService<ILogger<InsightsPage>>(), ex, what);

    /// <param name="transactional">
    /// The change and its audit row commit together, or neither does. False only for an action that runs long or reaches
    /// outside the database (a rebuild, retention, a test email or webhook): it is audited when it ends, as before.
    /// </param>
    protected async Task<IActionResult> AdminChangeAsync(bool transactional, Func<Task<string>> change)
    {
        if (!await PrepareAsync()) return Page();
        if (await RefusedThroughViewAsync()) return StatusCode(403);
        /* On an Admin page, whoever may open it (a limited administrator, their own pages); elsewhere, full administrators. */
        if (!MayChangeAdmin)
        {
            await S.Audit.WriteAsync(Viewer, "Denied", Request.Path, null, "admin change refused");
            return StatusCode(403);
        }
        return Back(await AuditedAsync("Admin", transactional, change));
    }

    /// <summary>
    /// Whether a change is refused because the page was opened through a view of someone else's organization: a view
    /// is for reading, so nothing is changed from it, and above all no view is passed on. Audited when it is.
    /// </summary>
    async Task<bool> RefusedThroughViewAsync()
    {
        if (ViewingFor is null) return false;
        await S.Audit.WriteAsync(Viewer, "Denied", Request.Path, AuditScope, "change refused: " + Delegation.NotPassedOn);
        return true;
    }

    /// <summary>Work that follows an admin change, and what the person is told is left undone if it fails.</summary>
    protected sealed record Follow(Func<Task<string>> Work, string IfItFails);

    /// <summary>
    /// An admin change, then work that cannot run inside its transaction: a rebuild of the dashboard's tables, whose
    /// procedure commits as it goes and fails in a caller's transaction. The change and its audit row commit first.
    /// Only if they did, the work <paramref name="then"/> names runs (null: there is none), with an audit entry of its
    /// own. If it fails, the change stays saved and the person is told what was left undone, with a reference.
    /// </summary>
    protected async Task<IActionResult> AdminChangeThenAsync(Func<Task<string>> change, Func<Follow?> then)
    {
        if (!await PrepareAsync()) return Page();
        if (await RefusedThroughViewAsync()) return StatusCode(403);
        if (!MayChangeAdmin)
        {
            await S.Audit.WriteAsync(Viewer, "Denied", Request.Path, null, "admin change refused");
            return StatusCode(403);
        }
        var done = await AuditedAsync("Admin", true, change);
        if (_notChanged || then() is not { } follow) return Back(done);
        string said;
        try { said = await follow.Work(); }
        catch (Exception ex) when (ex is not OperationCanceledException) { said = Failure(ex, follow.IfItFails); }
        await S.Audit.WriteAsync(Viewer, "Admin", Request.Path, null, said);
        return Back(done + " " + said);
    }

    /* The change in hand was refused or failed, and nothing of it is saved: what follows a change does not run. */
    bool _notChanged;

    /// <summary>
    /// Back to the page after a change, with what it did: the same address without the handler, at the panel the form
    /// was sent from (its hidden <see cref="PanelLinks.Field"/>), where the message is then shown. Without the field,
    /// the page's top, as before.
    /// </summary>
    IActionResult Back(string done)
    {
        TempData["done"] = done;
        var at = Request.HasFormContentType ? PanelLinks.Valid(Request.Form[PanelLinks.Field].ToString()) : null;
        if (at is not null) TempData["at"] = at;
        var q = Request.Query.Where(kv => kv.Key != "handler").Select(kv => $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value.ToString())}").ToList();
        return Redirect(Request.Path + (q.Count > 0 ? "?" + string.Join("&", q) : "") + (at is null ? "" : "#" + at));
    }

    /// <summary>
    /// A change and its audit row, in one transaction where <paramref name="transactional"/>: the row says what was done,
    /// what was submitted (secrets masked) and the settings and role grants before and after. A change refused (its own
    /// message) or failed (a reference: the error is in the web server's log) is rolled back and audited as such.
    /// </summary>
    async Task<string> AuditedAsync(string kind, bool transactional, Func<Task<string>> change)
    {
        var submitted = AuditChange.Submitted(Request.HasFormContentType ? Request.Form.Select(kv => (kv.Key, kv.Value.ToString())) : []);
        try
        {
            if (!transactional)
            {
                var result = await change();
                await S.Audit.WriteAsync(Viewer, kind, Request.Path, null, result, AuditChange.Json(submitted, null, null));
                return result;
            }
            using var scope = new System.Transactions.TransactionScope(System.Transactions.TransactionScopeOption.Required,
                new System.Transactions.TransactionOptions { IsolationLevel = System.Transactions.IsolationLevel.ReadCommitted, Timeout = TimeSpan.FromMinutes(5) },
                System.Transactions.TransactionScopeAsyncFlowOption.Enabled);
            var before = await AuditChange.SnapshotAsync(Db);
            var done = await change();
            var after = await AuditChange.SnapshotAsync(Db);
            await S.Audit.WriteAsync(Viewer, kind, Request.Path, null, done, AuditChange.Json(submitted, before, after));
            scope.Complete();
            return done;
        }
        catch (ArgumentException ex)
        {
            /* Outside a transaction, part of it may already be done: said so, not "Not changed". */
            var refused = (transactional ? "Not changed: " : "Stopped: ") + ex.Message;
            _notChanged = true;
            await S.Audit.WriteAsync(Viewer, kind, Request.Path, null, refused, AuditChange.Json(submitted, null, null));
            return refused;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            /* Any failure: a database error, a transaction that could not commit, or one that would have reached a second
               server (NotSupportedException): audited, with a reference to the log. */
            _notChanged = true;
            var failed = Incident.Note(HttpContext.RequestServices.GetRequiredService<ILogger<InsightsPage>>(), ex,
                transactional ? "Not changed: it failed" : "It stopped with an error, and part of it may be done");
            await S.Audit.WriteAsync(Viewer, kind, Request.Path, null, failed, AuditChange.Json(submitted, null, null));
            return failed;
        }
    }

    /// <summary>
    /// A change a persona role may make (Security triaging a flag, a viewer saving their own view):
    /// the role checked, always audited, then back to the page with a message.
    /// </summary>
    protected async Task<IActionResult> RoleChangeAsync(string? role, Func<Task<string>> change)
    {
        if (!await PrepareAsync()) return Page();
        if (await RefusedThroughViewAsync()) return StatusCode(403);
        if (role is not null && !Viewer.Has(role))
        {
            await S.Audit.WriteAsync(Viewer, "Denied", Request.Path, null, $"change refused: needs {role}");
            return StatusCode(403);
        }
        return Back(await AuditedAsync("Change", true, change));
    }

    /// <summary>The line a revoke, reclaim or training list opens with, saying which levels it never lists; empty when none are.</summary>
    protected async Task<string> ProtectedNoteAsync()
    {
        var note = await CopilotInsights.Data.ProtectedLevels.NoteAsync(S.Settings);
        return note.Length == 0 ? "" : $"<p class=\"sub protected\">{E(note.Trim())}</p>";
    }

    /// <summary>
    /// What a page says when the tables it needs are not there. It said only "run Install-CopilotAudit.ps1
    /// -Dashboard", and a client that had run it saw the same line: the install had gone to another database, or this
    /// dashboard's account could not see the tables (OBJECT_ID is NULL for a table the account has no permission on).
    /// An administrator is told which are missing, in which database, as which account.
    /// </summary>
    protected async Task<string> NotSetUpAsync(string cannot, string version, params string[] objects)
    {
        var plain = $"{cannot}. An administrator sets this up by running Install-CopilotAudit.ps1 -Dashboard from {version} or later.";
        if (!Viewer.AnyAdmin || Warming || ForEmail) return plain;
        var names = string.Join(", ", objects.Select(o => "(N'" + o.Replace("'", "''") + "')"));
        var (database, account, missing) = (await Db.QueryAsync<(string Database, string Account, string? Missing)>($@"
SELECT DB_NAME(), USER_NAME(), STRING_AGG(n, N'|') FROM (VALUES {names}) AS o(n) WHERE OBJECT_ID(o.n) IS NULL;")).Single();
        return missing is null ? plain
            : $"{cannot}: {Joined(missing.Split('|'))} {(missing.Contains('|') ? "are" : "is")} not found in the {database} database, as this dashboard's account ({account}) sees it. " +
              $"Run Install-CopilotAudit.ps1 -Dashboard from {version} or later with -Database {database}. If it was run there, the account cannot see the tables: add it to the CopilotInsightsApp role in {database}.";
    }

    static string Joined(string[] items) => items.Length < 2 ? string.Join("", items) : string.Join(", ", items[..^1]) + " and " + items[^1];

    IReadOnlyList<CopilotInsights.Data.AssumptionValue>? _assumptions;

    /// <summary>
    /// How a figure is worked out: the formula, with the values put in, and the assumptions it rests on by their
    /// keys in the register (<see cref="CopilotInsights.Data.Assumptions"/>), each with its value now; for an administrator
    /// who may open the page it is set on, a link that opens that page at the field.
    /// </summary>
    protected async Task<KpiWhy> WhyAsync(string formula, params string[] keys)
    {
        _assumptions ??= await HttpContext.RequestServices.GetRequiredService<CopilotInsights.Data.AssumptionData>().AllAsync();
        var inputs = keys.Select(k => _assumptions.FirstOrDefault(a => a.Def.Key == k)).OfType<CopilotInsights.Data.AssumptionValue>()
            .Select(a => new WhyInput(a.Def.Label, a.Shown, !Warming && Viewer.CanAdmin(a.Def.Page) ? CopilotInsights.Data.Assumptions.EditHref(a.Def) : null,
                a.Def.Default is { } d ? (a.Def.Unit is { } u ? $"{d} {u}" : d) : null, CopilotInsights.Data.AssumptionReferences.For(a.Def))).ToList();
        return new(formula, inputs);
    }

    /// <summary>A figure's "how it is worked out" as HTML, for a page that draws its own tiles; _Report draws a Kpi's.</summary>
    protected static string WhyHtml(KpiWhy? w) => w is null ? "" :
        $"<details class=\"kwhy\"><summary>How it is worked out</summary><p>{E(w.Formula)}</p>" +
        (w.Inputs.Count == 0 ? "" : "<ul>" + string.Concat(w.Inputs.Select(i => $"<li>{E(i.Label)}: <b>{E(i.Value)}</b>" +
            (i.Href is null ? "" : $" · <a href=\"{E(i.Href)}\">Change it</a>") + BasisHtml(i) + "</li>")) + "</ul>") + "</details>";

    /// <summary>An assumption's default, why, and its source link, under its value (3.1.3).</summary>
    public static string BasisHtml(WhyInput i) => i.Basis.Length == 0 ? "" :
        $"<span class=\"kbasis\">{E(i.Basis)}" + (i.Ref?.SourceUrl is { } u ? $" <a href=\"{E(u)}\" target=\"_blank\" rel=\"noopener noreferrer\">Source: {E(i.Ref.SourceTitle ?? u)}</a>" : "") + "</span>";

    /// <summary>The message a change left for the page it redirected back to.</summary>
    protected void ShowDone()
    {
        if (Warming || ForEmail) return;
        if (TempData["done"] is string d) Notice = d;
        if (TempData["at"] is string at) NoticeAt = PanelLinks.Valid(at);
    }

    /* ---- forms the pages write themselves (anti-forgery token included) ---------------------- */

    /// <summary>
    /// The address of a report, the period and team kept, if this viewer may open it; null if not. A figure or
    /// row that leads to its detail links only where the detail would open: a leader without the Licensing role sees
    /// the count of licenses to take back, but no link to the list that names the people. The test is the menu's
    /// (<see cref="Nav.Allowed"/>), section role included; a page the menu does not list is open.
    /// </summary>
    protected string? Open(string path, string? extra = null) => Open(path, extra, keepOrg: true);

    /// <summary>
    /// The same, choosing whether the team shown is kept: a page that shows the whole organization whatever the team
    /// (Costs and savings) passes false, so its figures lead to lists of the whole organization, as they count it.
    /// </summary>
    protected string? Open(string path, string? extra, bool keepOrg) => Open(path, extra, keepOrg, null);

    /// <summary>The same for another period (3.4.0): a week's figure opens its page over the 7 days it counts.</summary>
    protected string? Open(string path, string? extra, bool keepOrg, int? days)
    {
        /* A path that carries its own query ("/forecasting/actions?kind=revoke") keeps it after the period and team. */
        var parts = path.Split('?', 2);
        var bare = parts[0];
        if (parts.Length > 1 && parts[1].Length > 0) extra = extra is null ? parts[1] : parts[1] + "&" + extra;
        var listed = false;
        foreach (var g in Nav.Groups)
            foreach (var page in g.Pages)
                if (string.Equals(page.Path, bare, StringComparison.OrdinalIgnoreCase))
                {
                    /* A page listed in several sections (Copilot on non-human accounts) opens through any the viewer may. */
                    listed = true;
                    if (g.OpenTo(Viewer) && Nav.Allowed(page, Viewer.ForSection(g.Key), PrivacyMode)) return Ctx.Url(bare, days: days, keepOrg: keepOrg, extra: extra);
                }
        return listed ? null : Ctx.Url(bare, days: days, keepOrg: keepOrg, extra: extra);
    }

    /// <summary>Compliance's Person record: everything recorded about one person's Copilot use.</summary>
    public const string PersonRecordPath = "/compliance/person";

    /// <summary>
    /// What a list's Licensed since column holds, shown behind the column's information icon (<see cref="SinceTips"/>).
    /// Every list of people who may hold a license has the column, read from bi.DimUser.LicensedSinceUtc beside the
    /// person's name.
    /// </summary>
    public const string LicensedSinceHelp = "Since when the person has held the Microsoft 365 Copilot license they hold today, from the license tool; blank for someone without one.";

    /// <summary>The information icon on a list's Licensed since column (<see cref="Table.Tips"/>).</summary>
    public static readonly IReadOnlyDictionary<string, string> SinceTips = new Dictionary<string, string> { ["Licensed since"] = LicensedSinceHelp };

    /// <summary>
    /// The order of a list sorted by Licensed since, for the column given (du.LicensedSinceUtc): licensed longest first,
    /// and people without a license last.
    /// </summary>
    public static string SinceOrder(string column, string then) => $"CASE WHEN {column} IS NULL THEN 1 ELSE 0 END {Paging.Kept}, {column}, {then}";

    /// <summary>
    /// A person's name in a list, linked to their Person record where this viewer may open it (the Compliance or Ad hoc
    /// reporting role, as the menu says, and the page neither turned off nor in beta for them); otherwise the name as
    /// text, as it always is in the CSV. days and dates: the period, or a list's own dates ("&amp;from=...&amp;to=..."),
    /// so the record covers the days of the row; neither, the page's period.
    /// </summary>
    protected object? PersonRecordCell(string? name, string? upn, int? days = null, string? dates = null) =>
        string.IsNullOrEmpty(upn) || CopilotInsights.Pages.HiddenReports.IsOff(HiddenReports, PersonRecordPath, Viewer)
        || Open(PersonRecordPath, "upn=" + Uri.EscapeDataString(upn) + dates, keepOrg: false, days) is not { } href ? name
        : new Link(name ?? upn, href);

    /* ---- names in lists that open their detail -------------------------------------------------
       One helper for each kind of thing a list names. Each gives a link only where this viewer may open the
       detail (Open, the menu's own test), and the plain text otherwise, so a list never shows a link that refuses.
       A CSV always carries the text. */

    /// <summary>A person's name, opening their Person record: the short name for <see cref="PersonRecordCell"/>.</summary>
    protected object? PersonCell(string? name, string? upn) => PersonRecordCell(string.IsNullOrWhiteSpace(name) ? upn : name, upn);

    /// <summary>Agent detail's address.</summary>
    public const string AgentDetailPath = "/agents/detail";

    /// <summary>An agent's name, opening Agent detail: by its key where the audit log knows it, else by its workbook id.</summary>
    protected object? AgentCell(string? name, int? agentKey, string? inventoryAgentId = null)
    {
        if (string.IsNullOrWhiteSpace(name) || (agentKey is null && string.IsNullOrEmpty(inventoryAgentId))) return name;
        var extra = agentKey is { } k ? $"agent={k}" : "inv=" + Uri.EscapeDataString(inventoryAgentId!);
        return Open(AgentDetailPath, extra) is { } href ? new Link(name, href) : name;
    }

    /// <summary>
    /// An agent owner's name, opening the agents they own (My agents for that owner), for those who may open another
    /// owner's: organization-wide viewers and administrators. Nothing in privacy mode, as the agent lists have it.
    /// </summary>
    protected object? OwnerCell(string? name, string? upn)
    {
        if (PrivacyMode) return null;
        var text = string.IsNullOrWhiteSpace(name) ? upn : name;
        if (string.IsNullOrWhiteSpace(upn) || !(Viewer.OrgWide || Viewer.AnyAdmin)) return text;
        return Open("/agents/mine", "owner=" + Uri.EscapeDataString(upn)) is { } href ? new Link(text ?? upn, href) : text;
    }

    /// <summary>An app's name, opening App detail.</summary>
    protected object? AppCell(string? name, int? appKey) =>
        string.IsNullOrWhiteSpace(name) || appKey is null || Open("/apps/detail", $"app={appKey}") is not { } href ? name : new Link(name, href);

    /// <summary>A department's name, opening Departments on it. The made-up rows (no department, smaller departments) stay text.</summary>
    protected object? DepartmentCell(string? department) =>
        string.IsNullOrWhiteSpace(department) || department.StartsWith('(') || department.StartsWith("Smaller ", StringComparison.OrdinalIgnoreCase)
        || Open("/adoption/departments", "dept=" + Uri.EscapeDataString(department)) is not { } href ? department : new Link(department, href);

    /// <summary>An Azure AI resource's name (a Foundry account, an AI app's resource), opening its detail.</summary>
    protected object? ResourceCell(string? name) =>
        string.IsNullOrWhiteSpace(name) || Open("/governance/ai-apps/resource", "r=" + Uri.EscapeDataString(name)) is not { } href ? name : new Link(name, href);

    /// <summary>A form that posts to one of the page's handlers. On a page with tabs it carries the tab shown, so the page comes back to it.</summary>
    protected string Form(string handler, string body, string? extraQuery = null) =>
        $"<form class=\"admin\" method=\"post\" action=\"{E(Request.Path + "?handler=" + handler + (extraQuery is null ? "" : "&" + extraQuery) + TabQuery + TenantQuery)}\">{Token()}{body}</form>";

    /// <summary>"&amp;tab=key" on a page with tabs, where the address named one; else empty (the first tab needs no naming).</summary>
    string TabQuery => Tabs.Count > 0 && Request.Query.ContainsKey("tab") && Tab is { } t ? "&tab=" + Uri.EscapeDataString(t) : "";

    /// <summary>A form on one line, posting back with the page's own query (its period, scope and filters).</summary>
    protected string InlineForm(string handler, string body)
    {
        var q = Request.Query.Where(kv => kv.Key is not ("handler" or "p" or "tenant")).Select(kv => $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value.ToString())}");
        return $"<form class=\"inline\" method=\"post\" action=\"{E(Request.Path + "?" + string.Join("&", q.Append("handler=" + handler)) + TenantQuery)}\">{Token()}{body}</form>";
    }

    /// <summary>"&amp;tenant=Name" with several tenants: a form posts to the tenant its page showed (see <see cref="TenantAccessor.SelectAsync"/>).</summary>
    protected string TenantQuery => HttpContext.RequestServices.GetService<TenantAccessor>()?.FormQuery is { } t ? "&" + t : "";

    /* The tips for this page's forms, read as the page is prepared. */
    IReadOnlyDictionary<string, string>? _fieldTips;

    /// <summary>A field's information icon, where the page has a tip for it.</summary>
    /// <summary>The information icon for a field a page writes itself, from the same tips.</summary>
    protected string FieldTip(string name, string label) => Tip(name, label);

    /// <summary>A label's words with the field's information icon beside them; the words alone where the field has no tip.</summary>
    protected string LabelWithTip(string name, string label) =>
        _fieldTips is { } tips && tips.TryGetValue(name, out var tip) ? Beside(label, tip) : E(label);

    string Tip(string name, string label) =>
        _fieldTips is { } tips && tips.TryGetValue(name, out var tip) ? ((HtmlString)InfoTip.Icon(tip, label)).Value ?? "" : "";

    /// <param name="tipBeside">The information icon beside the label's words, not under the box (see <see cref="Select(string, string, IEnumerable{string}, string?, bool)"/>).</param>
    protected string Input(string name, string label, string? value, int size = 24, string type = "text", bool tipBeside = false) =>
        $"<label>{(tipBeside ? LabelWithTip(name, label) : E(label))}<input type=\"{type}\" name=\"{name}\" value=\"{E(value)}\" size=\"{size}\"/>{(tipBeside ? "" : Tip(name, label))}</label>";   // after the field: a label's clicks go to its first control

    /// <param name="tipBeside">The information icon beside the label's words, not under the box: for a row whose other boxes have theirs there, so they all stay level with the button.</param>
    protected string Select(string name, string label, IEnumerable<string> options, string? selected, bool tipBeside = false) =>
        $"<label>{(tipBeside && _fieldTips is { } tips && tips.TryGetValue(name, out var tip) ? Beside(label, tip) : E(label))}<select name=\"{name}\">" +
        string.Concat(options.Select(o => $"<option{(o == selected ? " selected" : "")}>{E(o)}</option>")) + "</select>" + (tipBeside ? "" : Tip(name, label)) + "</label>";

    /// <summary>
    /// A label's words with its information icon after the last of them, as one piece of the label: left as two (the
    /// words, then the last word with its icon), a label that stacks its parts put the last word on a line of its own.
    /// </summary>
    protected static string Beside(string label, string tip) => $"<span class=\"lt\">{((HtmlString)InfoTip.After(label, tip)).Value}</span>";

    /// <summary>A choice whose stored value is not what the reader should see: "ActiveShare" is offered as "Share of people active".</summary>
    protected string Select(string name, string label, IEnumerable<(string Value, string Label)> options, string? selected, bool tipBeside = false) =>
        $"<label>{(tipBeside ? LabelWithTip(name, label) : E(label))}<select name=\"{name}\">" +
        string.Concat(options.Select(o => $"<option value=\"{E(o.Value)}\"{(o.Value == selected ? " selected" : "")}>{E(o.Label)}</option>")) + "</select>" + (tipBeside ? "" : Tip(name, label)) + "</label>";

    protected static string Button(string text, string? confirm = null, bool quiet = false) =>
        $"<button class=\"btn{(quiet ? " quiet" : "")}\" type=\"submit\"{(confirm is null ? "" : $" data-confirm=\"{E(confirm)}\"")}>{E(text)}</button>";

    /// <summary>A small x box that removes the item beside it, named for screen readers and asked to confirm.</summary>
    protected static string RemoveBox(string what) =>
        $"<button class=\"btn quiet x\" type=\"submit\" aria-label=\"{E(what)}\" title=\"{E(what)}\" data-confirm=\"{E(what)}?\">&#215;</button>";

    /// <summary>An explanation folded behind one line, opened by whoever wants it: the page stays short, and nothing is lost. Works without script, and prints open.</summary>
    protected static string Fold(string summary, string html) => $"<details class=\"phelp\"><summary>{E(summary)}</summary>{html}</details>";

    protected static string Hidden(string name, object? value) => $"<input type=\"hidden\" name=\"{name}\" value=\"{E(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture))}\"/>";

    /// <summary>A hidden anti-forgery field for forms the page writes itself.</summary>
    protected string Token()
    {
        var af = HttpContext.RequestServices.GetRequiredService<Microsoft.AspNetCore.Antiforgery.IAntiforgery>();
        var t = af.GetAndStoreTokens(HttpContext);
        return $"<input type=\"hidden\" name=\"{t.FormFieldName}\" value=\"{WebUtility.HtmlEncode(t.RequestToken)}\"/>";
    }

    protected static string E(string? s) => WebUtility.HtmlEncode(s ?? "");

    /* ---- helpers for pages ---------------------------------------------------- */

    /// <summary>"1 unit", "3 units": a count with its noun (the pages wrote "3 unit(s)").</summary>
    protected static string Count(int n, string noun, string? plural = null) => $"{n:#,0} {(n == 1 ? noun : plural ?? noun + "s")}";

    /// <summary>"is" for one, "are" for more: "1 unit is combined", "3 units are combined".</summary>
    protected static string Are(int n) => n == 1 ? "is" : "are";

    /// <summary>Where the figures are from, in a sentence: "the organization", or "this part of the organization".</summary>
    protected string Here => Ctx.Root is null && Viewer.OrgWide ? "the organization" : "this part of the organization";

    protected static string Pct(double? v) => Chart.Format(v, Fmt.Percent);
    /// <summary>
    /// Whether a table is there and holds a row. The table is named in code, never by a visitor. Asked in two steps: a
    /// statement naming a table that does not exist fails as it runs, whatever its CASE says first.
    /// </summary>
    protected async Task<bool> TableHasRowsAsync(string table)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(table, @"^[a-z]+\.[A-Za-z]+$")) throw new ArgumentException("Not a table name.", nameof(table));
        return await Db.ScalarAsync<int>($"IF OBJECT_ID(N'{table}', N'U') IS NULL SELECT 0; ELSE EXEC (N'SELECT CASE WHEN EXISTS (SELECT 1 FROM {table}) THEN 1 ELSE 0 END;');") == 1;
    }

    /// <summary>A section's name as the page's body carries it, for its color: lower case letters and hyphens only ("AI platforms" is "ai-platforms").</summary>
    public static string SectionSlug(string? persona) =>
        string.Join('-', new string((persona ?? "").ToLowerInvariant().Select(c => c is >= 'a' and <= 'z' ? c : ' ').ToArray()).Split(' ', StringSplitOptions.RemoveEmptyEntries));
    protected static string Num(double? v) => Chart.Format(v, Fmt.Count);
    protected static double? Ratio(double a, double b) => b > 0 ? a / b : null;
    /// <summary>The trend's points (days or weeks), oldest first, and their labels.</summary>
    protected IReadOnlyList<Bucket> Buckets() => Ctx.Buckets();
    protected IReadOnlyList<string> Labels()
    {
        var buckets = Ctx.Buckets();
        var axis = new Axis(buckets.Select(b => b.Label)) { Note = HeldBack(), LastDay = Ctx.Daily ? null : Ctx.End.ToString("d MMM") };
        /* A week the period covers only in part is not drawn (see Axis.Partial), nor a day held back. It
           stays in the trend's rows, which several pages add up for the period's totals. */
        for (var i = 0; i < buckets.Count; i++)
            if (buckets[i].Partial) axis.Partial.Add(i);
        foreach (var m in _markers)
        {
            var key = Ctx.Daily ? m.Day.Date : ReportContext.WeekEnding(m.Day);
            var i = buckets.ToList().FindIndex(b => b.Key == key);
            if (i >= 0) axis.Markers.Add(new(i, m.Label, m.Kind, m.Day));
        }
        return axis;
    }

    List<(DateTime Day, string Label, string Kind)> _markers = [];

    /// <summary>The events in the period, for the trend charts (Admin › Classifications and events).</summary>
    async Task LoadMarkersAsync()
    {
        try
        {
            _markers = await Db.QueryAsync<(DateTime, string, string)>(
                "SELECT Day, Label, Kind FROM dash.EventMarker WHERE Day BETWEEN @d0 AND @d1 ORDER BY Day;", new { d0 = Ctx.Start.AddDays(-6), d1 = Ctx.End });
        }
        catch (Microsoft.Data.SqlClient.SqlException) { _markers = []; }
    }
    protected string TrendNote => Ctx.Daily ? "Each point is a day." + (HeldBack() is null ? "" : " The two newest days of records are not drawn: Purview can deliver a record up to 48 hours late, so they may not all be in yet. The page's other figures count them.")
        : "Each point is a whole Saturday-to-Friday week, labeled by its Friday. A week the period covers only in part, at its start or not yet over, is not drawn; the page's other figures count its days.";

    /// <summary>Said of a line drawn to the period's last day (<see cref="Series.ToEnd"/>), in its chart's information.</summary>
    protected string ToEndNote =>
        $"The license line runs to the period's last day, {Ctx.End:d MMM}, and ends on the same number as the headline: licenses held are counted on a day, so a week not yet over, or a day whose records are still arriving, cannot make that line dip.";

    /// <summary>
    /// Said in a line under a daily trend: the day it is shown to, and why it stops short of the period. Each
    /// nightly load reads the last 48 hours again, because Purview can deliver a record that late; until it has, the two
    /// newest days of records may not all be in, so a daily trend leaves them out (see <see cref="ReportContext.DrawnTo"/>).
    /// Null on a weekly trend.
    /// </summary>
    protected string? HeldBack(string shown = "Shown") => Ctx.Daily && Ctx.DrawnTo < Ctx.End
        ? $"{shown} to {Ctx.DrawnTo:d MMM}. Records from the last 48 hours may not all be in yet, so the newest days are left out."
        : null;

    /// <summary>A table with a trend in each row, and that line under it: a sparkline has no room to say it.</summary>
    protected HtmlString WithTrendNote(HtmlString table) => new(table.Value + Chart.Held(HeldBack("Trends shown")));

    /// <summary>The CSV export of this page's list, with its current search and sort.</summary>
    protected string CsvUrl()
    {
        var q = Request.Query.Where(kv => kv.Key is not ("p" or "handler")).Select(kv => $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value.ToString())}");
        return Request.Path + "?" + string.Join("&", q.Append("handler=csv"));
    }

    /// <summary>Folds rows for groups smaller than the minimum into one "Smaller groups" row that itself reaches it (see <see cref="CopilotInsights.Data.SmallGroups"/>).</summary>
    protected List<T> FoldSmall<T>(IEnumerable<T> rows, Func<T, int> people, Func<IReadOnlyList<T>, T> combine, out int folded) =>
        CopilotInsights.Data.SmallGroups.Fold(rows, people, combine, Ctx.MinGroupSize, out folded);

    /// <summary>
    /// A count of people that is shown only at the minimum group size or more: the people who used one agent,
    /// for one, are a group, and an agent used by one person is that person's use. Null (a dash) below it.
    /// </summary>
    protected int? AtLeastMin(int people) => people >= Ctx.MinGroupSize ? people : null;

    /// <summary>
    /// The department chosen (?dept=), one of those offered, or null for every department, and a box to choose it
    /// that keeps the period and the part of the organization.
    /// </summary>
    protected (string? Chosen, HtmlString Picker) DepartmentFilter(IEnumerable<string> departments)
    {
        var list = departments.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(d => d, StringComparer.OrdinalIgnoreCase).ToList();
        var asked = Request.Query["dept"].FirstOrDefault();
        var chosen = list.FirstOrDefault(d => string.Equals(d, asked, StringComparison.OrdinalIgnoreCase));
        var options = string.Concat(list.Select(d =>
            $"<option value=\"{E(Ctx.Url(Request.Path, extra: "dept=" + Uri.EscapeDataString(d)))}\"{(d == chosen ? " selected" : "")}>{E(d)}</option>"));
        return (chosen, new HtmlString(
            $"<p class=\"sub\"><label>Department <select class=\"pick\" aria-label=\"Department\" data-navigate>" +
            $"<option value=\"{E(Ctx.Url(Request.Path))}\"{(chosen is null ? " selected" : "")}>All departments</option>{options}</select></label></p>"));
    }

    /// <summary>
    /// People's display names for their sign-ins: every Owner column shows a name. From the directory loaded from
    /// AD (audit.UserDirectory, everyone, Copilot users or not), else the report tables' (bi.DimUser). A sign-in neither
    /// knows (someone outside the directory, or a DOMAIN\name) is shown as it is.
    /// </summary>
    protected async Task<Func<string?, string?>> NamesAsync(IEnumerable<string?> signIns)
    {
        var keys = signIns.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToList();
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var chunk in keys.Chunk(1000))   // under SQL Server's 2,100 parameters
            foreach (var (upn, name) in await Db.QueryAsync<(string Upn, string Name)>(
                "SELECT UserPrincipalName, DisplayName FROM bi.DimUser WHERE UserPrincipalName IN @upns AND NULLIF(LTRIM(RTRIM(DisplayName)), N'') IS NOT NULL;", new { upns = chunk }))
                names[upn] = name;
        /* The directory has the owners who never used Copilot, whom the report tables do not. */
        var missing = keys.Where(k => !names.ContainsKey(k)).ToList();
        if (missing.Count > 0 && await Db.ScalarAsync<int>("SELECT CASE WHEN OBJECT_ID(N'audit.UserDirectory', N'U') IS NULL THEN 0 ELSE 1 END;") == 1)
            foreach (var chunk in missing.Chunk(1000))
                foreach (var (upn, name) in await Db.QueryAsync<(string Upn, string Name)>(
                    "SELECT UserPrincipalName, FullName FROM audit.UserDirectory WHERE UserPrincipalName IN @upns AND NULLIF(LTRIM(RTRIM(FullName)), N'') IS NOT NULL;", new { upns = chunk }))
                    names[upn] = name;
        return s => s is null ? null : names.TryGetValue(s.Trim(), out var n) ? n : s;
    }

    /// <summary>
    /// The same for a point on a trend: nobody is shown as 0, a count under the minimum as a gap. A day when two
    /// people used an agent is those two people's use, as much as the period's total is.
    /// </summary>
    protected double? PointAtMin(int people) => people == 0 ? 0 : AtLeastMin(people);

    /// <summary>
    /// A group's adoption, shown only where its license holders reach the minimum group size, as the charts and
    /// the digests rank it: a team of twelve with one license holder is that one person's use. Blank below it.
    /// </summary>
    protected string AdoptionAtMin(int activeLicensed, int licensed) =>
        Pct(licensed >= Ctx.MinGroupSize ? Ratio(activeLicensed, licensed) : null);

    /// <summary>The same, in words: "12 people", or "fewer than 5 people".</summary>
    protected string AgentPeople(int people) => people >= Ctx.MinGroupSize ? $"{people:#,0} people" : $"fewer than {Ctx.MinGroupSize} people";

    /// <summary>What a breakdown says under it when groups were folded: how many, and why.</summary>
    protected string FoldNote(int folded, string noun, string? plural = null) =>
        folded == 0 ? "" : $"{Count(folded, "smaller " + noun, "smaller " + (plural ?? noun + "s"))} {Are(folded)} combined, so no row describes fewer than {Ctx.MinGroupSize} people.";

    /* ---- Reading side by side -----------------------------------------------------------------------------------
       A page's queries that do not need each other's answers can start together and be awaited together: the page
       then takes about as long as its slowest, not their sum. Each query opens its own connection (Db); the query
       cache's switch flows with the tasks, and the request's memo is shared under a lock (RequestMemo). Only the reads
       run side by side: the page is built from their answers in order. */

    protected static async Task<(T1, T2)> Queries<T1, T2>(Task<T1> a, Task<T2> b)
    {
        await Task.WhenAll(a, b);
        return (a.Result, b.Result);
    }

    protected static async Task<(T1, T2, T3)> Queries<T1, T2, T3>(Task<T1> a, Task<T2> b, Task<T3> c)
    {
        await Task.WhenAll(a, b, c);
        return (a.Result, b.Result, c.Result);
    }

    protected static async Task<(T1, T2, T3, T4)> Queries<T1, T2, T3, T4>(Task<T1> a, Task<T2> b, Task<T3> c, Task<T4> d)
    {
        await Task.WhenAll(a, b, c, d);
        return (a.Result, b.Result, c.Result, d.Result);
    }

    protected static async Task<(T1, T2, T3, T4, T5)> Queries<T1, T2, T3, T4, T5>(Task<T1> a, Task<T2> b, Task<T3> c, Task<T4> d, Task<T5> e)
    {
        await Task.WhenAll(a, b, c, d, e);
        return (a.Result, b.Result, c.Result, d.Result, e.Result);
    }

    protected static async Task<(T1, T2, T3, T4, T5, T6)> Queries<T1, T2, T3, T4, T5, T6>(Task<T1> a, Task<T2> b, Task<T3> c, Task<T4> d, Task<T5> e, Task<T6> f)
    {
        await Task.WhenAll(a, b, c, d, e, f);
        return (a.Result, b.Result, c.Result, d.Result, e.Result, f.Result);
    }
}
