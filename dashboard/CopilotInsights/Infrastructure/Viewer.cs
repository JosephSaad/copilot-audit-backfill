using System.Security.Claims;
using System.Security.Principal;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace CopilotInsights.Infrastructure;

/// <summary>The roles an admin can grant. Admin runs the admin module; Organization sees everyone; the rest unlock a persona's named detail.</summary>
public static class Roles
{
    public const string Admin = "Admin", Organization = "Organization", Adoption = "Adoption", Licensing = "Licensing",
        Security = "Security", Compliance = "Compliance", Agents = "Agents", Enablement = "Enablement";

    /// <summary>
    /// The Governance Workbench's page roles. They open its central pages; they show no usage data, so they never let
    /// anyone past the dashboard's level limit and never widen to the whole organization.
    /// </summary>
    public const string Governance = "Governance", GovernanceOperator = "GovernanceOperator", GovernanceAuditor = "GovernanceAuditor";

    public static readonly string[] Workbench = [Governance, GovernanceOperator, GovernanceAuditor];

    /// <summary>
    /// A grant of menu sections (see <see cref="Infrastructure.Sections"/>): the sections ticked, whole organization or the
    /// holder's own part, and whether the lists that name people show in them. Held, it lets its holder in at any level.
    /// </summary>
    public const string Sections = "Sections";

    /// <summary>
    /// Preview opens every beta report and beta Copilot seat page (Admin › Reports shown) inside what the holder sees already; a grant made
    /// before 3.2.0 that names some reports (dash.RoleGrant.Pages) opens those only. Stories curates the success stories. Neither shows usage data, so neither lets anyone past the level limit.
    /// </summary>
    public const string Preview = "Preview", Stories = "Stories";

    /// <summary>The AI platforms section's lists that name people: who holds each GitHub Copilot seat.</summary>
    public const string Platforms = "Platforms";

    /// <summary>
    /// Ad hoc reporting: its own menu section, Agent usage and User usage, which list named people for any manager's
    /// organization, line of business or AD group the holder chooses, whatever their own place in it.
    /// </summary>
    public const string AdhocReporting = "AdhocReporting";

    /// <summary>
    /// Weekly report: its own menu section, the weekly Copilot email's figures for any week, company-wide totals with no
    /// names. It opens that section and nothing else: no other section, and no wider view anywhere else.
    /// </summary>
    public const string WeeklyReport = "WeeklyReport";

    /// <summary>
    /// Glossary manager: the glossary's review, for the Center of Excellence. Reads what readers asked, suggested and voted,
    /// answers or rejects it, proposes a new wording for an entry, approves or rejects a proposal, and lists the approved
    /// changes for the next release. Nobody changes a definition in the dashboard: an approved change is made in the
    /// product's files, in a release. Shows no usage data, so it lets nobody past the level limit. Full administrators have it.
    /// </summary>
    public const string GlossaryManager = "GlossaryManager";

    public static readonly string[] All = [Admin, Organization, Adoption, Licensing, Security, Compliance, Agents, Enablement, Governance, GovernanceOperator, GovernanceAuditor, Sections, Preview, Stories, Platforms, AdhocReporting, WeeklyReport, GlossaryManager];

    public static bool IsWorkbench(string role) => Workbench.Contains(role, StringComparer.OrdinalIgnoreCase);

    /// <summary>The roles that never let their holder past the level limit: Admin, the Workbench's, Preview, Stories and Glossary manager.</summary>
    public static bool Admits(string role) =>
        !string.Equals(role, Admin, StringComparison.OrdinalIgnoreCase) && !IsWorkbench(role)
        && !string.Equals(role, Preview, StringComparison.OrdinalIgnoreCase) && !string.Equals(role, Stories, StringComparison.OrdinalIgnoreCase)
        && !string.Equals(role, GlossaryManager, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// How a role is named on the pages. The Workbench's three keep their stored codes (Governance, GovernanceOperator,
    /// GovernanceAuditor), so every grant keeps working, but show as Seat management: the menu section called
    /// Governance holds AI apps and controls beyond Copilot, which these roles do not open. Organization is shown by what
    /// it does, so it is not taken for a section grant's choice of the whole company, which widens its own sections only.
    /// </summary>
    public static string Title(string role) => role switch
    {
        Governance => "Seat management",
        GovernanceOperator => "Seat management operator",
        GovernanceAuditor => "Seat management auditor",
        AdhocReporting => "Ad hoc reporting",
        WeeklyReport => "Weekly report",
        GlossaryManager => "Glossary manager",
        Organization => "Company-wide access (all sections)",
        _ => role,
    };

    /// <summary>
    /// The same, for what the Workbench is used for: with the whole Workbench its three roles open more than seats, and
    /// are named for it (Workbench, Workbench operator, Workbench auditor), as the Admin menu names its pages.
    /// </summary>
    public static string Title(string role, bool seatsOnly) =>
        seatsOnly || !IsWorkbench(role) ? Title(role) : Title(role).Replace("Seat management", "Workbench", StringComparison.Ordinal);

    public static readonly Dictionary<string, string> Describe = new()
    {
        [Admin] = "Runs the admin module: access, settings, reference data, health and the audit log; or only the Admin pages ticked for them. Sees no usage data by itself.",
        [Organization] = "Shows the whole company in every section this person has, from any grant or group, with the company-wide pages in them (such as license pool, budget, costs and AI spend). Opens no section by itself. Power BI's Organization role follows it. (Stored as Organization.)",
        [Adoption] = "The Adoption section, and in it the named people who were licensed but have not started.",
        [Licensing] = "The Licensing and Forecasting sections, and in them the named unused licenses, unlicensed Copilot Chat users and license recommendations.",
        [Security] = "The Security section, and in it the individual interactions flagged for jailbreak, prompt injection or a block by a Purview policy.",
        [Compliance] = "The Compliance section, and in it who accessed which sensitivity-labeled or blocked files.",
        [Agents] = "The Agents section, and in it the named people using each agent.",
        [Enablement] = "The Enablement section, and in it the named champions and people who may need support.",
        [Governance] = "Copilot Seat Management for every line of business: Copilot seats, Lines of business, the seat reports and the seat findings. It needs no section ticked, and shows no usage data. (Stored as Governance.)",
        [GovernanceOperator] = "Everything Seat management opens, and the operator pages: sync and freshness, and reading the seats on demand. (Stored as GovernanceOperator.)",
        [GovernanceAuditor] = "The seat reports and the audit trail, read only, with exports. Copilot seats itself needs the Copilot Seat Management section ticked as well. (Stored as GovernanceAuditor.)",
        [Sections] = "The menu sections ticked on the grant, for the holder's own part of the organization or the whole of it, with or without the lists that name people.",
        [Preview] = "Every beta report and beta Copilot seat page (Admin › Reports shown sets which are beta), in the sections and seat pages the holder sees already, as those show them. Shows nothing else.",
        [Stories] = (CopilotInsights.Data.SuccessStories.Offered ? "" : "No longer offered: success stories are not shown, and this role opens nothing; untick it to remove it. Was: ") + "Curates the success stories: sees every story entered, edits, approves or declines them, and ticks the ones the weekly report quotes. Shows no usage data.",
        [Platforms] = "The AI platforms section, and in it the named holders of GitHub Copilot seats, idle seats and seats held by people who have left.",
        [AdhocReporting] = "The Ad hoc reporting section: Agent usage, User usage, Compare two teams and Person record, for any manager's organization, line of business or group, with dates of their choosing and CSV exports. Like Company-wide access, it also shows the whole company in every other section this person has.",
        [GlossaryManager] = "Reviews the glossary for the Center of Excellence on the Glossary review page: answers or rejects readers' questions and suggestions, proposes new wording for a term, metric or data source, approves or rejects proposals, and lists the approved changes for the next release. Nobody changes a definition in the dashboard: an approved change is made in the product, in a release. Shows no usage data. Administrators have it without it.",
        [WeeklyReport] = "The Weekly report section: the weekly Copilot email's table, charts and notes for any week, as they were emailed, with each week's send and an Excel download. Company-wide totals, no names. It opens no other section and widens nothing else this person has. Administrators see it without it.",
    };
}

/// <summary>Who is looking, and what they may see.</summary>
public sealed class Viewer
{
    public required string WindowsName { get; init; }
    public string? Upn { get; init; }
    public string? DisplayName { get; init; }
    /// <summary>1 = the configured top of the organization, 2 = reports to them. Null when not under the top or no top is set.</summary>
    public int? Level { get; init; }
    public bool InDirectory { get; init; }
    public int PeopleBelow { get; init; }
    public required IReadOnlySet<string> Roles { get; init; }
    /// <summary>
    /// Whether the dashboard's limit (Admin › Access, MaxViewerLevel, 2.4.4) lets them in. An administrator
    /// who is not still reaches the Admin pages, so a wrong limit can always be put right.
    /// </summary>
    public bool Admitted { get; init; } = true;
    /// <summary>The limit in force when they signed in: 0 for none, else levels 1 to this.</summary>
    public int MaxLevel { get; init; }

    /// <summary>
    /// The Admin pages an Admin grant limited to some pages opens, by path. Empty for everyone else, a full
    /// administrator among them: their Admin role is in <see cref="Roles"/>, a limited one's is not.
    /// </summary>
    public IReadOnlySet<string> AdminPaths { get; init; } = new HashSet<string>();

    /// <summary>A full administrator: every Admin page, and the only one who may grant, limit or remove Admin.</summary>
    public bool IsAdmin => Roles.Contains(Infrastructure.Roles.Admin);
    /// <summary>Whether the viewer may open and change this Admin page: a full administrator, or one limited to pages that include it.</summary>
    public bool CanAdmin(string? path) => IsAdmin || AdminPaths.Contains(CopilotInsights.Data.AdminPages.Normalize(path));
    /// <summary>Any Admin page at all.</summary>
    public bool AnyAdmin => IsAdmin || AdminPaths.Count > 0;

    /// <summary>The beta reports a Preview grant opens to them, by the key Admin › Reports shown keeps (<see cref="Pages.Nav.Key"/>).</summary>
    public IReadOnlySet<string> PreviewPaths { get; init; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether a Preview grant opens every beta report to them (one that names no reports).</summary>
    public bool PreviewsAll { get; init; }

    /// <summary>Whether a beta report is open to them: a full administrator, the Preview role, or an older Preview grant that names it.</summary>
    public bool Previews(string? key) => IsAdmin || PreviewsAll || key is not null && PreviewPaths.Contains(key.Length > 1 ? key.TrimEnd('/') : key);
    public bool OrgWide => AccessRules.SeesWholeOrganization(Level, Roles) || WidenedForSection;
    public bool Has(string role) => Roles.Contains(role);
    /// <summary>Whether they review the glossary: the Glossary manager role, or a full administrator.</summary>
    public bool ManagesGlossary => IsAdmin || Has(Infrastructure.Roles.GlossaryManager);
    public string Name => DisplayName ?? Upn ?? WindowsName;

    /// <summary>How they signed in: Windows or Entra (<see cref="SignIn"/>).</summary>
    public string SignedInWith { get; init; } = SignIn.Windows;

    /// <summary>
    /// The persona roles they hold across the whole organization (a grant, or an access profile, with that box ticked):
    /// those roles' pages show the whole organization, where otherwise they show the viewer's own part.
    /// </summary>
    public IReadOnlySet<string> OrgWideRoles { get; init; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The menu sections their grants open, by key (<see cref="Infrastructure.Sections"/>): a Sections grant's ticked
    /// sections, and each persona role's own. A section not here is not in their menu, and its pages are refused,
    /// whatever their level.
    /// </summary>
    public IReadOnlySet<string> SectionKeys { get; init; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>The sections they see across the whole organization (a grant with Whole organization), by key.</summary>
    public IReadOnlySet<string> OrgWideSections { get; init; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether a grant opens this section for them.</summary>
    public bool Sees(string? section) => section is not null && SectionKeys.Contains(section);

    /// <summary>
    /// The sections a grant gives them with the lists that name people (a Sections grant with that box ticked), by key.
    /// Most sections' named lists go by a role the same tick gives; a list that names people and has no role of its own
    /// (Leadership's lists of a manager's own people) goes by this.
    /// </summary>
    public IReadOnlySet<string> NamedSectionKeys { get; init; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether a grant gives them this section with its lists that name people.</summary>
    public bool NamesIn(string? section) => section is not null && NamedSectionKeys.Contains(section);

    /// <summary>Whether they see any section at all; with none, the start page says they have no access yet.</summary>
    public bool SeesAny => SectionKeys.Count > 0;

    /// <summary>Set on the viewer of one page whose section they hold across the whole organization.</summary>
    public bool WidenedForSection { get; private set; }

    /// <summary>
    /// This viewer as the page reached through <paramref name="section"/> sees them: across the whole organization when a
    /// grant gives them that section so; otherwise as they are. Agents across the organization widens the Agents pages
    /// only, never Leadership or another section's.
    /// </summary>
    public Viewer ForSection(string? section)
    {
        if (section is null || OrgWide || !OrgWideSections.Contains(section) || !Sees(section)) return this;
        var v = (Viewer)MemberwiseClone();
        v.WidenedForSection = true;
        return v;
    }
}

/// <summary>
/// What a person's grants give: their roles; the Admin pages of a limited Admin grant; the persona roles held across the
/// whole organization; the menu sections opened, and those across the whole organization.
/// </summary>
public sealed record GrantedAccess(HashSet<string> Roles, HashSet<string> Paths, HashSet<string> OrgWideRoles, HashSet<string> Sections, HashSet<string> OrgWideSections)
{
    /// <summary>The beta reports their Preview grants name (grants made before 3.2.0).</summary>
    public HashSet<string> Preview { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The sections granted with the lists that name people (<see cref="Viewer.NamedSectionKeys"/>).</summary>
    public HashSet<string> NamedSections { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether a Preview grant opens every beta report: one that names none, as Preview is granted from 3.2.0.</summary>
    public bool PreviewAll { get; set; }
}

/// <summary>The security model's decisions, kept pure so they can be tested on their own.</summary>
public static class AccessRules
{
    /// <summary>
    /// What the grants that reach a person give them. A limited Admin grant adds its pages and not the Admin role (one
    /// with no pages named is the whole role, whatever the others say). A Sections grant opens its sections, across the
    /// whole organization when it says so (a section that always shows the whole organization, whatever it says), and with
    /// named people adds the roles their named lists need. A persona role
    /// (granted before 3.1.0) opens its own section with its named lists, as it did. Organization opens no section: it
    /// shows whatever sections are open for the whole organization.
    /// </summary>
    public static GrantedAccess Resolve(IEnumerable<ViewerService.GrantRow> grants)
    {
        var a = new GrantedAccess(new(StringComparer.OrdinalIgnoreCase), new(StringComparer.OrdinalIgnoreCase), new(StringComparer.OrdinalIgnoreCase),
                                  new(StringComparer.OrdinalIgnoreCase), new(StringComparer.OrdinalIgnoreCase));
        foreach (var g in grants)
        {
            if (string.Equals(g.Role, Roles.Admin, StringComparison.OrdinalIgnoreCase) && CopilotInsights.Data.AdminPages.Limits(g.Pages))
                a.Paths.UnionWith(CopilotInsights.Data.AdminPages.Parse(g.Pages));
            else if (string.Equals(g.Role, Roles.Sections, StringComparison.OrdinalIgnoreCase))
            {
                var keys = Sections.Parse(g.Sections);
                if (keys.Count == 0) continue;
                a.Roles.Add(Roles.Sections);
                a.Sections.UnionWith(keys);
                /* A section that always shows the whole organization does so whatever this grant says; the rest follow it. */
                a.OrgWideSections.UnionWith(g.OrgWide ? keys : keys.Where(Sections.AlwaysWholeOrganization));
                if (g.NamedPeople)
                {
                    a.Roles.UnionWith(Sections.NamedRoles(keys));
                    a.NamedSections.UnionWith(keys);
                }
                continue;
            }
            else if (string.Equals(g.Role, Roles.Preview, StringComparison.OrdinalIgnoreCase))
            {
                /* Every beta report, or, granted before 3.2.0, the ones it names; it opens no section and no named list. */
                var named = CopilotInsights.Pages.HiddenReports.ParseKeys(g.Pages).ToList();
                if (named.Count == 0) a.PreviewAll = true; else a.Preview.UnionWith(named);
                a.Roles.Add(Roles.Preview);
                continue;
            }
            /* Restricted, withdrawn before use, is accepted by the database and gives nothing. */
            else if (!string.Equals(g.Role, "Restricted", StringComparison.OrdinalIgnoreCase)) a.Roles.Add(g.Role);
            var own = Sections.OfRole(Roles.All.FirstOrDefault(r => string.Equals(r, g.Role, StringComparison.OrdinalIgnoreCase)));
            a.Sections.UnionWith(own);
            /* A section that always shows the whole organization does so given by its role too (Weekly report). */
            a.OrgWideSections.UnionWith(own.Where(Sections.AlwaysWholeOrganization));
            if (g.OrgWide && IsPersona(g.Role))
            {
                a.OrgWideRoles.Add(g.Role);
                a.OrgWideSections.UnionWith(own);
            }
        }
        return a;
    }

    /// <summary>
    /// What a full administrator has on top of their grants: the sections administrators have without one (Weekly report:
    /// the weekly email's company-wide figures), each across the whole organization where it always shows it. A limited
    /// administrator (some Admin pages only) does not hold the Admin role and gets none. Changes <paramref name="a"/> and
    /// returns it. Pure, for the tests.
    /// </summary>
    public static GrantedAccess WithAdminSections(GrantedAccess a)
    {
        if (!a.Roles.Contains(Roles.Admin)) return a;
        foreach (var s in Sections.All.Where(s => s.Admins))
        {
            a.Sections.Add(s.Key);
            if (s.AlwaysWide) a.OrgWideSections.Add(s.Key);
        }
        return a;
    }

    /// <summary>
    /// The roles granted before sections were: each opens its own sections with their lists that name people. They are
    /// still read, so a grant of one works as it always did, and are no longer granted: a section grant says the same.
    /// </summary>
    public static readonly string[] OlderRoles = [Roles.Adoption, Roles.Licensing, Roles.Security, Roles.Compliance, Roles.Agents, Roles.Enablement, Roles.Platforms];

    public static bool IsOlder(string role) => OlderRoles.Contains(role, StringComparer.OrdinalIgnoreCase);

    /// <summary>A persona role, whose section "across the whole organization" can widen: not Admin, not Organization.</summary>
    public static bool IsPersona(string role) =>
        Roles.All.Contains(role, StringComparer.OrdinalIgnoreCase) && !Roles.IsWorkbench(role)
        && !string.Equals(role, Roles.Sections, StringComparison.OrdinalIgnoreCase)
        && !string.Equals(role, Roles.Admin, StringComparison.OrdinalIgnoreCase) && !string.Equals(role, Roles.Organization, StringComparison.OrdinalIgnoreCase)
        && !string.Equals(role, Roles.GlossaryManager, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Level 1 or 2 below the configured top, or granted Organization, or Ad hoc reporting (a role for someone who answers
    /// questions about any part of the organization). Admin alone is not enough.
    /// </summary>
    public static bool SeesWholeOrganization(int? level, IReadOnlySet<string> roles) =>
        roles.Contains(Roles.Organization) || roles.Contains(Roles.AdhocReporting) || level is 1 or 2;

    /// <summary>
    /// The dashboard's limit: with <paramref name="maxLevel"/> 0 everyone may use it, as before;
    /// otherwise only levels 1 to <paramref name="maxLevel"/> below the configured top, and anyone granted
    /// a role other than Admin (Admin › Access is the list of exceptions). Administrators alone are not
    /// admitted: they keep the Admin pages, which show no usage data. The level comes from the directory
    /// record of the SID-checked sign-in, never from the request.
    /// </summary>
    public static bool MayUseDashboard(int? level, IReadOnlySet<string> roles, int maxLevel) =>
        maxLevel <= 0
        || level is { } l && l >= 1 && l <= maxLevel
        || roles.Any(Roles.Admits);

    /// <summary>
    /// The SID comparison: the directory records no SID for the person, or records exactly the SID in the
    /// account's Windows token. Pure, for the tests. Which way the person was found decides whether no SID
    /// is enough (see <see cref="MayBe"/>).
    /// </summary>
    public static bool SidMatches(string? recordedSid, string? tokenSid) =>
        string.IsNullOrWhiteSpace(recordedSid) || (tokenSid is not null && string.Equals(recordedSid.Trim(), tokenSid, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The SID rule: whether the signed-in account may be the person a UPN names, by how the UPN was found.
    /// By the account's SID in the directory: yes. From Insights:IdentityMap, which an administrator wrote: yes, unless
    /// the directory records a different SID for the person. From Active Directory's answer, or a sign-in name that is
    /// a UPN: only when the directory records the person's SID and it is this account's. Those answers are the account's
    /// own say, and in another domain or forest an account can carry anyone's UPN; with no SID on record they let it be
    /// anyone without one (a manager outside the directory table, an administrator granted by UPN). Pure, for the tests.
    /// </summary>
    public static bool MayBe(UpnSource source, string? recordedSid, string? tokenSid) => source switch
    {
        UpnSource.Sid => true,
        UpnSource.IdentityMap => SidMatches(recordedSid, tokenSid),
        _ => !string.IsNullOrWhiteSpace(recordedSid) && SidMatches(recordedSid, tokenSid),
    };

    /// <summary>
    /// The same rule for a sign-in through Entra ID, whose UPN the tenant itself vouches for: the person a UPN (or the
    /// identity map) names may be this account unless the directory records another account for them, by its Entra
    /// object ID or, when the token carries the on-premises SID, by that SID. A UPN given to someone new keeps the
    /// person who held it before out of reach. Pure, for the tests.
    /// </summary>
    public static bool MayBeEntra(Guid? recordedObjectId, string? recordedSid, Guid? tokenObjectId, string? tokenSid) =>
        (recordedObjectId is null || recordedObjectId == tokenObjectId)
        && (string.IsNullOrWhiteSpace(recordedSid) || string.IsNullOrWhiteSpace(tokenSid) || SidMatches(recordedSid, tokenSid));

    /// <summary>
    /// Whether a viewer may look at the subtree under <paramref name="rootUpn"/>:
    /// anyone who sees the whole organization may; others only at themselves or
    /// someone under them (<paramref name="rootIsUnderViewer"/>, from dash.OrgClosure).
    /// </summary>
    public static bool MayViewSubtree(Viewer viewer, string rootUpn, bool rootIsUnderViewer) =>
        viewer.OrgWide
        || (viewer.Upn is not null && string.Equals(viewer.Upn, rootUpn, StringComparison.OrdinalIgnoreCase))
        || rootIsUnderViewer;
}

/// <summary>How a sign-in's UPN was found.</summary>
public enum UpnSource { Sid, IdentityMap, Directory }

/// <summary>What an Entra ID sign-in's token says, by the claim names Entra ID and ASP.NET Core give them. Pure, for the tests.</summary>
public static class EntraClaims
{
    static string? First(ClaimsPrincipal user, params string[] types) =>
        types.Select(t => user.FindFirst(t)?.Value).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim();

    public static Guid? ObjectId(ClaimsPrincipal user) =>
        Guid.TryParse(First(user, "oid", "http://schemas.microsoft.com/identity/claims/objectidentifier"), out var g) ? g : null;

    /// <summary>The on-premises SID, an optional claim a hybrid tenant's app registration can add.</summary>
    public static string? OnPremisesSid(ClaimsPrincipal user) => First(user, "onprem_sid");

    /// <summary>The UPN the tenant gives the account: upn, else preferred_username where it is an address.</summary>
    public static string? Upn(ClaimsPrincipal user) =>
        First(user, "upn", ClaimTypes.Upn) ?? (First(user, "preferred_username") is { } p && p.Contains('@') ? p : null);

    /// <summary>The name the audit log and the header show for the account.</summary>
    public static string SignInName(ClaimsPrincipal user) =>
        Upn(user) ?? First(user, "preferred_username", "name", ClaimTypes.Name) ?? "(anonymous)";

    public static bool HasAppRole(ClaimsPrincipal user, string role) =>
        user.FindAll("roles").Concat(user.FindAll(ClaimTypes.Role)).Any(c => string.Equals(c.Value, role, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The group IDs in the token, or null when it has none to give: no groups claim, or more groups than fit (the
    /// overage, where Entra ID names a Graph call instead). Then Graph is asked.
    /// </summary>
    public static IReadOnlySet<Guid>? Groups(ClaimsPrincipal user)
    {
        if (user.FindFirst("hasgroups") is not null || user.FindFirst("_claim_names")?.Value.Contains("groups") == true) return null;
        var g = user.FindAll("groups").Select(c => Guid.TryParse(c.Value, out var id) ? id : Guid.Empty).Where(id => id != Guid.Empty).ToHashSet();
        return g.Count == 0 ? null : g;
    }

    /// <summary>Whether this request was signed in through Entra ID (a cookie from it, or a token for the data API).</summary>
    public static bool IsEntra(ClaimsPrincipal user) => ObjectId(user) is not null && user.Identity is not WindowsIdentity;
}

/// <summary>Resolves the signed-in account to a Viewer, once per request.</summary>
/// <remarks>
/// The viewer is always the account Windows, or Entra ID, authenticated: nothing in the URL, a cookie or a header can
/// change who they are. The UPN they are matched to is checked against the SID in their Windows token wherever the
/// directory records one (see <see cref="ResolveUpnAsync"/>), and against the object ID (and the on-premises SID) in
/// their Entra ID token wherever it records those (see <see cref="ResolveEntraUpnAsync"/>).
/// </remarks>
public sealed class ViewerService(
    IHttpContextAccessor http, Db db, IMemoryCache cache, IOptions<InsightsOptions> options,
    TenantAccessor tenants, Settings settings, EntraGraph graph, ILogger<ViewerService> log)
{
    readonly InsightsOptions _o = options.Value;
    Viewer? _viewer;

    public async Task<Viewer> GetAsync()
    {
        if (_viewer is not null) return _viewer;
        return _viewer = await ResolveAsync();
    }

    /// <summary>The viewer in the current tenant's database, not cached: for pages that look across tenants.</summary>
    public async Task<Viewer> ResolveAsync()
    {
        var ctx = http.HttpContext ?? throw new InvalidOperationException("No request.");
        var user = ctx.User;
        var entra = EntraClaims.IsEntra(user);
        var signInName = entra ? EntraClaims.SignInName(user) : user.Identity?.Name ?? "(anonymous)";
        var upn = entra ? await ResolveEntraUpnAsync(user, signInName) : await ResolveUpnAsync(user, signInName);

        var access = await RolesForAsync(upn, signInName, user, entra);
        if (AdminByConfiguration(user, upn, signInName)) access.Roles.Add(Roles.Admin);
        return await BuildAsync(signInName, upn, access, entra ? SignIn.Entra : SignIn.Windows);
    }

    /// <summary>The viewer this request is built for, where it is not the one signed in: a report subscription's sender.</summary>
    public void Use(Viewer viewer) => _viewer = viewer;

    /// <summary>
    /// Who a person is to the dashboard without signing in, for a report subscription sent while they are away: the
    /// grants to their UPN and to the account they subscribed with, their AD groups' as the nightly directory load records
    /// them (audit.GroupMember), and their Entra groups' as Microsoft Graph answers now, where it can be asked, as the
    /// manager digest reads them (<see cref="GrantMap"/>). A group Windows would give at sign-in that the directory load
    /// does not record gives nothing here; the subscription then pauses, saying why.
    /// </summary>
    public async Task<Viewer> WithoutSignInAsync(string upn, string signInName, string signedInWith, CancellationToken ct = default)
    {
        var map = await GrantMap.LoadAsync(db);
        IReadOnlySet<Guid>? entra = null;
        if (map.EntraGroups.Count > 0 && graph.Available && await PersonObjectIdAsync(upn) is { } oid)
            try { entra = await graph.MemberOfAsync(oid, map.EntraGroups, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "The Entra groups of {Upn} could not be read for a report subscription.", upn); }
        var held = map.Held(upn, entra).Select(x => x.Grant)
            .Concat(map.Grants.Where(g => Same(g.Principal, signInName) && !Same(g.Principal, upn)));
        var access = AccessRules.Resolve(held);
        if (_o.BootstrapAdmins.Any(b => Same(b, upn) || Same(b, signInName))) access.Roles.Add(Roles.Admin);
        return await BuildAsync(signInName, upn, access, signedInWith);
    }

    async Task<Viewer> BuildAsync(string signInName, string? upn, GrantedAccess access, string signedInWith)
    {
        /* After the Admin role from the configuration is added: the sections every full administrator has. */
        access = AccessRules.WithAdminSections(access);
        var roles = access.Roles;
        var paths = access.Paths;
        PersonRow? p = null;
        if (upn is not null)
            p = (await db.QueryAsync<PersonRow>(
                "SELECT DisplayName, Level, PeopleBelow FROM dash.Person WHERE Upn = @upn", new { upn })).FirstOrDefault();
        var max = Math.Clamp(await settings.IntAsync("MaxViewerLevel", 0), 0, 15);
        return new Viewer
        {
            WindowsName = signInName, Upn = upn, DisplayName = p?.DisplayName, Level = p?.Level,
            InDirectory = p is not null, PeopleBelow = p?.PeopleBelow ?? 0, Roles = roles,
            MaxLevel = max, Admitted = AccessRules.MayUseDashboard(p?.Level, roles, max),
            AdminPaths = roles.Contains(Roles.Admin) ? new HashSet<string>() : paths,
            OrgWideRoles = access.OrgWideRoles, SignedInWith = signedInWith,
            SectionKeys = access.Sections, OrgWideSections = access.OrgWideSections, PreviewPaths = access.Preview, PreviewsAll = access.PreviewAll,
            NamedSectionKeys = access.NamedSections,
        };
    }

    sealed record PersonRow(string? DisplayName, byte? Level, int PeopleBelow)
    {
        public int? LevelInt => Level;
    }

    /// <summary>
    /// One grant as it reaches a viewer: a role given directly, or one of an access profile's. A Sections grant names its
    /// sections and whether the lists that name people show in them.
    /// </summary>
    public sealed record GrantRow(string Principal, string PrincipalType, string Role, string? Pages, bool OrgWide, int? ProfileId, string? Sections = null, bool NamedPeople = false);

    /// <summary>
    /// Every grant, the role-by-role ones and each access profile's roles, with the columns a database from before them
    /// lacks given as they were: no pages (the whole Admin role), not across the organization, no profile, no sections.
    /// </summary>
    public static Task<List<GrantRow>> GrantsAsync(Db db) => db.QueryAsync<GrantRow>(GrantsSql);

    /// <summary>The query behind <see cref="GrantsAsync"/>: one row a grant, a profile's roles as rows of each of its holders.</summary>
    public const string GrantsSql = @"
DECLARE @pages NVARCHAR(60) = CASE WHEN COL_LENGTH(N'dash.RoleGrant', N'Pages') IS NULL THEN N'CAST(NULL AS NVARCHAR(1000))' ELSE N'Pages' END;
DECLARE @org NVARCHAR(60) = CASE WHEN COL_LENGTH(N'dash.RoleGrant', N'OrgWide') IS NULL THEN N'CAST(0 AS BIT)' ELSE N'OrgWide' END;
DECLARE @sec NVARCHAR(60) = CASE WHEN COL_LENGTH(N'dash.RoleGrant', N'Sections') IS NULL THEN N'CAST(NULL AS NVARCHAR(1000))' ELSE N'Sections' END;
DECLARE @named NVARCHAR(60) = CASE WHEN COL_LENGTH(N'dash.RoleGrant', N'NamedPeople') IS NULL THEN N'CAST(0 AS BIT)' ELSE N'NamedPeople' END;
DECLARE @psec NVARCHAR(60) = CASE WHEN COL_LENGTH(N'dash.AccessProfileRole', N'Sections') IS NULL THEN N'CAST(NULL AS NVARCHAR(1000))' ELSE N'r.Sections' END;
DECLARE @pnamed NVARCHAR(60) = CASE WHEN COL_LENGTH(N'dash.AccessProfileRole', N'NamedPeople') IS NULL THEN N'CAST(0 AS BIT)' ELSE N'r.NamedPeople' END;
DECLARE @sql NVARCHAR(MAX) = N'SELECT Principal, PrincipalType, Role, ' + @pages + N' AS Pages, ' + @org + N' AS OrgWide, CAST(NULL AS INT) AS ProfileId, '
    + @sec + N' AS Sections, ' + @named + N' AS NamedPeople FROM dash.RoleGrant';
IF OBJECT_ID(N'dash.ProfileGrant', N'U') IS NOT NULL
    SET @sql += N' UNION ALL SELECT g.Principal, g.PrincipalType, r.Role, r.Pages, r.OrgWide, g.ProfileId, ' + @psec + N', ' + @pnamed + N'
                   FROM dash.ProfileGrant AS g JOIN dash.AccessProfileRole AS r ON r.ProfileId = g.ProfileId';
EXEC sys.sp_executesql @sql;";

    /// <summary>
    /// The roles granted to the account, its UPN or its groups, directly or through an access profile, and what they
    /// open (<see cref="AccessRules.Resolve"/>).
    /// </summary>
    async Task<GrantedAccess> RolesForAsync(string? upn, string signInName, ClaimsPrincipal user, bool entra)
    {
        var grants = await GrantsAsync(db);
        var held = await GroupsHeldAsync(grants, upn, user, entra);
        /* Whatever the grant says it is: a DOMAIN\name recorded as a user may be a group, and the other way round. */
        return AccessRules.Resolve(grants.Where(g => Same(g.Principal, upn) || Same(g.Principal, signInName) || held.Contains(g.Principal)
                                                    || (!entra && IsInGroup(user, g.Principal))));
    }

    /// <summary>
    /// The groups named in grants that the person is in, by the grant's name for them. Entra groups (entra:&lt;ID&gt;)
    /// from the token's groups claim, else from Microsoft Graph; AD groups (DOMAIN\Group) from Windows at sign-in, or,
    /// signed in through Entra ID, from the members the nightly directory load records (audit.GroupMember).
    /// </summary>
    async Task<HashSet<string>> GroupsHeldAsync(List<GrantRow> grants, string? upn, ClaimsPrincipal user, bool entra)
    {
        var held = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var entraGroups = grants.Select(g => EntraPrincipal.TryParse(g.Principal, out var id) ? id : Guid.Empty).Where(id => id != Guid.Empty).Distinct().ToList();
        if (entraGroups.Count > 0)
        {
            var person = entra ? EntraClaims.ObjectId(user) : upn is null ? null : await PersonObjectIdAsync(upn);
            IReadOnlySet<Guid> inGroups = entra && EntraClaims.Groups(user) is { } fromToken ? fromToken
                : person is { } pid ? await graph.MemberOfAsync(pid, entraGroups) : new HashSet<Guid>();
            foreach (var id in entraGroups.Where(inGroups.Contains)) held.Add(EntraPrincipal.Of(id));
        }
        if (entra && upn is not null && grants.Any(g => g.Principal.Contains('\\')))
        {
            try
            {
                held.UnionWith(await db.QueryAsync<string>(
                    "IF OBJECT_ID(N'audit.GroupMember', N'U') IS NOT NULL SELECT GroupName FROM audit.GroupMember WHERE UserPrincipalName = @upn;", new { upn }));
            }
            catch (Microsoft.Data.SqlClient.SqlException ex) { log.LogWarning("Could not read the AD groups recorded for {Upn}: {Message}", upn, ex.Message); }
        }
        return held;
    }

    /// <summary>The Entra object ID the directory records for this UPN (the Workbench finds its person by it).</summary>
    public Task<Guid?> ObjectIdOfAsync(string upn) => PersonObjectIdAsync(upn);

    async Task<Guid?> PersonObjectIdAsync(string upn)
    {
        try
        {
            return await db.ScalarAsync<Guid?>(
                "IF COL_LENGTH(N'dash.Person', N'ObjectId') IS NOT NULL EXEC (N'SELECT TOP (1) ObjectId FROM dash.Person WHERE Upn = @upn') ELSE SELECT CAST(NULL AS UNIQUEIDENTIFIER);",
                new { upn });
        }
        catch (Microsoft.Data.SqlClient.SqlException) { return null; }
    }

    /// <summary>
    /// Whether the site's configuration, whatever is granted, makes this sign-in a full administrator: the account or one
    /// of its Windows groups is named in Insights:BootstrapAdmins, or it holds the Entra app role.
    /// </summary>
    public bool AdminByConfiguration(ClaimsPrincipal user, string? upn, string signInName) =>
        IsBootstrapAdmin(upn, signInName, user) || EntraClaims.IsEntra(user) && EntraClaims.HasAppRole(user, _o.Entra.BootstrapAdminRole);

    bool IsBootstrapAdmin(string? upn, string signInName, ClaimsPrincipal user) =>
        _o.BootstrapAdmins.Any(b => Same(b, upn) || Same(b, signInName) || (user.Identity is WindowsIdentity && IsInGroup(user, b)));

    static bool Same(string a, string? b) => b is not null && string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    bool IsInGroup(ClaimsPrincipal user, string group)
    {
        if (!group.Contains('\\')) return false;   // DOMAIN\Group only
        try { return user.IsInRole(group); }
        catch (Exception ex) { log.LogDebug(ex, "Group check failed for {Group}", group); return false; }
    }

    /// <summary>
    /// A sign-in through Entra ID's UPN: the person whose Entra object ID it is first, then the person whose on-premises SID
    /// the token carries (a hybrid tenant's optional onprem_sid claim), then the UPN the tenant gives it, or the identity
    /// map, unless the directory records another account for that person (<see cref="AccessRules.MayBeEntra"/>). Cached
    /// for ten minutes per account.
    /// </summary>
    async Task<string?> ResolveEntraUpnAsync(ClaimsPrincipal user, string signInName)
    {
        var oid = EntraClaims.ObjectId(user);
        var sid = EntraClaims.OnPremisesSid(user);
        var key = tenants.Key("upn-entra:" + (oid?.ToString() ?? signInName));
        if (cache.TryGetValue(key, out string? known)) return known;
        string? upn = null;
        try
        {
            if (oid is not null)
                upn = await db.ScalarAsync<string?>(
                    "IF COL_LENGTH(N'dash.Person', N'ObjectId') IS NOT NULL EXEC (N'SELECT TOP (1) Upn FROM dash.Person WHERE ObjectId = @oid ORDER BY AccountEnabled DESC', N'@oid UNIQUEIDENTIFIER', @oid);",
                    new { oid });
            if (upn is null && sid is not null)
                upn = await db.ScalarAsync<string?>("SELECT TOP (1) Upn FROM dash.Person WHERE Sid = @sid ORDER BY AccountEnabled DESC", new { sid });
        }
        catch (Exception ex) { log.LogInformation("No object ID or SID match for {Name}: {Message}", signInName, ex.Message); }
        if (upn is null)
        {
            var claimed = _o.IdentityMap.TryGetValue(signInName, out var mapped) ? mapped : EntraClaims.Upn(user);
            if (claimed is not null)
            {
                (Guid? ObjectId, string? Sid) recorded = (null, null);
                try
                {
                    recorded = (await db.QueryAsync<(Guid? ObjectId, string? Sid)>(
                        "IF COL_LENGTH(N'dash.Person', N'ObjectId') IS NOT NULL EXEC (N'SELECT TOP (1) ObjectId, Sid FROM dash.Person WHERE Upn = @upn', N'@upn NVARCHAR(256)', @upn) " +
                        "ELSE SELECT TOP (1) CAST(NULL AS UNIQUEIDENTIFIER) AS ObjectId, Sid FROM dash.Person WHERE Upn = @upn;", new { upn = claimed })).FirstOrDefault();
                }
                catch (Exception ex) { log.LogWarning("Could not check the directory record of {Upn}: {Message}", claimed, ex.Message); claimed = null; }
                if (claimed is not null && AccessRules.MayBeEntra(recorded.ObjectId, recorded.Sid, oid, sid)) upn = claimed;
                else if (claimed is not null)
                    log.LogWarning("{Name} (object ID {Oid}) gives the UPN {Upn}, whose directory record names another account: not signed in as them.", signInName, oid, claimed);
            }
        }
        cache.Set(key, upn, TimeSpan.FromMinutes(10));
        return upn;
    }

    /// <summary>
    /// The viewer's UPN: the account's SID in the directory table first (no lookup at
    /// sign-in, so it works when the web servers are in another domain from the users),
    /// then the configured map, then Active Directory by the SID, then the sign-in name
    /// itself when it already is one. Whichever way it was found, the SID is checked
    /// (<see cref="AccessRules.MayBe"/>): a person whose directory record carries a SID can
    /// be signed in as only by the account with that SID, and an answer from Active
    /// Directory or the sign-in name makes the account no one whose SID is not on record
    /// so no mapping, name or lookup can land one account on another person.
    /// Cached for ten minutes per account.
    /// </summary>
    async Task<string?> ResolveUpnAsync(ClaimsPrincipal user, string windowsName)
    {
        var sid = OperatingSystem.IsWindows() && user.Identity is WindowsIdentity w ? w.User?.Value : null;
        var key = tenants.Key("upn:" + (sid ?? windowsName));
        if (cache.TryGetValue(key, out string? known)) return known;
        string? upn = null;
        var source = UpnSource.Sid;
        if (sid is not null)
        {
            try { upn = await db.ScalarAsync<string?>("SELECT TOP (1) Upn FROM dash.Person WHERE Sid = @sid ORDER BY AccountEnabled DESC", new { sid }); }
            catch (Exception ex) { log.LogInformation("No SID match for {Name}: {Message}", windowsName, ex.Message); }
        }
        if (upn is null && _o.IdentityMap.TryGetValue(windowsName, out var mapped)) (upn, source) = (mapped, UpnSource.IdentityMap);
        if (upn is null && FromDirectory(user, windowsName, await DirectoryDomainAsync()) is { } found) (upn, source) = (found, UpnSource.Directory);
        if (upn is not null && source != UpnSource.Sid && !await SidAllowsAsync(upn, sid, source))
        {
            if (source == UpnSource.Directory)
                log.LogWarning("{Name} (SID {Sid}) is {Upn} by Active Directory or its sign-in name, but the people directory records no SID for {Upn} that is this account's: not signed in as them. " +
                               "Load the person with their SID, or map the account in Insights:IdentityMap.", windowsName, sid ?? "none", upn, upn);
            else
                log.LogWarning("{Name} (SID {Sid}) is mapped to {Upn}, whose directory record carries a different SID: not signed in as them.", windowsName, sid ?? "none", upn);
            upn = null;
        }
        cache.Set(key, upn, TimeSpan.FromMinutes(10));
        return upn;
    }

    /// <summary>Whether the signed-in account's SID may be this person, found this way (see <see cref="AccessRules.MayBe"/>).</summary>
    async Task<bool> SidAllowsAsync(string upn, string? sid, UpnSource source)
    {
        string? recorded;
        try { recorded = await db.ScalarAsync<string?>("SELECT TOP (1) Sid FROM dash.Person WHERE Upn = @upn", new { upn }); }
        catch (Exception ex) { log.LogWarning("Could not check the SID for {Upn}: {Message}", upn, ex.Message); return false; }
        return AccessRules.MayBe(source, recorded, sid);
    }

    /// <summary>
    /// The users' AD domain set on Admin › Directory quality (3.1.3, DirectoryDomain), or null. The dashboard can run in
    /// another domain than the users, so a lookup never relies on the server's own domain when this is set.
    /// </summary>
    async Task<string?> DirectoryDomainAsync()
    {
        try { return await settings.StringAsync("DirectoryDomain") is { Length: > 0 } d ? d.Trim() : null; }
        catch (Exception ex) { log.LogInformation("No directory domain setting: {Message}", ex.Message); return null; }
    }

    /// <summary>
    /// The viewer's UPN from AD, by their SID: in the domain of their sign-in name (DOMAIN\user), then in the users'
    /// domain set on the dashboard (3.1.3). Only when neither is known does it ask the server's own domain.
    /// </summary>
    string? FromDirectory(ClaimsPrincipal user, string windowsName, string? usersDomain)
    {
        if (_o.ResolveUpnFromDirectory && OperatingSystem.IsWindows() && user.Identity is WindowsIdentity wi && wi.User is not null)
        {
            var signInDomain = windowsName.Contains('\\') ? windowsName[..windowsName.IndexOf('\\')] : null;
            var domains = new[] { signInDomain, usersDomain }.Where(d => !string.IsNullOrWhiteSpace(d)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (domains.Count == 0) domains.Add(null);
            foreach (var domain in domains)
            {
                try
                {
                    using var pc = domain is null
                        ? new System.DirectoryServices.AccountManagement.PrincipalContext(System.DirectoryServices.AccountManagement.ContextType.Domain)
                        : new System.DirectoryServices.AccountManagement.PrincipalContext(System.DirectoryServices.AccountManagement.ContextType.Domain, domain);
                    using var up = System.DirectoryServices.AccountManagement.UserPrincipal.FindByIdentity(
                        pc, System.DirectoryServices.AccountManagement.IdentityType.Sid, wi.User.Value);
                    if (!string.IsNullOrWhiteSpace(up?.UserPrincipalName)) return up!.UserPrincipalName;
                }
                catch (Exception ex) { log.LogInformation("No directory UPN for {Name} in {Domain}: {Message}", windowsName, domain ?? "the server's domain", ex.Message); }
            }
        }
        return windowsName.Contains('@') ? windowsName : null;
    }
}
