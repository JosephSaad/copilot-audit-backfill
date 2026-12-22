using Governance.Application.Data;

namespace Governance.Application.Seats;

/// <summary>
/// Who held a Copilot seat in each line of business, kept as spans of days (intg.SeatHolderSpan), after every seat read:
/// a holder of a line's tracking group with an active Copilot seat today. A span runs on while each read finds them,
/// so a span whose last day is the day of the read before today's is carried to today; anyone else starts a new span
/// today. A second read the same day adds whoever it newly finds. Seat holder details reads the spans, so a line's
/// business owner and seat admins can open someone who held a seat in their line on any day of the period shown.
/// Nothing is written where the table is not there yet (the Workbench database not upgraded).
/// </summary>
public static class SeatHolderSpans
{
    /// <summary>
    /// The holders found once into a keyed temporary table (each tracking group's members a seek on its group key, as
    /// the day's counts read them), then one update and one insert against the spans' key: a few seconds for tens of
    /// thousands of seats, once or twice a day.
    /// </summary>
    public const string Sql = """
        IF OBJECT_ID(N'intg.SeatHolderSpan', N'U') IS NULL OR OBJECT_ID(N'intg.SeatHolderSpanDay', N'U') IS NULL RETURN;
        /* The day of the last read before today's that wrote the spans (not their own days: a span that ended then would
           read as that day after today's first read). */
        DECLARE @prev date = (SELECT MAX(Day) FROM intg.SeatHolderSpanDay WHERE Day < @day);
        CREATE TABLE #held (FundingOwnerId int NOT NULL, MemberObjectId uniqueidentifier NOT NULL, UserPrincipalName nvarchar(256) NULL,
                            PRIMARY KEY (FundingOwnerId, MemberObjectId));
        INSERT INTO #held (FundingOwnerId, MemberObjectId, UserPrincipalName)
        SELECT g.FundingOwnerId, gm.MemberObjectId, MAX(COALESCE(p.UserPrincipalName, x.UserPrincipalName))
        FROM core.SeatGroup AS g
        CROSS APPLY (VALUES (g.EntraGroupId), (g.AdObjectGuid)) AS k (GroupKey)
        JOIN intg.GroupMember AS gm ON gm.GroupId = k.GroupKey
        JOIN rpt.fn_SeatHolders() AS h ON h.MemberObjectId = gm.MemberObjectId
        LEFT JOIN sec.Person AS p ON p.EntraObjectId = gm.MemberObjectId
        OUTER APPLY (SELECT TOP (1) s.UserPrincipalName FROM intg.SeatHolder AS s
                     WHERE s.MemberObjectId = gm.MemberObjectId AND s.UserPrincipalName IS NOT NULL) AS x
        WHERE g.Purpose = 'LOB_TRACKING' AND g.FundingOwnerId IS NOT NULL AND k.GroupKey IS NOT NULL
          AND g.EffectiveFrom <= @day AND (g.EffectiveTo IS NULL OR g.EffectiveTo >= @day)
        GROUP BY g.FundingOwnerId, gm.MemberObjectId;

        /* Held at the read before today's too: the span runs on to today. */
        UPDATE sp SET LastDay = @day, UserPrincipalName = COALESCE(h.UserPrincipalName, sp.UserPrincipalName)
        FROM intg.SeatHolderSpan AS sp
        JOIN #held AS h ON h.FundingOwnerId = sp.FundingOwnerId AND h.MemberObjectId = sp.MemberObjectId
        WHERE @prev IS NOT NULL AND sp.LastDay >= @prev AND sp.LastDay < @day
          AND NOT EXISTS (SELECT 1 FROM intg.SeatHolderSpan AS t
                          WHERE t.FundingOwnerId = sp.FundingOwnerId AND t.MemberObjectId = sp.MemberObjectId AND t.LastDay >= @day);

        /* Not held then, or never before: a new span from today. */
        INSERT INTO intg.SeatHolderSpan (FundingOwnerId, MemberObjectId, FirstDay, LastDay, UserPrincipalName)
        SELECT h.FundingOwnerId, h.MemberObjectId, @day, @day, h.UserPrincipalName
        FROM #held AS h
        WHERE NOT EXISTS (SELECT 1 FROM intg.SeatHolderSpan AS sp
                          WHERE sp.FundingOwnerId = h.FundingOwnerId AND sp.MemberObjectId = h.MemberObjectId AND sp.LastDay >= @day);
        DROP TABLE #held;

        UPDATE intg.SeatHolderSpanDay SET Reads = Reads + 1, UpdatedUtc = SYSUTCDATETIME() WHERE Day = @day;
        IF @@ROWCOUNT = 0 INSERT INTO intg.SeatHolderSpanDay (Day) VALUES (@day);
        """;

    /// <summary>Records today's holders, today being the Workbench time zone's (Calendar.TimeZone), as the day's counts are.</summary>
    public static async Task RecordAsync(Uow uow, DateTime utcNow)
    {
        var day = await SeatMonths.LocalTodayAsync(uow, utcNow);
        await uow.ExecuteAsync(Sql, new { day });
    }
}
