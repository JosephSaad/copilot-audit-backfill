using System.Globalization;
using CopilotInsights.Infrastructure;

namespace CopilotInsights.Pages;

/// <summary>
/// Links to a person's Person record from outside the report pages: the seat management lists, which show each
/// person's Copilot use over whole weeks. Only where the viewer may open it, as the menu says (the Compliance or Ad hoc
/// reporting role, privacy mode, and the page not turned off or in beta for them), and for the days of the row.
/// </summary>
public static class PersonRecordLinks
{
    /// <summary>Whether Person record is among the pages this viewer may open. Pure, for the tests.</summary>
    public static bool Opens(Viewer? viewer, bool privacyMode, IReadOnlySet<string>? hidden) =>
        Nav.For(viewer, privacyMode, hidden: hidden).SelectMany(g => g.Pages)
            .Any(p => string.Equals(p.Path, InsightsPage.PersonRecordPath, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Whether the signed-in person may open Person record, read as the report pages read them. False when it cannot be
    /// read: the names then stay text, and the list still shows.
    /// </summary>
    public static async Task<bool> OpensAsync(HttpContext http, ILogger log)
    {
        if (http.User.Identity?.IsAuthenticated != true) return false;
        try
        {
            var viewer = await http.RequestServices.GetRequiredService<ViewerService>().GetAsync();
            var settings = http.RequestServices.GetRequiredService<Settings>();
            var hidden = HiddenReports.ForViewer(await HiddenReports.GetAsync(settings), await HiddenReports.BetaAsync(settings), viewer);
            return Opens(viewer, await settings.PrivacyModeAsync(), hidden);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Whether the person may open Person record could not be read; the names are shown without links.");
            return false;
        }
    }

    /// <summary>The person's record between two days, both included, in place of the period. Pure, for the tests.</summary>
    public static string Href(string upn, DateTime from, DateTime to) =>
        InsightsPage.PersonRecordPath + "?upn=" + Uri.EscapeDataString(upn) +
        "&from=" + from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "&to=" + to.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
