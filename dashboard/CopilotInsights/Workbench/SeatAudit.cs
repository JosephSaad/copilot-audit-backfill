using Governance.Application.Queries;
using Microsoft.Extensions.Caching.Memory;

namespace Governance.Web.Infrastructure;

/// <summary>
/// The tracking group and manager hierarchy audit: is each Copilot seat holder in the tracking group their manager chain
/// says? Each tracking group names the leader its members report up to and that leader's level under the top of the
/// organization (Hierarchy mapping). A holder passes when the person at that level in their chain is the expected leader.
/// The audit only recommends: it never changes a group or a license.
/// </summary>
public static class SeatAuditRules
{
    public const string Pass = "PASS";
    public const string NewHire = "NEW_HIRE";
    public const string IncorrectGroup = "REVIEW_INCORRECT_GROUP";
    public const string DifferentLevel = "REVIEW_DIFFERENT_LEVEL";
    public const string Mismatch = "REVIEW_HIERARCHY_MISMATCH";
    public const string UnknownGroup = "REVIEW_UNKNOWN_GROUP";
    public const string MissingData = "REVIEW_MISSING_DATA";

    public static readonly IReadOnlyList<string> Reviews = [IncorrectGroup, DifferentLevel, Mismatch, UnknownGroup, MissingData];

    public static string Label(string status) => status switch
    {
        Pass => "PASS",
        NewHire => "NEW HIRE - No Investigation Required",
        IncorrectGroup => "REVIEW - Possible Incorrect Tracking Group",
        DifferentLevel => "REVIEW - Expected Leader at Different Hierarchy Level",
        Mismatch => "REVIEW - Hierarchy Mismatch",
        UnknownGroup => "REVIEW - Unknown Tracking Group",
        MissingData => "REVIEW - Missing Data",
        _ => status,
    };

    public static string Definition(string status) => status switch
    {
        Pass => "The person at the group's expected level in the holder's manager chain is the expected leader.",
        NewHire => "Hired, or the AD account created, within the new-hire days (Seats.NewHireDays): hierarchy validation deferred, no investigation now.",
        IncorrectGroup => "Another group's designated leader (not the current one) appears in the holder's chain at the level that group requires; the deepest such group is suggested.",
        DifferentLevel => "The expected leader is in the holder's chain, but not at the required level.",
        Mismatch => "The expected leader is not in the holder's chain, and no other mapped leader fits.",
        UnknownGroup => "The holder's tracking group has no expected leader on Hierarchy mapping.",
        MissingData => "The holder or their manager chain is not in the directory, or does not reach the required level (the top of the organization excepted).",
        _ => "",
    };

    public static bool IsReview(string status) => status.StartsWith("REVIEW", StringComparison.Ordinal);

    /// <summary>A person in the directory: their level under the top (1 = the top), null when not under it.</summary>
    public sealed record Person(string Upn, string? Name, int? Level);

    /// <summary>A tracking group's mapping, and the line of business whose group it is (<paramref name="Lob"/>).</summary>
    public sealed record Mapping(Guid Group, string GroupName, string? LobName, string? LeaderUpn, int? Level, int? Lob = null);

    /// <summary>
    /// The lines of business whose group's expected leader is anywhere in a holder's manager chain: whose leader the
    /// holder reports up to. For the New hire report of a line of business, whose new hires may not be in its group yet.
    /// Pure, for the tests.
    /// </summary>
    public static int[] LeadersAbove(IReadOnlyList<Person> chain, IReadOnlyList<Mapping> all) =>
        [.. all.Where(m => m.Lob is int && !string.IsNullOrWhiteSpace(m.LeaderUpn) && chain.Any(p => Same(p.Upn, m.LeaderUpn))).Select(m => m.Lob!.Value).Distinct()];

    /// <summary>One holder's result.</summary>
    public sealed record Result(string Status, Person? AtLevel, Mapping? Potential);

    /// <summary>
    /// One holder in one group. <paramref name="chain"/> is the holder then each manager up to the top (empty when the
    /// holder is not in the directory). Pure, for the tests.
    /// </summary>
    public static Result Evaluate(Mapping group, IReadOnlyList<Person> chain, DateTime? hired, DateTime today, int newHireDays, IReadOnlyList<Mapping> all)
    {
        // A new hire by date only: the hire date, else (from on-premises AD) the day the account was created. A blank
        // manager alone is not enough: an account from years ago with no manager is missing data, not a new hire.
        if (hired is DateTime h && h.Date > today.AddDays(-newHireDays) && h.Date <= today) return new(NewHire, null, null);
        if (string.IsNullOrWhiteSpace(group.LeaderUpn) || group.Level is null) return new(UnknownGroup, null, null);
        if (chain.Count == 0 || chain[0].Level is null) return new(MissingData, null, null);
        if (chain[0].Level == 1) return new(Pass, chain[0], null);               // the top of the organization
        var level = group.Level.Value;
        var at = chain.FirstOrDefault(p => p.Level == level);
        if (at is null) return new(chain[0].Level < level ? Mismatch : MissingData, null, null);
        if (Same(at.Upn, group.LeaderUpn)) return new(Pass, at, null);
        var other = all.Where(m => m.Group != group.Group && !Same(m.LeaderUpn, group.LeaderUpn) && m.Level is int l && !string.IsNullOrWhiteSpace(m.LeaderUpn)
                                   && chain.Any(p => p.Level == l && Same(p.Upn, m.LeaderUpn)))
            .OrderByDescending(m => m.Level).ThenBy(m => m.GroupName, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
        if (other is not null) return new(IncorrectGroup, at, other);
        if (chain.Any(p => Same(p.Upn, group.LeaderUpn))) return new(DifferentLevel, at, null);
        return new(Mismatch, at, null);
    }

    static bool Same(string? a, string? b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);
}

/// <summary>One seat holder in one tracking group, audited.</summary>
public sealed class SeatAuditRow
{
    public Guid MemberObjectId { get; init; }
    public string? Upn { get; init; }
    public string Name { get; init; } = "";
    public string GroupName { get; init; } = "";
    public Guid GroupPublicId { get; init; }
    public string? LobName { get; init; }
    /// <summary>The line of business whose tracking group the row is for; null on a row frozen before it was kept.</summary>
    public int? FundingOwnerId { get; init; }
    /// <summary>The line of business of the potential correct tracking group, when there is one.</summary>
    public int? PotentialFundingOwnerId { get; init; }
    /// <summary>A new hire: the lines of business whose expected leader is in their manager chain (<see cref="SeatAuditRules.LeadersAbove"/>).</summary>
    public int[]? LeaderFundingOwnerIds { get; init; }
    public string? ExpectedLeaderUpn { get; init; }
    public string? ExpectedLeaderName { get; init; }
    public int? ExpectedLevel { get; init; }
    public string? ActualAtLevelName { get; init; }
    public string? ActualAtLevelUpn { get; init; }
    public string Status { get; init; } = "";
    public string? PotentialGroup { get; init; }
    public string? PotentialLeaderName { get; init; }
    public DateTime? HireDate { get; init; }
    /// <summary>Where <see cref="HireDate"/> came from (a <see cref="SeatHireDates"/> source); null on a row frozen before sources were kept.</summary>
    public string? HireDateFrom { get; init; }
    /// <summary>The manager chain from the top down, as names.</summary>
    public string? Chain { get; init; }
    /// <summary>For missing data: what is missing (a SeatAuditWhy kind) and, in words, where the chain breaks.</summary>
    public string? WhyKind { get; init; }
    public string? Why { get; init; }
    /// <summary>For missing data: what on-premises AD said (a SeatAuditWhy AD kind), when it was asked.</summary>
    public string? AdKind { get; init; }
    /// <summary>For missing data: what Entra ID said (a SeatAuditWhy Entra kind), when it was asked.</summary>
    public string? EntraKind { get; init; }
    /// <summary>For missing data found in on-premises AD: their AD domain, employeeType and, when it differs, their AD sign-in.</summary>
    public string? AdDomain { get; init; }
    public string? AdEmployeeType { get; init; }
    public string? AdSignIn { get; init; }
}

/// <summary>
/// Which tracking group a person in two or more should stay in, from the hierarchy audit's results for each of their
/// groups: the group whose expected leader (Hierarchy mapping) is at that level in their manager chain. When several
/// match, the deepest level wins (an L3 leader's group over the L2 above it). A recommendation only: nothing changes a group.
/// </summary>
public static class SeatDuplicateAdvice
{
    public const string Keep = "KEEP", Move = "MOVE", Choose = "CHOOSE", NewHire = "NEW_HIRE", Missing = "MISSING_DATA", NoMatch = "NO_MATCH", NotAudited = "NOT_AUDITED";

    /// <summary>The advice: its kind, the group to keep (or move to), and in words.</summary>
    public sealed record Advice(string Kind, string? Group, string Text);

    static string Named(string group, string? lob) => string.IsNullOrWhiteSpace(lob) ? group : $"{group} ({lob})";

    /// <summary><paramref name="rows"/> is the audit's rows for one person, one per tracking group. Pure, for the tests.</summary>
    public static Advice For(IReadOnlyList<SeatAuditRow> rows)
    {
        if (rows.Count == 0) return new(NotAudited, null, "Not in the hierarchy audit (no active Copilot seat): no recommendation.");
        var pass = rows.Where(r => r.Status == SeatAuditRules.Pass).ToList();
        if (pass.Count > 0)
        {
            var deepest = pass.Max(r => r.ExpectedLevel ?? 0);
            var best = pass.Where(r => (r.ExpectedLevel ?? 0) == deepest).GroupBy(r => r.GroupPublicId).Select(g => g.First()).ToList();
            if (best.Count > 1)
                return new(Choose, null, $"Several groups match their manager chain at level {deepest}: {string.Join(", ", best.Select(r => Named(r.GroupName, r.LobName)))}. Choose one by hand.");
            var keep = best[0];
            var others = rows.Where(r => r.GroupPublicId != keep.GroupPublicId).Select(r => r.GroupName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var leader = keep.ActualAtLevelName ?? keep.ExpectedLeaderName ?? keep.ExpectedLeaderUpn;
            return new(Keep, keep.GroupName, $"Keep {Named(keep.GroupName, keep.LobName)}"
                + (keep.ExpectedLevel is int l && leader is not null ? $": {leader} is their level {l} leader" : "")
                + (others.Count > 0 ? $". Remove from {string.Join(", ", others)}." : "."));
        }
        var potential = rows.Where(r => r.Status == SeatAuditRules.IncorrectGroup && !string.IsNullOrWhiteSpace(r.PotentialGroup))
            .Select(r => (Group: r.PotentialGroup!, Leader: r.PotentialLeaderName)).FirstOrDefault();
        if (potential.Group is { } to)
            return new(Move, to, $"None of their groups matches their manager chain. Move to {to}"
                + (potential.Leader is { } pl ? $" ({pl} is in their chain)" : "") + $" and remove from {string.Join(", ", rows.Select(r => r.GroupName).Distinct(StringComparer.OrdinalIgnoreCase))}.");
        if (rows.All(r => r.Status == SeatAuditRules.NewHire))
            return new(NewHire, null, "New hire: their manager chain is not checked yet. Look again once the new-hire days have passed.");
        if (rows.Any(r => r.Status == SeatAuditRules.MissingData))
            return new(Missing, null, "Their manager chain is missing or incomplete (Exception report, Missing data). Fix it, then look again.");
        return new(NoMatch, null, "No group's expected leader is in their manager chain at its level. Check Hierarchy mapping, or choose by hand.");
    }
}

/// <summary>
/// Why a holder is missing data: where the manager chain breaks in AI Insights' directory and what on-premises AD
/// said about them. Pure, for the tests.
/// </summary>
public static class SeatAuditWhy
{
    public const string NoSignIn = "NO_SIGNIN", NotInDirectory = "NOT_IN_DIRECTORY", NoManager = "NO_MANAGER",
        ManagerMissing = "MANAGER_NOT_IN_DIRECTORY", NotUnderTop = "NOT_UNDER_TOP", LevelGap = "LEVEL_GAP";
    public const string AdUnavailable = "AD_UNAVAILABLE", AdFailed = "AD_FAILED", AdNotFound = "AD_NOT_FOUND",
        AdNoManager = "AD_NO_MANAGER", AdManagerMissing = "AD_MANAGER_NOT_IN_DIRECTORY", AdManagerNotUnderTop = "AD_MANAGER_NOT_UNDER_TOP";

    public static readonly IReadOnlyList<string> Kinds = [NotInDirectory, NoManager, ManagerMissing, NotUnderTop, LevelGap, NoSignIn];
    public static readonly IReadOnlyList<string> AdKinds = [AdUnavailable, AdFailed, AdNotFound, AdNoManager, AdManagerMissing, AdManagerNotUnderTop];
    public const string EntraUnavailable = "ENTRA_UNAVAILABLE", EntraRefused = "ENTRA_REFUSED", EntraFailed = "ENTRA_FAILED", EntraNotFound = "ENTRA_NOT_FOUND",
        EntraNoManager = "ENTRA_NO_MANAGER", EntraNotInDirectory = "ENTRA_CHAIN_NOT_IN_DIRECTORY";
    public static readonly IReadOnlyList<string> EntraKinds = [EntraUnavailable, EntraRefused, EntraFailed, EntraNotFound, EntraNoManager, EntraNotInDirectory];

    public static string Label(string kind) => kind switch
    {
        NotInDirectory => "Not in the directory",
        NoManager => "No manager in the directory",
        ManagerMissing => "Manager not in the directory",
        NotUnderTop => "Chain does not reach the top",
        LevelGap => "Nobody at the expected level",
        NoSignIn => "No sign-in",
        AdUnavailable => "AD not readable from this server",
        AdFailed => "AD read failed",
        AdNotFound => "Not found in AD",
        AdNoManager => "No manager in AD",
        AdManagerMissing => "AD manager not in the directory",
        AdManagerNotUnderTop => "AD manager's chain does not reach the top",
        EntraUnavailable => "Entra ID not readable from this server",
        EntraRefused => "Entra ID refused (User.Read.All)",
        EntraFailed => "Entra ID read failed",
        EntraNotFound => "Not found in Entra ID",
        EntraNoManager => "No manager in Entra ID",
        EntraNotInDirectory => "Entra ID chain has nobody in the directory",
        _ => kind,
    };

    public static string Fix(string kind) => kind switch
    {
        NotInDirectory => "The nightly directory load (tools\\Export-UsersWithHierarchy-ToSql.ps1) left them out: it reads the users' domain and the other users' domains (Admin › Directory quality), and only the employee types in EmployeeTypes; its log counts those skipped. The table below gives each one's AD domain and employee type: add a missing domain to Other users' domains.",
        NoManager => "Set the manager attribute on their AD account; the next nightly directory load picks it up.",
        ManagerMissing => "The manager is not in the nightly directory (another domain, a disabled or service account): fix the manager attribute, or bring that account into the directory load.",
        NotUnderTop => "Someone in the chain has no manager and is not the top of the organization (Admin › Access › Settings): set that person's manager in AD.",
        LevelGap => "The chain reaches the top but skips the expected level: check the levels on Hierarchy mapping and the managers in the chain.",
        NoSignIn => "The seat read has no sign-in for this member: check the account in Entra ID.",
        AdUnavailable => "This web server cannot reach on-premises AD (no domain, or not joined): set Seats.AdDomain on Seat groups.",
        AdFailed => "Reading on-premises AD failed: the error is in this web server's Windows Application log.",
        AdNotFound => "No AD account has this sign-in as its userPrincipalName in the Global Catalog.",
        AdNoManager => "Their AD account has no manager: set it in AD.",
        AdManagerMissing => "Their AD manager is not in AI Insights' nightly directory.",
        AdManagerNotUnderTop => "Their AD manager is in the directory, but that manager's chain does not reach the top.",
        EntraUnavailable => "This web server has no Microsoft Graph connection (the Workbench's Tenant section and certificate).",
        EntraRefused => "Grant the Workbench's app the Microsoft Graph application permission User.Read.All (admin consent).",
        EntraFailed => "Reading Entra ID failed: the error is in this web server's Windows Application log.",
        EntraNotFound => "No Entra ID user has this sign-in.",
        EntraNoManager => "Their Entra ID account has no manager (it comes from on-premises AD through Entra Connect).",
        EntraNotInDirectory => "Entra ID has a manager chain, but none of those managers is in AI Insights' nightly directory: the directory load misses that part of the organization.",
        _ => "",
    };

    /// <summary>What Entra ID said about a holder still not placed. <paramref name="state"/>: UNAVAILABLE, REFUSED, FAILED or READ. Pure, for the tests.</summary>
    public static (string Kind, string Text) ExplainEntra(string state, Governance.Application.Integrations.EntraPersonData? person) => state switch
    {
        "UNAVAILABLE" => (EntraUnavailable, "Entra ID cannot be read from this server."),
        "REFUSED" => (EntraRefused, "Entra ID refused to read their manager (User.Read.All)."),
        "FAILED" => (EntraFailed, "Entra ID could not be read (the error is in this server's Application log)."),
        _ when person is null => (EntraNotFound, "Not found in Entra ID."),
        _ when person.Managers.Count == 0 => (EntraNoManager, "In Entra ID with no manager."),
        _ => (EntraNotInDirectory, $"Entra ID's chain ({string.Join(" > ", person.Managers.AsEnumerable().Reverse().Select(m => m.DisplayName ?? m.UserPrincipalName))}) has nobody in AI Insights' directory."),
    };

    /// <summary>
    /// <paramref name="directory"/> is the chain AI Insights' directory gave (the holder first, empty when not in it),
    /// <paramref name="stopManager"/> the manager of its last person when that manager is not in the directory.
    /// <paramref name="adState"/> is null when AD was not asked, else "UNAVAILABLE", "FAILED" or "READ";
    /// <paramref name="adManager"/> the AD manager's sign-in when AD found the person (empty string: found, no manager);
    /// <paramref name="adChain"/> that manager's chain in the directory, and <paramref name="adStopManager"/> where it stops.
    /// </summary>
    public static (string Kind, string? AdKind, string Text) Explain(string? upn, IReadOnlyList<SeatAuditRules.Person> directory, string? stopManager,
        string? adState, string? adManager, IReadOnlyList<SeatAuditRules.Person> adChain, string? adStopManager, int? expectedLevel)
    {
        if (string.IsNullOrWhiteSpace(upn)) return (NoSignIn, null, "The seat read has no sign-in for this member, so the directory cannot be searched.");
        static string Who(SeatAuditRules.Person p) => p.Name ?? p.Upn;
        string kind, text;
        if (directory.Count == 0) { kind = NotInDirectory; text = "Not in AI Insights' directory."; }
        else if (directory[^1].Level is int && expectedLevel is int el) { kind = LevelGap; text = $"Their chain reaches the top, but nobody in it is at level {el}: {string.Join(" > ", directory.Reverse().Select(p => $"{Who(p)} (level {p.Level?.ToString() ?? "?"})"))}."; }
        else if (directory.Count == 1 && stopManager is null) { kind = NoManager; text = "In AI Insights' directory with no manager."; }
        else if (stopManager is not null) { kind = ManagerMissing; text = directory.Count == 1 ? $"Their manager {stopManager} is not in AI Insights' directory." : $"Their chain stops at {Who(directory[^1])}, whose manager {stopManager} is not in AI Insights' directory."; }
        else { kind = NotUnderTop; text = $"Their chain ends at {Who(directory[^1])}, who has no manager and is not the top of the organization."; }

        if (adState is null) return (kind, null, text);
        string adKind, adText;
        switch (adState)
        {
            case "UNAVAILABLE": adKind = AdUnavailable; adText = "On-premises AD cannot be read from this server."; break;
            case "FAILED": adKind = AdFailed; adText = "On-premises AD could not be read (the error is in this server's Application log)."; break;
            default:
                if (adManager is null) { adKind = AdNotFound; adText = "Not found in on-premises AD by this sign-in."; }
                else if (adManager.Length == 0) { adKind = AdNoManager; adText = "In on-premises AD with no manager."; }
                else if (adChain.Count == 0) { adKind = AdManagerMissing; adText = $"Their AD manager {adManager} is not in AI Insights' directory."; }
                else if (adChain[^1].Level is int && expectedLevel is int al) { adKind = LevelGap; adText = $"Their AD manager {Who(adChain[0])}'s chain reaches the top, but nobody in it is at level {al}."; }
                else
                {
                    adKind = AdManagerNotUnderTop;
                    adText = adStopManager is not null
                        ? $"Their AD manager {Who(adChain[0])}'s chain stops at {Who(adChain[^1])}, whose manager {adStopManager} is not in the directory."
                        : $"Their AD manager {Who(adChain[0])}'s chain ends at {Who(adChain[^1])}, who has no manager and is not the top of the organization.";
                }
                break;
        }
        return (kind, adKind, text + " " + adText);
    }
}

/// <summary>
/// The date a seat holder counts as hired from, and where it came from. The best source known wins: Entra ID's hire
/// date, then the hire-date attribute named for on-premises AD (Seats.AdHireDateAttribute), then the day the AD account
/// was created. Pure, for the tests.
/// </summary>
public static class SeatHireDates
{
    public const string Entra = "ENTRA", AdHireAttribute = "AD_HIRE", AdCreated = "AD_CREATED";

    static int Rank(string? from) => from switch { Entra => 3, AdHireAttribute => 2, AdCreated => 1, _ => 0 };

    /// <summary>Records a date for a holder unless a better source already gave one. An empty sign-in is left out.</summary>
    public static void Take(IDictionary<string, (DateTime Date, string From)> dates, string? upn, DateTime? date, string from)
    {
        if (string.IsNullOrWhiteSpace(upn) || date is not DateTime d) return;
        var key = upn.Trim();
        if (!dates.TryGetValue(key, out var known) || Rank(from) > Rank(known.From)) dates[key] = (d, from);
    }

    /// <summary>How a row names the date under a holder: only Entra ID and the AD attribute hold a hire date.</summary>
    public static string Word(string? from) => from == AdCreated ? "AD account created" : "hired";

    /// <summary>The source in words, for the export.</summary>
    public static string? Label(string? from) => from switch
    {
        Entra => "Entra ID hire date",
        AdHireAttribute => "AD hire date attribute",
        AdCreated => "AD account created",
        _ => null,
    };
}

/// <summary>The audit of every seat holder, read when asked and kept five minutes on each web server.</summary>
public sealed class SeatAudit(SeatQueries seats, CopilotInsights.Infrastructure.Db insights, IMemoryCache cache, ILogger<SeatAudit> log, Governance.Application.Integrations.IAdUserApi? ad = null, Governance.Application.Integrations.IEntraPeopleApi? entra = null)
{
    const string CacheKey = "seat-hierarchy-audit";
    public static void Forget(IMemoryCache cache) => cache.Remove(CacheKey);

    public sealed record Outcome(IReadOnlyList<SeatAuditRow> Rows, DateTime TakenUtc, int NewHireDays, bool DirectoryRead, IReadOnlyList<SeatAuditRules.Mapping> Mappings, string? AdNote = null);

    /// <summary>
    /// A holder whose chain the nightly directory cannot give (not in it, or in it with no manager above and no level)
    /// gets one from on-premises AD: their AD manager's chain, one level below the manager. Pure, for the tests.
    /// </summary>
    public static List<SeatAuditRules.Person> ChainFromManager(string upn, string? name, IReadOnlyList<SeatAuditRules.Person> managerChain)
        => managerChain.Count == 0 ? [] : [new SeatAuditRules.Person(upn, name, managerChain[0].Level is int l ? l + 1 : null), .. managerChain];

    /// <summary>
    /// Not placed: nobody in the chain has a level, so the directory alone cannot audit the holder (not in it, no manager,
    /// or a chain that stops at someone outside it, such as a manager in another domain). On-premises AD and Entra ID are
    /// asked about these.
    /// </summary>
    public static bool Blank(IReadOnlyList<SeatAuditRules.Person> chain) => !chain.Any(p => p.Level is int);

    /// <summary>
    /// A holder's chain from Entra ID's managers (nearest first): up to the first manager the directory places at a level,
    /// then that manager's directory chain; each person below is one level deeper. Empty when no manager is placed. Pure, for the tests.
    /// </summary>
    public static List<SeatAuditRules.Person> ChainFromEntra(string upn, string? name, IReadOnlyList<Governance.Application.Integrations.EntraManagerData> managers,
        IReadOnlyDictionary<string, List<SeatAuditRules.Person>> directory)
    {
        for (var i = 0; i < managers.Count; i++)
            if (managers[i].UserPrincipalName is { } mu && directory.TryGetValue(mu, out var dc) && dc.Count > 0 && dc[0].Level is int level)
            {
                var list = new List<SeatAuditRules.Person> { new(upn, name, level + i + 1) };
                for (var j = 0; j < i; j++) list.Add(new(managers[j].UserPrincipalName ?? "", managers[j].DisplayName, level + i - j));
                list.AddRange(dc);
                return list;
            }
        return [];
    }

    public async Task<Outcome> GetAsync()
    {
        if (cache.TryGetValue(CacheKey, out Outcome? known) && known is not null) return known;
        var settings = await seats.SeatSettingRowsAsync();
        var newHireDays = int.TryParse(settings.FirstOrDefault(s => s.SettingKey == "Seats.NewHireDays")?.SettingValue, out var d) ? d : 90;
        var members = await seats.AuditPopulationAsync();
        var mapping = await seats.MappingAsync();
        var maps = mapping.Select(m => new SeatAuditRules.Mapping(m.PublicId, m.GroupName, m.LobName, m.ExpectedLeaderUpn, m.ExpectedLevel, m.FundingOwnerId)).ToList();

        var upns = members.Select(m => m.UserPrincipalName).Concat(maps.Select(m => m.LeaderUpn))
            .Where(u => !string.IsNullOrWhiteSpace(u)).Select(u => u!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var chains = new Dictionary<string, List<SeatAuditRules.Person>>(StringComparer.OrdinalIgnoreCase);
        var hired = new Dictionary<string, (DateTime Date, string From)>(StringComparer.OrdinalIgnoreCase);
        var stops = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var read = true;
        try
        {
            var json = System.Text.Json.JsonSerializer.Serialize(upns);
            foreach (var r in await insights.QueryAsync<(string Root, string Upn, string? DisplayName, int? Level, int Depth, string? ManagerUpn)>(ChainSqlChains, new { upns = json }, 600))
            {
                if (!chains.TryGetValue(r.Root, out var list)) chains[r.Root] = list = [];
                list.Add(new(r.Upn, r.DisplayName, r.Level));
                stops[r.Root] = string.Equals(r.ManagerUpn, r.Upn, StringComparison.OrdinalIgnoreCase) ? null : r.ManagerUpn;   // the last row's manager: set when the chain breaks on someone not in the directory
            }
            foreach (var r in await insights.QueryAsync<(string Upn, DateTime? Hired)>(HireSql, new { upns = json }, 600))
                SeatHireDates.Take(hired, r.Upn, r.Hired, SeatHireDates.Entra);
        }
        catch (Exception ex)
        {
            read = false;
            Incident.Note(log, ex, "reading manager chains from AI Insights' directory for the hierarchy audit");
        }
        // Entra ID has no hire date for many organizations: the day the AD account was created stands in, for every holder.
        // A read of its own: without it the chains still stand, and only the account dates are missing.
        if (read)
        {
            try
            {
                foreach (var r in await insights.QueryAsync<(string Upn, DateTime? Created)>(CreatedSql, new { upns = System.Text.Json.JsonSerializer.Serialize(upns) }, 600))
                    SeatHireDates.Take(hired, r.Upn, r.Created, SeatHireDates.AdCreated);
            }
            catch (Exception ex)
            {
                Incident.Note(log, ex, "reading the days AD accounts were created from AI Insights' directory for the hierarchy audit");
            }
        }

        async Task ReadChainsAsync(IEnumerable<string> roots)
        {
            var list = roots.Where(u => !string.IsNullOrWhiteSpace(u) && !chains.ContainsKey(u)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (list.Count == 0) return;
            foreach (var r in await insights.QueryAsync<(string Root, string Upn, string? DisplayName, int? Level, int Depth, string? ManagerUpn)>(ChainSqlChains, new { upns = System.Text.Json.JsonSerializer.Serialize(list) }, 600))
            {
                if (!chains.TryGetValue(r.Root, out var l)) chains[r.Root] = l = [];
                l.Add(new(r.Upn, r.DisplayName, r.Level));
                stops[r.Root] = string.Equals(r.ManagerUpn, r.Upn, StringComparison.OrdinalIgnoreCase) ? null : r.ManagerUpn;
            }
        }
        bool Placed(string u) => chains.TryGetValue(u, out var c) && !Blank(c) && c.Any(p => p.Level is int);

        // Holders the nightly directory leaves blank: their manager, account date and name from on-premises AD.
        var adNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var adManagers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);   // found in AD: their manager, "" for none
        var adOwnUpn = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);     // found in AD under another sign-in
        var adFacts = new Dictionary<string, Governance.Application.Integrations.AdPersonData>(StringComparer.OrdinalIgnoreCase);
        var directory = new Dictionary<string, List<SeatAuditRules.Person>>(chains, StringComparer.OrdinalIgnoreCase);   // before AD fills any
        string? adState = null;
        var notes = new List<string>();
        var blank = members.Select(m => m.UserPrincipalName).OfType<string>().Select(u => u.Trim()).Where(u => Blank(chains.TryGetValue(u, out var c) ? c : [])).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (blank.Count > 0 && ad is not null)
        {
            try
            {
                var domain = settings.FirstOrDefault(s => s.SettingKey == "Seats.AdDomain")?.SettingValue;
                var attribute = settings.FirstOrDefault(s => s.SettingKey == "Seats.AdHireDateAttribute")?.SettingValue;
                var people = await ad.PeopleAsync(blank, string.IsNullOrWhiteSpace(domain) ? null : domain, string.IsNullOrWhiteSpace(attribute) ? null : attribute, CancellationToken.None);
                adState = "READ";
                foreach (var p in people)
                {
                    adManagers[p.UserPrincipalName] = p.ManagerUpn ?? "";
                    adFacts[p.UserPrincipalName] = p;
                    if (p.OnPremisesUpn is { } own) adOwnUpn[p.UserPrincipalName] = own;
                }
                // The directory may know them under their on-premises sign-in, and their manager under theirs.
                await ReadChainsAsync(people.Select(p => p.OnPremisesUpn).OfType<string>().Concat(people.Select(p => p.ManagerUpn).OfType<string>()));
                int byOwn = 0, filled = 0;
                foreach (var p in people)
                {
                    if (!string.IsNullOrWhiteSpace(p.DisplayName)) adNames[p.UserPrincipalName] = p.DisplayName!;
                    SeatHireDates.Take(hired, p.UserPrincipalName, p.HireDate, SeatHireDates.AdHireAttribute);
                    SeatHireDates.Take(hired, p.UserPrincipalName, p.Created, SeatHireDates.AdCreated);
                    if (p.OnPremisesUpn is { } own && chains.TryGetValue(own, out var oc) && !Blank(oc))
                    {
                        chains[p.UserPrincipalName] = oc;
                        byOwn++;
                    }
                    else if (p.ManagerUpn is { } mu && chains.TryGetValue(mu, out var mc) && !Blank(mc) && ChainFromManager(p.UserPrincipalName, p.DisplayName, mc) is { Count: > 0 } fromAd)
                    {
                        chains[p.UserPrincipalName] = fromAd;
                        filled++;
                    }
                }
                notes.Add($"{blank.Count:N0} holders have no manager in AI Insights' directory. On-premises AD found {people.Count:N0} of them"
                          + (byOwn > 0 ? $" ({byOwn:N0} under another sign-in, which the directory knows)" : "") + $" and gave a manager chain for {filled:N0}.");
            }
            catch (Exception ex)
            {
                adState = "FAILED";
                notes.Add($"{blank.Count:N0} holders have no manager in AI Insights' directory, and on-premises AD could not be read for them (the error is in this web server's Windows Application log).");
                Incident.Note(log, ex, "reading managers from on-premises AD for the hierarchy audit");
            }
        }
        else if (blank.Count > 0)
        {
            adState = "UNAVAILABLE";
            notes.Add($"{blank.Count:N0} holders have no manager in AI Insights' directory, and on-premises AD cannot be read from this server.");
        }

        // Still not placed: Entra ID, whose manager chain is the one Teams shows.
        var entraState = (string?)null;
        var entraPeople = new Dictionary<string, Governance.Application.Integrations.EntraPersonData?>(StringComparer.OrdinalIgnoreCase);
        var unplaced = blank.Where(u => !Placed(u)).ToList();
        if (unplaced.Count > 0 && entra is null) entraState = "UNAVAILABLE";
        else if (unplaced.Count > 0)
        {
            try
            {
                var ask = new List<string>();
                foreach (var u in unplaced)
                    if (cache.TryGetValue("entra-person:" + u.ToLowerInvariant(), out Governance.Application.Integrations.EntraPersonData? cached)) entraPeople[u] = cached; else ask.Add(u);
                if (ask.Count > 0)
                {
                    var got = (await entra!.PeopleWithManagersAsync(ask, CancellationToken.None)).GroupBy(p => p.UserPrincipalName, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
                    foreach (var u in ask)
                    {
                        got.TryGetValue(u, out var p);
                        entraPeople[u] = p;
                        cache.Set("entra-person:" + u.ToLowerInvariant(), p, TimeSpan.FromHours(6));
                    }
                }
                entraState = "READ";
                await ReadChainsAsync(entraPeople.Values.OfType<Governance.Application.Integrations.EntraPersonData>().SelectMany(p => p.Managers.Select(m => m.UserPrincipalName)).OfType<string>());
                var filled = 0;
                foreach (var (u, p) in entraPeople)
                {
                    if (p is null) continue;
                    if (!string.IsNullOrWhiteSpace(p.DisplayName)) adNames.TryAdd(u, p.DisplayName!);
                    SeatHireDates.Take(hired, u, p.HireDate, SeatHireDates.Entra);
                    if (ChainFromEntra(u, p.DisplayName, p.Managers, chains) is { Count: > 0 } fromEntra)
                    {
                        chains[u] = fromEntra;
                        filled++;
                    }
                }
                notes.Add($"Entra ID was asked about the {unplaced.Count:N0} still not placed: it found {entraPeople.Values.Count(p => p is not null):N0} and gave a manager chain that reaches the directory for {filled:N0}.");
            }
            catch (Governance.Application.Integrations.EntraRefusedException)
            {
                entraState = "REFUSED";
                notes.Add($"Entra ID refused to read the managers of the {unplaced.Count:N0} still not placed: the Workbench's app needs the Microsoft Graph permission User.Read.All.");
            }
            catch (Exception ex)
            {
                entraState = "FAILED";
                notes.Add($"Entra ID could not be read for the {unplaced.Count:N0} still not placed (the error is in this web server's Windows Application log).");
                Incident.Note(log, ex, "reading managers from Entra ID for the hierarchy audit");
            }
        }
        var adNote = notes.Count == 0 ? null : string.Join(" ", notes);
        var today = DateTime.UtcNow.Date;
        string? NameOf(string? upn) => upn is not null && chains.TryGetValue(upn, out var c) && c.Count > 0 ? c[0].Name : null;
        var rows = new List<SeatAuditRow>(members.Count);
        foreach (var m in members)
        {
            var group = maps.FirstOrDefault(x => x.Group == m.GroupPublicId) ?? new(m.GroupPublicId, m.GroupName, m.LobName, m.ExpectedLeaderUpn, m.ExpectedLevel, m.FundingOwnerId);
            var chain = m.UserPrincipalName is { } u && chains.TryGetValue(u, out var c) ? c : [];
            (DateTime Date, string From)? since = m.UserPrincipalName is { } hu && hired.TryGetValue(hu.Trim(), out var hd) ? hd : null;
            DateTime? hire = since?.Date;
            var r = SeatAuditRules.Evaluate(group, chain, hire, today, newHireDays, maps);
            (string Kind, string? AdKind, string Text)? why = null;
            (string Kind, string Text)? entraWhy = null;
            if (r.Status == SeatAuditRules.MissingData)
            {
                var upn = m.UserPrincipalName?.Trim();
                var dir = upn is not null && directory.TryGetValue(upn, out var dc) ? dc : [];
                var asked = upn is not null && blank.Contains(upn, StringComparer.OrdinalIgnoreCase);
                var adm = upn is not null && adManagers.TryGetValue(upn, out var am) ? am : null;
                var adChain = adm is { Length: > 0 } && chains.TryGetValue(adm, out var ac) ? ac : [];
                why = SeatAuditWhy.Explain(upn, dir, upn is not null ? stops.GetValueOrDefault(upn) : null, asked ? adState : null, adm, adChain,
                    adm is { Length: > 0 } ? stops.GetValueOrDefault(adm) : null, group.Level);
                if (upn is not null && unplaced.Contains(upn, StringComparer.OrdinalIgnoreCase) && entraState is not null)
                    entraWhy = SeatAuditWhy.ExplainEntra(entraState, entraPeople.GetValueOrDefault(upn));
            }
            rows.Add(new SeatAuditRow
            {
                MemberObjectId = m.MemberObjectId, Upn = m.UserPrincipalName,
                Name = m.DisplayName ?? (chain.Count > 0 ? chain[0].Name : null) ?? (m.UserPrincipalName is { } an && adNames.TryGetValue(an, out var adn) ? adn : null) ?? m.UserPrincipalName ?? m.MemberObjectId.ToString("D"),
                GroupName = m.GroupName, GroupPublicId = m.GroupPublicId, LobName = m.LobName,
                FundingOwnerId = group.Lob ?? m.FundingOwnerId, PotentialFundingOwnerId = r.Potential?.Lob,
                LeaderFundingOwnerIds = r.Status == SeatAuditRules.NewHire ? SeatAuditRules.LeadersAbove(chain, maps) : null,
                ExpectedLeaderUpn = group.LeaderUpn, ExpectedLeaderName = NameOf(group.LeaderUpn) ?? group.LeaderUpn, ExpectedLevel = group.Level,
                ActualAtLevelName = r.AtLevel?.Name ?? r.AtLevel?.Upn, ActualAtLevelUpn = r.AtLevel?.Upn,
                Status = r.Status, PotentialGroup = r.Potential?.GroupName, PotentialLeaderName = r.Potential is null ? null : NameOf(r.Potential.LeaderUpn) ?? r.Potential.LeaderUpn,
                HireDate = hire, HireDateFrom = since?.From,
                Chain = chain.Count == 0 ? null : string.Join(" > ", chain.AsEnumerable().Reverse().Select(p => p.Name ?? p.Upn)),
                WhyKind = why?.Kind, AdKind = why?.AdKind, EntraKind = entraWhy?.Kind,
                AdDomain = why is not null && m.UserPrincipalName is { } fu && adFacts.TryGetValue(fu.Trim(), out var fact) ? fact.Domain : null,
                AdEmployeeType = why is not null && m.UserPrincipalName is { } fu2 && adFacts.TryGetValue(fu2.Trim(), out var fact2) ? fact2.EmployeeType ?? "(empty)" : null,
                AdSignIn = why is not null && m.UserPrincipalName is { } fu3 && adFacts.TryGetValue(fu3.Trim(), out var fact3) ? fact3.OnPremisesUpn : null,
                Why = why is null ? null : entraWhy is null ? why.Value.Text : why.Value.Text + " " + entraWhy.Value.Text,
            });
        }
        var outcome = new Outcome(rows.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList(), DateTime.UtcNow, newHireDays, read, maps, adNote);
        cache.Set(CacheKey, outcome, TimeSpan.FromMinutes(5));
        return outcome;
    }

    const string ChainSqlChains = """
        DECLARE @t TABLE (Upn nvarchar(256) NOT NULL PRIMARY KEY);
        INSERT @t (Upn) SELECT DISTINCT LEFT(j.value, 256) FROM OPENJSON(@upns) AS j WHERE j.value IS NOT NULL AND j.value <> N'';
        WITH c AS (
            SELECT t.Upn AS Root, p.Upn, p.DisplayName, p.ManagerUpn, p.Level, 0 AS Depth
            FROM @t AS t JOIN dash.Person AS p ON p.Upn = t.Upn
            UNION ALL
            SELECT c.Root, m.Upn, m.DisplayName, m.ManagerUpn, m.Level, c.Depth + 1
            FROM c JOIN dash.Person AS m ON m.Upn = c.ManagerUpn
            WHERE c.Depth < 20 AND c.ManagerUpn <> c.Upn)
        SELECT Root, Upn, DisplayName, CAST(Level AS int) AS Level, Depth, ManagerUpn FROM c ORDER BY Root, Depth OPTION (MAXRECURSION 25);
        """;

    /// <summary>Hire dates from the license load, where it recorded them.</summary>
    const string HireSql = """
        IF COL_LENGTH(N'audit.CopilotLicense', N'EmployeeHireDate') IS NULL
            SELECT CAST(NULL AS nvarchar(256)) AS Upn, CAST(NULL AS date) AS Hired WHERE 1 = 0;
        ELSE EXEC sp_executesql N'
            SELECT l.UserPrincipalName AS Upn, CAST(l.EmployeeHireDate AS datetime2) AS Hired
            FROM audit.CopilotLicense AS l
            WHERE l.EmployeeHireDate IS NOT NULL AND l.UserPrincipalName IN (SELECT j.value FROM OPENJSON(@upns) AS j)',
            N'@upns nvarchar(max)', @upns = @upns;
        """;

    /// <summary>The day each AD account was created, from the nightly directory load, where it records them.</summary>
    const string CreatedSql = """
        IF COL_LENGTH(N'audit.UserDirectory', N'AccountCreatedUtc') IS NULL
            SELECT CAST(NULL AS nvarchar(256)) AS Upn, CAST(NULL AS datetime2) AS Created WHERE 1 = 0;
        ELSE EXEC sp_executesql N'
            SELECT d.UserPrincipalName AS Upn, CAST(d.AccountCreatedUtc AS datetime2) AS Created
            FROM audit.UserDirectory AS d
            WHERE d.AccountCreatedUtc IS NOT NULL AND d.UserPrincipalName IN (SELECT j.value FROM OPENJSON(@upns) AS j)',
            N'@upns nvarchar(max)', @upns = @upns;
        """;
}

/// <summary>
/// Sorting a list held in memory by a heading's key (?sort=key&amp;desc=true), before it is paged, so the order is the
/// whole list's. Text compares without case; empty values go last either way.
/// </summary>
public static class ListSort
{
    public static IEnumerable<T> By<T>(IEnumerable<T> rows, string? sort, bool desc, IReadOnlyDictionary<string, Func<T, IComparable?>> keys)
    {
        if (string.IsNullOrEmpty(sort) || !keys.TryGetValue(sort, out var key)) return rows;
        var withValue = rows.Select(r => (Row: r, Key: key(r))).ToList();
        var known = withValue.Where(x => x.Key is not null);
        var ordered = desc ? known.OrderByDescending(x => x.Key, Comparer) : known.OrderBy(x => x.Key, Comparer);
        return ordered.Concat(withValue.Where(x => x.Key is null)).Select(x => x.Row);
    }

    static readonly IComparer<IComparable?> Comparer = Comparer<IComparable?>.Create((a, b) =>
        a is string x && b is string y ? string.Compare(x, y, StringComparison.OrdinalIgnoreCase) : Comparer<IComparable?>.Default.Compare(a, b));
}
