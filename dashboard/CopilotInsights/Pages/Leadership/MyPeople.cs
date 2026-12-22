using CopilotInsights.Infrastructure;

namespace CopilotInsights.Pages.Leadership;

/// <summary>
/// A manager's own people, by name: everyone who reports to the viewer, at any depth, with their Copilot use over the
/// time range and whether they hold a license today. The list Ad hoc reporting's User usage gives for a manager's
/// organization, run by the same query, with whose organization fixed: the viewer's own, never one named in the
/// address, and no line of business or group. Open with the Leadership section; privacy mode closes it. By email it
/// comes with the list. A leader shares their organization from here (Who can see your organization), and someone a
/// leader or an administrator shared one with opens it here for that leader (see <see cref="Delegation"/>).
/// </summary>
public sealed partial class MyPeopleModel(PageServices s) : Adhoc.UserUsageModel(s)
{
    public override string Title => "My people's usage";
    public override string Persona => "Leadership";
    public override string Intro => "Everyone who reports to you, at any depth, with their Copilot use over the time range you choose: interactions, those in Copilot Chat, premium interactions, sessions, days active, first and last use, and whether they hold a Copilot license today. Show those who used Copilot or those who did not, and those who hold a license or not. The list is always of your own organization.";
    public override string? RequiredRole => null;
    public override bool NamesPeople => true;
    public override bool UsesPeriod => true;
    public override bool EmailsList => true;
    public override IReadOnlyList<string> EmailColumns => ["Person", "Department", "Licensed today", "Interactions", "Sessions", "Active days", "Last use"];
    /// <summary>The name box of Who can see your organization: the viewer's own people only, never through a view shared with them.</summary>
    public override CopilotInsights.Data.LookupKind Lookup => CopilotInsights.Data.LookupKind.OwnPeople;
    protected override bool OwnOrganization => true;
    protected override (DateTime? From, DateTime? To) Period => MyPeople.Period(Ctx);
    public override bool Delegable => true;

    /// <summary>
    /// A person's name opens Person details, with the period, or the viewer's own dates where the list is shown with
    /// them, so the details cover the days of the row; where that page is open to the viewer (not turned off, nor in beta for them).
    /// Through a view shared with the viewer, for the same leader.
    /// </summary>
    protected override object? PersonCell(string? name, string? upn) =>
        CopilotInsights.Pages.HiddenReports.IsOff(HiddenReports, PersonDetailsModel.PagePath, Viewer) ? name
        : new Link(name ?? upn, Ctx.Url(PersonDetailsModel.PagePath, extra: "upn=" + Uri.EscapeDataString(upn) + OwnDatesQuery + ForQuery));
}

/// <summary>What the two lists of a manager's own people share.</summary>
public static class MyPeople
{
    /// <summary>The report period as dates: the last 7 to 730 days ending on the latest day loaded, or blank for all the data.</summary>
    public static (DateTime? From, DateTime? To) Period(ReportContext c) => c.Choice == ReportContext.AllData ? (null, null) : (c.Start, c.End);
}

/// <summary>
/// The agents a manager's own people created or own, with their use of them over the time range: each agent's type,
/// creator, owner, environment and created date, and how many of those people used it and how often. The list Ad hoc
/// reporting's Agent usage gives for a manager's organization with "Created or owned", run by the same query, with whose
/// organization fixed: the viewer's own, and no relationship to choose. Open with the Leadership section; privacy mode
/// closes it. By email it comes with the list. Open, for a leader's organization, through a view shared with the viewer.
/// </summary>
public sealed class MyAgentsModel(PageServices s) : Adhoc.AgentUsageModel(s)
{
    public override string Title => "My people's agents";
    public override string Persona => "Leadership";
    public override string Intro => "The agents that the people who report to you, at any depth, created or own: each agent's type, creator, owner, environment and created date, and how many of your people used it over the time range you choose, how often, first and last. Choose the type of agent. The list is always of your own organization.";
    public override string? RequiredRole => null;
    public override bool NamesPeople => true;
    public override bool UsesPeriod => true;
    public override bool EmailsList => true;
    public override IReadOnlyList<string> EmailColumns => ["Agent", "Type", "Owner", "Users in your organization", "Interactions", "Last use"];
    public override CopilotInsights.Data.LookupKind Lookup => CopilotInsights.Data.LookupKind.None;
    protected override bool OwnOrganization => true;
    protected override (DateTime? From, DateTime? To) Period => MyPeople.Period(Ctx);
    protected override bool OwnedOnly => true;
    public override bool Delegable => true;
}
