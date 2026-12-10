using Governance.Application.Queries;

namespace Governance.Web.Infrastructure;

/// <summary>
/// Each person's Copilot use over whole Saturday-to-Friday weeks, from AI Insights (dash.UserWeek, already summed per
/// person and week), for a line of business's people list: interactions and active days, read in one go for everyone
/// in its tracking groups. The lists the use sorts and filters: Inactive (with a seat, no use in the weeks) and Low use
/// (with a seat, some use, fewer interactions than Seats.LowUseInteractions). Pure apart from the read, for the tests.
/// </summary>
public static class SeatUsage
{
    /// <summary>One person's use in the weeks.</summary>
    public sealed class Use
    {
        public Guid ObjectId { get; init; }
        public long Interactions { get; init; }
        public int ActiveDays { get; init; }
    }

    /// <summary>How far AI Insights' weekly records reach in the weeks asked for: null when it holds none of them.</summary>
    public sealed class Coverage
    {
        public DateTime? UsageTo { get; init; }
    }

    /// <summary>The weeks: from the Saturday starting the first to the Friday ending the last whole week. Pure.</summary>
    public static (DateTime From, DateTime To) Period(int weeks, DateTime today)
        => (SeatStudio.FirstWeekEnding(today, weeks).AddDays(-6), SeatStudio.LastWeekEnding(today));

    /// <summary>
    /// With a seat and no Copilot use in the weeks: no interaction in AI Insights' records, and the usage report's last
    /// activity (when it has one) before the first day. Pure.
    /// </summary>
    public static bool Inactive(SeatHolderRow h, Use? use, DateTime from)
        => h.HasSeat && (use?.Interactions ?? 0) == 0 && (h.LastActivityDate is null || h.LastActivityDate < from);

    /// <summary>
    /// With a seat, not inactive, and fewer interactions than <paramref name="below"/> in the weeks; only where AI
    /// Insights' records cover the weeks and know the person (a sign-in it has not seen is not counted as low). Pure.
    /// </summary>
    public static bool Low(SeatHolderRow h, Use? use, DateTime from, int below, bool covered)
        => covered && use is not null && h.HasSeat && !Inactive(h, use, from) && use.Interactions < below;

    /* Each member's sign-in (from the seat read, else AI Insights' directory by Entra object ID), then their weeks in
       dash.UserWeek: a seek on (WeekEnding, UserKey) for each person found in bi.DimUser, with no row for a person AI
       Insights does not know and zeros for one it knows with no use in the weeks. Only where the tables exist. */
    const string UseSql = """
        SET NOCOUNT ON;
        CREATE TABLE #m (ObjectId uniqueidentifier NOT NULL PRIMARY KEY, Upn nvarchar(512) COLLATE DATABASE_DEFAULT NULL);
        INSERT INTO #m (ObjectId, Upn)
        SELECT TRY_CAST(j.o AS uniqueidentifier), MAX(NULLIF(j.u, N''))
        FROM OPENJSON(@members) WITH (o nvarchar(40) '$.o', u nvarchar(512) '$.u') AS j
        WHERE TRY_CAST(j.o AS uniqueidentifier) IS NOT NULL
        GROUP BY TRY_CAST(j.o AS uniqueidentifier);
        IF COL_LENGTH(N'dash.Person', N'ObjectId') IS NOT NULL
            EXEC (N'UPDATE m SET Upn = p.Upn FROM #m AS m JOIN dash.Person AS p ON p.ObjectId = m.ObjectId WHERE m.Upn IS NULL;');
        CREATE INDEX IX_m_Upn ON #m (Upn);
        CREATE TABLE #u (ObjectId uniqueidentifier NOT NULL PRIMARY KEY, Interactions bigint NOT NULL, ActiveDays int NOT NULL);
        DECLARE @to date;
        IF OBJECT_ID(N'dash.UserWeek', N'U') IS NOT NULL AND OBJECT_ID(N'bi.DimUser', N'U') IS NOT NULL
            EXEC sp_executesql N'
                INSERT INTO #u (ObjectId, Interactions, ActiveDays)
                SELECT m.ObjectId, ISNULL(SUM(CAST(w.Interactions AS bigint)), 0), ISNULL(SUM(CAST(w.ActiveDays AS int)), 0)
                FROM #m AS m
                JOIN bi.DimUser AS u ON u.UserPrincipalName = m.Upn
                LEFT JOIN dash.UserWeek AS w ON w.UserKey = u.UserKey AND w.WeekEnding BETWEEN @first AND @last
                GROUP BY m.ObjectId;
                SELECT @to = MAX(WeekEnding) FROM dash.UserWeek WHERE WeekEnding BETWEEN @first AND @last;',
                N'@first date, @last date, @to date OUTPUT', @first = @first, @last = @last, @to = @to OUTPUT;
        SELECT ObjectId, Interactions, ActiveDays FROM #u;
        SELECT CAST(@to AS datetime2(0)) AS UsageTo;
        """;

    /// <summary>Each member's use in the <paramref name="weeks"/> whole weeks to the last Friday, by Entra object ID, and how far the records reach.</summary>
    public static async Task<(IReadOnlyDictionary<Guid, Use> Uses, DateTime? UsageTo)> ReadAsync(CopilotInsights.Infrastructure.Db insights, IEnumerable<SeatHolderRow> members, int weeks, DateTime today)
    {
        var list = members.Where(h => h.MemberObjectId != Guid.Empty).GroupBy(h => h.MemberObjectId)
            .Select(g => new { o = g.Key.ToString("D"), u = g.Select(h => h.UserPrincipalName).FirstOrDefault(u => !string.IsNullOrWhiteSpace(u))?.ToLowerInvariant() })
            .OrderBy(x => x.o, StringComparer.Ordinal).ToList();
        if (list.Count == 0) return (new Dictionary<Guid, Use>(), null);
        var (uses, cover) = await insights.QueryTwoAsync<Use, Coverage>(UseSql, new
        {
            members = System.Text.Json.JsonSerializer.Serialize(list),
            first = SeatStudio.FirstWeekEnding(today, weeks),
            last = SeatStudio.LastWeekEnding(today),
        }, timeout: 120);
        return (uses.ToDictionary(u => u.ObjectId), cover.FirstOrDefault()?.UsageTo);
    }
}
