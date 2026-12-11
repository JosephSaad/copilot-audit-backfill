namespace CopilotInsights.Data;

/// <summary>
/// Grants to groups only (3.9.13). With the GroupGrantsOnly setting on (Admin › Access › Rules), Access and Profiles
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
}
