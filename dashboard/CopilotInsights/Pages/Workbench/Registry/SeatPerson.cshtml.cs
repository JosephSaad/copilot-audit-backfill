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
/// privacy mode closes the page. Whom: decided by one keyed query against the Workbench's seat rows for the person and
/// the viewer's lines (<see cref="SeatPersonLinks.MaySql"/>); everyone else gets one refusal that says nothing of
/// whether the sign-in exists. Every look and download is in the audit log, with the sign-in in the address it keeps.
/// Not in the menu and not sent by email.
/// </para>
/// </summary>
public sealed class SeatPersonModel(PageServices s) : CopilotInsights.Pages.Compliance.PersonModel(s)
{
    public const string PagePath = SeatPersonLinks.PagePath;

    public override string Title => "Seat holder details";
    public override string Persona => "Copilot Seat Management";
    public override string Intro => "One person who holds a Copilot seat in a line of business you manage, or held one there in the period: their directory and license record, the days they used Copilot, their use over time, and each interaction in the period with its app, its agent and whether it searched the web. Open it by choosing a name on your line of business's seats. Each look and download is in the audit log, with whose details they were.";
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
        $"{upn} holds no Copilot seat in a line of business you manage, and held none there in the period shown, so their details are not shown. Seat holder details is only for the people who hold a seat in your line of business, or held one there in the period: open it from a name on its seats.";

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
        try
        {
            _may = HttpContext.RequestServices.GetService<Governance.Application.Data.Db>() is { } workbench
                   && await SeatPersonLinks.MayOpenAsync(workbench, Me, upn, from, to);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Notice = "Whose seat this is could not be checked, so their details are not shown. " + Failure(ex, "Checking the seats of your lines of business failed");
            return;
        }
        if (!_may)
        {
            Notice = Refusal(upn);
            /* Refused looks are kept as refusals, the download's too (it is answered 404, with no View or Export row). */
            if (!Warming) await S.Audit.WriteAsync(Viewer, "Denied", Request.Path, Ctx.ScopeLabel, $"not a seat holder of the viewer's lines{Request.QueryString}");
            return;
        }
        await base.BuildAsync();
    }
}
