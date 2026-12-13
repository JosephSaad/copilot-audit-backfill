namespace CopilotInsights.Data;

/// <summary>
/// Grants to groups only. With the GroupGrantsOnly setting on (Admin › Access › Rules), Access and Profiles
/// refuse a new grant to a single person, and refuse to widen one a person holds: access is then given through AD or
/// Entra groups, which an identity governance tool (Oracle Identity Governance, Entra ID Governance, SailPoint) requests,
/// approves, reviews and takes away. What a person holds already is kept and can still be narrowed or removed.
/// Invoke-CopilotMaintenance.ps1 -Task GrantRole is not checked: it needs rights on the database, and is the break-glass way.
/// </summary>
public static class GroupGrants
{
    public const string Setting = "GroupGrantsOnly";

    public const string Refusal = "this dashboard grants access to groups only (Admin › Access › Rules): grant it to a group, " +
        "or, for a break-glass account, use Invoke-CopilotMaintenance.ps1 -Task GrantRole on the job server.";

    /// <summary>Whether the setting is on: "1" only, so a missing or other value leaves grants to people as they were.</summary>
    public static async Task<bool> OnlyAsync(Infrastructure.Settings settings) => (await settings.StringAsync(Setting))?.Trim() == "1";

    /// <summary>Refuses a new or wider grant to a person while the setting is on; a group passes.</summary>
    public static void Check(bool only, string? principalType)
    {
        if (only && string.Equals(principalType, "User", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException(Refusal);
    }

    /// <summary>
    /// As <see cref="Check(bool, string?)"/>, and a DOMAIN\name marked Group must be a group in AD: a grant matches the
    /// signed-in account by name whatever type it records, so DOMAIN\alice marked Group would give Alice the access
    /// herself. An Entra group is already looked up by its object ID when it is chosen. When AD cannot confirm it, the
    /// grant is refused.
    /// </summary>
    public static void Check(bool only, string? principalType, string? principal)
    {
        Check(only, principalType);
        if (only && principal is not null && principal.Contains('\\') && !AdGroup(principal))
            throw new ArgumentException($"{principal} is not a group in AD, or AD could not be asked: {Refusal}");
    }

    /// <summary>
    /// The check for one save, which may make it several times (a profile, the sections, each role). AD is asked here,
    /// once, when the save begins and before it writes anything; what comes back is the answer for the whole save, and
    /// refuses only where the save gives something new or wider. The lookup can take seconds: asked at each of those
    /// places, it ran while the save's changes held their locks. With the setting off, AD is not asked.
    /// </summary>
    public static Action ForSave(bool only, string? principalType, string? principal)
    {
        ArgumentException? refused = null;
        try { Check(only, principalType, principal); }
        catch (ArgumentException ex) { refused = ex; }
        return () => { if (refused is not null) throw new ArgumentException(refused.Message); };
    }

    /// <summary>Whether DOMAIN\name is a group in that AD domain. Settable so tests need no directory.</summary>
    public static Func<string, bool> AdGroup { get; set; } = InDirectory;

    static bool InDirectory(string principal)
    {
        if (!OperatingSystem.IsWindows()) return false;
        var i = principal.IndexOf('\\');
        if (i <= 0 || i == principal.Length - 1) return false;
        try
        {
            using var pc = new System.DirectoryServices.AccountManagement.PrincipalContext(System.DirectoryServices.AccountManagement.ContextType.Domain, principal[..i]);
            using var g = System.DirectoryServices.AccountManagement.GroupPrincipal.FindByIdentity(
                pc, System.DirectoryServices.AccountManagement.IdentityType.SamAccountName, principal[(i + 1)..]);
            return g is not null;
        }
        catch (Exception) { return false; }
    }

    /// <summary>
    /// Whether a profile's new roles give anything its old ones did not: a new role, organization-wide or named people
    /// turned on, a new section, or more Admin pages. Narrowing, and changing nothing, is not widening.
    /// </summary>
    public static bool Widens(IReadOnlyList<ProfileRole> before, IReadOnlyList<ProfileRole> after)
    {
        foreach (var r in after)
        {
            var was = before.FirstOrDefault(b => string.Equals(b.Role, r.Role, StringComparison.OrdinalIgnoreCase));
            if (was is null) return true;
            if (r.OrgWide && !was.OrgWide) return true;
            if (r.NamedPeople && !was.NamedPeople) return true;
            if (Infrastructure.Sections.Parse(r.Sections).Except(Infrastructure.Sections.Parse(was.Sections), StringComparer.OrdinalIgnoreCase).Any()) return true;
            if (!string.IsNullOrEmpty(was.Pages) &&
                (string.IsNullOrEmpty(r.Pages) || AdminPages.Parse(r.Pages).Except(AdminPages.Parse(was.Pages), StringComparer.OrdinalIgnoreCase).Any())) return true;
        }
        return false;
    }
}
