/*
    Fix-DuplicateRecords.sql - finds records stored more than once in audit.CopilotAudit, and removes the extra copies.

    Why: the refresh after a load stops at "Flattening records..." with
      "The MERGE statement attempted to UPDATE or DELETE the same row more than once"
    when one RecordId is in audit.CopilotAudit twice. Every refresh over those days then fails the same way.

    How to run: open in SSMS, pick the AUDIT database, press F5. (A release asset as .sql.txt: rename to .sql first if SSMS does not open .txt files.)
      1. First as it is (@Remove = 0): a report only, nothing changes.
      2. Then, with no load, nightly or CSV import running, set @Remove = 1 and press F5 again. It keeps one copy of
         each record (they are the same record) in audit.CopilotAudit and in audit.CopilotInteraction, in one
         transaction, under the same lock a merge takes, so it waits for a merge that is running.
      3. Run the nightly run again by hand (.\Invoke-CopilotPipeline.ps1): the refresh it owes, from the first day
         of the failed one, runs on its own.

    The report's "where the copies came from" tells how they got there: a load (LoadId), a CSV import (CsvImportId)
    or the backfill (both NULL). Send it with any question.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @Remove BIT = 0;   -- 1: remove the extra copies (after reading the report)

IF OBJECT_ID(N'audit.CopilotAudit', N'U') IS NULL
BEGIN
    SELECT 'audit.CopilotAudit not found: pick the audit database and run again.' AS note;
    RETURN;
END;

/* ---- 1. The RecordIds stored more than once ----------------------------------------------------- */

DROP TABLE IF EXISTS #dup;
SELECT RecordId, COUNT_BIG(*) AS Copies
INTO #dup
FROM audit.CopilotAudit
GROUP BY RecordId
HAVING COUNT_BIG(*) > 1;
CREATE CLUSTERED INDEX CIX_dup ON #dup (RecordId);

DROP TABLE IF EXISTS #rows;
SELECT a.RecordId, a.CreatedDateTime, a.LoadId, a.CsvImportId, a.WindowId,
       CONVERT(VARCHAR(64), a.RecordId COLLATE Latin1_General_BIN2) AS ExactId
INTO #rows
FROM audit.CopilotAudit AS a
WHERE a.RecordId IN (SELECT RecordId FROM #dup);

SELECT COUNT_BIG(*)                          AS records_stored_twice_or_more,
       ISNULL(SUM(Copies - 1), 0)            AS extra_copies,
       (SELECT MIN(CreatedDateTime) FROM #rows) AS earliest_utc,
       (SELECT MAX(CreatedDateTime) FROM #rows) AS latest_utc
FROM #dup;

-- Where the copies came from
SELECT CASE WHEN LoadId IS NOT NULL THEN CONCAT('load ', LoadId)
            WHEN CsvImportId IS NOT NULL THEN CONCAT('CSV import ', CsvImportId)
            ELSE 'backfill' END                AS came_from,
       COUNT_BIG(*)                            AS rows,
       MIN(CreatedDateTime)                    AS earliest_utc,
       MAX(CreatedDateTime)                    AS latest_utc
FROM #rows
GROUP BY CASE WHEN LoadId IS NOT NULL THEN CONCAT('load ', LoadId)
              WHEN CsvImportId IS NOT NULL THEN CONCAT('CSV import ', CsvImportId)
              ELSE 'backfill' END
ORDER BY rows DESC;

-- How the copies differ: the time stored, or the RecordId's letter case
SELECT SUM(CASE WHEN Times > 1 THEN 1 ELSE 0 END) AS copies_with_different_times,
       SUM(CASE WHEN Ids   > 1 THEN 1 ELSE 0 END) AS ids_differing_in_letter_case
FROM (SELECT RecordId, COUNT(DISTINCT CreatedDateTime) AS Times, COUNT(DISTINCT ExactId) AS Ids
      FROM #rows GROUP BY RecordId) AS x;

-- A sample
SELECT TOP (20) RecordId, ExactId, CreatedDateTime, LoadId, CsvImportId, WindowId
FROM #rows
ORDER BY RecordId, CreatedDateTime;

-- The same in the shredded table
IF OBJECT_ID(N'audit.CopilotInteraction', N'U') IS NOT NULL
    SELECT COUNT_BIG(*) AS interaction_rows_stored_twice_or_more
    FROM (SELECT RecordId FROM audit.CopilotInteraction
          WHERE RecordId IN (SELECT RecordId FROM #dup)
          GROUP BY RecordId HAVING COUNT_BIG(*) > 1) AS x;

/* ---- 2. Remove the extra copies (@Remove = 1) --------------------------------------------------- */

IF @Remove = 0
BEGIN
    SELECT 'Report only: nothing was changed. Set @Remove = 1 to keep one copy of each record.' AS note;
    RETURN;
END;
IF NOT EXISTS (SELECT 1 FROM #dup)
BEGIN
    SELECT 'No record is stored twice: nothing to remove.' AS note;
    RETURN;
END;

DECLARE @lock INT, @auditRemoved BIGINT = 0, @interRemoved BIGINT = 0;
BEGIN TRANSACTION;
EXEC @lock = sys.sp_getapplock @Resource = N'audit.CopilotAudit:append', @LockMode = N'Exclusive',
                               @LockOwner = N'Transaction', @LockTimeout = -1;
IF @lock < 0
BEGIN
    ROLLBACK TRANSACTION;
    RAISERROR('The merge lock was not granted (%d). Run again when no load or import is running.', 16, 1, @lock);
    RETURN;
END;

/* One copy kept: the earliest source (backfill, then the lowest load or import), then the latest window. */
WITH d AS
(
    SELECT ROW_NUMBER() OVER (PARTITION BY a.RecordId
                              ORDER BY CASE WHEN a.LoadId IS NULL AND a.CsvImportId IS NULL THEN 0 ELSE 1 END,
                                       ISNULL(a.LoadId, 2147483647), ISNULL(a.CsvImportId, 2147483647), a.WindowId DESC) AS rn
    FROM audit.CopilotAudit AS a
    WHERE a.RecordId IN (SELECT RecordId FROM #dup)
)
DELETE FROM d WHERE rn > 1;
SET @auditRemoved = @@ROWCOUNT;

IF OBJECT_ID(N'audit.CopilotInteraction', N'U') IS NOT NULL
BEGIN
    WITH d AS
    (
        SELECT ROW_NUMBER() OVER (PARTITION BY i.RecordId ORDER BY i.CreatedDateTime) AS rn
        FROM audit.CopilotInteraction AS i
        WHERE i.RecordId IN (SELECT RecordId FROM #dup)
    )
    DELETE FROM d WHERE rn > 1;
    SET @interRemoved = @@ROWCOUNT;
END;

COMMIT TRANSACTION;

SELECT @auditRemoved AS removed_from_CopilotAudit, @interRemoved AS removed_from_CopilotInteraction,
       'Done. Now run .\Invoke-CopilotPipeline.ps1 by hand: it makes up the refresh that failed.' AS next_step;
