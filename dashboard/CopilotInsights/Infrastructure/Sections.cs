namespace CopilotInsights.Infrastructure;

/// <summary>
/// The menu's sections as an administrator grants them (Admin › Access): each header in the menu is one section, and a
/// section no grant opens for a person is not in their menu, and its pages are refused. Whole organization and the lists
/// that name people come with the grant. The Workbench's two everyday sections are granted the same way; its central
/// roles (shown as Seat management, Seat management operator and Seat management auditor) stay roles. What the
/// Workbench's sections are called follows what it is used for (<see cref="Shown"/>): the stored keys never change.
/// </summary>
public static class Sections
{
    public const string Leadership = "leadership", Adoption = "adoption", Licensing = "licensing", Forecasting = "forecasting",
        Security = "security", Compliance = "compliance", Agents = "agents", AgentOnboarding = "agent-onboarding", Enablement = "enablement", Regions = "regions",
        People = "people", AppOwners = "app-owners", Governance = "governance", Platforms = "platforms", Adhoc = "adhoc", WeeklyReport = "weekly-report",
        WorkbenchOwnership = "wb-ownership", WorkbenchRegistry = "wb-registry";

    /// <param name="Key">What a grant stores (dash.RoleGrant.Sections).</param>
    /// <param name="Name">The header in the menu.</param>
    /// <param name="Who">Who it is for, in a few words.</param>
    /// <param name="NamedRole">The role its lists that name people need, which a grant with named people gives; null when it has none.</param>
    /// <param name="Workbench">One of the Governance Workbench's sections, offered only where the Workbench is set up.</param>
    /// <param name="AlwaysWide">It shows the whole organization to everyone who has it, whatever the grant says and whatever their level or team.</param>
    /// <param name="Admins">Full administrators have it without a grant, as they have the Admin pages (<see cref="AccessRules.WithAdminSections"/>).</param>
    public sealed record Section(string Key, string Name, string Who, string? NamedRole, bool Workbench = false, bool AlwaysWide = false, bool Admins = false);

    /// <summary>In the menu's order.</summary>
    public static readonly IReadOnlyList<Section> All =
    [
        new(Leadership, "Leadership", "Executives and department heads", null),
        new(Adoption, "Adoption", "Copilot program leads", Roles.Adoption),
        new(Licensing, "Licensing", "Licensing, IT asset management and FinOps", Roles.Licensing),
        new(Security, "Security", "Security operations", Roles.Security),
        new(Compliance, "Compliance", "Data protection and compliance", Roles.Compliance),
        new(Agents, "Agents", "Copilot Studio makers and the center of excellence", Roles.Agents),
        new(AgentOnboarding, AgentOnboardingName, "The center of excellence's agent onboarding tracker", null, AlwaysWide: true),
        new(Enablement, "Enablement", "Training leads and champions", Roles.Enablement),
        new(Forecasting, "Forecasting", "Finance, licensing and program leads", Roles.Licensing),
        new(Regions, "Regions", "Country, office and site leads", null),
        new(People, "People", "HR and people analytics", null),
        new(AppOwners, "App owners", "Microsoft 365 workload owners", null),
        new(Governance, "AI apps and controls", "Models, AI apps beyond Copilot and agent policies", null),
        new(Platforms, "AI platforms", "Teams running Foundry and GitHub Copilot", Roles.Platforms),
        new(Adhoc, AdhocName, "Analysts answering one-off questions", Roles.AdhocReporting),
        /* The weekly Copilot email's figures, company-wide totals with no names: its own role opens it and nothing else. */
        new(WeeklyReport, WeeklyReportName, "Readers of the weekly Copilot email", null, AlwaysWide: true, Admins: true),
        new(WorkbenchOwnership, "Ownership and approvals", "Requests, approvals and the workloads people own", null, true),
        new(WorkbenchRegistry, "Ownership registry", "Funding owners, workloads, seats and the service catalog", null, true),
    ];

    public static readonly IReadOnlyList<string> Keys = [.. All.Select(s => s.Key)];

    public static Section? Find(string? key) => All.FirstOrDefault(s => string.Equals(s.Key, key, StringComparison.OrdinalIgnoreCase));

    public static string NameOf(string key) => Find(key)?.Name ?? key;

    /// <summary>The Workbench's header in the menu while it holds Copilot seats per line of business only, and its name as the whole Workbench.</summary>
    public const string SeatManagement = "Copilot Seat Management", WholeWorkbench = "Governance Workbench";

    /// <summary>The names of the two report sections the menu shows as parts of their own, after the other reports.</summary>
    public const string AdhocName = "Ad hoc reporting", AgentOnboardingName = "Agent onboarding";

    /// <summary>The Weekly report section's name, which its role and its one page share.</summary>
    public const string WeeklyReportName = "Weekly report";

    /// <summary>A section full administrators have without a grant (<see cref="Section.Admins"/>).</summary>
    public static bool ForAdmins(string? key) => Find(key)?.Admins == true;

    /// <summary>What the Workbench is called on the pages: one name for what it is used for.</summary>
    public static string WorkbenchName(bool seatsOnly) => seatsOnly ? SeatManagement : WholeWorkbench;

    /// <summary>
    /// A section as the menu shows it. With Copilot seats only, the Workbench's menu is one header, Copilot Seat
    /// Management: the registry section is what puts it there (Copilot seats and Lines of business), so it carries that
    /// name, and Ownership and approvals, which opens nothing in that menu, says so. With the whole Workbench the two keep
    /// their own headers. Only the words differ: what a grant stores and what it opens are the same either way.
    /// </summary>
    public static Section Shown(Section s, bool seatsOnly) => !seatsOnly || !s.Workbench ? s
        : s.Key == WorkbenchRegistry ? s with { Name = SeatManagement, Who = "Business owners and seat admins, for their own line of business" }
        : s with { Name = s.Name + " (whole Workbench only)", Who = "Opens nothing while the Workbench holds Copilot seats only" };

    public static string NameOf(string key, bool seatsOnly) => Find(key) is { } s ? Shown(s, seatsOnly).Name : key;

    /// <summary>
    /// A grant that ticks only the Workbench's sections. Their own team or the whole organization says nothing about
    /// it: the Workbench shows by line of business, as a person's seat roles cover them.
    /// </summary>
    public static bool OnlyWorkbench(string? stored) => Parse(stored) is { Count: > 0 } keys && keys.All(k => Find(k)!.Workbench);

    /// <summary>Where Copilot seats is in the menu.</summary>
    public static string SeatsPlace(bool seatsOnly) => NameOf(WorkbenchRegistry, seatsOnly) + " › Copilot seats";

    /// <summary>Where the lines of business are in the menu: Funding owners with the whole Workbench.</summary>
    public static string LinesPlace(bool seatsOnly) => NameOf(WorkbenchRegistry, seatsOnly) + (seatsOnly ? " › Lines of business" : " › Funding owners");

    /// <summary>
    /// The sections a role granted before 3.1.0 opens, as it opened them: each persona role its own section (Licensing,
    /// Licensing and Forecasting), with its lists that name people. Every other role opens none.
    /// </summary>
    public static IReadOnlyList<string> OfRole(string? role) => role switch
    {
        Roles.Adoption => [Adoption],
        Roles.Licensing => [Licensing, Forecasting],
        Roles.Security => [Security],
        Roles.Compliance => [Compliance],
        Roles.Agents => [Agents],
        Roles.Enablement => [Enablement],
        Roles.Platforms => [Platforms],
        Roles.AdhocReporting => [Adhoc],
        Roles.WeeklyReport => [WeeklyReport],
        _ => [],
    };

    /// <summary>
    /// The sections a section brings with it. Agent onboarding brings Agents: its pages open the agents they list, so
    /// whoever is given it has Agents too. Never the other way round: Agents alone does not open Agent onboarding.
    /// </summary>
    public static IReadOnlyList<string> BroughtBy(string? key) =>
        string.Equals(key, AgentOnboarding, StringComparison.OrdinalIgnoreCase) ? [Agents] : [];

    /// <summary>
    /// A section that is not limited by the organization's structure: whoever has it sees the whole organization on its
    /// pages, whether the grant says their own team or the whole organization, and whatever their level. Agent onboarding
    /// is one: the tracker is the whole organization's agents being onboarded. Weekly report is another: its figures are
    /// the whole company's. Only its own pages: the Agents section Agent onboarding brings keeps what the grant says.
    /// </summary>
    public static bool AlwaysWholeOrganization(string? key) => Find(key)?.AlwaysWide == true;

    /// <summary>
    /// What a grant for their own team says after those words when it holds a section that always shows the whole
    /// organization: ", Agent onboarding always the whole company"; nothing otherwise.
    /// </summary>
    public static string AlwaysWideNote(string? stored) =>
        Parse(stored).Where(AlwaysWholeOrganization).ToList() is { Count: > 0 } always ? $", {Names(always)} always the whole company" : "";

    /// <summary>
    /// The known keys in a stored list, in the menu's order, with the sections they bring (<see cref="BroughtBy"/>);
    /// unknown ones are dropped. Everything that reads a grant's sections reads them through this, so a section that
    /// brings another does so wherever the grant came from, and a save stores both.
    /// </summary>
    public static IReadOnlyList<string> Parse(string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored)) return [];
        var given = stored.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var has = new HashSet<string>(given, StringComparer.OrdinalIgnoreCase);
        foreach (var k in given) has.UnionWith(BroughtBy(k));
        return [.. Keys.Where(has.Contains)];
    }

    /// <summary>What a grant stores: the known keys ticked, in the menu's order; null when none.</summary>
    public static string? Format(IEnumerable<string?>? ticked)
    {
        var list = Parse(string.Join(",", (ticked ?? []).Where(t => !string.IsNullOrWhiteSpace(t))));
        return list.Count == 0 ? null : string.Join(",", list);
    }

    /// <summary>The names of the stored keys, for messages and lists: "Leadership, Licensing".</summary>
    public static string Names(string? stored) => Names(Parse(stored));

    public static string Names(IEnumerable<string> keys) => string.Join(", ", keys.Select(NameOf));

    /// <summary>The names as the menu shows them for what the Workbench is used for.</summary>
    public static string Names(string? stored, bool seatsOnly) => Names(Parse(stored), seatsOnly);

    public static string Names(IEnumerable<string> keys, bool seatsOnly) => string.Join(", ", keys.Select(k => NameOf(k, seatsOnly)));

    /// <summary>The roles a grant of these sections with named people gives, for the pages that name people in them.</summary>
    public static IEnumerable<string> NamedRoles(IEnumerable<string> keys) =>
        keys.Select(k => Find(k)?.NamedRole).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase);
}
