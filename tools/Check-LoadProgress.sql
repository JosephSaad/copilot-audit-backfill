/*
    Check-LoadProgress.sql - what a running load or reload is doing right now.

    Read-only: safe to run while Invoke-CopilotAuditBackfill.ps1 -Incremental (or the nightly run,
    or -ReloadFromUtc) is running. Open it in SSMS, pick the AUDIT database, press F5.
    (A release asset as .sql.txt: rename to .sql first if SSMS does not open .txt files.)

    Part A needs only read access to the audit database:
      1. Merge: is audit.usp_MergeCopilotLoad holding its lock right now?
      2. The latest loads: MergedUtc filled = merged; DerivedRefreshedUtc filled = refresh finished too.
      3. The latest bi and dashboard refreshes that FINISHED (a row is written when each one ends).
    The load's log file shows each refresh step as it starts: Flattening records..., Shredding...,
    Rebuilding sessions..., then the bi and dashboard refreshes, then "Incremental load N complete".

    Part B needs VIEW SERVER PERFORMANCE STATE (SQL Server 2022) or VIEW SERVER STATE (older).
    Without it, Part B is skipped with a note; a DBA can run this file for you, or grant it.
      4. Requests running in user databases: the statement in progress, minutes, waits, blocking.
         - SELECT ... INTO #cand, CREATE CLUSTERED INDEX CIX_cand, DELETE c FROM #cand,
           INSERT INTO audit.CopilotAudit   -> still merging
         - a bi.* or dash.* procedure      -> merge done, the derived tables are being refreshed
         - blocking_session_id not 0      -> another session holds it up (the nightly, Power BI, a query)
         - PAGEIOLATCH_* / IO_COMPLETION  -> working, limited by disk speed (normal on large loads)
      5. tempdb space used per session, and tempdb's size and free space.
*/
SET NOCOUNT ON;

/* ===== Part A ===================================================================== */

IF OBJECT_ID(N'audit.CopilotLoad', N'U') IS NULL
BEGIN
    SELECT 'audit.CopilotLoad not found: pick the audit database and run again.' AS note;
    RETURN;
END;

-- 1. The merge lock (taken for the whole merge, released when it commits)
SELECT CASE APPLOCK_TEST(N'public', N'audit.CopilotAudit:append', N'Exclusive', N'Session')
            WHEN 0 THEN 'A merge (or a CSV import) is running now: it holds the merge lock.'
            ELSE        'No merge is running now.' END AS merge_now;

-- 2. The latest loads
SELECT TOP (5) LoadId, RangeStartUtc, RangeEndUtc, DownloadedUtc, MergedUtc, DerivedRefreshedUtc,
       RowsStaged, RowsAdded, RowsAlreadyLoaded
FROM audit.CopilotLoad
ORDER BY LoadId DESC;

-- 3. The latest finished refreshes
IF OBJECT_ID(N'bi.RefreshRun', N'U') IS NOT NULL
    EXEC (N'SELECT TOP (3) ''bi'' AS refresh, RunId, StartedUtc, EndedUtc, SinceUtc,
                 DATEDIFF(MINUTE, StartedUtc, EndedUtc) AS minutes, InteractionRows
          FROM bi.RefreshRun ORDER BY RunId DESC;');
IF OBJECT_ID(N'dash.RefreshRun', N'U') IS NOT NULL
    EXEC (N'SELECT TOP (3) ''dashboard'' AS refresh, RunId, StartedUtc, EndedUtc, SinceUtc,
                 DATEDIFF(MINUTE, StartedUtc, EndedUtc) AS minutes, UserDayRows
          FROM dash.RefreshRun ORDER BY RunId DESC;');

/* ===== Part B ===================================================================== */

IF COALESCE(HAS_PERMS_BY_NAME(NULL, NULL, N'VIEW SERVER PERFORMANCE STATE'), 0) = 0
   AND COALESCE(HAS_PERMS_BY_NAME(NULL, NULL, N'VIEW SERVER STATE'), 0) = 0
BEGIN
    SELECT 'Part B skipped: your login lacks VIEW SERVER PERFORMANCE STATE (or VIEW SERVER STATE). Parts 1 to 3 above and the load''s log file still show where it is.' AS note;
    RETURN;
END;

-- 4. What is running
EXEC (N'
SELECT r.session_id,
       DB_NAME(r.database_id)                 AS db,
       r.status,
       r.command,
       r.total_elapsed_time / 60000           AS minutes,
       r.wait_type,
       r.wait_time / 1000                     AS wait_seconds,
       r.blocking_session_id,
       r.percent_complete,
       s.program_name,
       SUBSTRING(t.text, r.statement_start_offset / 2 + 1,
                 (CASE r.statement_end_offset WHEN -1 THEN DATALENGTH(t.text)
                  ELSE r.statement_end_offset END - r.statement_start_offset) / 2 + 1) AS running_now,
       OBJECT_NAME(t.objectid, t.dbid)        AS in_procedure
FROM sys.dm_exec_requests AS r
JOIN sys.dm_exec_sessions AS s ON s.session_id = r.session_id
CROSS APPLY sys.dm_exec_sql_text(r.sql_handle) AS t
WHERE r.session_id <> @@SPID
  AND r.database_id > 4
ORDER BY r.total_elapsed_time DESC;');

-- 5. tempdb space in use per session (GB), then tempdb's size and free space
EXEC (N'
SELECT u.session_id,
       CAST((SUM(u.user_objects_alloc_page_count - u.user_objects_dealloc_page_count)
           + SUM(u.internal_objects_alloc_page_count - u.internal_objects_dealloc_page_count)) * 8 / 1048576.0 AS DECIMAL(10, 1)) AS tempdb_gb
FROM sys.dm_db_task_space_usage AS u
WHERE u.session_id <> @@SPID
GROUP BY u.session_id
HAVING SUM(u.user_objects_alloc_page_count) + SUM(u.internal_objects_alloc_page_count) > 0
ORDER BY tempdb_gb DESC;

SELECT CAST(SUM(u.total_page_count) * 8 / 1048576.0 AS DECIMAL(10, 1))             AS tempdb_size_gb,
       CAST(SUM(u.unallocated_extent_page_count) * 8 / 1048576.0 AS DECIMAL(10, 1)) AS tempdb_free_gb
FROM tempdb.sys.dm_db_file_space_usage AS u;');
