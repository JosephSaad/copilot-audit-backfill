using System.Text.Json;
using CopilotInsights.Infrastructure;

namespace CopilotInsights.Data;

/// <summary>
/// Since when each person has held the Microsoft 365 Copilot license they hold today (bi.DimUser.LicensedSinceUtc, as the
/// license tool last read it), for a list worked out in memory before it is paged: read for the people it shows, one
/// keyed lookup each by UserKey, never a scan of the license history. Lists read in SQL take the column beside the
/// person's name instead.
/// </summary>
public static class LicensedSince
{
    /// <summary>The date for each of these people by UserKey; a person without a license today has none.</summary>
    public static async Task<IReadOnlyDictionary<int, DateTime?>> ByKeyAsync(Db db, IEnumerable<int> keys)
    {
        var list = keys.Distinct().ToList();
        if (list.Count == 0) return new Dictionary<int, DateTime?>();
        var rows = await db.QueryAsync<(int UserKey, DateTime? Since)>(@"
SELECT du.UserKey, du.LicensedSinceUtc
FROM OPENJSON(@keys) WITH (UserKey INT '$') AS j
JOIN bi.DimUser AS du ON du.UserKey = j.UserKey;", new { keys = JsonSerializer.Serialize(list) });
        return rows.ToDictionary(r => r.UserKey, r => r.Since);
    }
}
