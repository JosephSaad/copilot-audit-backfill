using CopilotInsights.Infrastructure;

namespace CopilotInsights.Pages.Leadership;

/// <summary>
/// A manager's own people, by name: everyone who reports to the viewer, at any depth, with their Copilot use over the
/// time range (how much, how regularly, in which apps, with agents, and whether it is rising or falling), whether they
/// are a heavy user, and whether they hold a license today and since when. The list Ad hoc reporting's User usage gives for a manager's
/// organization, run by the same query, with whose organization fixed: the viewer's own, never one named in the
/// address, and no line of business or group. Open with the Leadership section; privacy mode closes it. By email it
/// comes with the list. A leader shares their organization from here (Who can see your organization), and someone a
/// leader or an administrator shared one with opens it here for that leader (see <see cref="Delegation"/>).
/// </summary>
public sealed partial class MyPeopleModel(PageServices s) : Adhoc.UserUsageModel(s)
{
    public override string Title => "My people's usage";
    public override string Persona => "Leadership";
    public override string Intro => "Everyone who reports to you (or to the leader whose view is shared with you), at any depth, with their Copilot use over the time range you choose: how much, how regularly (days and weeks active), in Outlook, Teams, Word, Excel and PowerPoint, with agents, and whether their use is new, rising, steady, falling or stopped; who is a heavy user, and who held a Copilot license at the period's end and since when. Show those who used Copilot or not, those who hold a license or not, and those picking Copilot up or dropping off. The list is of your own organization, or of a leader's organization shared with you: never one chosen in the address.";
    public override string? RequiredRole => null;
    public override bool NamesPeople => true;
    public override bool UsesPeriod => true;
    public override bool EmailsList => true;
    /* Seven at most (ReportEmail.ListColumns): Licensed since took the place of Sessions. */
    public override IReadOnlyList<string> EmailColumns => ["Person", "Department", "Licensed at period end", "Licensed since", "Interactions", "Active days", "Last use"];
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

    protected override string PersonOpens => "their Person details for these dates, where that page is open to you";
}

/// <summary>What the two lists of a manager's own people share.</summary>
public static class MyPeople
{
    /// <summary>The report period as dates: the last 7 to 730 days ending on the latest day loaded, or blank for all the data.</summary>
    public static (DateTime? From, DateTime? To) Period(ReportContext c) => c.Choice == ReportContext.AllData ? (null, null) : (c.Start, c.End);
}

/// <summary>
/// The agents a manager's own people created, own or used, with their use of them over the time range: each agent's
/// type, creator, owner, environment and created date, and how many of those people used it and how often. An agent
/// built elsewhere that the people used is listed with their use of it. The list Ad hoc reporting's Agent usage gives
/// for a manager's organization, run by the same query, with the same Agents choice (Created, owned or used by
/// default) and whose organization fixed: the viewer's own. Open with the Leadership section; privacy mode closes it.
/// By email it comes with the list. Open, for a leader's organization, through a view shared with the viewer.
/// </summary>
public sealed class MyAgentsModel(PageServices s) : Adhoc.AgentUsageModel(s)
{
    public override string Title => "My people's agents";
    public override string Persona => "Leadership";
    public override string Intro => "The agents that the people who report to you (or to the leader whose view is shared with you), at any depth, created, own or used, wherever the agent was built: each agent's type, creator, owner, environment and created date, and how many of your people used it over the time range you choose, how often, first and last. Choose created or owned, used, either or both, and the type of agent. The list is of your own organization, or of a leader's organization shared with you: never one chosen in the address.";
    public override string? RequiredRole => null;
    public override bool NamesPeople => true;
    public override bool UsesPeriod => true;
    public override bool EmailsList => true;
    public override IReadOnlyList<string> EmailColumns => ["Agent", "Type", "Owner", "Created or owned in your organization", "Users in your organization", "Interactions", "Last use"];
    public override CopilotInsights.Data.LookupKind Lookup => CopilotInsights.Data.LookupKind.None;
    protected override bool OwnOrganization => true;
    protected override (DateTime? From, DateTime? To) Period => MyPeople.Period(Ctx);
    public override bool Delegable => true;
}
