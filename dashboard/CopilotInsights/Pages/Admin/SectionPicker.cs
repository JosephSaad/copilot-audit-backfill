using CopilotInsights.Infrastructure;
using Microsoft.AspNetCore.Html;

namespace CopilotInsights.Pages.Admin;

/// <summary>
/// The menu's sections as boxes to tick, each with who it is for, how many reports it holds and an information icon
/// naming them; then the whole organization or the holder's own part, and the lists that name people. The Workbench has
/// one step of its own (<see cref="WorkbenchStep"/>), under the name its menu has, holding everything that opens it: its
/// section and its central roles. The access editor and the profile editor both write it.
/// </summary>
public static class SectionPicker
{
    static string E(string? s) => System.Net.WebUtility.HtmlEncode(s ?? "");

    static string Icon(string text, string about) => ((HtmlString)InfoTip.Icon(text, about)).Value ?? "";

    /// <summary>The reports a section holds, by their names in the menu.</summary>
    /// <param name="seatsOnly">The Workbench holds Copilot seats only: its two sections hold what its one menu header shows.</param>
    public static IReadOnlyList<string> Reports(string key, bool seatsOnly = false) => key switch
    {
        Sections.WorkbenchOwnership => seatsOnly ? [] : ["Start", "My work", "Requests", "Report a consumption problem", "Recertification", "Exceptions", "Retirement", "Your Workbench roles"],
        Sections.WorkbenchRegistry => seatsOnly ? ["Copilot seats", "Lines of business"] : ["Funding owners", "Workloads", "Envelopes", "Copilot seats", "Services", "Control templates"],
        _ => [.. Nav.Groups.FirstOrDefault(g => g.Key == key)?.Pages.Where(p => !p.ManyTenants).Select(p => p.Title) ?? []],
    };

    /// <summary>What a section's information icon says: who it is for, its reports, and its lists that name people.</summary>
    public static string Tip(Sections.Section s, bool seatsOnly = false)
    {
        if (s.Workbench) return WorkbenchTip(s, seatsOnly);
        var named = Nav.Groups.FirstOrDefault(g => g.Key == s.Key)?.Pages.Where(p => p.Named || (s.NamedRole is not null && p.Role is not null)).Select(p => p.Title).ToList() ?? [];
        return $"{s.Name} ({s.Who}): {string.Join(", ", Reports(s.Key))}." +
               (named.Count > 0 ? $" Lists that name people, shown with Named people ticked: {string.Join(", ", named)}." : " It has no list that names people.") +
               (Sections.BroughtBy(s.Key) is { Count: > 0 } brings ? $" Ticking it gives {Sections.Names(brings)} too, and saves both: its pages open the agents they list. {Sections.Names(brings)} alone does not open it." : "") +
               (s.AlwaysWide ? $" {s.Name} always shows the whole company, whatever is chosen under it and whatever the person's level or team: {(s.Key == Sections.AgentOnboarding ? "every agent being onboarded" : "its figures are the whole company's")}. The choice applies to the other sections ticked." : "") +
               (GivenAsRole(s.Key) ? $" It is given as the role {s.Name}, under Other roles: this box is here only because it was ticked before." : "");
    }

    /// <summary>The same for one of the Workbench's sections, in the words of its menu.</summary>
    static string WorkbenchTip(Sections.Section s, bool seatsOnly)
    {
        var shown = Sections.Shown(s, seatsOnly);
        var central = $"The roles {Roles.Title(Roles.Governance)} and {Roles.Title(Roles.GovernanceOperator)}, and Admin, open it without a tick";
        if (!seatsOnly) return $"{shown.Name} ({shown.Who}): {string.Join(", ", Reports(s.Key))}. {central}.";
        return s.Key == Sections.WorkbenchRegistry
            ? $"Puts {shown.Name} in their menu, with {string.Join(" and ", Reports(s.Key, true))}. Copilot seats shows the lines of business where they hold a seat role (business owner or seat admin), " +
              $"which the line of business's own page gives; with no seat role they see the list of lines of business only. {central}, for every line of business. (Stored as {s.Key}.)"
            : $"{s.Name} holds the Workbench's requests and approvals. It opens nothing in the menu while the Workbench holds Copilot seats only: this box is here only because it was ticked before, " +
              $"and it counts again if the whole Workbench is turned on. (Stored as {s.Key}.)";
    }

    /// <summary>
    /// A section offered once, as its role under Other roles, and not as a box here: every report in it needs that role,
    /// so the box alone would open a header with nothing under it, and the role is one tick that touches no other section.
    /// Its box is still shown where a grant or a profile already has it ticked, so a save keeps what is stored.
    /// </summary>
    public static bool GivenAsRole(string key) => key is Sections.Adhoc or Sections.WeeklyReport;

    static string Box(Sections.Section s, IReadOnlySet<string> ticked, bool seatsOnly)
    {
        var shown = Sections.Shown(s, seatsOnly);
        var n = Reports(s.Key, seatsOnly).Count;
        return $"<label class=\"sec\"><input type=\"checkbox\" name=\"section\" value=\"{E(s.Key)}\"{(ticked.Contains(s.Key) ? " checked" : "")}/>" +
               $"<span class=\"sn\"><b>{E(shown.Name)}{Icon(Tip(s, seatsOnly), shown.Name)}</b><small>{E(shown.Who)}{(n == 0 ? "" : $" · {n} report{(n == 1 ? "" : "s")}")}{(Sections.BroughtBy(s.Key) is { Count: > 0 } brings ? $" · gives {E(Sections.Names(brings))} too" : "")}{(s.AlwaysWide ? " · always the whole company" : "")}</small></span></label>";
    }

    /// <summary>
    /// The boxes for AI Insights' sections, ticked where <paramref name="ticked"/> holds it. The Workbench's are not
    /// among them: they are in its own step, beside its roles.
    /// </summary>
    public static string Boxes(IReadOnlySet<string> ticked) =>
        "<div class=\"secgrid\">" + string.Concat(Sections.All.Where(s => !s.Workbench && (!GivenAsRole(s.Key) || ticked.Contains(s.Key))).Select(s => Box(s, ticked, false))) + "</div>";

    /// <summary>
    /// The Workbench's sections offered. With Copilot seats only that is the one that puts Copilot Seat Management in the
    /// menu; Ownership and approvals opens nothing there, so its box shows only where it is ticked already, and a save
    /// keeps what is stored. With the whole Workbench, both.
    /// </summary>
    public static IReadOnlyList<Sections.Section> WorkbenchOffered(IReadOnlySet<string> ticked, bool seatsOnly) =>
        [.. Sections.All.Where(s => s.Workbench && (!seatsOnly || s.Key == Sections.WorkbenchRegistry || ticked.Contains(s.Key)))];

    /// <summary>The legend of the Workbench's step: the name its menu has.</summary>
    public static string WorkbenchLegend(bool seatsOnly) => Sections.WorkbenchName(seatsOnly);

    /// <summary>
    /// Everything that opens the Workbench, in one place and under one name: the section, for a person's own line of
    /// business, then the three central roles, for every line of business, then where the work itself is given.
    /// </summary>
    /// <param name="withSections">False where this database cannot store sections yet: the roles only.</param>
    /// <param name="roleBoxes">The three central roles as boxes, as the editor draws its roles.</param>
    public static string WorkbenchStep(IReadOnlySet<string> ticked, bool seatsOnly, bool withSections, string roleBoxes) =>
        (withSections
            ? $"<p class=\"grouphead\">{(seatsOnly ? "For their own line of business" : "The everyday sections")}</p><div class=\"secgrid\">" +
              string.Concat(WorkbenchOffered(ticked, seatsOnly).Select(s => Box(s, ticked, seatsOnly))) + "</div>"
            : "") +
        $"<p class=\"grouphead\">{(seatsOnly ? "For every line of business: the central team" : "The central team")}</p>" +
        $"<fieldset class=\"roles\"><legend>Roles</legend>{roleBoxes}</fieldset>" +
        $"<p class=\"sub\">{E(WorkbenchNote(seatsOnly))}</p>";

    /// <summary>Under the Workbench's step: these tick which pages open; the work on them is given elsewhere, and where.</summary>
    public static string WorkbenchNote(bool seatsOnly) => seatsOnly
        ? "These open the pages. What a person does on them is their seat role: a line of business's business owner and seat admins are named on its page under Lines of business, " +
          "and the Platform Owner, FinOps and the other central seat roles in Admin \u203a Access \u203a Seat management roles."
        : "These open the pages. The work a person does on them is their Workbench role: a line of business's roles are given on its page under Funding owners, " +
          "and the central ones in Admin \u203a Access \u203a Workbench roles.";

    /// <summary>How much of the organization the ticked sections show, as two choices side by side.</summary>
    public static string Scope(bool orgWide) =>
        "<div class=\"seg\" role=\"radiogroup\" aria-label=\"How much of the organization\">" +
        $"<label><input type=\"radio\" name=\"orgWide\" value=\"false\"{(orgWide ? "" : " checked")}/> Their own team, these sections only</label>" +
        $"<label><input type=\"radio\" name=\"orgWide\" value=\"true\"{(orgWide ? " checked" : "")}/> Whole company, these sections only</label></div>";

    /// <summary>Beside a role that shows the whole company in every section its holder has (<see cref="AccessRules.SeesWholeOrganization"/>): what it does to everything else they hold.</summary>
    public const string CompanyWideNote = "<small>(also widens the sections they get from other grants and groups)</small>";

    /// <summary><see cref="CompanyWideNote"/> for the roles that widen every section; nothing for the others.</summary>
    public static string WidensNote(string role) => AccessRules.SeesWholeOrganization(null, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { role }) ? " " + CompanyWideNote : "";

    /// <summary>The lists that name people, one box for every ticked section that has them.</summary>
    public static string Named(bool named) =>
        $"<label class=\"check\"><input type=\"checkbox\" name=\"named\" value=\"true\"{(named ? " checked" : "")}/> Show the lists that name people in the ticked sections</label>";

    /// <summary>The help under the steps: what ticking does, and what levels still decide.</summary>
    public const string Help =
        "Each section box is a header in the menu. Ticked, the header and its reports appear; not ticked, the header is gone and its reports are refused, whatever the person's level. " +
        "Their own team is themselves and everyone under them in the directory; people at levels 1 and 2 always see the whole company in the sections they have. Whole company is for the sections ticked here: the roles Company-wide access and Ad hoc reporting widen every section the person has; the role Weekly report widens nothing. " +
        "Agent onboarding always shows the whole company, to everyone who has it: every agent being onboarded. " +
        "Named people adds the lists that name people (who has not started, unused licenses, flagged interactions, and in Leadership a manager's own people and their agents) in the ticked sections that have them; privacy mode and the minimum group size still apply.";
}
