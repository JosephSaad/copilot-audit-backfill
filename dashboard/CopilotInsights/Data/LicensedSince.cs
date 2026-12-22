using System.Text.Json;
using CopilotInsights.Infrastructure;
using Microsoft.AspNetCore.Html;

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

    /// <summary>The label of a person's license on their record: whether they hold one today, and since when.</summary>
    public const string Field = "Copilot license";

    /// <summary>What the label's information icon says, under the glossary's meaning of a Copilot license.</summary>
    public const string Help = "Whether they hold a Copilot license today, as the license tool last read it, and since when. " +
        "Not licensed: no Copilot license today; their use of Copilot Chat without one still shows under Last used. " +
        "Not known: the license tool has not read them yet.";

    /// <summary>
    /// A person's license as their record shows it, from bi.DimUser's CopilotLicenseToday (Licensed, Not licensed or
    /// Unknown) and LicensedSinceUtc: never a bare blank, which read as a license with no date.
    /// </summary>
    public static string State(string? today, DateTime? since) => today switch
    {
        "Licensed" => since is { } d ? $"Licensed since {d:yyyy-MM-dd}" : "Licensed, start date not known",
        "Not licensed" => "Not licensed",
        _ => "Not known",
    };

    /// <summary>The same at the top of the record: a tag that reads at a glance, then since when, and a disabled account.</summary>
    public static HtmlString Summary(string? today, DateTime? since, bool? enabled)
    {
        var (tag, cls, under) = today switch
        {
            "Licensed" => ("Licensed", "tag good", since is { } d ? $"since {d:yyyy-MM-dd}" : "start date not known"),
            "Not licensed" => ("Not licensed", "tag", "no Copilot license today"),
            _ => ("Not known", "tag", "not read by the license tool yet"),
        };
        if (today == "Licensed" && enabled == false) under += ", on a disabled account";
        return new($"<span class=\"{cls}\">{tag}</span><span class=\"psub\">{under}</span>");
    }

    /// <summary>The Licensed since cell of a person's full record: the date, or why there is none.</summary>
    public static object? Cell(string? today, DateTime? since) => today switch
    {
        "Licensed" => since is { } d ? d : "Start date not known",
        "Not licensed" => "Not licensed",
        _ => "Not known",
    };
}
