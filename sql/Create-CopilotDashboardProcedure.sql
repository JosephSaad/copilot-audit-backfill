/*
    dash.usp_RefreshDashboard
    ------------------------------------------------------------------------
    Rebuilds what the Copilot Insights dashboard reads besides the bi schema:

      1. dash.Person and dash.OrgClosure, whole, from audit.UserDirectory
         (on-premises AD) - so the security model follows today's
         organization. Small: one row per person, and one per (manager,
         person under them) pair.
      2. dash.UserDay from the bi facts, and dash.ResourceDay (labels and
         sites) from bi.FactAccessedResource, for the days from
         @SinceUtc's day on (every day when NULL), replaced in one transaction.
         Every day, too, when a full bi refresh has run since the last
         rollup, and from the first day of an app whose category a
         bi refresh changed.
      3. dash.AgentUse, whole: when each agent was first and last used.
      4. The totals the pages read: dash.UserItemDay (per person per app and
         agent) from @SinceUtc's day, as dash.UserDay; dash.UserWeek and
         dash.UserItemWeek from the week it falls in, dash.AdoptionDay from
         its day; dash.UserActivity, dash.UserPeriod, dash.UserItemPeriod and
         dash.SitePerson whole; each whole the first time.
      5. The columnstores over what it wrote, compressed, when the caller may
         alter the tables.

    Invoke-CopilotAuditBackfill.ps1 -Incremental and the CSV importer call it
    last, after bi.usp_RefreshBi, with the same @SinceUtc.

    While a full bi rebuild has not finished (bi.RebuildInProgress has a row:
    it is running, or was stopped part way), steps 2 and 3 are skipped and
    the rollups left as they are: the facts are half written. The
    first rollup after the rebuild has finished builds every day.

    The closure follows ManagerUPN up from each person. A manager missing from
    the directory (another employee type, say) still becomes an ancestor, so
    they can see their people when they sign in. A loop in the manager
    attributes stops at 40 levels and each pair keeps its shortest distance.

    The dashboard's app-pool account may run it (Admin > Health > Refresh)
    without ALTER: it truncates a table only when the caller may, and deletes
    its rows otherwise, which ownership chaining allows. That account needs
    EXECUTE on it, SELECT on bi (its first check looks for bi.FactInteraction)
    and SELECT on audit.UserDirectory, which it reads through dynamic SQL
    because the table is optional. Install-CopilotInsights.ps1 grants all three.

    Requires Create-CopilotDashboardSchema.sql and the bi schema.
*/
SET NOCOUNT ON;
GO

/*
    dash.usp_RefreshResourceTotals
    ------------------------------------------------------------------------
    The totals of resources read that Sensitive content, Access to labeled content, Oversharing hotspots, Labeled
    content by unit and Usage by license read (see the schema's notes on dash.ReadMix): called by
    dash.usp_RefreshDashboard after its own totals, with the first day that run rewrote (@FromKey, NULL for every day),
    the last day with data and the day before it (@MaxKey, @PrevKey: the days the period totals end on) and the first
    day with data (@MinKey). The period totals are rebuilt whole, from one pass each over the resources read,
    dash.ResourceDay and the conversations; the readers of each site and the copy of the conversations from @FromKey on.
    The setting DashResourceTotalsEnds records the two days once all of it is built, and is cleared while it is.
*/
CREATE OR ALTER PROCEDURE dash.usp_RefreshResourceTotals
    @FromKey INT = NULL,
    @MaxKey  INT = NULL,
    @PrevKey INT = NULL,
    @MinKey  INT = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @started DATETIME2(3) = SYSUTCDATETIME(), @msg NVARCHAR(400), @step DATETIME2(3) = SYSUTCDATETIME(), @times NVARCHAR(200) = N'';
    SET @MaxKey = ISNULL(@MaxKey, (SELECT MAX(DateKey) FROM dash.UserDay));
    SET @MinKey = ISNULL(@MinKey, (SELECT MIN(DateKey) FROM dash.UserDay));
    SET @PrevKey = ISNULL(@PrevKey, (SELECT MAX(DateKey) FROM dash.UserDay WHERE DateKey < @MaxKey));
    IF @MaxKey IS NULL RETURN;   -- no data yet

    /* Cleared first: a run stopped part way leaves the pages counting the old way. */
    UPDATE dash.Setting SET Value = NULL, UpdatedBy = N'dash.usp_RefreshResourceTotals', UpdatedUtc = SYSUTCDATETIME() WHERE Name = 'DashResourceTotalsEnds';
    DECLARE @mayTruncate BIT = CASE WHEN HAS_PERMS_BY_NAME(N'dash.ReadMixPeriod', N'OBJECT', N'ALTER') = 1 THEN 1 ELSE 0 END;

    /* The first day of each period a page offers, ending on either day (All data: from the first day with data). */
    DECLARE @maxDate DATE = CONVERT(DATE, CONVERT(CHAR(8), @MaxKey)), @prevDate DATE = CONVERT(DATE, CONVERT(CHAR(8), ISNULL(@PrevKey, @MaxKey)));
    DECLARE @m7 INT = CONVERT(INT, CONVERT(CHAR(8), DATEADD(DAY, -6, @maxDate), 112)), @m14 INT = CONVERT(INT, CONVERT(CHAR(8), DATEADD(DAY, -13, @maxDate), 112)),
            @m30 INT = CONVERT(INT, CONVERT(CHAR(8), DATEADD(DAY, -29, @maxDate), 112)), @m90 INT = CONVERT(INT, CONVERT(CHAR(8), DATEADD(DAY, -89, @maxDate), 112)),
            @m180 INT = CONVERT(INT, CONVERT(CHAR(8), DATEADD(DAY, -179, @maxDate), 112)), @m365 INT = CONVERT(INT, CONVERT(CHAR(8), DATEADD(DAY, -364, @maxDate), 112)),
            @m730 INT = CONVERT(INT, CONVERT(CHAR(8), DATEADD(DAY, -729, @maxDate), 112));
    DECLARE @p7 INT = CONVERT(INT, CONVERT(CHAR(8), DATEADD(DAY, -6, @prevDate), 112)), @p14 INT = CONVERT(INT, CONVERT(CHAR(8), DATEADD(DAY, -13, @prevDate), 112)),
            @p30 INT = CONVERT(INT, CONVERT(CHAR(8), DATEADD(DAY, -29, @prevDate), 112)), @p90 INT = CONVERT(INT, CONVERT(CHAR(8), DATEADD(DAY, -89, @prevDate), 112)),
            @p180 INT = CONVERT(INT, CONVERT(CHAR(8), DATEADD(DAY, -179, @prevDate), 112)), @p365 INT = CONVERT(INT, CONVERT(CHAR(8), DATEADD(DAY, -364, @prevDate), 112)),
            @p730 INT = CONVERT(INT, CONVERT(CHAR(8), DATEADD(DAY, -729, @prevDate), 112));
    /* Without a day before the last (one day of data), only the last day's totals are written. */
    DECLARE @prev INT = ISNULL(@PrevKey, -1);

    /* ---- Resources read, per person and combination ------------------------ */

    /* Every combination the dimensions allow, numbered once: a few hundred rows, and a reader of them needs no scan to
       find the ones in use. */
    INSERT INTO dash.ReadMix (MixKey, ResourceTypeKey, SensitivityLabelKey, FileTypeKey, IsBlocked)
    SELECT ISNULL((SELECT MAX(MixKey) FROM dash.ReadMix), 0) + ROW_NUMBER() OVER (ORDER BY t.ResourceTypeKey, l.SensitivityLabelKey, ft.FileTypeKey, b.IsBlocked),
           t.ResourceTypeKey, l.SensitivityLabelKey, ft.FileTypeKey, b.IsBlocked
    FROM bi.DimResourceType AS t
    CROSS JOIN bi.DimSensitivityLabel AS l
    CROSS JOIN bi.DimFileType AS ft
    CROSS JOIN (VALUES (CAST(0 AS BIT)), (CAST(1 AS BIT))) AS b (IsBlocked)
    WHERE NOT EXISTS (SELECT 1 FROM dash.ReadMix AS m WHERE m.ResourceTypeKey = t.ResourceTypeKey AND m.SensitivityLabelKey = l.SensitivityLabelKey
                                                         AND m.FileTypeKey = ft.FileTypeKey AND m.IsBlocked = b.IsBlocked);

    /* One pass over every resource read, both days' periods side by side. */
    DROP TABLE IF EXISTS #mix;
    SELECT f.UserKey, m.MixKey,
           SUM(CASE WHEN f.DateKey >= @m7 THEN 1 ELSE 0 END) AS M7, SUM(CASE WHEN f.DateKey >= @m14 THEN 1 ELSE 0 END) AS M14,
           SUM(CASE WHEN f.DateKey >= @m30 THEN 1 ELSE 0 END) AS M30, SUM(CASE WHEN f.DateKey >= @m90 THEN 1 ELSE 0 END) AS M90,
           SUM(CASE WHEN f.DateKey >= @m180 THEN 1 ELSE 0 END) AS M180, SUM(CASE WHEN f.DateKey >= @m365 THEN 1 ELSE 0 END) AS M365,
           SUM(CASE WHEN f.DateKey >= @m730 THEN 1 ELSE 0 END) AS M730, COUNT(*) AS MAll,
           SUM(CASE WHEN f.DateKey BETWEEN @p7 AND @prev THEN 1 ELSE 0 END) AS P7, SUM(CASE WHEN f.DateKey BETWEEN @p14 AND @prev THEN 1 ELSE 0 END) AS P14,
           SUM(CASE WHEN f.DateKey BETWEEN @p30 AND @prev THEN 1 ELSE 0 END) AS P30, SUM(CASE WHEN f.DateKey BETWEEN @p90 AND @prev THEN 1 ELSE 0 END) AS P90,
           SUM(CASE WHEN f.DateKey BETWEEN @p180 AND @prev THEN 1 ELSE 0 END) AS P180, SUM(CASE WHEN f.DateKey BETWEEN @p365 AND @prev THEN 1 ELSE 0 END) AS P365,
           SUM(CASE WHEN f.DateKey BETWEEN @p730 AND @prev THEN 1 ELSE 0 END) AS P730, SUM(CASE WHEN f.DateKey <= @prev THEN 1 ELSE 0 END) AS PAll
    INTO #mix
    FROM bi.FactAccessedResource AS f
    JOIN dash.ReadMix AS m ON m.ResourceTypeKey = f.ResourceTypeKey AND m.SensitivityLabelKey = f.SensitivityLabelKey
                          AND m.FileTypeKey = f.FileTypeKey AND m.IsBlocked = f.IsBlocked
    WHERE f.DateKey BETWEEN @MinKey AND @MaxKey
    GROUP BY f.UserKey, m.MixKey
    OPTION (RECOMPILE);

    BEGIN TRANSACTION;
    IF @mayTruncate = 1 TRUNCATE TABLE dash.ReadMixPeriod; ELSE DELETE FROM dash.ReadMixPeriod;
    INSERT INTO dash.ReadMixPeriod WITH (TABLOCK) (EndKey, UserKey, MixKey, Reads7, Reads14, Reads30, Reads90, Reads180, Reads365, Reads730, ReadsAll)
    SELECT @MaxKey, UserKey, MixKey, M7, M14, M30, M90, M180, M365, M730, MAll FROM #mix
    UNION ALL
    SELECT @PrevKey, UserKey, MixKey, P7, P14, P30, P90, P180, P365, P730, PAll FROM #mix WHERE PAll > 0 AND @PrevKey IS NOT NULL;
    COMMIT TRANSACTION;
    DROP TABLE #mix;
    SELECT @times = CONCAT(N'resources read ', DATEDIFF(SECOND, @step, SYSUTCDATETIME()), N' s'), @step = SYSUTCDATETIME();

    /* ---- dash.ResourceDay, per person ------------------------------------- */

    /* Summed per person and label or site first (by the text, as dash.ResourceDay keeps them), then each label id and
       site is numbered where it is new, from those rows, and the sums are kept by number. Read and numbered in one
       statement, its threads deadlocked on each other; read twice, the days were read twice. */
    DROP TABLE IF EXISTS #rps;
    SELECT rd.Kind, rd.Item, rd.UserKey,
               SUM(CASE WHEN rd.DateKey >= @m7 THEN rd.Interactions ELSE 0 END) AS M7, SUM(CASE WHEN rd.DateKey >= @m14 THEN rd.Interactions ELSE 0 END) AS M14,
               SUM(CASE WHEN rd.DateKey >= @m30 THEN rd.Interactions ELSE 0 END) AS M30, SUM(CASE WHEN rd.DateKey >= @m90 THEN rd.Interactions ELSE 0 END) AS M90,
               SUM(CASE WHEN rd.DateKey >= @m180 THEN rd.Interactions ELSE 0 END) AS M180, SUM(CASE WHEN rd.DateKey >= @m365 THEN rd.Interactions ELSE 0 END) AS M365,
               SUM(CASE WHEN rd.DateKey >= @m730 THEN rd.Interactions ELSE 0 END) AS M730, SUM(rd.Interactions) AS MAll,
               SUM(CASE WHEN rd.DateKey BETWEEN @p7 AND @prev THEN rd.Interactions ELSE 0 END) AS P7, SUM(CASE WHEN rd.DateKey BETWEEN @p14 AND @prev THEN rd.Interactions ELSE 0 END) AS P14,
               SUM(CASE WHEN rd.DateKey BETWEEN @p30 AND @prev THEN rd.Interactions ELSE 0 END) AS P30, SUM(CASE WHEN rd.DateKey BETWEEN @p90 AND @prev THEN rd.Interactions ELSE 0 END) AS P90,
               SUM(CASE WHEN rd.DateKey BETWEEN @p180 AND @prev THEN rd.Interactions ELSE 0 END) AS P180, SUM(CASE WHEN rd.DateKey BETWEEN @p365 AND @prev THEN rd.Interactions ELSE 0 END) AS P365,
               SUM(CASE WHEN rd.DateKey BETWEEN @p730 AND @prev THEN rd.Interactions ELSE 0 END) AS P730, SUM(CASE WHEN rd.DateKey <= @prev THEN rd.Interactions ELSE 0 END) AS PAll
    INTO #rps
    FROM dash.ResourceDay AS rd
    WHERE rd.DateKey BETWEEN @MinKey AND @MaxKey
    GROUP BY rd.Kind, rd.Item, rd.UserKey
    OPTION (RECOMPILE);
    INSERT INTO dash.ResourceItem (Kind, Item)
    SELECT i.Kind, i.Item FROM (SELECT DISTINCT s.Kind, s.Item FROM #rps AS s) AS i
    WHERE NOT EXISTS (SELECT 1 FROM dash.ResourceItem AS ri WHERE ri.Kind = i.Kind AND ri.Item = i.Item)
    OPTION (MAXDOP 1);

    DROP TABLE IF EXISTS #rp;
    SELECT CAST(CASE s.Kind WHEN 'Label' THEN 'L' WHEN 'Site' THEN 'S' ELSE 'B' END AS CHAR(1)) AS Kind, ri.ItemKey, s.UserKey,
           s.M7, s.M14, s.M30, s.M90, s.M180, s.M365, s.M730, s.MAll, s.P7, s.P14, s.P30, s.P90, s.P180, s.P365, s.P730, s.PAll
    INTO #rp
    FROM #rps AS s JOIN dash.ResourceItem AS ri ON ri.Kind = s.Kind AND ri.Item = s.Item
    OPTION (RECOMPILE);
    DROP TABLE #rps;

    /* All labels together, with the days that had any (a person's day counts once however many labels it read), and all
       blocked sites together. */
    DROP TABLE IF EXISTS #rpd;
    WITH d AS (SELECT rd.UserKey, rd.DateKey, SUM(rd.Interactions) AS N FROM dash.ResourceDay AS rd
               WHERE rd.Kind = 'Label' AND rd.DateKey BETWEEN @MinKey AND @MaxKey GROUP BY rd.UserKey, rd.DateKey)
    SELECT d.UserKey,
           SUM(CASE WHEN d.DateKey >= @m7 THEN d.N ELSE 0 END) AS M7, SUM(CASE WHEN d.DateKey >= @m14 THEN d.N ELSE 0 END) AS M14,
           SUM(CASE WHEN d.DateKey >= @m30 THEN d.N ELSE 0 END) AS M30, SUM(CASE WHEN d.DateKey >= @m90 THEN d.N ELSE 0 END) AS M90,
           SUM(CASE WHEN d.DateKey >= @m180 THEN d.N ELSE 0 END) AS M180, SUM(CASE WHEN d.DateKey >= @m365 THEN d.N ELSE 0 END) AS M365,
           SUM(CASE WHEN d.DateKey >= @m730 THEN d.N ELSE 0 END) AS M730, SUM(d.N) AS MAll,
           SUM(CASE WHEN d.DateKey BETWEEN @p7 AND @prev THEN d.N ELSE 0 END) AS P7, SUM(CASE WHEN d.DateKey BETWEEN @p14 AND @prev THEN d.N ELSE 0 END) AS P14,
           SUM(CASE WHEN d.DateKey BETWEEN @p30 AND @prev THEN d.N ELSE 0 END) AS P30, SUM(CASE WHEN d.DateKey BETWEEN @p90 AND @prev THEN d.N ELSE 0 END) AS P90,
           SUM(CASE WHEN d.DateKey BETWEEN @p180 AND @prev THEN d.N ELSE 0 END) AS P180, SUM(CASE WHEN d.DateKey BETWEEN @p365 AND @prev THEN d.N ELSE 0 END) AS P365,
           SUM(CASE WHEN d.DateKey BETWEEN @p730 AND @prev THEN d.N ELSE 0 END) AS P730, SUM(CASE WHEN d.DateKey <= @prev THEN d.N ELSE 0 END) AS PAll,
           COUNT(CASE WHEN d.DateKey >= @m7 THEN 1 END) AS DM7, COUNT(CASE WHEN d.DateKey >= @m14 THEN 1 END) AS DM14,
           COUNT(CASE WHEN d.DateKey >= @m30 THEN 1 END) AS DM30, COUNT(CASE WHEN d.DateKey >= @m90 THEN 1 END) AS DM90,
           COUNT(CASE WHEN d.DateKey >= @m180 THEN 1 END) AS DM180, COUNT(CASE WHEN d.DateKey >= @m365 THEN 1 END) AS DM365,
           COUNT(CASE WHEN d.DateKey >= @m730 THEN 1 END) AS DM730, COUNT(*) AS DMAll,
           COUNT(CASE WHEN d.DateKey BETWEEN @p7 AND @prev THEN 1 END) AS DP7, COUNT(CASE WHEN d.DateKey BETWEEN @p14 AND @prev THEN 1 END) AS DP14,
           COUNT(CASE WHEN d.DateKey BETWEEN @p30 AND @prev THEN 1 END) AS DP30, COUNT(CASE WHEN d.DateKey BETWEEN @p90 AND @prev THEN 1 END) AS DP90,
           COUNT(CASE WHEN d.DateKey BETWEEN @p180 AND @prev THEN 1 END) AS DP180, COUNT(CASE WHEN d.DateKey BETWEEN @p365 AND @prev THEN 1 END) AS DP365,
           COUNT(CASE WHEN d.DateKey BETWEEN @p730 AND @prev THEN 1 END) AS DP730, COUNT(CASE WHEN d.DateKey <= @prev THEN 1 END) AS DPAll
    INTO #rpd
    FROM d
    GROUP BY d.UserKey
    OPTION (RECOMPILE);

    BEGIN TRANSACTION;
    IF @mayTruncate = 1 TRUNCATE TABLE dash.ResourcePeriod; ELSE DELETE FROM dash.ResourcePeriod;
    INSERT INTO dash.ResourcePeriod WITH (TABLOCK) (EndKey, Kind, ItemKey, UserKey, N7, N14, N30, N90, N180, N365, N730, NAll, D7, D14, D30, D90, D180, D365, D730, DAll)
    SELECT @MaxKey, Kind, ItemKey, UserKey, M7, M14, M30, M90, M180, M365, M730, MAll, 0, 0, 0, 0, 0, 0, 0, 0 FROM #rp
    UNION ALL
    SELECT @PrevKey, Kind, ItemKey, UserKey, P7, P14, P30, P90, P180, P365, P730, PAll, 0, 0, 0, 0, 0, 0, 0, 0 FROM #rp WHERE PAll > 0 AND @PrevKey IS NOT NULL
    UNION ALL
    SELECT @MaxKey, 'X', 0, UserKey, SUM(M7), SUM(M14), SUM(M30), SUM(M90), SUM(M180), SUM(M365), SUM(M730), SUM(MAll), 0, 0, 0, 0, 0, 0, 0, 0
    FROM #rp WHERE Kind = 'B' GROUP BY UserKey
    UNION ALL
    SELECT @PrevKey, 'X', 0, UserKey, SUM(P7), SUM(P14), SUM(P30), SUM(P90), SUM(P180), SUM(P365), SUM(P730), SUM(PAll), 0, 0, 0, 0, 0, 0, 0, 0
    FROM #rp WHERE Kind = 'B' AND @PrevKey IS NOT NULL GROUP BY UserKey HAVING SUM(PAll) > 0
    UNION ALL
    SELECT @MaxKey, 'A', 0, UserKey, M7, M14, M30, M90, M180, M365, M730, MAll, DM7, DM14, DM30, DM90, DM180, DM365, DM730, DMAll FROM #rpd
    UNION ALL
    SELECT @PrevKey, 'A', 0, UserKey, P7, P14, P30, P90, P180, P365, P730, PAll, DP7, DP14, DP30, DP90, DP180, DP365, DP730, DPAll FROM #rpd WHERE DPAll > 0 AND @PrevKey IS NOT NULL;
    COMMIT TRANSACTION;
    DROP TABLE #rp;
    DROP TABLE #rpd;
    SELECT @times = CONCAT(@times, N', labels and sites ', DATEDIFF(SECOND, @step, SYSUTCDATETIME()), N' s'), @step = SYSUTCDATETIME();

    /* ---- The readers of each site, from @FromKey on ------------------------- */

    /* Each person's last two days at each site, from the days this run rewrote. A pair's two days are worked out from its
       new days and what the table knew of its days before @FromKey; where that is not enough (its days from @FromKey on
       are gone, or both its days were in them), its days before @FromKey are read again, for those pairs alone.
       PrevKey 0: not worked out, for a pair whose last day is more than a week before the data's last day when the
       table was built whole; it is worked out when the pair is next read. A page reads PrevKey only for a pair whose last
       day is after the period's, which is the data's last day, so it never reads a 0. */
    DECLARE @siteWhole BIT = CASE WHEN @FromKey IS NULL OR NOT EXISTS (SELECT 1 FROM dash.SiteReader) THEN 1 ELSE 0 END;
    IF @siteWhole = 1
    BEGIN
        DROP TABLE IF EXISTS #last;
        SELECT f.SiteKey, f.UserKey, MAX(f.DateKey) AS LastKey
        INTO #last
        FROM bi.FactAccessedResource AS f
        WHERE f.SiteKey > 1 AND f.DateKey <= @MaxKey
        GROUP BY f.SiteKey, f.UserKey
        OPTION (RECOMPILE);
        /* The day before the last, for the pairs read in the last week: the only ones a page or the next nights can need it for. */
        DECLARE @weekKey INT = @m7;
        DROP TABLE IF EXISTS #prev;
        SELECT f.SiteKey, f.UserKey, MAX(f.DateKey) AS PrevKey
        INTO #prev
        FROM bi.FactAccessedResource AS f
        JOIN #last AS l ON l.SiteKey = f.SiteKey AND l.UserKey = f.UserKey AND l.LastKey >= @weekKey
        WHERE f.SiteKey > 1 AND f.DateKey < l.LastKey
        GROUP BY f.SiteKey, f.UserKey
        OPTION (RECOMPILE);
        BEGIN TRANSACTION;
        IF @mayTruncate = 1 TRUNCATE TABLE dash.SiteReader; ELSE DELETE FROM dash.SiteReader;
        INSERT INTO dash.SiteReader WITH (TABLOCK) (SiteKey, UserKey, LastKey, PrevKey)
        SELECT l.SiteKey, l.UserKey, l.LastKey, CASE WHEN l.LastKey >= @weekKey THEN p.PrevKey ELSE 0 END
        FROM #last AS l LEFT JOIN #prev AS p ON p.SiteKey = l.SiteKey AND p.UserKey = l.UserKey;
        COMMIT TRANSACTION;
        DROP TABLE #last;
        DROP TABLE #prev;
    END;
    ELSE
    BEGIN
        DROP TABLE IF EXISTS #nd;
        SELECT f.SiteKey, f.UserKey, f.DateKey
        INTO #nd
        FROM bi.FactAccessedResource AS f
        WHERE f.DateKey BETWEEN @FromKey AND @MaxKey AND f.SiteKey > 1
        GROUP BY f.SiteKey, f.UserKey, f.DateKey
        OPTION (RECOMPILE);
        DROP TABLE IF EXISTS #nw;
        SELECT n.SiteKey, n.UserKey, MAX(n.DateKey) AS N1, COUNT(*) AS Cnt, CAST(NULL AS INT) AS N2
        INTO #nw
        FROM #nd AS n GROUP BY n.SiteKey, n.UserKey;
        UPDATE w SET N2 = x.N2
        FROM #nw AS w
        JOIN (SELECT n.SiteKey, n.UserKey, MAX(n.DateKey) AS N2 FROM #nd AS n JOIN #nw AS w2 ON w2.SiteKey = n.SiteKey AND w2.UserKey = n.UserKey AND n.DateKey < w2.N1
              GROUP BY n.SiteKey, n.UserKey) AS x ON x.SiteKey = w.SiteKey AND x.UserKey = w.UserKey;

        /* The pairs this run touches: read from @FromKey on, before or now. */
        DROP TABLE IF EXISTS #aff;
        SELECT COALESCE(w.SiteKey, o.SiteKey) AS SiteKey, COALESCE(w.UserKey, o.UserKey) AS UserKey,
               o.LastKey AS OL1, o.PrevKey AS OL0, CASE WHEN o.SiteKey IS NULL THEN 0 ELSE 1 END AS Old,
               w.N1, w.N2, ISNULL(w.Cnt, 0) AS Cnt, CAST(NULL AS INT) AS O1, CAST(NULL AS INT) AS O2, CAST(0 AS BIT) AS Fallback
        INTO #aff
        FROM #nw AS w
        FULL JOIN (SELECT r.SiteKey, r.UserKey, r.LastKey, r.PrevKey FROM dash.SiteReader AS r
                   WHERE r.LastKey >= @FromKey
                      OR EXISTS (SELECT 1 FROM #nw AS x WHERE x.SiteKey = r.SiteKey AND x.UserKey = r.UserKey)) AS o
            ON o.SiteKey = w.SiteKey AND o.UserKey = w.UserKey;
        /* What is known of each pair's days before @FromKey: its last two, its last, or nothing. */
        UPDATE #aff SET
            O1 = CASE WHEN OL1 < @FromKey THEN OL1 WHEN OL0 > 0 AND OL0 < @FromKey THEN OL0 END,
            O2 = CASE WHEN OL1 < @FromKey THEN OL0 END,
            Fallback = CASE WHEN Old = 0 OR OL1 < @FromKey THEN 0
                            WHEN OL0 IS NULL THEN 0                               -- no day before its last at all
                            WHEN OL0 > 0 AND OL0 < @FromKey THEN CASE WHEN Cnt = 0 THEN 1 ELSE 0 END
                            ELSE CASE WHEN Cnt < 2 THEN 1 ELSE 0 END END;
        IF EXISTS (SELECT 1 FROM #aff WHERE Fallback = 1)
        BEGIN
            DROP TABLE IF EXISTS #fb;
            SELECT f.SiteKey, f.UserKey, f.DateKey
            INTO #fb
            FROM bi.FactAccessedResource AS f
            JOIN #aff AS a ON a.SiteKey = f.SiteKey AND a.UserKey = f.UserKey AND a.Fallback = 1
            WHERE f.DateKey < @FromKey AND f.SiteKey > 1
            GROUP BY f.SiteKey, f.UserKey, f.DateKey
            OPTION (RECOMPILE);
            UPDATE a SET O1 = x.O1, O2 = (SELECT MAX(b.DateKey) FROM #fb AS b WHERE b.SiteKey = a.SiteKey AND b.UserKey = a.UserKey AND b.DateKey < x.O1)
            FROM #aff AS a
            LEFT JOIN (SELECT SiteKey, UserKey, MAX(DateKey) AS O1 FROM #fb GROUP BY SiteKey, UserKey) AS x ON x.SiteKey = a.SiteKey AND x.UserKey = a.UserKey
            WHERE a.Fallback = 1;
            DROP TABLE #fb;
        END;
        BEGIN TRANSACTION;
        DELETE r FROM dash.SiteReader AS r JOIN #aff AS a ON a.SiteKey = r.SiteKey AND a.UserKey = r.UserKey;
        INSERT INTO dash.SiteReader (SiteKey, UserKey, LastKey, PrevKey)
        SELECT SiteKey, UserKey, COALESCE(N1, O1),
               CASE WHEN N2 IS NOT NULL THEN N2 WHEN N1 IS NOT NULL THEN O1 ELSE O2 END
        FROM #aff WHERE COALESCE(N1, O1) IS NOT NULL;
        COMMIT TRANSACTION;
        DROP TABLE #nd;
        DROP TABLE #nw;
        DROP TABLE #aff;
    END;

    SELECT @times = CONCAT(@times, N', site readers ', DATEDIFF(SECOND, @step, SYSUTCDATETIME()), N' s'), @step = SYSUTCDATETIME();

    /* ---- The conversations, from @FromKey on --------------------------------- */

    /* Loaded in parallel, which a columnstore takes a large load fastest by. Should SQL Server pick the load as a
       deadlock victim among its own threads (it did, loading 30 million conversations), it is loaded again on one thread. */
    DECLARE @sessionWhole BIT = CASE WHEN @FromKey IS NULL OR NOT EXISTS (SELECT 1 FROM dash.SessionSpan) THEN 1 ELSE 0 END;
    DECLARE @try INT = 0;
    WHILE 1 = 1
    BEGIN
        BEGIN TRY
            BEGIN TRANSACTION;
            IF @sessionWhole = 1 AND @mayTruncate = 1 TRUNCATE TABLE dash.SessionSpan;
            ELSE IF @sessionWhole = 1 DELETE FROM dash.SessionSpan;
            ELSE DELETE FROM dash.SessionSpan WHERE DateKey >= @FromKey;
            IF @try = 0
                INSERT INTO dash.SessionSpan WITH (TABLOCK) (SessionKey, DateKey, UserKey, AppKey, SessionStart, SpanMinutes, PromptCount)
                SELECT fs.SessionKey, fs.DateKey, fs.UserKey, fs.AppKey, fs.SessionStart, fs.SpanMinutes, fs.PromptCount
                FROM bi.FactSession AS fs
                WHERE @sessionWhole = 1 OR fs.DateKey >= @FromKey
                OPTION (RECOMPILE);
            ELSE
                INSERT INTO dash.SessionSpan WITH (TABLOCK) (SessionKey, DateKey, UserKey, AppKey, SessionStart, SpanMinutes, PromptCount)
                SELECT fs.SessionKey, fs.DateKey, fs.UserKey, fs.AppKey, fs.SessionStart, fs.SpanMinutes, fs.PromptCount
                FROM bi.FactSession AS fs
                WHERE @sessionWhole = 1 OR fs.DateKey >= @FromKey
                OPTION (RECOMPILE, MAXDOP 1);
            COMMIT TRANSACTION;
            BREAK;
        END TRY
        BEGIN CATCH
            IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
            IF ERROR_NUMBER() <> 1205 OR @try > 0 THROW;
            SET @try = 1;
            RAISERROR('  The load of dash.SessionSpan was chosen as a deadlock victim: loading it again on one thread.', 0, 1) WITH NOWAIT;
        END CATCH;
    END;

    /* Rows changed in place wait in delta stores, read row by row, until compressed: compressed now, where the caller may. */
    IF @mayTruncate = 1
    BEGIN
        ALTER INDEX CCI_DashSiteReader ON dash.SiteReader REORGANIZE WITH (COMPRESS_ALL_ROW_GROUPS = ON);
        ALTER INDEX CCI_DashSessionSpan ON dash.SessionSpan REORGANIZE WITH (COMPRESS_ALL_ROW_GROUPS = ON);
    END;

    /* Each person's minutes and conversations in each app over each period, from the conversations as they now stand:
       Usage by license summed them from every conversation of the period, 3 to 8 seconds for two years. */
    DROP TABLE IF EXISTS #sp;
    SELECT s.UserKey, s.AppKey,
           SUM(CASE WHEN s.DateKey >= @m7 THEN s.SpanMinutes ELSE 0 END) AS MM7, COUNT(CASE WHEN s.DateKey >= @m7 AND s.SpanMinutes > 0 THEN 1 END) AS NM7, COUNT(CASE WHEN s.DateKey >= @m7 THEN 1 END) AS SM7,
           SUM(CASE WHEN s.DateKey >= @m14 THEN s.SpanMinutes ELSE 0 END) AS MM14, COUNT(CASE WHEN s.DateKey >= @m14 AND s.SpanMinutes > 0 THEN 1 END) AS NM14, COUNT(CASE WHEN s.DateKey >= @m14 THEN 1 END) AS SM14,
           SUM(CASE WHEN s.DateKey >= @m30 THEN s.SpanMinutes ELSE 0 END) AS MM30, COUNT(CASE WHEN s.DateKey >= @m30 AND s.SpanMinutes > 0 THEN 1 END) AS NM30, COUNT(CASE WHEN s.DateKey >= @m30 THEN 1 END) AS SM30,
           SUM(CASE WHEN s.DateKey >= @m90 THEN s.SpanMinutes ELSE 0 END) AS MM90, COUNT(CASE WHEN s.DateKey >= @m90 AND s.SpanMinutes > 0 THEN 1 END) AS NM90, COUNT(CASE WHEN s.DateKey >= @m90 THEN 1 END) AS SM90,
           SUM(CASE WHEN s.DateKey >= @m180 THEN s.SpanMinutes ELSE 0 END) AS MM180, COUNT(CASE WHEN s.DateKey >= @m180 AND s.SpanMinutes > 0 THEN 1 END) AS NM180, COUNT(CASE WHEN s.DateKey >= @m180 THEN 1 END) AS SM180,
           SUM(CASE WHEN s.DateKey >= @m365 THEN s.SpanMinutes ELSE 0 END) AS MM365, COUNT(CASE WHEN s.DateKey >= @m365 AND s.SpanMinutes > 0 THEN 1 END) AS NM365, COUNT(CASE WHEN s.DateKey >= @m365 THEN 1 END) AS SM365,
           SUM(CASE WHEN s.DateKey >= @m730 THEN s.SpanMinutes ELSE 0 END) AS MM730, COUNT(CASE WHEN s.DateKey >= @m730 AND s.SpanMinutes > 0 THEN 1 END) AS NM730, COUNT(CASE WHEN s.DateKey >= @m730 THEN 1 END) AS SM730,
           SUM(s.SpanMinutes) AS MMAll, COUNT(CASE WHEN s.SpanMinutes > 0 THEN 1 END) AS NMAll, COUNT(*) AS SMAll,
           SUM(CASE WHEN s.DateKey BETWEEN @p7 AND @prev THEN s.SpanMinutes ELSE 0 END) AS MP7, COUNT(CASE WHEN s.DateKey BETWEEN @p7 AND @prev AND s.SpanMinutes > 0 THEN 1 END) AS NP7, COUNT(CASE WHEN s.DateKey BETWEEN @p7 AND @prev THEN 1 END) AS SP7,
           SUM(CASE WHEN s.DateKey BETWEEN @p14 AND @prev THEN s.SpanMinutes ELSE 0 END) AS MP14, COUNT(CASE WHEN s.DateKey BETWEEN @p14 AND @prev AND s.SpanMinutes > 0 THEN 1 END) AS NP14, COUNT(CASE WHEN s.DateKey BETWEEN @p14 AND @prev THEN 1 END) AS SP14,
           SUM(CASE WHEN s.DateKey BETWEEN @p30 AND @prev THEN s.SpanMinutes ELSE 0 END) AS MP30, COUNT(CASE WHEN s.DateKey BETWEEN @p30 AND @prev AND s.SpanMinutes > 0 THEN 1 END) AS NP30, COUNT(CASE WHEN s.DateKey BETWEEN @p30 AND @prev THEN 1 END) AS SP30,
           SUM(CASE WHEN s.DateKey BETWEEN @p90 AND @prev THEN s.SpanMinutes ELSE 0 END) AS MP90, COUNT(CASE WHEN s.DateKey BETWEEN @p90 AND @prev AND s.SpanMinutes > 0 THEN 1 END) AS NP90, COUNT(CASE WHEN s.DateKey BETWEEN @p90 AND @prev THEN 1 END) AS SP90,
           SUM(CASE WHEN s.DateKey BETWEEN @p180 AND @prev THEN s.SpanMinutes ELSE 0 END) AS MP180, COUNT(CASE WHEN s.DateKey BETWEEN @p180 AND @prev AND s.SpanMinutes > 0 THEN 1 END) AS NP180, COUNT(CASE WHEN s.DateKey BETWEEN @p180 AND @prev THEN 1 END) AS SP180,
           SUM(CASE WHEN s.DateKey BETWEEN @p365 AND @prev THEN s.SpanMinutes ELSE 0 END) AS MP365, COUNT(CASE WHEN s.DateKey BETWEEN @p365 AND @prev AND s.SpanMinutes > 0 THEN 1 END) AS NP365, COUNT(CASE WHEN s.DateKey BETWEEN @p365 AND @prev THEN 1 END) AS SP365,
           SUM(CASE WHEN s.DateKey BETWEEN @p730 AND @prev THEN s.SpanMinutes ELSE 0 END) AS MP730, COUNT(CASE WHEN s.DateKey BETWEEN @p730 AND @prev AND s.SpanMinutes > 0 THEN 1 END) AS NP730, COUNT(CASE WHEN s.DateKey BETWEEN @p730 AND @prev THEN 1 END) AS SP730,
           SUM(CASE WHEN s.DateKey <= @prev THEN s.SpanMinutes ELSE 0 END) AS MPAll, COUNT(CASE WHEN s.DateKey <= @prev AND s.SpanMinutes > 0 THEN 1 END) AS NPAll,
           COUNT(CASE WHEN s.DateKey <= @prev THEN 1 END) AS SPAll
    INTO #sp
    FROM dash.SessionSpan AS s
    WHERE s.DateKey BETWEEN @MinKey AND @MaxKey
    GROUP BY s.UserKey, s.AppKey
    OPTION (RECOMPILE);
    BEGIN TRANSACTION;
    IF @mayTruncate = 1 TRUNCATE TABLE dash.SessionPeriod; ELSE DELETE FROM dash.SessionPeriod;
    INSERT INTO dash.SessionPeriod WITH (TABLOCK) (EndKey, UserKey, AppKey, Minutes7, Minutes14, Minutes30, Minutes90, Minutes180, Minutes365, Minutes730, MinutesAll, Spanned7, Spanned14, Spanned30, Spanned90, Spanned180, Spanned365, Spanned730, SpannedAll, Sessions7, Sessions14, Sessions30, Sessions90, Sessions180, Sessions365, Sessions730, SessionsAll)
    SELECT @MaxKey, UserKey, AppKey, MM7, MM14, MM30, MM90, MM180, MM365, MM730, MMAll, NM7, NM14, NM30, NM90, NM180, NM365, NM730, NMAll, SM7, SM14, SM30, SM90, SM180, SM365, SM730, SMAll FROM #sp
    UNION ALL
    SELECT @PrevKey, UserKey, AppKey, MP7, MP14, MP30, MP90, MP180, MP365, MP730, MPAll, NP7, NP14, NP30, NP90, NP180, NP365, NP730, NPAll, SP7, SP14, SP30, SP90, SP180, SP365, SP730, SPAll FROM #sp WHERE SPAll > 0 AND @PrevKey IS NOT NULL
    OPTION (MAXDOP 1);
    COMMIT TRANSACTION;
    DROP TABLE #sp;
    SELECT @times = CONCAT(@times, N', conversations ', DATEDIFF(SECOND, @step, SYSUTCDATETIME()), N' s');
    DECLARE @ends NVARCHAR(40) = CONCAT(@MaxKey, N',', @PrevKey);
    MERGE dash.Setting AS t
    USING (SELECT 'DashResourceTotalsEnds' AS Name, @ends AS Value) AS s ON t.Name = s.Name
    WHEN MATCHED THEN UPDATE SET Value = s.Value, UpdatedBy = N'dash.usp_RefreshResourceTotals', UpdatedUtc = SYSUTCDATETIME()
    WHEN NOT MATCHED THEN INSERT (Name, Value, Description, UpdatedBy)
        VALUES (s.Name, s.Value, N'The last days the totals of resources read end on. Written by each refresh once they are built.', N'dash.usp_RefreshResourceTotals');

    SET @msg = CONCAT(N'  Totals of resources read', CASE WHEN @FromKey IS NULL THEN N' (every day)' ELSE CONCAT(N', readers and conversations from ', @FromKey) END,
                      N': ', FORMAT(DATEDIFF(MILLISECOND, @started, SYSUTCDATETIME()) / 1000.0, 'N1'), N' s (', @times, N').');
    RAISERROR(@msg, 0, 1) WITH NOWAIT;
END;
GO

IF OBJECT_ID(N'dash.usp_RefreshDashboard', N'P') IS NULL
    EXEC (N'CREATE PROCEDURE dash.usp_RefreshDashboard AS BEGIN SET NOCOUNT ON; END;');
GO

ALTER PROCEDURE dash.usp_RefreshDashboard
    @SinceUtc DATETIME2(0) = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @started DATETIME2(0) = SYSUTCDATETIME(), @msg NVARCHAR(600);
    IF OBJECT_ID(N'bi.FactInteraction', N'U') IS NULL
        THROW 50201, N'The bi schema is missing: run sql/Create-CopilotBiSchema.sql and bi.usp_RefreshBi first.', 1;

    /* ---- 1. People, levels and the org closure ----------------------------- */

    DROP TABLE IF EXISTS #dir;
    CREATE TABLE #dir (Upn NVARCHAR(256) COLLATE DATABASE_DEFAULT NOT NULL PRIMARY KEY,
                       ManagerUpn NVARCHAR(256) COLLATE DATABASE_DEFAULT NULL, OrgDepth INT NULL);
    IF OBJECT_ID(N'audit.UserDirectory', N'U') IS NOT NULL
        EXEC (N'INSERT INTO #dir (Upn, ManagerUpn, OrgDepth)
                SELECT UserPrincipalName, NULLIF(NULLIF(ManagerUPN, N''''), UserPrincipalName), OrgDepth FROM audit.UserDirectory;');

    DROP TABLE IF EXISTS #clo;
    WITH c AS
    (
        SELECT d.Upn AS AncestorUpn, d.Upn AS DescendantUpn, 0 AS Depth
        FROM #dir AS d
        UNION ALL
        /* One step up: the current ancestor's own manager. A manager missing
           from #dir becomes an ancestor here and the walk stops there. */
        SELECT a.ManagerUpn, c.DescendantUpn, c.Depth + 1
        FROM c
        JOIN #dir AS a ON a.Upn = c.AncestorUpn
        WHERE a.ManagerUpn IS NOT NULL AND c.Depth < 40
    )
    SELECT AncestorUpn, DescendantUpn, MIN(Depth) AS Depth
    INTO #clo
    FROM c
    GROUP BY AncestorUpn, DescendantUpn
    OPTION (MAXRECURSION 41);

    DECLARE @top NVARCHAR(256) = (SELECT NULLIF(LTRIM(RTRIM(Value)), N'') FROM dash.Setting WHERE Name = 'OrgTopUpn');

    /* No top set: take it from the org chart - the one person with no manager
       who has at least half the directory under them - and record it, so the
       dashboard works with nothing configured. OrgTopUpn, when set, wins. */
    DECLARE @detected NVARCHAR(256) =
    (
        SELECT TOP (1) c.AncestorUpn
        FROM #clo AS c
        JOIN #dir AS d ON d.Upn = c.AncestorUpn AND d.ManagerUpn IS NULL
        GROUP BY c.AncestorUpn
        HAVING COUNT(*) * 2 >= (SELECT COUNT(*) FROM #dir)
        ORDER BY COUNT(*) DESC
    );
    MERGE dash.Setting AS t
    USING (SELECT 'OrgTopUpnDetected' AS Name, @detected AS Value) AS s ON t.Name = s.Name
    WHEN MATCHED THEN UPDATE SET Value = s.Value, UpdatedBy = N'dash.usp_RefreshDashboard', UpdatedUtc = SYSUTCDATETIME()
    WHEN NOT MATCHED THEN INSERT (Name, Value, Description, UpdatedBy)
        VALUES (s.Name, s.Value, N'The top of the organization found in the org chart, used while OrgTopUpn is empty. Written by each refresh.', N'dash.usp_RefreshDashboard');
    SET @top = COALESCE(@top, @detected);

    DROP TABLE IF EXISTS #person;
    CREATE TABLE #person (Upn NVARCHAR(256) COLLATE DATABASE_DEFAULT NOT NULL PRIMARY KEY, DisplayName NVARCHAR(256) NULL,
                          ManagerUpn NVARCHAR(256) NULL, Department NVARCHAR(200) NULL, AccountEnabled BIT NULL,
                          Sid VARCHAR(184) NULL);
    /* The SID column arrives with the 2.2.0 enrichment schema; a directory table from before it has none. */
    DECLARE @sidCol NVARCHAR(4) = CASE WHEN COL_LENGTH(N'audit.UserDirectory', N'Sid') IS NULL THEN N'NULL' ELSE N'Sid' END;
    IF OBJECT_ID(N'audit.UserDirectory', N'U') IS NOT NULL
        EXEC (N'INSERT INTO #person (Upn, DisplayName, ManagerUpn, Department, AccountEnabled, Sid)
                SELECT UserPrincipalName, FullName, NULLIF(NULLIF(ManagerUPN, N''''), UserPrincipalName), Department, AccountEnabled, ' + @sidCol + N'
                FROM audit.UserDirectory;');
    /* Managers outside the directory table still get a row, so they can sign in and see their people. */
    INSERT INTO #person (Upn)
    SELECT DISTINCT c.AncestorUpn FROM #clo AS c WHERE NOT EXISTS (SELECT 1 FROM #person AS p WHERE p.Upn = c.AncestorUpn);

    /* A level counts every manager between a person and the top, those without a UPN too. The closure runs
       on ManagerUPN, which passes over a manager without a UPN to the one above, so a person under such a manager
       right below the top came out at level 2, which sees the whole organization. The AD load's OrgDepth counts them
       all; the deeper of the two is taken, so a level is never nearer the top than the chart puts it. */
    DECLARE @topDepth INT = (SELECT OrgDepth FROM #dir WHERE Upn = @top);

    BEGIN TRANSACTION;
    /* Truncated where the caller may: deleting 1.5 million pairs through their indexes took half a minute. */
    IF HAS_PERMS_BY_NAME(N'dash.OrgClosure', N'OBJECT', N'ALTER') = 1 TRUNCATE TABLE dash.OrgClosure; ELSE DELETE FROM dash.OrgClosure;
    /* With each person's bi.DimUser key and whether their account is enabled, which the pages read with the pairs. */
    INSERT INTO dash.OrgClosure (AncestorUpn, DescendantUpn, Depth, DescendantKey, DescendantEnabled)
    SELECT c.AncestorUpn, c.DescendantUpn, c.Depth, u.UserKey, p.AccountEnabled
    FROM #clo AS c
    LEFT JOIN bi.DimUser AS u ON u.UserPrincipalName = c.DescendantUpn
    LEFT JOIN #person AS p ON p.Upn = c.DescendantUpn;

    DELETE FROM dash.Person;
    INSERT INTO dash.Person (Upn, DisplayName, ManagerUpn, Department, AccountEnabled, Sid, Level, DirectReports, PeopleBelow)
    SELECT p.Upn, p.DisplayName, p.ManagerUpn, p.Department, p.AccountEnabled, p.Sid,
           CASE WHEN @top IS NULL OR t.DescendantUpn IS NULL THEN NULL
                WHEN d.OrgDepth - @topDepth > t.Depth THEN d.OrgDepth - @topDepth + 1
                ELSE t.Depth + 1 END,
           (SELECT COUNT(*) FROM #clo AS c WHERE c.AncestorUpn = p.Upn AND c.Depth = 1),
           (SELECT COUNT(*) FROM #clo AS c WHERE c.AncestorUpn = p.Upn AND c.Depth >= 1)
    FROM #person AS p
    LEFT JOIN #clo AS t ON t.AncestorUpn = @top AND t.DescendantUpn = p.Upn
    LEFT JOIN #dir AS d ON d.Upn = p.Upn;
    /* Each person's Entra ID object ID, which a sign-in through Entra ID is matched by first. The column arrives with
       the dashboard schema, and its source with the enrichment schema: either may not be there yet. */
    IF COL_LENGTH(N'dash.Person', N'ObjectId') IS NOT NULL AND COL_LENGTH(N'audit.CopilotLicense', N'EntraObjectId') IS NOT NULL
        EXEC (N'UPDATE p SET ObjectId = l.EntraObjectId
                FROM dash.Person AS p JOIN audit.CopilotLicense AS l ON l.UserPrincipalName = p.Upn
                WHERE l.EntraObjectId IS NOT NULL;');
    COMMIT TRANSACTION;

    DECLARE @people INT = (SELECT COUNT(*) FROM dash.Person), @closure INT = (SELECT COUNT(*) FROM dash.OrgClosure);

    /* ---- 1b. The directory as it was ----------------------------------------- */

    /* Every change in audit.UserDirectory since the last comparison, kept in dash.PersonHistory, and the day's count
       in dash.DirectoryDay (see the schema). Left alone when the tables are not there yet, and when the directory is
       empty: that is a load that has not run, not everyone leaving. Only the history pages read it, so a failure here is
       said and the refresh goes on. */
    IF OBJECT_ID(N'dash.PersonHistory', N'U') IS NOT NULL AND OBJECT_ID(N'dash.DirectoryDay', N'U') IS NOT NULL
       AND OBJECT_ID(N'audit.UserDirectory', N'U') IS NOT NULL
    BEGIN
        BEGIN TRY
            DROP TABLE IF EXISTS #dirNow;
            /* Every text column in the database's collation, not tempdb's: they are compared with the history's. */
            CREATE TABLE #dirNow (Upn NVARCHAR(256) COLLATE DATABASE_DEFAULT NOT NULL PRIMARY KEY, DisplayName NVARCHAR(256) COLLATE DATABASE_DEFAULT NULL,
                                  ManagerUpn NVARCHAR(256) COLLATE DATABASE_DEFAULT NULL, Department NVARCHAR(200) COLLATE DATABASE_DEFAULT NULL,
                                  Division NVARCHAR(256) COLLATE DATABASE_DEFAULT NULL, JobTitle NVARCHAR(128) COLLATE DATABASE_DEFAULT NULL,
                                  EmployeeType NVARCHAR(32) COLLATE DATABASE_DEFAULT NULL, Company NVARCHAR(64) COLLATE DATABASE_DEFAULT NULL,
                                  Office NVARCHAR(128) COLLATE DATABASE_DEFAULT NULL, City NVARCHAR(128) COLLATE DATABASE_DEFAULT NULL,
                                  Country NVARCHAR(128) COLLATE DATABASE_DEFAULT NULL, AccountEnabled BIT NULL);
            EXEC (N'INSERT INTO #dirNow (Upn, DisplayName, ManagerUpn, Department, Division, JobTitle, EmployeeType, Company, Office, City, Country, AccountEnabled)
                    SELECT UserPrincipalName, FullName, NULLIF(ManagerUPN, N''''), Department, Division, JobTitle, EmployeeType, Company, Office, City, Country, AccountEnabled
                    FROM audit.UserDirectory;');
            IF EXISTS (SELECT 1 FROM #dirNow)
            BEGIN
                /* Today in the reporting time zone, and never a day before one already kept (a zone changed since). */
                DECLARE @dirZone SYSNAME = NULL;
                IF OBJECT_ID(N'bi.RefreshRun', N'U') IS NOT NULL
                    SET @dirZone = (SELECT TOP (1) ReportingTimeZone FROM bi.RefreshRun ORDER BY RunId DESC);
                DECLARE @dirDay DATE = CAST(SYSDATETIMEOFFSET() AT TIME ZONE ISNULL(@dirZone, N'UTC') AS DATE);
                DECLARE @dirLast DATE = (SELECT MAX(ValidFrom) FROM dash.PersonHistory);
                IF @dirLast > @dirDay SET @dirDay = @dirLast;
                SET @dirLast = (SELECT MAX([Day]) FROM dash.DirectoryDay);
                IF @dirLast > @dirDay SET @dirDay = @dirLast;

                /* Whoever differs from their row still open: new to the directory, back in it, or a kept value changed. */
                DROP TABLE IF EXISTS #dirDiff;
                SELECT n.Upn, n.DisplayName, n.ManagerUpn, n.Department, n.Division, n.JobTitle, n.EmployeeType, n.Company,
                       n.Office, n.City, n.Country, n.AccountEnabled, h.ValidFrom AS OpenFrom
                INTO #dirDiff
                FROM #dirNow AS n
                LEFT JOIN dash.PersonHistory AS h ON h.Upn = n.Upn AND h.ValidTo IS NULL
                WHERE h.Upn IS NULL OR h.InDirectory = 0
                   OR EXISTS (SELECT n.DisplayName, n.ManagerUpn, n.Department, n.Division, n.JobTitle, n.EmployeeType, n.Company, n.Office, n.City, n.Country, n.AccountEnabled
                              EXCEPT
                              SELECT h.DisplayName, h.ManagerUpn, h.Department, h.Division, h.JobTitle, h.EmployeeType, h.Company, h.Office, h.City, h.Country, h.AccountEnabled);
                /* And whoever is no longer in the directory. */
                DROP TABLE IF EXISTS #dirGone;
                SELECT h.Upn, h.ValidFrom AS OpenFrom
                INTO #dirGone
                FROM dash.PersonHistory AS h
                WHERE h.ValidTo IS NULL AND h.InDirectory = 1 AND NOT EXISTS (SELECT 1 FROM #dirNow AS n WHERE n.Upn = h.Upn);

                BEGIN TRANSACTION;
                /* A row that started today is rewritten: a day holds the directory as last seen on it. */
                UPDATE h
                SET InDirectory = 1, DisplayName = d.DisplayName, ManagerUpn = d.ManagerUpn, Department = d.Department, Division = d.Division,
                    JobTitle = d.JobTitle, EmployeeType = d.EmployeeType, Company = d.Company, Office = d.Office, City = d.City,
                    Country = d.Country, AccountEnabled = d.AccountEnabled, RecordedUtc = SYSUTCDATETIME()
                FROM dash.PersonHistory AS h
                JOIN #dirDiff AS d ON d.Upn = h.Upn
                WHERE h.ValidTo IS NULL AND h.ValidFrom = @dirDay;
                /* An older row ends today, and today's begins. */
                UPDATE h SET ValidTo = @dirDay
                FROM dash.PersonHistory AS h
                JOIN #dirDiff AS d ON d.Upn = h.Upn
                WHERE h.ValidTo IS NULL AND h.ValidFrom < @dirDay;
                INSERT INTO dash.PersonHistory (Upn, ValidFrom, InDirectory, DisplayName, ManagerUpn, Department, Division, JobTitle, EmployeeType,
                                                Company, Office, City, Country, AccountEnabled)
                SELECT d.Upn, @dirDay, 1, d.DisplayName, d.ManagerUpn, d.Department, d.Division, d.JobTitle, d.EmployeeType,
                       d.Company, d.Office, d.City, d.Country, d.AccountEnabled
                FROM #dirDiff AS d
                WHERE d.OpenFrom IS NULL OR d.OpenFrom < @dirDay;
                /* Someone gone keeps the values last seen, in a row that says they are not in the directory. */
                UPDATE h SET InDirectory = 0, RecordedUtc = SYSUTCDATETIME()
                FROM dash.PersonHistory AS h
                JOIN #dirGone AS g ON g.Upn = h.Upn
                WHERE h.ValidTo IS NULL AND h.ValidFrom = @dirDay;
                INSERT INTO dash.PersonHistory (Upn, ValidFrom, InDirectory, DisplayName, ManagerUpn, Department, Division, JobTitle, EmployeeType,
                                                Company, Office, City, Country, AccountEnabled)
                SELECT h.Upn, @dirDay, 0, h.DisplayName, h.ManagerUpn, h.Department, h.Division, h.JobTitle, h.EmployeeType,
                       h.Company, h.Office, h.City, h.Country, h.AccountEnabled
                FROM dash.PersonHistory AS h
                JOIN #dirGone AS g ON g.Upn = h.Upn
                WHERE h.ValidTo IS NULL AND h.ValidFrom < @dirDay;
                UPDATE h SET ValidTo = @dirDay
                FROM dash.PersonHistory AS h
                JOIN #dirGone AS g ON g.Upn = h.Upn
                WHERE h.ValidTo IS NULL AND h.ValidFrom < @dirDay;
                /* A row that begins today just as the one before it ended is no change (a value changed and put back
                   the same day, someone gone and back, or someone gone before who came and went today): today's row
                   goes and the earlier one stays open. */
                DROP TABLE IF EXISTS #dirSame;
                CREATE TABLE #dirSame (Upn NVARCHAR(256) COLLATE DATABASE_DEFAULT NOT NULL PRIMARY KEY);
                DELETE h
                OUTPUT deleted.Upn INTO #dirSame (Upn)
                FROM dash.PersonHistory AS h
                JOIN dash.PersonHistory AS p ON p.Upn = h.Upn AND p.ValidTo = @dirDay
                WHERE h.ValidFrom = @dirDay AND h.ValidTo IS NULL AND h.InDirectory = p.InDirectory
                  AND (h.InDirectory = 0 OR NOT EXISTS (SELECT h.DisplayName, h.ManagerUpn, h.Department, h.Division, h.JobTitle, h.EmployeeType, h.Company, h.Office, h.City, h.Country, h.AccountEnabled
                                  EXCEPT
                                  SELECT p.DisplayName, p.ManagerUpn, p.Department, p.Division, p.JobTitle, p.EmployeeType, p.Company, p.Office, p.City, p.Country, p.AccountEnabled));
                UPDATE p SET ValidTo = NULL
                FROM dash.PersonHistory AS p
                JOIN #dirSame AS s ON s.Upn = p.Upn
                WHERE p.ValidTo = @dirDay;
                /* Nor is someone first seen today and gone again today: they were never in a day's directory. */
                DELETE h
                FROM dash.PersonHistory AS h
                WHERE h.ValidFrom = @dirDay AND h.InDirectory = 0
                  AND NOT EXISTS (SELECT 1 FROM dash.PersonHistory AS p WHERE p.Upn = h.Upn AND p.ValidFrom < @dirDay);

                /* The day's count, from the rows that start on it against the rows they ended: the same whether the
                   directory was compared once today or several times. */
                DECLARE @dirAdded INT, @dirChanged INT, @dirLeft INT;
                SELECT @dirAdded = ISNULL(SUM(CASE WHEN h.InDirectory = 1 AND (p.Upn IS NULL OR p.InDirectory = 0) THEN 1 ELSE 0 END), 0),
                       @dirChanged = ISNULL(SUM(CASE WHEN h.InDirectory = 1 AND p.InDirectory = 1 THEN 1 ELSE 0 END), 0),
                       @dirLeft = ISNULL(SUM(CASE WHEN h.InDirectory = 0 THEN 1 ELSE 0 END), 0)
                FROM dash.PersonHistory AS h
                LEFT JOIN dash.PersonHistory AS p ON p.Upn = h.Upn AND p.ValidTo = @dirDay
                WHERE h.ValidFrom = @dirDay;
                MERGE dash.DirectoryDay AS t
                USING (SELECT @dirDay AS [Day], (SELECT COUNT(*) FROM #dirNow) AS People,
                              (SELECT COUNT(*) FROM #dirNow WHERE AccountEnabled = 1) AS Enabled) AS s ON t.[Day] = s.[Day]
                WHEN MATCHED THEN UPDATE SET People = s.People, Enabled = s.Enabled, Added = @dirAdded, Changed = @dirChanged, [Left] = @dirLeft, RecordedUtc = SYSUTCDATETIME()
                WHEN NOT MATCHED THEN INSERT ([Day], People, Enabled, Added, Changed, [Left]) VALUES (s.[Day], s.People, s.Enabled, @dirAdded, @dirChanged, @dirLeft);
                COMMIT TRANSACTION;

                SET @msg = CONCAT(N'  Directory history for ', CONVERT(CHAR(10), @dirDay, 120), N': ', FORMAT(@dirAdded, 'N0'), N' added, ',
                                  FORMAT(@dirChanged, 'N0'), N' changed, ', FORMAT(@dirLeft, 'N0'), N' left.');
                RAISERROR(N'%s', 0, 1, @msg) WITH NOWAIT;
            END;
        END TRY
        BEGIN CATCH
            IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
            SET @msg = CONCAT(N'  Directory history was not kept this time (error ', ERROR_NUMBER(), N'): ', LEFT(ERROR_MESSAGE(), 400));
            /* As text, not as a format: an error can quote a value with a percent sign in it. */
            RAISERROR(N'%s', 0, 1, @msg) WITH NOWAIT;
        END CATCH;
    END;

    /* ---- 2. The daily rollup ------------------------------------------------- */

    /* Not while a full bi rebuild has not finished, running or stopped part way: the facts are half written.
       A rollup over them took every month the rebuild had not reached yet out of the rollups (the dashboard
       installer's refresh during an upgrade's rebuild, say), and the windowed rollups after it never put them back.
       The run that finishes the rebuild is a full one, so the first rollup after it builds every day (below). */
    DECLARE @rebuilding BIT = 0;
    IF OBJECT_ID(N'bi.RebuildInProgress', N'U') IS NOT NULL
        SET @rebuilding = CASE WHEN EXISTS (SELECT 1 FROM bi.RebuildInProgress) THEN 1 ELSE 0 END;
    IF @rebuilding = 1
    BEGIN
        SET @msg = CONCAT(N'Dashboard: org chart refreshed (', FORMAT(@people, 'N0'), N' people). The rollups are left as they are: a full ',
                          N'refresh of the bi schema has not finished (it is running, or was stopped part way). The next bi refresh finishes it, ',
                          N'and the first dashboard refresh after that rolls up every day.');
        RAISERROR(@msg, 0, 1) WITH NOWAIT;
        RETURN;
    END;

    DECLARE @fromKey INT = NULL;
    IF @SinceUtc IS NOT NULL
    BEGIN
        /* The bi facts are dated in the reporting zone of the last bi refresh. */
        DECLARE @zone SYSNAME = (SELECT TOP (1) ReportingTimeZone FROM bi.RefreshRun ORDER BY RunId DESC);
        DECLARE @localDay DATE = CAST(CAST(@SinceUtc AS DATETIMEOFFSET) AT TIME ZONE ISNULL(@zone, N'UTC') AS DATE);
        SET @fromKey = YEAR(@localDay) * 10000 + MONTH(@localDay) * 100 + DAY(@localDay);
    END;

    /* The bi refreshes since the last rollup, read before the facts are: a full rebuild that starts while this reads
       them is one of the next rollup's, which then builds every day. */
    DECLARE @biRun INT = (SELECT MAX(RunId) FROM bi.RefreshRun);
    DECLARE @lastBiRun INT = ISNULL((SELECT TOP (1) r.BiRunId FROM dash.RefreshRun AS r WHERE r.BiRunId IS NOT NULL ORDER BY r.RunId DESC), 0);

    /* A full bi refresh since the last rollup rewrote every interaction (a new rule for Premium or licensed
       use, license history that arrived late, another time zone, a stopped rebuild the nightly run finished), so
       every day is rolled up again. Before, only the window asked for was, and every older day kept the figures of
       the facts before it, for good: the dashboard and Power BI disagreed, and an upgrade's new Premium rule never
       reached the days before it (Forecasting's revoke list among them). */
    IF @fromKey IS NOT NULL AND EXISTS (SELECT 1 FROM bi.RefreshRun WHERE RunId > @lastBiRun AND SinceUtc IS NULL)
    BEGIN
        RAISERROR('A full refresh of the bi schema ran since the last rollup: rolling up every day.', 0, 1) WITH NOWAIT;
        SET @fromKey = NULL;
    END;

    /* The facts were restated for the blocked-resource rule (bi.usp_ApplyBlockedRule) and the rollup has not
       caught up: every day once, so the days before the window lose the resources that only failed to load. */
    DECLARE @blockedRule NVARCHAR(400) = CASE WHEN OBJECT_ID(N'audit.PipelineSetting', N'U') IS NOT NULL
        THEN (SELECT Value FROM audit.PipelineSetting WHERE Name = N'BlockedResourceRule') END;
    IF @fromKey IS NOT NULL AND @blockedRule IS NOT NULL
       AND NOT EXISTS (SELECT 1 FROM dash.Setting WHERE Name = 'DashBlockedRule' AND Value = @blockedRule)
    BEGIN
        RAISERROR('Blocked resources are counted by a new rule: rolling up every day once.', 0, 1) WITH NOWAIT;
        SET @fromKey = NULL;
    END;

    /* A bi refresh since the last rollup that changed an app's category moves the start back to the
       first day that app was used: Premium use and ChatInteractions depend on the category. */
    IF @fromKey IS NOT NULL
    BEGIN
        DECLARE @recatFrom INT = (SELECT MIN(b.RecategorizedFromDateKey) FROM bi.RefreshRun AS b WHERE b.RunId > @lastBiRun);
        IF @recatFrom < @fromKey SET @fromKey = @recatFrom;
    END;

    DECLARE @noAgent INT = (SELECT AgentKey FROM bi.DimAgent WHERE AgentId = N'(none)');

    DROP TABLE IF EXISTS #day;
    WITH i AS
    (
        SELECT f.DateKey, f.UserKey,
               COUNT_BIG(*)                                                          AS Interactions,
               SUM(f.PromptCount)                                                    AS Prompts,
               COUNT(DISTINCT f.AppKey)                                              AS AppsUsed,
               SUM(CASE WHEN f.AgentKey <> ISNULL(@noAgent, -1) THEN 1 ELSE 0 END)   AS AgentInteractions,
               SUM(CAST(f.UsedWebSearch AS INT))                                     AS WebGrounded,
               SUM(CASE WHEN a.AppCategory = N'Copilot Chat' THEN 1 ELSE 0 END)      AS ChatInteractions,
               SUM(CASE WHEN f.LicenseStatusKey = 1 THEN 1 ELSE 0 END)               AS LicensedUse,
               SUM(CAST(f.PremiumUse AS INT))                                        AS PremiumUse,   -- set by bi.usp_RefreshBi, the rule's one definition
               SUM(CAST(f.JailbreakDetected AS INT))                                 AS Jailbreak,
               SUM(CAST(f.PromptInjectionDetected AS INT))                           AS PromptInjection,
               SUM(CAST(f.HasBlockedResource AS INT))                                AS BlockedResource,
               SUM(CAST(f.HasSensitivityLabel AS INT))                               AS LabeledContent
        FROM bi.FactInteraction AS f
        JOIN bi.DimApp AS a ON a.AppKey = f.AppKey
        WHERE @fromKey IS NULL OR f.DateKey >= @fromKey
        GROUP BY f.DateKey, f.UserKey
    ),
    s AS
    (
        SELECT s.DateKey, s.UserKey, COUNT(*) AS Sessions, SUM(CAST(s.IsMultiTurn AS INT)) AS MultiTurnSessions
        FROM bi.FactSession AS s
        WHERE @fromKey IS NULL OR s.DateKey >= @fromKey
        GROUP BY s.DateKey, s.UserKey
    )
    SELECT COALESCE(i.DateKey, s.DateKey) AS DateKey, COALESCE(i.UserKey, s.UserKey) AS UserKey,
           CAST(ISNULL(i.Interactions, 0) AS INT) AS Interactions, ISNULL(i.Prompts, 0) AS Prompts,
           CAST(ISNULL(i.AppsUsed, 0) AS TINYINT) AS AppsUsed,
           ISNULL(i.AgentInteractions, 0) AS AgentInteractions, ISNULL(i.WebGrounded, 0) AS WebGrounded,
           ISNULL(i.ChatInteractions, 0) AS ChatInteractions, ISNULL(i.LicensedUse, 0) AS LicensedUse, ISNULL(i.PremiumUse, 0) AS PremiumUse,
           ISNULL(i.Jailbreak, 0) AS Jailbreak, ISNULL(i.PromptInjection, 0) AS PromptInjection,
           ISNULL(i.BlockedResource, 0) AS BlockedResource, ISNULL(i.LabeledContent, 0) AS LabeledContent,
           ISNULL(s.Sessions, 0) AS Sessions, ISNULL(s.MultiTurnSessions, 0) AS MultiTurnSessions
    INTO #day
    FROM i
    FULL JOIN s ON s.DateKey = i.DateKey AND s.UserKey = i.UserKey
    OPTION (RECOMPILE);

    /* Labels and sites, from bi.FactAccessedResource: the label on each resource
       read, the site of labeled content, and the site of content Copilot was
       blocked from. Sites are already cut to https://host/sites/name there.
       Interactions, not resources: the fact has a row per resource, and
       each was counted, so an answer drawn from six files with one label added
       six to that label and its site, where the page's own count of labeled
       interactions added one, and the label alert fired on a single interaction. */
    DROP TABLE IF EXISTS #res;
    WITH r AS
    (
        SELECT f.DateKey, f.UserKey, f.RecordId, f.IsBlocked, l.LabelId, s.Site
        FROM bi.FactAccessedResource AS f
        JOIN bi.DimSensitivityLabel AS l ON l.SensitivityLabelKey = f.SensitivityLabelKey
        JOIN bi.DimSite AS s ON s.SiteKey = f.SiteKey
        WHERE (@fromKey IS NULL OR f.DateKey >= @fromKey)
          AND (l.LabelId IS NOT NULL OR f.IsBlocked = 1)
    ),
    items AS
    (
        SELECT DateKey, UserKey, RecordId, 'Label' AS Kind, LOWER(CAST(LabelId AS NVARCHAR(36))) AS Item FROM r WHERE LabelId IS NOT NULL
        UNION ALL
        SELECT DateKey, UserKey, RecordId, 'Site', Site FROM r WHERE LabelId IS NOT NULL AND Site <> N'(none)'
        UNION ALL
        SELECT DateKey, UserKey, RecordId, 'Blocked', Site FROM r WHERE IsBlocked = 1 AND Site <> N'(none)'
    )
    SELECT DateKey, UserKey, Kind, CAST(LEFT(Item, 400) AS NVARCHAR(400)) AS Item, COUNT(DISTINCT RecordId) AS Interactions
    INTO #res
    FROM items
    GROUP BY DateKey, UserKey, Kind, LEFT(Item, 400)
    OPTION (RECOMPILE);

    BEGIN TRANSACTION;
    IF @fromKey IS NULL AND HAS_PERMS_BY_NAME(N'dash.UserDay', N'OBJECT', N'ALTER') = 1
        TRUNCATE TABLE dash.UserDay;
    ELSE IF @fromKey IS NULL
        DELETE FROM dash.UserDay;
    ELSE
        DELETE FROM dash.UserDay WHERE DateKey >= @fromKey;
    INSERT INTO dash.UserDay WITH (TABLOCK)
        (DateKey, UserKey, Interactions, Prompts, AppsUsed, AgentInteractions, WebGrounded, ChatInteractions,
         LicensedUse, PremiumUse, Jailbreak, PromptInjection, BlockedResource, LabeledContent, Sessions, MultiTurnSessions)
    SELECT DateKey, UserKey, Interactions, Prompts, AppsUsed, AgentInteractions, WebGrounded, ChatInteractions,
           LicensedUse, PremiumUse, Jailbreak, PromptInjection, BlockedResource, LabeledContent, Sessions, MultiTurnSessions
    FROM #day;
    DECLARE @dayRows INT = @@ROWCOUNT;
    IF @fromKey IS NULL AND HAS_PERMS_BY_NAME(N'dash.ResourceDay', N'OBJECT', N'ALTER') = 1
        TRUNCATE TABLE dash.ResourceDay;
    ELSE IF @fromKey IS NULL
        DELETE FROM dash.ResourceDay;
    ELSE
        DELETE FROM dash.ResourceDay WHERE DateKey >= @fromKey;
    INSERT INTO dash.ResourceDay WITH (TABLOCK) (DateKey, UserKey, Kind, Item, Interactions)
    SELECT DateKey, UserKey, Kind, Item, Interactions FROM #res;
    /* The flagged interactions, for Security > Flagged interactions. From @fromKey on, or all of them when
       the table is empty, as it is the first time after an upgrade (a refresh of today alone would leave history out). */
    IF OBJECT_ID(N'dash.FlaggedInteraction', N'U') IS NOT NULL
    BEGIN
        DECLARE @flagFrom INT = CASE WHEN EXISTS (SELECT 1 FROM dash.FlaggedInteraction) THEN @fromKey ELSE NULL END;
        DELETE FROM dash.FlaggedInteraction WHERE @flagFrom IS NULL OR DateKey >= @flagFrom;
        INSERT INTO dash.FlaggedInteraction (DateKey, UserKey, RecordId, ActivityHour, AppKey, AgentKey, JailbreakDetected, PromptInjectionDetected, HasBlockedResource)
        SELECT f.DateKey, f.UserKey, f.RecordId, f.ActivityHour, f.AppKey, f.AgentKey, f.JailbreakDetected, f.PromptInjectionDetected, f.HasBlockedResource
        FROM bi.FactInteraction AS f
        WHERE (@flagFrom IS NULL OR f.DateKey >= @flagFrom)
          AND (f.JailbreakDetected = 1 OR f.PromptInjectionDetected = 1 OR f.HasBlockedResource = 1);
        /* 3.9.8: the policies behind their blocked resources and the labels on what they read (dash.FlaggedItem), for the
           same days, or all of them when it is empty, as it is the first time after an upgrade. */
        IF OBJECT_ID(N'dash.FlaggedItem', N'U') IS NOT NULL
        BEGIN
            DECLARE @itemFlagFrom INT = CASE WHEN EXISTS (SELECT 1 FROM dash.FlaggedItem) THEN @flagFrom ELSE NULL END;
            DELETE FROM dash.FlaggedItem WHERE @itemFlagFrom IS NULL OR DateKey >= @itemFlagFrom;
            /* The labels: as dash.ResourceDay keeps them, the label id in lower case. */
            INSERT INTO dash.FlaggedItem (DateKey, UserKey, RecordId, Kind, Item)
            SELECT DISTINCT fi.DateKey, fi.UserKey, fi.RecordId, 'L', LOWER(CAST(l.LabelId AS NVARCHAR(36)))
            FROM dash.FlaggedInteraction AS fi
            JOIN bi.FactAccessedResource AS ar ON ar.DateKey = fi.DateKey AND ar.RecordId = fi.RecordId
            JOIN bi.DimSensitivityLabel AS l ON l.SensitivityLabelKey = ar.SensitivityLabelKey
            WHERE (@itemFlagFrom IS NULL OR fi.DateKey >= @itemFlagFrom)
              AND l.LabelId IS NOT NULL
            OPTION (RECOMPILE);
            /* The policies: from each blocked resource's PolicyDetails, kept as JSON text by the flattening, only the
               policies whose outcome was other than None. Named by PolicyName, else PolicyId, else PolicyType. A record
               purged from the audit tables has none here, and the pages say its policy is not recorded. */
            IF OBJECT_ID(N'audit.RawLogAccessedResource', N'U') IS NOT NULL
            BEGIN
                DROP TABLE IF EXISTS #pol;
                SELECT fi.DateKey, fi.UserKey, fi.RecordId,
                       CAST(LEFT(COALESCE(NULLIF(pd.PolicyName, N''), NULLIF(pd.PolicyId, N''),
                                          NULLIF(pd.PolicyType, N'') + N' policy (not named)', N'(policy not named)'), 300) AS NVARCHAR(300)) AS Policy,
                       NULLIF(pd.RuleName, N'') AS RuleName
                INTO #pol
                FROM dash.FlaggedInteraction AS fi
                JOIN audit.RawLogAccessedResource AS a ON a.RecordId = fi.RecordId
                CROSS APPLY OPENJSON(CASE WHEN ISJSON(a.PolicyDetails) = 1 THEN a.PolicyDetails END)
                    WITH (PolicyName NVARCHAR(400) '$.PolicyName', PolicyId NVARCHAR(100) '$.PolicyId',
                          PolicyType NVARCHAR(100) '$.PolicyType', RuleName NVARCHAR(400) '$.Rules[0].RuleName',
                          PolicyOutcomes NVARCHAR(MAX) '$.PolicyOutcomes' AS JSON) AS pd
                WHERE fi.HasBlockedResource = 1
                  AND (@itemFlagFrom IS NULL OR fi.DateKey >= @itemFlagFrom)
                  AND a.PolicyOutcomes IS NOT NULL
                  AND EXISTS (SELECT 1 FROM OPENJSON(pd.PolicyOutcomes) AS v WHERE v.[value] NOT IN (N'None', N''));
                /* A blocked resource whose details name no policy at all still had a policy behind it. */
                INSERT INTO #pol (DateKey, UserKey, RecordId, Policy, RuleName)
                SELECT fi.DateKey, fi.UserKey, fi.RecordId, N'(policy not named)', NULL
                FROM dash.FlaggedInteraction AS fi
                WHERE fi.HasBlockedResource = 1
                  AND (@itemFlagFrom IS NULL OR fi.DateKey >= @itemFlagFrom)
                  AND EXISTS (SELECT 1 FROM audit.RawLogAccessedResource AS a WHERE a.RecordId = fi.RecordId AND a.PolicyOutcomes IS NOT NULL)
                  AND NOT EXISTS (SELECT 1 FROM #pol AS p WHERE p.RecordId = fi.RecordId);
                INSERT INTO dash.FlaggedItem (DateKey, UserKey, RecordId, Kind, Item)
                SELECT DISTINCT DateKey, UserKey, RecordId, 'P', Policy FROM #pol
                UNION
                SELECT DateKey, UserKey, RecordId, 'R', CAST(LEFT(Policy + N': ' + RuleName, 400) AS NVARCHAR(400)) FROM #pol WHERE RuleName IS NOT NULL;
            END;
        END;
    END;
    DELETE FROM dash.AgentUse;
    INSERT INTO dash.AgentUse (AgentKey, FirstDateKey, LastDateKey, Interactions)
    SELECT AgentKey, MIN(DateKey), MAX(DateKey), COUNT_BIG(*) FROM bi.FactInteraction GROUP BY AgentKey;
    COMMIT TRANSACTION;

    /* Each person's use of each app and each agent per day (dash.UserItemDay), from the same day as dash.UserDay, or
       every day the first time. Apps and agents apart: most interactions have no agent, and are not read twice. Also
       per use case (U), license type Copilot recorded (L), model (M), and the interactions with each of three flags
       (F). The kinds the table holds are recorded (setting DashItemKinds): a database whose table was built with
       fewer kinds is built whole once, so the new kinds cover every day. */
    DECLARE @kinds NVARCHAR(40) = N'A,G,U,L,M,F';
    DECLARE @itemFrom INT = CASE WHEN EXISTS (SELECT 1 FROM dash.UserItemDay)
                                  AND EXISTS (SELECT 1 FROM dash.Setting WHERE Name = 'DashItemKinds' AND Value = @kinds) THEN @fromKey END;
    DROP TABLE IF EXISTS #item;
    SELECT f.DateKey, f.UserKey, CAST('A' AS CHAR(1)) AS Kind, f.AppKey AS Item, CAST(COUNT_BIG(*) AS INT) AS Interactions,
           ISNULL(SUM(f.PromptCount), 0) AS Prompts, ISNULL(SUM(f.AccessedResourceCount), 0) AS Resources,
           ISNULL(SUM(CAST(f.UsedWebSearch AS INT)), 0) AS Web
    INTO #item
    FROM bi.FactInteraction AS f
    WHERE @itemFrom IS NULL OR f.DateKey >= @itemFrom
    GROUP BY f.DateKey, f.UserKey, f.AppKey
    OPTION (RECOMPILE);
    INSERT INTO #item WITH (TABLOCK) (DateKey, UserKey, Kind, Item, Interactions, Prompts, Resources, Web)
    SELECT f.DateKey, f.UserKey, 'G', f.AgentKey, CAST(COUNT_BIG(*) AS INT), ISNULL(SUM(f.PromptCount), 0),
           ISNULL(SUM(f.AccessedResourceCount), 0), ISNULL(SUM(CAST(f.UsedWebSearch AS INT)), 0)
    FROM bi.FactInteraction AS f
    WHERE (@itemFrom IS NULL OR f.DateKey >= @itemFrom) AND f.AgentKey <> ISNULL(@noAgent, -1)
    GROUP BY f.DateKey, f.UserKey, f.AgentKey
    OPTION (RECOMPILE);
    INSERT INTO #item WITH (TABLOCK) (DateKey, UserKey, Kind, Item, Interactions, Prompts, Resources, Web)
    SELECT f.DateKey, f.UserKey, k.Kind, k.Item, CAST(COUNT_BIG(*) AS INT), ISNULL(SUM(f.PromptCount), 0),
           ISNULL(SUM(f.AccessedResourceCount), 0), ISNULL(SUM(CAST(f.UsedWebSearch AS INT)), 0)
    FROM bi.FactInteraction AS f
    CROSS APPLY (VALUES ('U', f.UseCaseKey), ('L', f.LicenseTypeKey), ('M', f.ModelKey),
                        ('F', CASE WHEN f.MemoryUpdated = 1 THEN 1 END), ('F', CASE WHEN f.CalledAnotherAgent = 1 THEN 2 END),
                        ('F', CASE WHEN f.DlpEvaluationDeferred = 1 THEN 3 END)) AS k (Kind, Item)
    WHERE (@itemFrom IS NULL OR f.DateKey >= @itemFrom) AND k.Item IS NOT NULL
    GROUP BY f.DateKey, f.UserKey, k.Kind, k.Item
    OPTION (RECOMPILE);
    /* Written whole, the table's columnstore is set aside and built again after, in one pass: kept up row by row, a
       first build of tens of millions of rows takes minutes in its delta stores. */
    DECLARE @itemWhole BIT = CASE WHEN @itemFrom IS NULL AND HAS_PERMS_BY_NAME(N'dash.UserItemDay', N'OBJECT', N'ALTER') = 1 THEN 1 ELSE 0 END;
    BEGIN TRANSACTION;
    IF @itemWhole = 1
    BEGIN
        ALTER INDEX NCCI_DashUserItemDay ON dash.UserItemDay DISABLE;
        TRUNCATE TABLE dash.UserItemDay;
    END;
    ELSE IF @itemFrom IS NULL
        DELETE FROM dash.UserItemDay;
    ELSE
        DELETE FROM dash.UserItemDay WHERE DateKey >= @itemFrom;
    INSERT INTO dash.UserItemDay WITH (TABLOCK) (DateKey, UserKey, Kind, Item, Interactions, Prompts, Resources, Web)
    SELECT DateKey, UserKey, Kind, Item, Interactions, Prompts, Resources, Web FROM #item;
    IF @itemWhole = 1
        ALTER INDEX NCCI_DashUserItemDay ON dash.UserItemDay REBUILD;
    MERGE dash.Setting AS t
    USING (SELECT 'DashItemKinds' AS Name, @kinds AS Value) AS s ON t.Name = s.Name
    WHEN MATCHED AND t.Value <> s.Value THEN UPDATE SET Value = s.Value, UpdatedBy = N'dash.usp_RefreshDashboard', UpdatedUtc = SYSUTCDATETIME()
    WHEN NOT MATCHED THEN INSERT (Name, Value, Description, UpdatedBy)
        VALUES (s.Name, s.Value, N'The kinds dash.UserItemDay holds. Written by each refresh: one built with fewer is built whole once.', N'dash.usp_RefreshDashboard');
    COMMIT TRANSACTION;
    DROP TABLE #item;

    /* What the Copilot Credit estimate counts, per person, agent and day (dash.CreditUseDay), from the same day as
       dash.UserItemDay, or every day the first time. Billed: an agent used by someone not licensed at the time
       (status 2; an unknown status is not taken for unlicensed), or in a Copilot Studio channel. */
    DECLARE @creditFrom INT = CASE WHEN EXISTS (SELECT 1 FROM dash.CreditUseDay) THEN @itemFrom END;
    DROP TABLE IF EXISTS #credit;
    SELECT fi.DateKey, fi.UserKey, fi.AgentKey,
           CAST(COUNT_BIG(*) AS INT) AS I, SUM(x.IsAgent) AS A, SUM(x.Billed) AS B, SUM(x.Billed * x.Work) AS BW, SUM(x.Billed * x.Calls) AS BA,
           SUM(CAST(ISNULL(fi.AccessedResourceCount, 0) AS BIGINT)) AS R, SUM(CAST(ISNULL(fi.MessageCount, 1) AS BIGINT)) AS M,
           CAST(MAX(x.Lic) AS TINYINT) AS Lic, CAST(MAX(x.Billed) AS TINYINT) AS AnyBilled
    INTO #credit
    FROM bi.FactInteraction AS fi
    JOIN bi.DimAgent AS ag ON ag.AgentKey = fi.AgentKey
    JOIN bi.DimApp AS ap ON ap.AppKey = fi.AppKey
    CROSS APPLY (SELECT CASE WHEN ag.AgentSource = N'(no agent)' THEN 0 ELSE 1 END AS IsAgent,
                        CASE WHEN fi.LicenseStatusKey = 1 THEN 1 ELSE 0 END AS Lic,
                        CASE WHEN ag.AgentSource <> N'(no agent)' AND (fi.LicenseStatusKey = 2 OR ap.App = N'Copilot Studio') THEN 1 ELSE 0 END AS Billed,
                        CASE WHEN fi.AccessedResourceCount > 0 OR fi.UseKind IN (1, 3) THEN 1 ELSE 0 END AS Work,
                        CAST(ISNULL(fi.CalledAnotherAgent, 0) AS INT) AS Calls) AS x
    WHERE @creditFrom IS NULL OR fi.DateKey >= @creditFrom
    GROUP BY fi.DateKey, fi.UserKey, fi.AgentKey
    OPTION (RECOMPILE);
    DECLARE @creditWhole BIT = CASE WHEN @creditFrom IS NULL AND HAS_PERMS_BY_NAME(N'dash.CreditUseDay', N'OBJECT', N'ALTER') = 1 THEN 1 ELSE 0 END;
    BEGIN TRANSACTION;
    IF @creditWhole = 1
    BEGIN
        ALTER INDEX NCCI_DashCreditUseDay ON dash.CreditUseDay DISABLE;
        TRUNCATE TABLE dash.CreditUseDay;
    END;
    ELSE IF @creditFrom IS NULL
        DELETE FROM dash.CreditUseDay;
    ELSE
        DELETE FROM dash.CreditUseDay WHERE DateKey >= @creditFrom;
    INSERT INTO dash.CreditUseDay WITH (TABLOCK) (DateKey, UserKey, AgentKey, I, A, B, BW, BA, R, M, Lic, AnyBilled)
    SELECT DateKey, UserKey, AgentKey, I, A, B, BW, BA, R, M, Lic, AnyBilled FROM #credit;
    IF @creditWhole = 1
        ALTER INDEX NCCI_DashCreditUseDay ON dash.CreditUseDay REBUILD;
    COMMIT TRANSACTION;
    DROP TABLE #credit;

    /* ---- 3. Totals of dash.UserDay the pages read ---------------------------- */

    /* Each is worked out from dash.UserDay as it now stands, into a temporary table, then put in place in a short
       transaction of its own: a page reading one waits for the swap, not for the sums. A page that reads one while
       another is still being swapped is kept under the data stamp from before, which this run's dash.RefreshRun row
       ends. Where the table is empty (the first refresh after an upgrade), or the run rebuilds every day, each is
       built whole. */
    DECLARE @maxKey INT = (SELECT MAX(DateKey) FROM dash.UserDay);
    DECLARE @minKey INT = (SELECT MIN(DateKey) FROM dash.UserDay);
    /* The last days the period totals end on, recorded once they are all built (setting DashTotalsEnds): the pages read
       that, where looking for each period's rows in the two columnstores cost them a second a request. Cleared while
       they are rebuilt, so a refresh stopped part way leaves the pages summing the days. */
    UPDATE dash.Setting SET Value = NULL, UpdatedBy = N'dash.usp_RefreshDashboard', UpdatedUtc = SYSUTCDATETIME() WHERE Name = 'DashTotalsEnds';

    /* The week @fromKey falls in: the per app and agent weeks are rebuilt from it. */
    DECLARE @weekFrom DATE = NULL, @weekFromKey INT = NULL;
    IF @fromKey IS NOT NULL AND EXISTS (SELECT 1 FROM dash.UserWeek)
        SELECT @weekFrom = d.WeekEnding,
               @weekFromKey = (SELECT s.DateKey FROM bi.DimDate AS s WHERE s.[Date] = DATEADD(DAY, -6, d.WeekEnding))
        FROM bi.DimDate AS d WHERE d.DateKey = @fromKey;
    IF @weekFromKey IS NULL SET @weekFrom = NULL;
    /* By week, whole: with whether the person held a license on the week's last day, which bi.usp_RefreshBi can change
       for any day when it rebuilds the license days. */
    DROP TABLE IF EXISTS #week;
    WITH w AS (
    SELECT d.WeekEnding, ud.UserKey, CAST(COUNT(CASE WHEN ud.Interactions > 0 THEN 1 END) AS TINYINT) AS ActiveDays,
           SUM(ud.Interactions) AS Interactions, SUM(ud.Prompts) AS Prompts, SUM(ud.AgentInteractions) AS AgentInteractions,
           SUM(ud.WebGrounded) AS WebGrounded, SUM(ud.ChatInteractions) AS ChatInteractions, SUM(ud.LicensedUse) AS LicensedUse,
           SUM(ud.PremiumUse) AS PremiumUse, SUM(ud.Jailbreak) AS Jailbreak, SUM(ud.PromptInjection) AS PromptInjection,
           SUM(ud.BlockedResource) AS BlockedResource, SUM(ud.LabeledContent) AS LabeledContent, SUM(ud.Sessions) AS Sessions,
           SUM(ud.MultiTurnSessions) AS MultiTurnSessions
    FROM dash.UserDay AS ud
    JOIN bi.DimDate AS d ON d.DateKey = ud.DateKey
    GROUP BY d.WeekEnding, ud.UserKey)
    SELECT w.*, CAST(CASE WHEN ld.UserKey IS NULL THEN 0 ELSE 1 END AS BIT) AS HeldAtEnd
    INTO #week
    FROM w
    LEFT JOIN bi.FactLicensedDay AS ld ON ld.DateKey = CONVERT(INT, CONVERT(CHAR(8), w.WeekEnding, 112)) AND ld.UserKey = w.UserKey
    OPTION (RECOMPILE);

    /* The same per app and agent (dash.UserItemWeek), from the same week, or every week the first time and whenever
       dash.UserItemDay was just built whole (new kinds). */
    DECLARE @itemWeekFrom DATE = CASE WHEN @itemFrom IS NOT NULL AND EXISTS (SELECT 1 FROM dash.UserItemWeek) THEN @weekFrom END;
    DECLARE @itemWeekFromKey INT = CASE WHEN @itemWeekFrom IS NOT NULL THEN @weekFromKey END;
    DROP TABLE IF EXISTS #itemweek;
    SELECT d.WeekEnding, ui.UserKey, ui.Kind, ui.Item, CAST(COUNT(*) AS TINYINT) AS ActiveDays, SUM(ui.Interactions) AS Interactions,
           SUM(ui.Prompts) AS Prompts, SUM(ui.Resources) AS Resources, SUM(ui.Web) AS Web
    INTO #itemweek
    FROM dash.UserItemDay AS ui
    JOIN bi.DimDate AS d ON d.DateKey = ui.DateKey
    WHERE @itemWeekFromKey IS NULL OR ui.DateKey >= @itemWeekFromKey
    GROUP BY d.WeekEnding, ui.UserKey, ui.Kind, ui.Item
    OPTION (RECOMPILE);

    /* Adoption's 28 days: each day a person used Copilot with a license keeps them adopted until their next such
       day, or for 28 days, so each person-day is written once. From @fromKey on: a day looks back, never forward,
       so the days before it keep theirs; it reads the 27 days before @fromKey for them. */
    DECLARE @adoptFrom INT = CASE WHEN @fromKey IS NOT NULL AND EXISTS (SELECT 1 FROM dash.AdoptionDay) THEN @fromKey END;
    DECLARE @adoptFromN INT = (SELECT DATEDIFF(DAY, 0, [Date]) FROM bi.DimDate WHERE DateKey = @adoptFrom);
    IF @adoptFromN IS NULL SET @adoptFrom = NULL;
    DECLARE @useFromKey INT = (SELECT MIN(DateKey) FROM bi.DimDate WHERE DATEDIFF(DAY, 0, [Date]) >= @adoptFromN - 27);
    DROP TABLE IF EXISTS #adopt;
    WITH used AS (SELECT ud.UserKey, DATEDIFF(DAY, 0, d.[Date]) AS N
                  FROM dash.UserDay AS ud JOIN bi.DimDate AS d ON d.DateKey = ud.DateKey
                  WHERE ud.LicensedUse > 0 AND (@adoptFrom IS NULL OR ud.DateKey >= @useFromKey)),
    iv AS (SELECT u.UserKey, u.N, ISNULL(LEAD(u.N) OVER (PARTITION BY u.UserKey ORDER BY u.N) - u.N, 28) AS Gap FROM used AS u),
    k AS (SELECT n FROM (VALUES (0), (1), (2), (3), (4), (5), (6), (7), (8), (9), (10), (11), (12), (13), (14), (15), (16), (17), (18), (19),
                                (20), (21), (22), (23), (24), (25), (26), (27)) AS v (n)),
    cover AS (SELECT iv.UserKey, iv.N + k.n AS DayN FROM iv JOIN k ON k.n < iv.Gap)
    SELECT d.DateKey, c.UserKey
    INTO #adopt
    FROM cover AS c
    JOIN bi.DimDate AS d ON DATEDIFF(DAY, 0, d.[Date]) = c.DayN
    WHERE d.DateKey <= @maxKey AND (@adoptFrom IS NULL OR d.DateKey >= @adoptFrom)
    OPTION (RECOMPILE);

    /* Each person and each site they read labeled content from or were blocked at, with the last day they did and the
       last before @maxKey (dash.SitePerson), from dash.ResourceDay as it now stands: whole, as both move every day. */
    DROP TABLE IF EXISTS #siteperson;
    SELECT CAST(CASE r.Kind WHEN 'Site' THEN 'S' ELSE 'B' END AS CHAR(1)) AS Kind, s.SiteKey, r.UserKey,
           MAX(r.DateKey) AS LastKey, MAX(CASE WHEN r.DateKey < @maxKey THEN r.DateKey END) AS PrevKey
    INTO #siteperson
    FROM dash.ResourceDay AS r
    JOIN bi.DimSite AS s ON CAST(LEFT(s.Site, 400) AS NVARCHAR(400)) = r.Item
    WHERE r.Kind IN ('Site', 'Blocked')
    GROUP BY r.Kind, s.SiteKey, r.UserKey
    OPTION (RECOMPILE);

    /* Each person's first and last day of use, over every day. */
    DROP TABLE IF EXISTS #act;
    SELECT ud.UserKey, MIN(CASE WHEN ud.Interactions > 0 THEN ud.DateKey END) AS FirstActiveKey,
           MAX(CASE WHEN ud.Interactions > 0 THEN ud.DateKey END) AS LastActiveKey
    INTO #act
    FROM dash.UserDay AS ud
    GROUP BY ud.UserKey;

    /* Each person's sums over every period a page offers, ending on the last day with data or the day before it: a
       page's period ends on the last complete day, which is one of the two whether or not today has begun arriving.
       Days 0 is All data, from the first day with data. */
    DROP TABLE IF EXISTS #period;
    CREATE TABLE #period (EndKey INT NOT NULL, Days SMALLINT NOT NULL, UserKey INT NOT NULL, ActiveDays SMALLINT NOT NULL, PremiumDays SMALLINT NOT NULL,
                          LastActiveKey INT NULL, MostApps TINYINT NOT NULL, Interactions INT NOT NULL, Prompts INT NOT NULL, AgentInteractions INT NOT NULL, WebGrounded INT NOT NULL,
                          ChatInteractions INT NOT NULL, LicensedUse INT NOT NULL, PremiumUse INT NOT NULL, Jailbreak INT NOT NULL, PromptInjection INT NOT NULL,
                          BlockedResource INT NOT NULL, LabeledContent INT NOT NULL, Sessions INT NOT NULL, MultiTurnSessions INT NOT NULL, HeldUse INT NOT NULL);
    DROP TABLE IF EXISTS #itemperiod;
    CREATE TABLE #itemperiod (EndKey INT NOT NULL, Days SMALLINT NOT NULL, Kind CHAR(1) NOT NULL, Item INT NOT NULL, UserKey INT NOT NULL,
                              ActiveDays SMALLINT NOT NULL, LastActiveKey INT NOT NULL, Interactions INT NOT NULL, Prompts INT NOT NULL,
                              Resources INT NOT NULL, Web INT NOT NULL);
    DROP TABLE IF EXISTS #creditperiod;
    CREATE TABLE #creditperiod (EndKey INT NOT NULL, Days SMALLINT NOT NULL, UserKey INT NOT NULL, AgentKey INT NOT NULL, I BIGINT NOT NULL,
                                A BIGINT NOT NULL, B BIGINT NOT NULL, BW BIGINT NOT NULL, BA BIGINT NOT NULL, R BIGINT NOT NULL, M BIGINT NOT NULL,
                                Lic TINYINT NOT NULL, AnyBilled TINYINT NOT NULL);
    DECLARE @pEnd INT, @pDays SMALLINT, @pFrom INT;
    DECLARE periods CURSOR LOCAL FAST_FORWARD FOR
        SELECT e.EndKey, p.Days
        FROM (SELECT @maxKey AS EndKey UNION SELECT MAX(DateKey) FROM dash.UserDay WHERE DateKey < @maxKey) AS e
        CROSS JOIN (VALUES (7), (14), (30), (90), (180), (365), (730), (0)) AS p (Days)
        WHERE e.EndKey IS NOT NULL;
    OPEN periods;
    FETCH NEXT FROM periods INTO @pEnd, @pDays;
    WHILE @@FETCH_STATUS = 0
    BEGIN
        SET @pFrom = CASE WHEN @pDays = 0 THEN @minKey
                          ELSE CONVERT(INT, CONVERT(CHAR(8), DATEADD(DAY, 1 - @pDays, CONVERT(DATE, CONVERT(CHAR(8), @pEnd))), 112)) END;
        INSERT INTO #period WITH (TABLOCK)
        SELECT @pEnd, @pDays, ud.UserKey, COUNT(CASE WHEN ud.Interactions > 0 THEN 1 END), COUNT(CASE WHEN ud.PremiumUse > 0 THEN 1 END),
               MAX(CASE WHEN ud.Interactions > 0 THEN ud.DateKey END), MAX(ud.AppsUsed),
               SUM(ud.Interactions), SUM(ud.Prompts), SUM(ud.AgentInteractions), SUM(ud.WebGrounded), SUM(ud.ChatInteractions),
               SUM(ud.LicensedUse), SUM(ud.PremiumUse), SUM(ud.Jailbreak), SUM(ud.PromptInjection), SUM(ud.BlockedResource),
               SUM(ud.LabeledContent), SUM(ud.Sessions), SUM(ud.MultiTurnSessions),
               SUM(CASE WHEN ld.UserKey IS NOT NULL THEN ud.Interactions ELSE 0 END)   -- use on days holding a license
        FROM dash.UserDay AS ud
        LEFT JOIN bi.FactLicensedDay AS ld ON ld.DateKey = ud.DateKey AND ld.UserKey = ud.UserKey
        WHERE ud.DateKey BETWEEN @pFrom AND @pEnd
        GROUP BY ud.UserKey
        OPTION (RECOMPILE);
        INSERT INTO #itemperiod WITH (TABLOCK)
        SELECT @pEnd, @pDays, ui.Kind, ui.Item, ui.UserKey, COUNT(*), MAX(ui.DateKey), SUM(ui.Interactions), SUM(ui.Prompts), SUM(ui.Resources), SUM(ui.Web)
        FROM dash.UserItemDay AS ui
        WHERE ui.DateKey BETWEEN @pFrom AND @pEnd
        GROUP BY ui.Kind, ui.Item, ui.UserKey
        OPTION (RECOMPILE);
        INSERT INTO #creditperiod WITH (TABLOCK)
        SELECT @pEnd, @pDays, cu.UserKey, cu.AgentKey, SUM(CAST(cu.I AS BIGINT)), SUM(CAST(cu.A AS BIGINT)), SUM(CAST(cu.B AS BIGINT)),
               SUM(CAST(cu.BW AS BIGINT)), SUM(CAST(cu.BA AS BIGINT)), SUM(cu.R), SUM(cu.M), MAX(cu.Lic), MAX(cu.AnyBilled)
        FROM dash.CreditUseDay AS cu
        WHERE cu.DateKey BETWEEN @pFrom AND @pEnd
        GROUP BY cu.UserKey, cu.AgentKey
        OPTION (RECOMPILE);
        FETCH NEXT FROM periods INTO @pEnd, @pDays;
    END;
    CLOSE periods;
    DEALLOCATE periods;

    DECLARE @mayTruncate BIT = CASE WHEN HAS_PERMS_BY_NAME(N'dash.UserWeek', N'OBJECT', N'ALTER') = 1 THEN 1 ELSE 0 END;

    BEGIN TRANSACTION;
    /* Written whole, its columnstore is set aside and built again after, in one pass: kept up row by row, 12 million
       weeks took a minute and a half. */
    IF @mayTruncate = 1
    BEGIN
        ALTER INDEX NCCI_DashUserWeek ON dash.UserWeek DISABLE;
        TRUNCATE TABLE dash.UserWeek;
    END;
    ELSE DELETE FROM dash.UserWeek;
    INSERT INTO dash.UserWeek WITH (TABLOCK)
        (WeekEnding, UserKey, ActiveDays, Interactions, Prompts, AgentInteractions, WebGrounded, ChatInteractions, LicensedUse, PremiumUse,
         Jailbreak, PromptInjection, BlockedResource, LabeledContent, Sessions, MultiTurnSessions, HeldAtEnd)
    SELECT WeekEnding, UserKey, ActiveDays, Interactions, Prompts, AgentInteractions, WebGrounded, ChatInteractions, LicensedUse, PremiumUse,
           Jailbreak, PromptInjection, BlockedResource, LabeledContent, Sessions, MultiTurnSessions, HeldAtEnd
    FROM #week;
    IF @mayTruncate = 1
        ALTER INDEX NCCI_DashUserWeek ON dash.UserWeek REBUILD;
    COMMIT TRANSACTION;

    BEGIN TRANSACTION;
    IF @adoptFrom IS NULL AND @mayTruncate = 1 TRUNCATE TABLE dash.AdoptionDay;
    ELSE IF @adoptFrom IS NULL DELETE FROM dash.AdoptionDay;
    ELSE DELETE FROM dash.AdoptionDay WHERE DateKey >= @adoptFrom;
    INSERT INTO dash.AdoptionDay WITH (TABLOCK) (DateKey, UserKey) SELECT DateKey, UserKey FROM #adopt;
    COMMIT TRANSACTION;

    BEGIN TRANSACTION;
    IF @mayTruncate = 1 TRUNCATE TABLE dash.UserActivity; ELSE DELETE FROM dash.UserActivity;
    INSERT INTO dash.UserActivity WITH (TABLOCK) (UserKey, FirstActiveKey, LastActiveKey) SELECT UserKey, FirstActiveKey, LastActiveKey FROM #act;
    IF @mayTruncate = 1 TRUNCATE TABLE dash.UserPeriod; ELSE DELETE FROM dash.UserPeriod;
    INSERT INTO dash.UserPeriod WITH (TABLOCK)
        (EndKey, Days, UserKey, ActiveDays, PremiumDays, LastActiveKey, MostApps, Interactions, Prompts, AgentInteractions, WebGrounded, ChatInteractions,
         LicensedUse, PremiumUse, Jailbreak, PromptInjection, BlockedResource, LabeledContent, Sessions, MultiTurnSessions, HeldUse)
    SELECT EndKey, Days, UserKey, ActiveDays, PremiumDays, LastActiveKey, MostApps, Interactions, Prompts, AgentInteractions, WebGrounded, ChatInteractions,
           LicensedUse, PremiumUse, Jailbreak, PromptInjection, BlockedResource, LabeledContent, Sessions, MultiTurnSessions, HeldUse
    FROM #period;
    COMMIT TRANSACTION;

    /* The whole organization's license holders on each day, those enabled today, and those of them adopted that day:
       after dash.AdoptionDay, whole, as the license days and the enabled flags are. */
    DROP TABLE IF EXISTS #held;
    SELECT ld.DateKey, COUNT(*) AS Held, COUNT(en.UserKey) AS HeldEnabled,
           COUNT(CASE WHEN en.UserKey IS NOT NULL AND ad.UserKey IS NOT NULL THEN 1 END) AS AdoptedEnabled
    INTO #held
    FROM bi.FactLicensedDay AS ld
    LEFT JOIN bi.DimUser AS en ON en.UserKey = ld.UserKey AND en.AccountEnabled = 1
    LEFT JOIN dash.AdoptionDay AS ad ON ad.DateKey = ld.DateKey AND ad.UserKey = ld.UserKey
    GROUP BY ld.DateKey
    OPTION (RECOMPILE);
    BEGIN TRANSACTION;
    DELETE FROM dash.HeldDay;
    INSERT INTO dash.HeldDay (DateKey, Held, HeldEnabled, AdoptedEnabled) SELECT DateKey, Held, HeldEnabled, AdoptedEnabled FROM #held;
    COMMIT TRANSACTION;

    BEGIN TRANSACTION;
    IF @itemWeekFrom IS NULL AND @mayTruncate = 1
    BEGIN
        ALTER INDEX NCCI_DashUserItemWeek ON dash.UserItemWeek DISABLE;   -- as dash.UserItemDay's, written whole
        TRUNCATE TABLE dash.UserItemWeek;
    END;
    ELSE IF @itemWeekFrom IS NULL DELETE FROM dash.UserItemWeek;
    ELSE DELETE FROM dash.UserItemWeek WHERE WeekEnding >= @itemWeekFrom;
    INSERT INTO dash.UserItemWeek WITH (TABLOCK) (WeekEnding, UserKey, Kind, Item, ActiveDays, Interactions, Prompts, Resources, Web)
    SELECT WeekEnding, UserKey, Kind, Item, ActiveDays, Interactions, Prompts, Resources, Web FROM #itemweek;
    IF @itemWeekFrom IS NULL AND @mayTruncate = 1
        ALTER INDEX NCCI_DashUserItemWeek ON dash.UserItemWeek REBUILD;
    COMMIT TRANSACTION;

    BEGIN TRANSACTION;
    IF @mayTruncate = 1 TRUNCATE TABLE dash.SitePerson; ELSE DELETE FROM dash.SitePerson;
    INSERT INTO dash.SitePerson WITH (TABLOCK) (Kind, SiteKey, UserKey, LastKey, PrevKey, AsOfKey)
    SELECT Kind, SiteKey, UserKey, LastKey, PrevKey, @maxKey FROM #siteperson;
    COMMIT TRANSACTION;

    /* On one thread: loaded in parallel, the threads of this load deadlocked on each other every night at 160 million
       interactions, and the attempt cost five minutes before the load on one thread, which takes two. */
    BEGIN TRANSACTION;
    IF @mayTruncate = 1 TRUNCATE TABLE dash.UserItemPeriod; ELSE DELETE FROM dash.UserItemPeriod;
    INSERT INTO dash.UserItemPeriod WITH (TABLOCK) (EndKey, Days, Kind, Item, UserKey, ActiveDays, LastActiveKey, Interactions, Prompts, Resources, Web)
    SELECT EndKey, Days, Kind, Item, UserKey, ActiveDays, LastActiveKey, Interactions, Prompts, Resources, Web FROM #itemperiod
    OPTION (MAXDOP 1);
    COMMIT TRANSACTION;

    /* Loaded in parallel, which a columnstore takes a large load fastest by. Should SQL Server pick this load as a
       deadlock victim among its own threads, it is loaded again on one thread. */
    DECLARE @periodTry INT = 0;
    WHILE 1 = 1
    BEGIN
        BEGIN TRY
            BEGIN TRANSACTION;
            IF @mayTruncate = 1 TRUNCATE TABLE dash.CreditUsePeriod; ELSE DELETE FROM dash.CreditUsePeriod;
            IF @periodTry = 0
                INSERT INTO dash.CreditUsePeriod WITH (TABLOCK) (EndKey, Days, UserKey, AgentKey, I, A, B, BW, BA, R, M, Lic, AnyBilled)
                SELECT EndKey, Days, UserKey, AgentKey, I, A, B, BW, BA, R, M, Lic, AnyBilled FROM #creditperiod;
            ELSE
                INSERT INTO dash.CreditUsePeriod WITH (TABLOCK) (EndKey, Days, UserKey, AgentKey, I, A, B, BW, BA, R, M, Lic, AnyBilled)
                SELECT EndKey, Days, UserKey, AgentKey, I, A, B, BW, BA, R, M, Lic, AnyBilled FROM #creditperiod
                OPTION (MAXDOP 1);
            COMMIT TRANSACTION;
            BREAK;
        END TRY
        BEGIN CATCH
            IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
            IF ERROR_NUMBER() <> 1205 OR @periodTry > 0 THROW;
            SET @periodTry = 1;
            RAISERROR('  The load of dash.CreditUsePeriod was chosen as a deadlock victim: loading it again on one thread.', 0, 1) WITH NOWAIT;
        END CATCH;
    END;

    /* The totals of the resources read, in a procedure of their own above: given the first day this run rewrote (NULL:
       every day) and the last two days the period totals end on. */
    DECLARE @prevKey INT = (SELECT MAX(DateKey) FROM dash.UserDay WHERE DateKey < @maxKey);
    IF OBJECT_ID(N'dash.usp_RefreshResourceTotals', N'P') IS NOT NULL
        EXEC dash.usp_RefreshResourceTotals @FromKey = @itemFrom, @MaxKey = @maxKey, @PrevKey = @prevKey, @MinKey = @minKey;

    DECLARE @ends NVARCHAR(40) = CONCAT(@maxKey, N',', (SELECT MAX(DateKey) FROM dash.UserDay WHERE DateKey < @maxKey));
    MERGE dash.Setting AS t
    USING (SELECT 'DashTotalsEnds' AS Name, @ends AS Value) AS s ON t.Name = s.Name
    WHEN MATCHED THEN UPDATE SET Value = s.Value, UpdatedBy = N'dash.usp_RefreshDashboard', UpdatedUtc = SYSUTCDATETIME()
    WHEN NOT MATCHED THEN INSERT (Name, Value, Description, UpdatedBy)
        VALUES (s.Name, s.Value, N'The last days the dashboard''s period totals end on. Written by each refresh once they are built.', N'dash.usp_RefreshDashboard');

    /* ---- 4. The columnstores over what this run wrote ------------------------ */

    /* Rows written to a table with a columnstore beside it wait in a delta store, read row by row, until a million have
       gathered: the newest days, the ones the 7- to 30-day pages read. Compressing them is online and takes seconds,
       and is done before this run is recorded, so the pages built ahead after it read them compressed. It needs ALTER
       on the tables: a refresh run by an account without it leaves them for the next. */
    IF @mayTruncate = 1
    BEGIN
        ALTER INDEX NCCI_DashUserDay ON dash.UserDay REORGANIZE WITH (COMPRESS_ALL_ROW_GROUPS = ON);
        ALTER INDEX NCCI_DashResourceDay ON dash.ResourceDay REORGANIZE WITH (COMPRESS_ALL_ROW_GROUPS = ON);
        ALTER INDEX NCCI_DashUserWeek ON dash.UserWeek REORGANIZE WITH (COMPRESS_ALL_ROW_GROUPS = ON);
        ALTER INDEX NCCI_DashAdoptionDay ON dash.AdoptionDay REORGANIZE WITH (COMPRESS_ALL_ROW_GROUPS = ON);
        ALTER INDEX NCCI_DashUserItemDay ON dash.UserItemDay REORGANIZE WITH (COMPRESS_ALL_ROW_GROUPS = ON);
        ALTER INDEX NCCI_DashUserItemWeek ON dash.UserItemWeek REORGANIZE WITH (COMPRESS_ALL_ROW_GROUPS = ON);
        ALTER INDEX CCI_DashUserItemPeriod ON dash.UserItemPeriod REORGANIZE WITH (COMPRESS_ALL_ROW_GROUPS = ON);
        ALTER INDEX NCCI_DashCreditUseDay ON dash.CreditUseDay REORGANIZE WITH (COMPRESS_ALL_ROW_GROUPS = ON);
        ALTER INDEX CCI_DashCreditUsePeriod ON dash.CreditUsePeriod REORGANIZE WITH (COMPRESS_ALL_ROW_GROUPS = ON);
    END;

    /* The month's money saved, in the saving ledger (Create-CopilotOperationsSchema.sql, installed after this file). */
    IF OBJECT_ID(N'dash.usp_RefreshSavingLedger', N'P') IS NOT NULL
        EXEC dash.usp_RefreshSavingLedger;

    /* Every day rolled up under the blocked-resource rule the facts follow: no full rollup is owed for it. */
    IF @fromKey IS NULL AND @blockedRule IS NOT NULL
        MERGE dash.Setting AS t
        USING (SELECT 'DashBlockedRule' AS Name, @blockedRule AS Value) AS s ON t.Name = s.Name
        WHEN MATCHED AND t.Value <> s.Value THEN UPDATE SET Value = s.Value, UpdatedBy = N'dash.usp_RefreshDashboard', UpdatedUtc = SYSUTCDATETIME()
        WHEN NOT MATCHED THEN INSERT (Name, Value, Description, UpdatedBy)
            VALUES (s.Name, s.Value, N'The blocked-resource rule every day was last rolled up under. Written by each full refresh: a new rule rolls up every day once.', N'dash.usp_RefreshDashboard');

    INSERT INTO dash.RefreshRun (StartedUtc, EndedUtc, SinceUtc, FromDateKey, People, ClosureRows, UserDayRows, BiRunId)
    VALUES (@started, SYSUTCDATETIME(), @SinceUtc, @fromKey, @people, @closure, @dayRows, @biRun);

    SET @msg = CONCAT(N'Dashboard refreshed', CASE WHEN @fromKey IS NULL THEN N' (every day)' ELSE CONCAT(N' from ', @fromKey) END,
                      N': ', FORMAT(@people, 'N0'), N' people, ', FORMAT(@closure, 'N0'), N' org pairs, ',
                      FORMAT(@dayRows, 'N0'), N' person-days written.',
                      CASE WHEN @top IS NULL THEN N' No top of the organization: none is set, and no one person has half the directory under them, so nobody sees the whole organization by level.'
                           WHEN @detected = @top AND NOT EXISTS (SELECT 1 FROM dash.Setting WHERE Name = 'OrgTopUpn' AND NULLIF(LTRIM(RTRIM(Value)), N'') IS NOT NULL)
                                THEN CONCAT(N' Top of the organization, from the org chart: ', @top, N'.')
                           ELSE N'' END);
    RAISERROR(@msg, 0, 1) WITH NOWAIT;
END;
GO

/*
    Older role grants as section grants, where that is exactly the same access.

    Before sections were granted, a person or group was given a role (Adoption, Licensing, Security, Compliance, Agents,
    Enablement, Platforms): it opens its own sections with their lists that name people, for the holder's own team or,
    with OrgWide, the whole organization. A section grant with named people says the same in one row, which is what
    Admin > Access now writes. This procedure rewrites a holder's older roles as its section grant only where nothing
    changes for anyone the grant reaches: the same sections, the same scope, the same named lists. Anything else is left
    as it is and listed in dash.RoleConversion with the reason; the dashboard keeps reading the older roles, so what is
    left works as before. The same for an access profile's roles.

    Safe to run again: a holder already converted has no older role left, and the list of what was left is rewritten.
    @WhatIf = 1 changes nothing and returns what a run would do. Install-CopilotAudit.ps1 -Dashboard runs it.
*/
CREATE OR ALTER PROCEDURE dash.usp_ConvertOlderRoles @WhatIf BIT = 0
AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    /* The menu's sections in the menu's order, each with the role its named lists need (Sections.cs in the dashboard).
       An older role's own sections are the ones that need it: Licensing has two. */
    DECLARE @sec TABLE (Ord INT NOT NULL PRIMARY KEY, SectionKey VARCHAR(32) NOT NULL, NamedRole VARCHAR(32) NULL);
    INSERT INTO @sec VALUES (1, 'leadership', NULL), (2, 'adoption', 'Adoption'), (3, 'licensing', 'Licensing'), (4, 'security', 'Security'),
        (5, 'compliance', 'Compliance'), (6, 'agents', 'Agents'), (7, 'agent-onboarding', NULL), (8, 'enablement', 'Enablement'), (9, 'forecasting', 'Licensing'),
        (10, 'regions', NULL), (11, 'people', NULL), (12, 'app-owners', NULL), (13, 'governance', NULL), (14, 'platforms', 'Platforms'), (15, 'adhoc', 'AdhocReporting'),
        (16, 'weekly-report', NULL), (17, 'wb-ownership', NULL), (18, 'wb-registry', NULL);
    DECLARE @old TABLE (Role VARCHAR(32) NOT NULL PRIMARY KEY);
    INSERT INTO @old VALUES ('Adoption'), ('Licensing'), ('Security'), ('Compliance'), ('Agents'), ('Enablement'), ('Platforms');

    /* Every older role row and every Sections row, of grants (Holder = the principal) and of profiles (Holder = the id).
       A Sections row's keys as ",a,b," in lower case without spaces, to look a key up in. */
    /* A temporary table's text takes tempdb's collation unless told otherwise: this database's, so it compares with the grants. */
    CREATE TABLE #row (Kind VARCHAR(8) COLLATE DATABASE_DEFAULT NOT NULL, Holder NVARCHAR(256) COLLATE DATABASE_DEFAULT NOT NULL,
                       Role VARCHAR(32) COLLATE DATABASE_DEFAULT NOT NULL, OrgWide BIT NOT NULL,
                       NamedPeople BIT NOT NULL, Stored NVARCHAR(1010) COLLATE DATABASE_DEFAULT NULL);
    INSERT INTO #row
    SELECT 'Grant', g.Principal, g.Role, g.OrgWide, g.NamedPeople, N',' + REPLACE(LOWER(ISNULL(g.Sections, N'')), N' ', N'') + N','
    FROM dash.RoleGrant AS g WHERE g.Role = 'Sections' OR g.Role IN (SELECT Role FROM @old);
    IF OBJECT_ID(N'dash.AccessProfileRole', N'U') IS NOT NULL AND COL_LENGTH(N'dash.AccessProfileRole', N'Sections') IS NOT NULL
        INSERT INTO #row
        SELECT 'Profile', CAST(r.ProfileId AS NVARCHAR(20)), r.Role, r.OrgWide, r.NamedPeople, N',' + REPLACE(LOWER(ISNULL(r.Sections, N'')), N' ', N'') + N','
        FROM dash.AccessProfileRole AS r WHERE r.Role = 'Sections' OR r.Role IN (SELECT Role FROM @old);

    /* One row per holder of an older role: its roles' scope, and its Sections row if it has one. */
    SELECT o.Kind, o.Holder,
           MIN(CAST(o.OrgWide AS INT)) AS Wide, MAX(CAST(o.OrgWide AS INT)) AS MaxWide,
           CAST(MAX(CASE WHEN s.Holder IS NULL THEN 0 ELSE 1 END) AS BIT) AS HasRow,
           MAX(ISNULL(s.Stored, N'')) AS Stored, MAX(ISNULL(CAST(s.OrgWide AS INT), 0)) AS RowWide, MAX(ISNULL(CAST(s.NamedPeople AS INT), 0)) AS RowNamed,
           CAST(NULL AS NVARCHAR(300)) AS Reason, CAST(NULL AS NVARCHAR(1000)) AS Merged, CAST(NULL AS VARCHAR(200)) AS Roles
    INTO #h
    FROM #row AS o LEFT JOIN #row AS s ON s.Kind = o.Kind AND s.Holder = o.Holder AND s.Role = 'Sections'
    WHERE o.Role <> 'Sections' GROUP BY o.Kind, o.Holder;

    UPDATE h SET Roles = STUFF((SELECT ',' + r.Role FROM #row AS r WHERE r.Kind = h.Kind AND r.Holder = h.Holder AND r.Role <> 'Sections' ORDER BY r.Role FOR XML PATH('')), 1, 1, '')
    FROM #h AS h;

    /* The sections each holder would have: those of its Sections row, and each older role's own. */
    SELECT h.Kind, h.Holder, s.Ord, s.SectionKey, s.NamedRole,
           CAST(CASE WHEN h.Stored LIKE N'%,' + s.SectionKey + N',%' THEN 1 ELSE 0 END AS BIT) AS InRow,
           CAST(CASE WHEN EXISTS (SELECT 1 FROM #row AS r WHERE r.Kind = h.Kind AND r.Holder = h.Holder AND r.Role = s.NamedRole AND r.Role <> 'Sections') THEN 1 ELSE 0 END AS BIT) AS FromRole
    INTO #k FROM #h AS h CROSS JOIN @sec AS s;
    DELETE FROM #k WHERE InRow = 0 AND FromRole = 0;

    /* Left as it is, with the first reason that applies. One section grant has one scope and one named-people switch. */
    UPDATE h SET Reason = CASE
        WHEN h.Wide <> h.MaxWide
            THEN N'Some of its older roles are for the whole organization and some are not; one section grant has one scope.'
        WHEN h.HasRow = 1 AND LEN(h.Stored) > 2
             AND LEN(h.Stored) - 2 <> ISNULL((SELECT SUM(LEN(k.SectionKey)) + COUNT(*) - 1 FROM #k AS k WHERE k.Kind = h.Kind AND k.Holder = h.Holder AND k.InRow = 1), -1)
            THEN N'Its section grant is stored in a form this step does not rewrite; save it once in Admin > Access.'
        WHEN EXISTS (SELECT 1 FROM #k AS k WHERE k.Kind = h.Kind AND k.Holder = h.Holder AND k.InRow = 1) AND h.RowWide <> h.Wide
            THEN N'Its section grant and its older roles differ on whole organization; one section grant has one scope.'
        WHEN h.RowNamed = 0 AND EXISTS (SELECT 1 FROM #k AS k WHERE k.Kind = h.Kind AND k.Holder = h.Holder AND k.InRow = 1 AND k.FromRole = 0 AND k.NamedRole IS NOT NULL)
            THEN N'Its section grant shows no named people; merged with the older roles it would show them in more sections.'
        END
    FROM #h AS h;
    UPDATE h SET Merged = STUFF((SELECT ',' + k.SectionKey FROM #k AS k WHERE k.Kind = h.Kind AND k.Holder = h.Holder ORDER BY k.Ord FOR XML PATH('')), 1, 1, '')
    FROM #h AS h WHERE h.Reason IS NULL;

    DECLARE @converted INT = (SELECT COUNT(*) FROM #h WHERE Reason IS NULL), @left INT = (SELECT COUNT(*) FROM #h WHERE Reason IS NOT NULL);

    IF @WhatIf = 1
    BEGIN
        SELECT h.Kind, CASE WHEN h.Kind = 'Profile' THEN ISNULL((SELECT p.Name FROM dash.AccessProfile AS p WHERE p.ProfileId = TRY_CAST(h.Holder AS INT)), h.Holder) ELSE h.Holder END AS Holder,
               h.Roles, CASE WHEN h.Reason IS NULL THEN 'Convert' ELSE 'Leave' END AS Outcome, h.Reason, h.Merged AS Sections
        FROM #h AS h ORDER BY h.Kind, Holder;
        RETURN;
    END;

    BEGIN TRANSACTION;
    /* Grants: the Sections row takes the merged sections with named people (a principal without one has its first older
       row become it, keeping who granted it and when); the older rows go. */
    UPDATE g SET Sections = h.Merged, NamedPeople = 1, OrgWide = h.Wide
    FROM dash.RoleGrant AS g JOIN #h AS h ON h.Kind = 'Grant' AND h.Holder = g.Principal AND h.Reason IS NULL AND h.HasRow = 1 WHERE g.Role = 'Sections';
    UPDATE g SET Role = 'Sections', Sections = h.Merged, NamedPeople = 1, Pages = NULL
    FROM dash.RoleGrant AS g JOIN #h AS h ON h.Kind = 'Grant' AND h.Holder = g.Principal AND h.Reason IS NULL AND h.HasRow = 0
    WHERE g.GrantId = (SELECT MIN(x.GrantId) FROM dash.RoleGrant AS x WHERE x.Principal = g.Principal AND x.Role IN (SELECT Role FROM @old));
    DELETE g FROM dash.RoleGrant AS g JOIN #h AS h ON h.Kind = 'Grant' AND h.Holder = g.Principal AND h.Reason IS NULL WHERE g.Role IN (SELECT Role FROM @old);

    /* Profiles, the same way. */
    IF EXISTS (SELECT 1 FROM #h WHERE Kind = 'Profile' AND Reason IS NULL)
    BEGIN
        UPDATE r SET Sections = h.Merged, NamedPeople = 1, OrgWide = h.Wide
        FROM dash.AccessProfileRole AS r JOIN #h AS h ON h.Kind = 'Profile' AND h.Holder = CAST(r.ProfileId AS NVARCHAR(20)) AND h.Reason IS NULL AND h.HasRow = 1 WHERE r.Role = 'Sections';
        UPDATE r SET Role = 'Sections', Sections = h.Merged, NamedPeople = 1, Pages = NULL
        FROM dash.AccessProfileRole AS r JOIN #h AS h ON h.Kind = 'Profile' AND h.Holder = CAST(r.ProfileId AS NVARCHAR(20)) AND h.Reason IS NULL AND h.HasRow = 0
        WHERE r.Role = (SELECT MIN(x.Role) FROM dash.AccessProfileRole AS x WHERE x.ProfileId = r.ProfileId AND x.Role IN (SELECT Role FROM @old));
        DELETE r FROM dash.AccessProfileRole AS r JOIN #h AS h ON h.Kind = 'Profile' AND h.Holder = CAST(r.ProfileId AS NVARCHAR(20)) AND h.Reason IS NULL WHERE r.Role IN (SELECT Role FROM @old);
    END;

    /* What was done, kept; what was left is the list as it stands now, so a second run repeats nothing. */
    DELETE FROM dash.RoleConversion WHERE Outcome = 'Left';
    INSERT INTO dash.RoleConversion (Kind, Holder, Roles, Outcome, Reason, Sections)
    SELECT h.Kind, CASE WHEN h.Kind = 'Profile' THEN ISNULL((SELECT p.Name FROM dash.AccessProfile AS p WHERE p.ProfileId = TRY_CAST(h.Holder AS INT)), h.Holder) ELSE h.Holder END,
           h.Roles, CASE WHEN h.Reason IS NULL THEN 'Converted' ELSE 'Left' END, h.Reason, h.Merged
    FROM #h AS h;

    DECLARE @msg NVARCHAR(400) = CONCAT(N'Older roles: ', @converted, N' converted to section grants with exactly the same access, ', @left,
        N' left as they are', CASE WHEN @left > 0 THEN N' (each with its reason on Admin > Access, and in dash.RoleConversion)' ELSE N'' END, N'.');
    /* A change to who holds what is in the audit log, as one made on the page is. */
    IF @converted > 0 AND OBJECT_ID(N'dash.AuditLog', N'U') IS NOT NULL
        INSERT INTO dash.AuditLog (Viewer, Kind, Page, Detail) VALUES (LEFT(SUSER_SNAME(), 256), 'Admin', N'/admin/access', LEFT(N'dash.usp_ConvertOlderRoles. ' + @msg, 2000));
    COMMIT TRANSACTION;

    RAISERROR(@msg, 0, 1) WITH NOWAIT;
    SELECT @converted AS Converted, @left AS LeftAsTheyAre;
END;
GO
