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
/// from the address, and no name box offers anyone. Through a view of a leader's organization shared with the viewer,
/// the person must report to that leader instead (<see cref="InsightsPage.OrgRoot"/>), checked on every request. Every
/// look and download is in the audit log, with the sign-in in the address it keeps. Not sent by email.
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
    public override bool Delegable => true;

    /// <summary>No box: the person comes from the link on My people's usage.</summary>
    protected override Panel? WhoseRecord(string? upn) => null;

    /// <summary>
    /// The person, only when they report to the organization's root, at any depth (the closure's rows below it: not the
    /// root themself): the viewer, or the leader of a view shared with them. The root is a parameter of the query, so it
    /// is in the key of every cached answer.
    /// </summary>
    protected override (string FromWhere, object Args)? WhoQuery(string upn) =>
        OrgRoot is not { } orgRoot ? null
        : (@"FROM bi.DimUser AS du
WHERE du.UserPrincipalName = @upn
  AND EXISTS (SELECT 1 FROM dash.OrgClosure AS c WHERE c.AncestorUpn = @orgRoot AND c.DescendantUpn = du.UserPrincipalName AND c.Depth > 0)", new { upn, orgRoot });

    /// <summary>
    /// The same refusal for someone outside the viewer's reporting line, a sign-in that does not exist and the viewer
    /// themself; one of their own people with no Copilot records is told so (they are on My people's usage already).
    /// </summary>
    protected override async Task<string> NotFoundAsync(string upn)
    {
        if (OrgRoot is { } orgRoot && await Db.ScalarAsync<int>(
                "SELECT COUNT(*) FROM dash.OrgClosure WHERE AncestorUpn = @orgRoot AND DescendantUpn = @upn AND Depth > 0;", new { orgRoot, upn }) > 0)
            return $"{upn} reports to {(ViewingFor is { } g ? g.Leader : "you")} and has no Copilot records yet: there is nothing to show beyond My people's usage.";
        return ViewingFor is { } shared ? Refusal(upn, shared.Leader) : Refusal(upn);
    }

    /// <summary>What anyone but one of the viewer's own people is told: not whether the sign-in exists.</summary>
    public static string Refusal(string upn) =>
        $"{upn} does not report to you in the directory, so their details are not shown. Person details is only for the people who report to you, at any depth: open it from My people's usage.";

    /// <summary>What anyone but one of the leader's people is told, through a view of the leader's organization: not whether the sign-in exists, nor the leader themself.</summary>
    public static string Refusal(string upn, string leader) =>
        $"{upn} does not report to {leader} in the directory, so their details are not shown. Through the view shared with you, Person details is only for the people who report to {leader}, at any depth: open it from My people's usage.";

    protected override async Task BuildAsync()
    {
        if (string.IsNullOrEmpty(Request.Query["upn"].FirstOrDefault()?.Trim()))
        {
            Panels.Add(new("Whose details", new HtmlString(
                $"<p>Choose a person on <a href=\"{E(Ctx.Url("/leadership/my-people", extra: ForQuery.Length == 0 ? null : ForQuery[1..]))}\">My people's usage</a>: each name there opens their details here, with the period chosen.</p>"),
                ViewingFor is { } g ? $"Person details is only for the people who report to {g.Leader}, at any depth, in the directory as it stands today."
                : "Person details is only for the people who report to you, at any depth, in the directory as it stands today.", "half"));
            return;
        }
        await base.BuildAsync();
    }
}
