using Governance.Application.Queries;

namespace Governance.Web.Infrastructure;

/// <summary>
/// Copilot Studio by line of business: how many seat holders have access, how many built in it over a period, how many
/// build regularly, and how many ever created an agent. Access is the Microsoft 365 Copilot seat (it carries the right
/// to build agents for Microsoft 365 Copilot in Copilot Studio). Use is building: creating, changing, publishing,
/// sharing or deleting an agent or its parts, from Copilot Studio's own audit records (bi.FactAgentEvent). An
/// administrator's action on an agent (blocking, deploying, settings) is not building and is left out.
/// </summary>
public static class SeatStudio
{
    /// <summary>The periods offered, in weeks counted back from today (about 30, 90 and 180 days).</summary>
    public static readonly int[] PeriodWeeks = [4, 13, 26];
    public const int DefaultWeeks = 13;

    /// <summary>The building actions, as bi.FactAgentEvent names them.</summary>
    public static readonly string[] BuildActions = ["Created", "Updated", "Component", "Published", "Shared", "Deleted"];

    public static int Weeks(int? asked) => asked is int w && PeriodWeeks.Contains(w) ? w : DefaultWeeks;

    /// <summary>Regular: built in at least half the weeks of the period (2 of 4, 7 of 13, 13 of 26).</summary>
    public static int RegularWeeks(int weeks) => (weeks + 1) / 2;

    /// <summary>The first day of the period: the last <paramref name="weeks"/> x 7 days, today included.</summary>
    public static DateTime From(DateTime today, int weeks) => today.Date.AddDays(1 - 7 * weeks);

    public static string PeriodLabel(int weeks) => $"last {weeks} weeks";

    /// <summary>One seat holder's building in Copilot Studio.</summary>
    public sealed class Use
    {
        public string Upn { get; set; } = "";
        public int ActionsInPeriod { get; set; }
        public int WeeksActive { get; set; }
        public int AgentsCreated { get; set; }
        public int AgentsPublished { get; set; }
        public DateTime? LastUtc { get; set; }
    }

    /// <summary>What Copilot Insights holds of Copilot Studio's records: none at all, or from and to when.</summary>
    public sealed class Coverage
    {
        public bool Loaded { get; set; }
        public DateTime? FirstUtc { get; set; }
        public DateTime? LastUtc { get; set; }
    }

    public sealed record Summary(int Weeks, int Access, int Built, int Regular, int Ever, DateTime? DataFrom, DateTime? DataTo)
    {
        public int RegularWeeks => SeatStudio.RegularWeeks(Weeks);
    }

    /// <summary>A seat holder with their building, for the list.</summary>
    public sealed record Row(SeatHolderRow Holder, Use? Use, int Weeks)
    {
        public int Actions => Use?.ActionsInPeriod ?? 0;
        public int WeeksActive => Use?.WeeksActive ?? 0;
        public bool Regular => WeeksActive >= SeatStudio.RegularWeeks(Weeks);
        public int Created => Use?.AgentsCreated ?? 0;
        public int Published => Use?.AgentsPublished ?? 0;
        public DateTime? Last => Use?.LastUtc;
    }

    /// <summary>The seat holders who can be matched to Copilot Studio's records: an active seat and a sign-in.</summary>
    public static List<SeatHolderRow> Access(IEnumerable<SeatHolderRow> holders) => holders
        .Where(h => h.HasSeat && !string.IsNullOrWhiteSpace(h.UserPrincipalName))
        .GroupBy(h => h.UserPrincipalName!, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();

    /// <summary>Every seat holder with their building in the period; pure, for the tests.</summary>
    public static List<Row> Rows(IEnumerable<SeatHolderRow> holders, IEnumerable<Use> uses, int weeks)
    {
        var byUpn = uses.GroupBy(u => u.Upn, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        return Access(holders).Select(h => new Row(h, byUpn.GetValueOrDefault(h.UserPrincipalName!), weeks)).ToList();
    }

    public static Summary Summarize(IReadOnlyList<Row> rows, int weeks, Coverage coverage) => new(
        weeks, rows.Count, rows.Count(r => r.Actions > 0), rows.Count(r => r.Regular), rows.Count(r => r.Created > 0),
        coverage.FirstUtc, coverage.LastUtc);

    /// <summary>The list a filter names (?show=): built in the period (default), regular, ever created an agent, not building, or everyone.</summary>
    public static IEnumerable<Row> Filter(IEnumerable<Row> rows, string? show) => show switch
    {
        "regular" => rows.Where(r => r.Regular),
        "ever" => rows.Where(r => r.Created > 0),
        "none" => rows.Where(r => r.Actions == 0),
        "all" => rows,
        _ => rows.Where(r => r.Actions > 0),
    };

    const string CoverageSql = """
        IF OBJECT_ID(N'bi.FactAgentEvent', N'U') IS NULL
            SELECT CAST(0 AS bit) AS Loaded, CAST(NULL AS datetime2) AS FirstUtc, CAST(NULL AS datetime2) AS LastUtc;
        ELSE
            EXEC (N'SELECT CAST(CASE WHEN COUNT_BIG(*) > 0 THEN 1 ELSE 0 END AS bit) AS Loaded, MIN(EventUtc) AS FirstUtc, MAX(EventUtc) AS LastUtc
                    FROM bi.FactAgentEvent WHERE Action IN (''Created'', ''Updated'', ''Component'', ''Published'', ''Shared'', ''Deleted'');');
        """;

    const string UseSql = """
        SELECT LOWER(e.ActorUpn) AS Upn,
               COUNT(CASE WHEN e.EventUtc >= @from THEN 1 END)                                  AS ActionsInPeriod,
               COUNT(DISTINCT CASE WHEN e.EventUtc >= @from THEN DATEDIFF(DAY, @from, e.EventUtc) / 7 END) AS WeeksActive,
               COUNT(DISTINCT CASE WHEN e.Action = 'Created' THEN COALESCE(e.BotId, e.BotSchemaName) END)  AS AgentsCreated,
               COUNT(DISTINCT CASE WHEN e.Action = 'Published' THEN COALESCE(e.BotId, e.BotSchemaName) END) AS AgentsPublished,
               MAX(e.EventUtc)                                                                    AS LastUtc
        FROM bi.FactAgentEvent AS e
        WHERE e.Action IN ('Created', 'Updated', 'Component', 'Published', 'Shared', 'Deleted')
          AND LOWER(e.ActorUpn) COLLATE DATABASE_DEFAULT IN (SELECT j.value COLLATE DATABASE_DEFAULT FROM OPENJSON(@upns) AS j)
        GROUP BY LOWER(e.ActorUpn);
        """;

    /// <summary>What Copilot Insights holds of Copilot Studio's records, and each given seat holder's building.</summary>
    public static async Task<(Coverage Coverage, List<Use> Uses)> ReadAsync(CopilotInsights.Infrastructure.Db insights, IEnumerable<string> upns, int weeks, DateTime today)
    {
        var coverage = (await insights.QueryAsync<Coverage>(CoverageSql)).FirstOrDefault() ?? new Coverage();
        if (!coverage.Loaded) return (coverage, []);
        var list = upns.Select(u => u.ToLowerInvariant()).Distinct().OrderBy(u => u, StringComparer.Ordinal).ToList();
        if (list.Count == 0) return (coverage, []);
        var uses = await insights.QueryAsync<Use>(UseSql, new { from = From(today, weeks), upns = System.Text.Json.JsonSerializer.Serialize(list) });
        return (coverage, uses);
    }
}
