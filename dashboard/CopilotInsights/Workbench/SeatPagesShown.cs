using CopilotInsights.Pages;

namespace Governance.Web.Infrastructure;

/// <summary>
/// The Copilot seat pages an administrator can turn off in Admin › Reports shown, as the reports of AI Insights are:
/// gone from the menu and refused at their address, for everyone. Kept the same way, one row of dash.Setting a page
/// (<see cref="HiddenReports.Prefix"/> and its address). A seat page, Copilot seats included, can be marked Beta as a
/// report is (<see cref="HiddenReports.BetaPrefix"/>): then it is closed to everyone but full administrators and the
/// Preview role, on top of the Workbench's own access, which it never replaces.
/// </summary>
public static class SeatPagesShown
{
    const string P = WorkbenchSetup.PathPrefix;

    /// <summary>
    /// The pages that can be turned off, in the menu's order. Not Copilot seats, where a closed address goes; nor the
    /// pages the seats are set up on (Lines of business, Seat groups, Seat management roles and settings), as no Admin
    /// page can be turned off.
    /// </summary>
    public static readonly IReadOnlyList<NavPage> Pages =
    [
        new("Detailed audit", $"{P}/Reports/SeatAudit/Detail"),
        new("Duplicate review", $"{P}/Reports/SeatMultipleGroups"),
        new("Exception report", $"{P}/Reports/SeatAudit/Exceptions"),
        new("Hierarchy audit", $"{P}/Reports/SeatAudit"),
        new("Hierarchy mapping", $"{P}/Admin/SeatMapping"),
        new("New hire report", $"{P}/Reports/SeatAudit/NewHires"),
        new("Reservation summary", $"{P}/Reports/ReservationSummary"),
        new("Seat findings", $"{P}/Operations/Findings"),
        new("Sync and freshness", $"{P}/Operations/Sync"),
        new("Weekly reservation", $"{P}/Registry/Seats/Weekly"),
    ];

    /// <summary>
    /// Copilot seats, with its line-of-business pages and their Copilot Studio pages beneath it: never turned off (a
    /// closed address goes there), but it can be marked Beta, to try Copilot Seat Management with a few people first.
    /// </summary>
    public static readonly NavPage Seats = new("Copilot seats", $"{P}/Registry/Seats");

    /// <summary>The card Admin › Reports shown draws for them.</summary>
    public static NavGroup Choices => new("Copilot Seat Management", "Each line of business's Copilot license holders and their use", Pages);

    /// <summary>Every seat page that can be marked Beta: Copilot seats, then the pages that can be turned off.</summary>
    public static IReadOnlyList<NavPage> BetaPages { get; } = [Seats, .. Pages];

    /// <summary>
    /// The page an address belongs to: itself, or the deepest of these above it, so a page's exports and forms go with
    /// it and a page listed under another (New hire report, under Hierarchy audit) is its own.
    /// </summary>
    public static NavPage? At(string? path) => Deepest(Pages, path);

    /// <summary>As <see cref="At"/>, Copilot seats included: the seat page an address belongs to for its Beta mark.</summary>
    public static NavPage? Covering(string? path) => Deepest(BetaPages, path);

    static NavPage? Deepest(IEnumerable<NavPage> pages, string? path)
    {
        var p = (path ?? "").TrimEnd('/');
        return pages.Where(x => p.Equals(x.Path, StringComparison.OrdinalIgnoreCase) || p.StartsWith(x.Path + "/", StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(x => x.Path.Length).FirstOrDefault();
    }

    /// <summary>
    /// The page closed that an address belongs to, or null. <paramref name="hidden"/> is the pages turned off, or what
    /// <see cref="ClosedTo"/> gives for one person (turned off, or beta and not open to them).
    /// </summary>
    public static NavPage? Off(IReadOnlySet<string>? hidden, string? path) =>
        hidden is { Count: > 0 } && Covering(path) is { } page && HiddenReports.Is(hidden, page.Path) ? page : null;

    /// <summary>The pages turned off as Admin › Reports shown keeps them, without Copilot seats: a row for it turns nothing off.</summary>
    public static IReadOnlySet<string>? TurnedOff(IReadOnlySet<string>? hidden) =>
        hidden is not null && HiddenReports.Is(hidden, Seats.Path)
            ? new HashSet<string>(hidden.Where(h => !string.Equals(h.TrimEnd('/'), Seats.Path, StringComparison.OrdinalIgnoreCase)), StringComparer.OrdinalIgnoreCase)
            : hidden;

    /// <summary>Whether a seat page is marked Beta: with none, nothing about the seat pages changes for anyone.</summary>
    public static bool AnyBeta(IReadOnlySet<string>? beta) => beta is { Count: > 0 } && BetaPages.Any(p => HiddenReports.Is(beta, p.Path));

    /// <summary>
    /// The seat pages closed to one person: those turned off (<see cref="HiddenReports.GetAsync"/>), and those marked
    /// Beta (<see cref="HiddenReports.BetaAsync"/>) that are not open to them (<see cref="CopilotInsights.Infrastructure.Viewer.Previews"/>:
    /// a full administrator or the Preview role). A null viewer, someone not known, previews nothing. Read the answer
    /// with <see cref="Off"/>. It only closes: a page still needs the Workbench's own access, which this never gives.
    /// Pure, for the tests, and for code that works for a person who is not signed in.
    /// </summary>
    public static IReadOnlySet<string> ClosedTo(IReadOnlySet<string>? hidden, IReadOnlySet<string>? beta, CopilotInsights.Infrastructure.Viewer? viewer)
    {
        var off = TurnedOff(hidden) ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return AnyBeta(beta) ? HiddenReports.ForViewer(off, BetaOf(beta), viewer) : off;
    }

    /// <summary>The seat pages among those marked Beta.</summary>
    public static IReadOnlySet<string> BetaOf(IReadOnlySet<string>? beta) =>
        new HashSet<string>(BetaPages.Select(p => p.Path).Where(p => HiddenReports.Is(beta, p)), StringComparer.OrdinalIgnoreCase);

    /// <summary>The seat page marked Beta that an address belongs to and that is open to this person, for its Beta badge; else null.</summary>
    public static NavPage? Previewed(IReadOnlySet<string>? hidden, IReadOnlySet<string>? beta, CopilotInsights.Infrastructure.Viewer? viewer, string? path) =>
        Covering(path) is { } page && HiddenReports.Is(beta, page.Path) && Off(ClosedTo(hidden, beta, viewer), path) is null ? page : null;

    /// <summary>A menu without the pages turned off, and without a section left empty.</summary>
    public static IReadOnlyList<NavGroup> Shown(IReadOnlyList<NavGroup> groups, IReadOnlySet<string>? hidden) =>
        hidden is not { Count: > 0 } || groups.Count == 0 ? groups
        : [.. groups.Select(g => g with { Pages = [.. g.Pages.Where(p => Off(hidden, p.Path) is null)] }).Where(g => g.Pages.Count > 0)];

    /// <summary>A menu without the pages closed to this person: turned off, or beta and not open to them (<see cref="ClosedTo"/>).</summary>
    public static IReadOnlyList<NavGroup> Shown(IReadOnlyList<NavGroup> groups, IReadOnlySet<string>? hidden, IReadOnlySet<string>? beta, CopilotInsights.Infrastructure.Viewer? viewer) =>
        Shown(groups, ClosedTo(hidden, beta, viewer));
}

/// <summary>
/// After the Workbench's scope: a seat page turned off in Admin › Reports shown is refused, for administrators too, and
/// a seat page marked Beta is refused to anyone it is not open to (<see cref="SeatPagesShown.ClosedTo"/>). A page visit
/// is answered by the page that says so (<see cref="WorkbenchStatusPages"/>); anything else (a form post, a download)
/// is not found. It only refuses: a page let through still meets the Workbench's own rules after it. Settings that
/// cannot be read turn nothing off.
/// </summary>
public sealed class SeatPagesShownMiddleware(RequestDelegate next)
{
    /// <summary>The pages closed to this person (turned off, or beta and not open to them), for the request's links (<see cref="GovPage.PageShown"/>).</summary>
    public const string HiddenKey = "workbench-pages-off";

    /// <summary>The title of the page turned off, or in beta and not open to this person, that this request asked for.</summary>
    public const string OffKey = "workbench-page-off";

    /// <summary>Set when the page asked for was refused for being in beta, not turned off.</summary>
    public const string BetaKey = "workbench-page-beta";

    /// <summary>The title of the beta seat page this person previews on this request, for its Beta badge.</summary>
    public const string PreviewKey = "workbench-page-preview";

    /// <summary>The seat pages marked Beta, for the menu's Beta badges.</summary>
    public const string BetaSetKey = "workbench-pages-beta";

    public async Task InvokeAsync(HttpContext http, CopilotInsights.Infrastructure.Settings settings, ILogger<SeatPagesShownMiddleware> log)
    {
        IReadOnlySet<string>? hidden = null, beta = null;
        try
        {
            hidden = await HiddenReports.GetAsync(settings);
            beta = await HiddenReports.BetaAsync(settings);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "The reports turned off could not be read; every seat page is shown."); hidden = beta = null; }
        CopilotInsights.Infrastructure.Viewer? viewer = null;
        /* Only with a seat page in beta: the person is read as the site's pages read them (one read a request). */
        if (SeatPagesShown.AnyBeta(beta) && http.User.Identity?.IsAuthenticated == true)
        {
            try { viewer = await http.RequestServices.GetRequiredService<CopilotInsights.Infrastructure.ViewerService>().GetAsync(); }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "The person could not be read; the seat pages in beta are closed to them on this request."); }
        }
        var closed = SeatPagesShown.ClosedTo(hidden, beta, viewer);
        http.Items[HiddenKey] = closed;
        http.Items[BetaSetKey] = SeatPagesShown.AnyBeta(beta) ? SeatPagesShown.BetaOf(beta) : null;
        http.Items.Remove(PreviewKey);
        var path = http.Request.Path.Value;
        /* Turned off wins over beta: said as turned off, to everyone. */
        var off = SeatPagesShown.Off(SeatPagesShown.TurnedOff(hidden), path);
        if ((off ?? SeatPagesShown.Off(closed, path)) is { } page)
        {
            if (HttpMethods.IsGet(http.Request.Method) || HttpMethods.IsHead(http.Request.Method))
            {
                http.Items[OffKey] = page.Title;
                if (off is null) http.Items[BetaKey] = true;
                http.Response.StatusCode = StatusCodes.Status403Forbidden;
            }
            else http.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }
        if (SeatPagesShown.Previewed(hidden, beta, viewer, path) is { } previewed) http.Items[PreviewKey] = previewed.Title;
        await next(http);
    }
}

/// <summary>
/// The Beta badge beside the title of a seat page in beta, for the people it is open to, as a beta report shows one.
/// On the first heading of the page only, and not on the page that says a page was refused.
/// </summary>
[Microsoft.AspNetCore.Razor.TagHelpers.HtmlTargetElement("h1")]
public sealed class SeatPageBetaTagHelper : Microsoft.AspNetCore.Razor.TagHelpers.TagHelper
{
    const string DoneKey = "workbench-page-preview-shown";

    [Microsoft.AspNetCore.Razor.TagHelpers.HtmlAttributeNotBound, Microsoft.AspNetCore.Mvc.ViewFeatures.ViewContext]
    public Microsoft.AspNetCore.Mvc.Rendering.ViewContext? ViewContext { get; set; }

    /// <summary>The badge, as a beta report's: the same words and look.</summary>
    public const string Badge = " <span class=\"beta\" title=\"A beta page: open to administrators and to the people given a preview of it (Admin › Access)\">Beta</span>";

    public override void Process(Microsoft.AspNetCore.Razor.TagHelpers.TagHelperContext context, Microsoft.AspNetCore.Razor.TagHelpers.TagHelperOutput output)
    {
        var http = ViewContext?.HttpContext;
        if (http?.Items[SeatPagesShownMiddleware.PreviewKey] is not string title || http.Items.ContainsKey(DoneKey)) return;
        /* The page asked for, not another answering for it. */
        if (!string.Equals(SeatPagesShown.Covering(http.Request.Path.Value)?.Title, title, StringComparison.Ordinal)) return;
        http.Items[DoneKey] = true;
        output.PostContent.AppendHtml(Badge);
    }
}
