using CopilotInsights.Infrastructure;
using Microsoft.AspNetCore.Html;

namespace CopilotInsights.Pages.Leadership;

/// <summary>
/// One of a manager's own people, opened from My people's usage: what Compliance's Person record shows of them (the
/// directory and license record, days active, interactions a day active and in the period, use over time, and each
/// interaction with its app, agent and web search), without the items for the Compliance role (security signals,
/// labeled content, resources read, record ids). Open as the two lists of a manager's own people are: the Leadership
/// section granted with the lists that name people, administrators too; privacy mode closes it. The person must report
/// to the viewer, at any depth, in the directory as it stands today: the viewer is the signed-in person, never a value
/// from the address, and no name box offers anyone. Every look and download is in the audit log, with the sign-in in
/// the address it keeps. Not sent by email.
/// </summary>
public sealed class PersonDetailsModel(PageServices s) : Compliance.PersonModel(s)
{
    public const string PagePath = "/leadership/person";

    public override string Title => "Person details";
    public override string Persona => "Leadership";
    public override string Intro => "One of the people who report to you, at any depth: their directory and license record, the days they used Copilot, their use over time, and each interaction in the period with its app, its agent and whether it searched the web. Open it from My people's usage by choosing a name. Each look and download is in the audit log, with whose details they were.";
    public override string? RequiredRole => null;
    public override bool NamesPeople => true;
    public override bool AllowedInPrivacyMode => false;
    public override CopilotInsights.Data.LookupKind Lookup => CopilotInsights.Data.LookupKind.None;
    protected override bool ComplianceItems => false;

    /// <summary>
    /// The dates My people's usage was shown with, where it was shown with dates of the viewer's own: its link carries
    /// them, so the person's figures cover the days of the row that was opened. Without them, the period.
    /// </summary>
    protected override (DateTime? From, DateTime? To)? OwnDates =>
        (Adhoc.AdhocScope.Date(Request.Query["from"].FirstOrDefault()), Adhoc.AdhocScope.Date(Request.Query["to"].FirstOrDefault())) is var (f, t) && (f is not null || t is not null) ? (f, t) : null;

    /// <summary>No box: the person comes from the link on My people's usage.</summary>
    protected override Panel? WhoseRecord(string? upn) => null;

    /// <summary>The person, only when they report to the viewer, at any depth (the closure's rows below the viewer: not the viewer themself).</summary>
    protected override (string FromWhere, object Args)? WhoQuery(string upn) =>
        Viewer.Upn is not { } me ? null
        : (@"FROM bi.DimUser AS du
WHERE du.UserPrincipalName = @upn
  AND EXISTS (SELECT 1 FROM dash.OrgClosure AS c WHERE c.AncestorUpn = @me AND c.DescendantUpn = du.UserPrincipalName AND c.Depth > 0)", new { upn, me });

    /// <summary>
    /// The same refusal for someone outside the viewer's reporting line, a sign-in that does not exist and the viewer
    /// themself; one of their own people with no Copilot records is told so (they are on My people's usage already).
    /// </summary>
    protected override async Task<string> NotFoundAsync(string upn)
    {
        if (Viewer.Upn is { } me && await Db.ScalarAsync<int>(
                "SELECT COUNT(*) FROM dash.OrgClosure WHERE AncestorUpn = @me AND DescendantUpn = @upn AND Depth > 0;", new { me, upn }) > 0)
            return $"{upn} reports to you and has no Copilot records yet: there is nothing to show beyond My people's usage.";
        return Refusal(upn);
    }

    /// <summary>What anyone but one of the viewer's own people is told: not whether the sign-in exists.</summary>
    public static string Refusal(string upn) =>
        $"{upn} does not report to you in the directory, so their details are not shown. Person details is only for the people who report to you, at any depth: open it from My people's usage.";

    protected override async Task BuildAsync()
    {
        if (string.IsNullOrEmpty(Request.Query["upn"].FirstOrDefault()?.Trim()))
        {
            Panels.Add(new("Whose details", new HtmlString(
                $"<p>Choose a person on <a href=\"{E(Ctx.Url("/leadership/my-people"))}\">My people's usage</a>: each name there opens their details here, with the period chosen.</p>"),
                "Person details is only for the people who report to you, at any depth, in the directory as it stands today.", "half"));
            return;
        }
        await base.BuildAsync();
    }
}
