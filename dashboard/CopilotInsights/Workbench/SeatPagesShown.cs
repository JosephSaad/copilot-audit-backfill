using CopilotInsights.Pages;

namespace Governance.Web.Infrastructure;

/// <summary>
/// The Copilot seat pages an administrator can turn off in Admin › Reports shown, as the reports of AI Insights are:
/// gone from the menu and refused at their address, for everyone. Kept the same way, one row of dash.Setting a page
/// (<see cref="HiddenReports.Prefix"/> and its address).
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
        new("Reservation summary", $"{P}/Reports/ReservationSummary"),
        new("Hierarchy audit", $"{P}/Reports/SeatAudit"),
        new("Exception report", $"{P}/Reports/SeatAudit/Exceptions"),
        new("New hire report", $"{P}/Reports/SeatAudit/NewHires"),
        new("Detailed audit", $"{P}/Reports/SeatAudit/Detail"),
        new("Duplicate review", $"{P}/Reports/SeatMultipleGroups"),
        new("Hierarchy mapping", $"{P}/Admin/SeatMapping"),
        new("Seat findings", $"{P}/Operations/Findings"),
        new("Sync and freshness", $"{P}/Operations/Sync"),
    ];

    /// <summary>The card Admin › Reports shown draws for them.</summary>
    public static NavGroup Choices => new("Copilot Seat Management", "Each line of business's Copilot license holders and their use", Pages);

    /// <summary>
    /// The page an address belongs to: itself, or the deepest of these above it, so a page's exports and forms go with
    /// it and a page listed under another (New hire report, under Hierarchy audit) is its own.
    /// </summary>
    public static NavPage? At(string? path)
    {
        var p = (path ?? "").TrimEnd('/');
        return Pages.Where(x => p.Equals(x.Path, StringComparison.OrdinalIgnoreCase) || p.StartsWith(x.Path + "/", StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(x => x.Path.Length).FirstOrDefault();
    }

    /// <summary>The page turned off that an address belongs to, or null.</summary>
    public static NavPage? Off(IReadOnlySet<string>? hidden, string? path) =>
        hidden is { Count: > 0 } && At(path) is { } page && HiddenReports.Is(hidden, page.Path) ? page : null;

    /// <summary>A menu without the pages turned off, and without a section left empty.</summary>
    public static IReadOnlyList<NavGroup> Shown(IReadOnlyList<NavGroup> groups, IReadOnlySet<string>? hidden) =>
        hidden is not { Count: > 0 } || groups.Count == 0 ? groups
        : [.. groups.Select(g => g with { Pages = [.. g.Pages.Where(p => Off(hidden, p.Path) is null)] }).Where(g => g.Pages.Count > 0)];
}

/// <summary>
/// After the Workbench's scope: a seat page turned off in Admin › Reports shown is refused, for administrators too. A
/// page visit is answered by the page that says so (<see cref="WorkbenchStatusPages"/>); anything else (a form post, a
/// download) is not found. Settings that cannot be read turn nothing off.
/// </summary>
public sealed class SeatPagesShownMiddleware(RequestDelegate next)
{
    /// <summary>The pages turned off, for the request's links (<see cref="GovPage.PageShown"/>).</summary>
    public const string HiddenKey = "workbench-pages-off";

    /// <summary>The title of the page turned off that this request asked for.</summary>
    public const string OffKey = "workbench-page-off";

    public async Task InvokeAsync(HttpContext http, CopilotInsights.Infrastructure.Settings settings, ILogger<SeatPagesShownMiddleware> log)
    {
        IReadOnlySet<string>? hidden = null;
        try { hidden = await HiddenReports.GetAsync(settings); }
        catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "The reports turned off could not be read; every seat page is shown."); }
        http.Items[HiddenKey] = hidden;
        if (SeatPagesShown.Off(hidden, http.Request.Path.Value) is { } page)
        {
            if (HttpMethods.IsGet(http.Request.Method) || HttpMethods.IsHead(http.Request.Method))
            {
                http.Items[OffKey] = page.Title;
                http.Response.StatusCode = StatusCodes.Status403Forbidden;
            }
            else http.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }
        await next(http);
    }
}
