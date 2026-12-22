/*
    Copilot audit backfill - the weekly Copilot report
    ------------------------------------------------------------------------
    Creates, in the Copilot database:

      audit.WeeklyReportSend       one row per week the report was sent (or
                                   tried): what Send-CopilotWeeklyReport.ps1
                                   uses to send each week once, and to catch
                                   up after a missed Tuesday.
      audit.WeeklyReportSnapshot   the figures of each week as they were
                                   emailed, for the dashboard's Weekly report.
      bi.usp_WeeklyCopilotReport   the figures for one Saturday-to-Friday week
                                   and the weeks before it.

    Install-CopilotAudit.ps1 runs it (3.1.2). Re-runnable: the tables are created
    only if missing, the procedure replaced.

    From 3.1.3 the report is the eight figures of a week (Saturday 00:00 to
    Friday 23:59:59.9999 in the reporting time zone, the days bi.Calendar and
    every report use), in two columns:
      With a license     use made with a Copilot license at the time
                         (LicenseStatusKey = 1); the M365 columns.
      Without a license  use made without one (Not licensed, and Unknown: a
                         license the history could not place); the Chat columns.
    People are counted only while their AD account is enabled (bi.DimUser
    AccountEnabled = 1), unless @GroupCount is 'All': accounts since disabled
    and people who have left are not among People given Copilot or Active
    users. What they did always counts: interactions and security flags are
    every interaction of the week.

      People given Copilot     the members of the AD group named for each
                               column (CopilotLicenseGroup, CopilotChatGroup
                               in copilot-audit.settings.psd1), as the nightly
                               AD load counted them on the last day it ran in
                               the week (audit.ReportGroupDay): enabled
                               accounts only, or every member, disabled
                               included, as @GroupCount says. NULL for a week
                               before the groups were counted.
      Active users             people who used Copilot in the week, with a
                               license or without one: with an account
                               enabled today, or everyone, as @GroupCount
                               says.
      Interactions             one per Copilot audit record,
                               whoever made it.
      Security flags           one per flag: jailbreak attempts, plus prompt
                               injections (XPIA) in content Copilot read, plus
                               resources a Purview policy blocked (an outcome
                               other than None), each an interaction with the
                               flag: an interaction with two flags counts two.
                               The dashboard's Security signals, its three
                               counts added, whoever made them. A resource that
                               only failed to load is not counted.
    Someone licensed part-way through a week can be active in both columns;
    each interaction is in one only.

    @GroupCount (3.1.3): which people the two people rows count. 'Enabled':
    People given Copilot counts the groups' enabled accounts and Active users people
    whose account is enabled today. 'All': every member and everyone who used
    Copilot, disabled accounts and people who have left included. NULL takes the dashboard's
    setting WeeklyReportGroupCount (Admin › Alerts and digests), or 'Enabled'
    when there is none.

    @ChatEnabled is read no more (3.1.3): People given Copilot comes from the groups.
    It is kept so a caller that passes it still runs.

    Result sets:
      1. The week: WeekStart, WeekEnding, WeekLabel, DataThrough (last day
         with data), DataComplete (data reaches the Monday after the week, so
         records Purview delivers late are in), GroupsCounted (the day the
         groups' count was taken, or NULL), GroupCount ('Enabled' or 'All',
         the count used), M365Group and ChatGroup (the groups' names that
         day, or NULL), M365Estimated (1: the week is before the groups were
         first counted, and People given Copilot with a license is the license
         holders on its last day), GroupsFirstCounted, ReportingTimeZone,
         and the
         footnote's two counts: M365OutsideGroup (people who used Copilot with
         a license in the week but are not in the license group now) and
         ChatOutsideGroup (people who used it without one and are not in the
         Chat group now); NULL when that group's members were not recorded.
      2. The table: Metric, WeekM365, WeekChat.
      3. The weeks: one row per week, oldest first, ending with this one;
         WeekLabel is the Saturday it starts (M/d), WeekRange both ends;
         M365Estimated as above, for each week.

    Requires SQL Server 2016+ (AT TIME ZONE).
*/
SET NOCOUNT ON;
GO

IF OBJECT_ID(N'audit.WeeklyReportSend', N'U') IS NULL
    CREATE TABLE audit.WeeklyReportSend
    (
        WeekEnding   DATE           NOT NULL CONSTRAINT PK_WeeklyReportSend PRIMARY KEY,
        Status       VARCHAR(16)    NOT NULL,   -- Sent, Failed
        Attempts     INT            NOT NULL CONSTRAINT DF_WeeklyReportSend_Attempts DEFAULT (0),
        FirstTryUtc  DATETIME2(0)   NOT NULL CONSTRAINT DF_WeeklyReportSend_First DEFAULT (SYSUTCDATETIME()),
        LastTryUtc   DATETIME2(0)   NOT NULL CONSTRAINT DF_WeeklyReportSend_Last DEFAULT (SYSUTCDATETIME()),
        SentUtc      DATETIME2(0)   NULL,
        Recipients   NVARCHAR(4000) NULL,
        DataComplete BIT            NULL,
        Detail       NVARCHAR(4000) NULL,
        GroupCount   VARCHAR(8)     NULL,       -- Enabled, All: how the send counted the people rows
        Scheduled    BIT            NULL,       -- 1: the scheduled task's run (-Scheduled); 0: a run by hand
        ResentUtc    DATETIME2(0)   NULL        -- the last -Force resend of a week already sent
    );
GO

/* How each send counted the people rows (Enabled, or All with -IncludeDisabled or the dashboard's setting), written on
   every try, so the dashboard works out a week no copy was kept of the way the emails go. NULL before it was recorded;
   -ImportKept fills it for an emailed week from the words of the workbook or the email its send left. */
IF COL_LENGTH(N'audit.WeeklyReportSend', N'GroupCount') IS NULL
    ALTER TABLE audit.WeeklyReportSend ADD GroupCount VARCHAR(8) NULL;
/* The send of record is the week's first send recorded as Sent, the scheduled one: whether it was the scheduled
   task's run, and when a -Force resend last went, which leaves SentUtc, Recipients and the kept copy as they were. */
IF COL_LENGTH(N'audit.WeeklyReportSend', N'Scheduled') IS NULL
    ALTER TABLE audit.WeeklyReportSend ADD Scheduled BIT NULL;
IF COL_LENGTH(N'audit.WeeklyReportSend', N'ResentUtc') IS NULL
    ALTER TABLE audit.WeeklyReportSend ADD ResentUtc DATETIME2(0) NULL;
GO

/*
    audit.WeeklyReportSnapshot: the figures of each week as they were emailed. Send-CopilotWeeklyReport.ps1 writes a
    week's row right after a real send is recorded as Sent (a scheduled or normal send, or -Force; never -Preview, and
    never a send with -To to other addresses), and a send with -Force replaces it. The dashboard's Weekly report shows
    a week from this row when it has one, so a past week reads as it was emailed; a week without one is worked out
    again from today's data by bi.usp_WeeklyCopilotReport, and the page says so.
      GroupCount  'Enabled' or 'All', as the send counted the people rows.
      Weeks       the weeks in the charts, the reported week included (the report's Weeks setting at the time).
      WeekJson    the procedure's first result set (the week), a JSON array of one object.
      TableJson   its second (the table), a JSON array, one object per row.
      WeeksJson   its third (the weeks), a JSON array, oldest first.
    Each object is named by the result set's own columns; dates are yyyy-MM-dd.
    What the email said in words, kept as it said it, so the page shows those words rather than writing them again:
      LineText      the one line under the table.
      NotesJson     the workbook's Notes sheet, a JSON array of {"Label", "Text"}, in its order.
      WarningsJson  the notices above the table (the data not yet complete), a JSON array of text; [] for none.
      StoriesJson   the success stories the email quoted, a JSON array of {"Quote", "Who", "Detail"}; [] for none,
                    NULL when not known (a copy taken from a workbook whose email could have quoted some).
      Source        Sent: kept by the send itself. Workbook: taken afterwards from the workbook the send kept in
                    reports\<week>\ (Send-CopilotWeeklyReport.ps1 -ImportKept), for a week sent before copies were kept.
      HasCharts     whether the email carried its two charts (0: they could not be drawn, and it went without them).
      HasWorkbook   whether it carried its workbook (0: it could not be written, and it went without it).
    Each is NULL in a copy kept before it was added: the page then writes those words from the result sets, as the
    email did.
*/
IF OBJECT_ID(N'audit.WeeklyReportSnapshot', N'U') IS NULL
    CREATE TABLE audit.WeeklyReportSnapshot
    (
        WeekEnding   DATE           NOT NULL CONSTRAINT PK_WeeklyReportSnapshot PRIMARY KEY,
        GroupCount   VARCHAR(8)     NOT NULL,
        Weeks        INT            NOT NULL,
        WeekJson     NVARCHAR(MAX)  NOT NULL CONSTRAINT CK_WeeklyReportSnapshot_WeekJson CHECK (ISJSON(WeekJson) = 1),
        TableJson    NVARCHAR(MAX)  NOT NULL CONSTRAINT CK_WeeklyReportSnapshot_TableJson CHECK (ISJSON(TableJson) = 1),
        WeeksJson    NVARCHAR(MAX)  NOT NULL CONSTRAINT CK_WeeklyReportSnapshot_WeeksJson CHECK (ISJSON(WeeksJson) = 1),
        StoredUtc    DATETIME2(0)   NOT NULL CONSTRAINT DF_WeeklyReportSnapshot_Stored DEFAULT (SYSUTCDATETIME()),
        LineText     NVARCHAR(1000) NULL,
        NotesJson    NVARCHAR(MAX)  NULL CONSTRAINT CK_WeeklyReportSnapshot_NotesJson CHECK (NotesJson IS NULL OR ISJSON(NotesJson) = 1),
        WarningsJson NVARCHAR(MAX)  NULL CONSTRAINT CK_WeeklyReportSnapshot_WarningsJson CHECK (WarningsJson IS NULL OR ISJSON(WarningsJson) = 1),
        StoriesJson  NVARCHAR(MAX)  NULL CONSTRAINT CK_WeeklyReportSnapshot_StoriesJson CHECK (StoriesJson IS NULL OR ISJSON(StoriesJson) = 1),
        Source       VARCHAR(16)    NULL,
        HasCharts    BIT            NULL,
        HasWorkbook  BIT            NULL
    );
GO

/* The email's words, on a database that has the table from before they were kept: added, each nullable. */
IF COL_LENGTH(N'audit.WeeklyReportSnapshot', N'LineText') IS NULL
    ALTER TABLE audit.WeeklyReportSnapshot ADD LineText NVARCHAR(1000) NULL;
IF COL_LENGTH(N'audit.WeeklyReportSnapshot', N'NotesJson') IS NULL
    ALTER TABLE audit.WeeklyReportSnapshot ADD NotesJson NVARCHAR(MAX) NULL
        CONSTRAINT CK_WeeklyReportSnapshot_NotesJson CHECK (NotesJson IS NULL OR ISJSON(NotesJson) = 1);
IF COL_LENGTH(N'audit.WeeklyReportSnapshot', N'WarningsJson') IS NULL
    ALTER TABLE audit.WeeklyReportSnapshot ADD WarningsJson NVARCHAR(MAX) NULL
        CONSTRAINT CK_WeeklyReportSnapshot_WarningsJson CHECK (WarningsJson IS NULL OR ISJSON(WarningsJson) = 1);
IF COL_LENGTH(N'audit.WeeklyReportSnapshot', N'StoriesJson') IS NULL
    ALTER TABLE audit.WeeklyReportSnapshot ADD StoriesJson NVARCHAR(MAX) NULL
        CONSTRAINT CK_WeeklyReportSnapshot_StoriesJson CHECK (StoriesJson IS NULL OR ISJSON(StoriesJson) = 1);
IF COL_LENGTH(N'audit.WeeklyReportSnapshot', N'Source') IS NULL
    ALTER TABLE audit.WeeklyReportSnapshot ADD Source VARCHAR(16) NULL;
/* Whether the email carried its charts and its workbook, so the page leaves out what the email went without. */
IF COL_LENGTH(N'audit.WeeklyReportSnapshot', N'HasCharts') IS NULL
    ALTER TABLE audit.WeeklyReportSnapshot ADD HasCharts BIT NULL;
IF COL_LENGTH(N'audit.WeeklyReportSnapshot', N'HasWorkbook') IS NULL
    ALTER TABLE audit.WeeklyReportSnapshot ADD HasWorkbook BIT NULL;
GO

/*
    audit.WeeklyReportEmail: each week's email itself, as it went: its HTML, with its two chart images in it as data:
    addresses, so it reads the same anywhere. Send-CopilotWeeklyReport.ps1 writes it with the copy of the figures, after
    a real send (a send with -Force replaces it). -ImportKept writes it for a week emailed before copies were kept, from
    the .html and the chart images the send left in reports\<week>\, and never over a row. The dashboard's Weekly report
    shows a week's figures when they were kept, and this email, as it went, when only it was (an email laid out before
    the workbook's current layout, whose figures cannot be read back).
      EmailHtml   the email's HTML.
      Source      Sent: kept by the send. Kept: taken from the files the send left in reports\<week>\.
      FileUtc     when that .html was written (Kept only).
*/
IF OBJECT_ID(N'audit.WeeklyReportEmail', N'U') IS NULL
    CREATE TABLE audit.WeeklyReportEmail
    (
        WeekEnding   DATE           NOT NULL CONSTRAINT PK_WeeklyReportEmail PRIMARY KEY,
        EmailHtml    NVARCHAR(MAX)  NOT NULL,
        Source       VARCHAR(16)    NOT NULL,
        FileUtc      DATETIME2(0)   NULL,
        StoredUtc    DATETIME2(0)   NOT NULL CONSTRAINT DF_WeeklyReportEmail_Stored DEFAULT (SYSUTCDATETIME())
    );
GO

CREATE OR ALTER PROCEDURE bi.usp_WeeklyCopilotReport
    @WeekEnding  DATE        = NULL,        -- the Friday; NULL = the last complete week
    @Weeks       INT         = 13,          -- weeks in the trend, this one included (13 = about 90 days)
    @ChatEnabled VARCHAR(16) = NULL,        -- not read from 3.1.3; kept for callers that pass it
    @GroupCount  VARCHAR(8)  = NULL         -- the people rows: 'Enabled' or 'All' (disabled included); NULL = the dashboard's setting
AS
BEGIN
    SET NOCOUNT ON;

    IF @Weeks IS NULL OR @Weeks < 1 OR @Weeks > 104
    BEGIN
        RAISERROR('@Weeks must be between 1 and 104.', 16, 1);
        RETURN;
    END;

    IF @GroupCount IS NULL AND OBJECT_ID(N'dash.Setting', N'U') IS NOT NULL
        EXEC sys.sp_executesql N'SELECT @g = CAST(NULLIF(LTRIM(RTRIM(Value)), N'''') AS VARCHAR(8)) FROM dash.Setting WHERE Name = N''WeeklyReportGroupCount'';',
            N'@g VARCHAR(8) OUTPUT', @g = @GroupCount OUTPUT;
    SET @GroupCount = ISNULL(@GroupCount, 'Enabled');
    IF @GroupCount NOT IN ('Enabled', 'All')
    BEGIN
        RAISERROR('@GroupCount must be Enabled or All (the setting WeeklyReportGroupCount says %s).', 16, 1, @GroupCount);
        RETURN;
    END;

    /* ---- the week ----------------------------------------------------- */

    DECLARE @zone SYSNAME = audit.ReportingTimeZone();
    DECLARE @today DATE = CAST(SYSUTCDATETIME() AT TIME ZONE 'UTC' AT TIME ZONE @zone AS DATE);

    IF @WeekEnding IS NULL
        SELECT @WeekEnding = MAX(WeekEnding) FROM bi.DimDate WHERE WeekEnding < @today;

    IF @WeekEnding IS NULL OR NOT EXISTS (SELECT 1 FROM bi.DimDate WHERE [Date] = @WeekEnding AND WeekEnding = @WeekEnding)
    BEGIN
        RAISERROR('@WeekEnding must be a Friday in bi.DimDate (weeks run Saturday to Friday).', 16, 1);
        RETURN;
    END;

    DECLARE @weekStart DATE = DATEADD(DAY, -6, @WeekEnding);
    DECLARE @firstWeekEnd DATE = DATEADD(DAY, -7 * (@Weeks - 1), @WeekEnding);
    DECLARE @rangeStart DATE = DATEADD(DAY, -6, @firstWeekEnd);

    DECLARE @endKey INT = CONVERT(INT, CONVERT(CHAR(8), @WeekEnding, 112));
    DECLARE @startKey INT = CONVERT(INT, CONVERT(CHAR(8), @weekStart, 112));
    DECLARE @rangeKey INT = CONVERT(INT, CONVERT(CHAR(8), @rangeStart, 112));
    DECLARE @mondayKey INT = CONVERT(INT, CONVERT(CHAR(8), DATEADD(DAY, 3, @WeekEnding), 112));

    /* The last day loaded. The trend's own days first: the columnstore skips every segment before them, and only
       when none is loaded from them on does it look further back. */
    DECLARE @lastKey INT = (SELECT MAX(DateKey) FROM bi.FactInteraction WHERE DateKey >= @rangeKey);
    IF @lastKey IS NULL SET @lastKey = (SELECT MAX(DateKey) FROM bi.FactInteraction);
    DECLARE @hasGroups BIT = CASE WHEN OBJECT_ID(N'audit.ReportGroupDay', N'U') IS NULL THEN 0 ELSE 1 END;

    /* ---- the weeks ---------------------------------------------------- */

    CREATE TABLE #wk
    (
        WeekEnding      DATE    NOT NULL PRIMARY KEY,
        WeekStart       DATE    NOT NULL,
        M365Enabled     INT     NULL,
        M365Active      INT     NULL,
        M365Actions     BIGINT  NULL,
        M365Signals     BIGINT  NULL,
        ChatEnabled     INT     NULL,
        ChatActive      INT     NULL,
        ChatActions     BIGINT  NULL,
        ChatSignals     BIGINT  NULL,
        GroupsCounted   DATE    NULL,
        M365Estimated   BIT     NOT NULL DEFAULT (0)
    );

    INSERT INTO #wk (WeekEnding, WeekStart)
    SELECT DISTINCT d.WeekEnding, DATEADD(DAY, -6, d.WeekEnding)
    FROM bi.DimDate AS d
    WHERE d.WeekEnding BETWEEN @firstWeekEnd AND @WeekEnding;

    /* ---- one pass over the trend's weeks: each week's people, actions and alerts, with a license and without ----
       The interactions are summed by week, person and license, then by week and license, in one statement: a
       person is active in a column once, counted when their account is enabled now (or always, @GroupCount 'All').
       No table of every person's weeks is kept: only the reported week's people are, below, for the footnote. */
    CREATE TABLE #act
    (
        WeekEnding   DATE    NOT NULL,
        IsLic        BIT     NOT NULL,
        Active       INT     NOT NULL,
        Interactions BIGINT  NOT NULL,
        Signals      BIGINT  NOT NULL,
        PRIMARY KEY (WeekEnding, IsLic)
    );

    INSERT INTO #act (WeekEnding, IsLic, Active, Interactions, Signals)
    SELECT p.WeekEnding, p.IsLic,
           SUM(CASE WHEN @GroupCount = 'All' OR p.Enabled = 1 THEN 1 ELSE 0 END),
           SUM(p.Interactions),
           SUM(p.Signals)
    FROM (SELECT d.WeekEnding,
                 f.UserKey,
                 CASE WHEN f.LicenseStatusKey = 1 THEN 1 ELSE 0 END AS IsLic,
                 MAX(CASE WHEN u.AccountEnabled = 1 THEN 1 ELSE 0 END) AS Enabled,
                 COUNT_BIG(*) AS Interactions,
                 SUM(CAST(f.JailbreakDetected AS BIGINT) + CAST(f.PromptInjectionDetected AS BIGINT)
                     + CAST(f.HasBlockedResource AS BIGINT)) AS Signals
          FROM bi.FactInteraction AS f
          JOIN bi.DimDate AS d ON d.DateKey = f.DateKey
          JOIN bi.DimUser AS u ON u.UserKey = f.UserKey
          WHERE f.DateKey BETWEEN @rangeKey AND @endKey
          GROUP BY d.WeekEnding, f.UserKey, CASE WHEN f.LicenseStatusKey = 1 THEN 1 ELSE 0 END) AS p
    GROUP BY p.WeekEnding, p.IsLic;

    /* A week with no use has none: no one active, no actions, no alerts. */
    UPDATE w SET
        M365Active  = ISNULL(l.Active, 0),
        M365Actions = ISNULL(l.Interactions, 0),
        M365Signals = ISNULL(l.Signals, 0),
        ChatActive  = ISNULL(c.Active, 0),
        ChatActions = ISNULL(c.Interactions, 0),
        ChatSignals = ISNULL(c.Signals, 0)
    FROM #wk AS w
    LEFT JOIN #act AS l ON l.WeekEnding = w.WeekEnding AND l.IsLic = 1
    LEFT JOIN #act AS c ON c.WeekEnding = w.WeekEnding AND c.IsLic = 0;

    /* Users Enabled: the groups' count on the last day the nightly AD load ran in the week. A load in the small
       hours of a Saturday counts the week that ended on the Friday, so the day after the week counts too.
       @GroupCount picks the column: EnabledMembers, or Members (disabled accounts included). */
    DECLARE @countCol SYSNAME = CASE @GroupCount WHEN 'All' THEN N'Members' ELSE N'EnabledMembers' END;
    IF @hasGroups = 1
    BEGIN
        DECLARE @groupSql NVARCHAR(MAX) = N'
        UPDATE w SET
            GroupsCounted = g.SnapshotDate,
            M365Enabled   = g.M365,
            ChatEnabled   = g.Chat
        FROM #wk AS w
        CROSS APPLY (SELECT TOP (1) r.SnapshotDate,
                            (SELECT x.EnabledMembers FROM audit.ReportGroupDay AS x WHERE x.SnapshotDate = r.SnapshotDate AND x.Role = ''CopilotLicense'') AS M365,
                            (SELECT x.EnabledMembers FROM audit.ReportGroupDay AS x WHERE x.SnapshotDate = r.SnapshotDate AND x.Role = ''CopilotChat'') AS Chat
                     FROM audit.ReportGroupDay AS r
                     WHERE r.SnapshotDate > w.WeekStart AND r.SnapshotDate <= DATEADD(DAY, 1, w.WeekEnding)
                     ORDER BY r.SnapshotDate DESC) AS g;';
        SET @groupSql = REPLACE(@groupSql, N'x.EnabledMembers', N'x.' + QUOTENAME(@countCol));
        EXEC sys.sp_executesql @groupSql;
    END;

    /* Before the nightly load first counted the groups there is no count to show, and AD keeps no history of a
       group's members. M365 Copilot's is estimated for those weeks (3.1.3) from the people holding a Microsoft 365
       Copilot license on the week's last day (bi.FactLicensedDay), which the license group gives: enabled accounts
       only, or every holder, as @GroupCount says. Marked M365Estimated. Copilot Chat has no such history: it stays
       NULL. A week after the first count that has none (a night the load did not run) is not estimated.
       The weeks' last days in one pass: a seek on each day's rows, then one read of the people (the join order is
       fixed: left to the optimizer it read the people once for each day). */
    DECLARE @firstCounted DATE;
    IF @hasGroups = 1
        EXEC sys.sp_executesql N'SELECT @f = MIN(SnapshotDate) FROM audit.ReportGroupDay WHERE Role = ''CopilotLicense'';',
            N'@f DATE OUTPUT', @f = @firstCounted OUTPUT;
    UPDATE w SET
        M365Enabled   = h.Holders,
        M365Estimated = 1
    FROM #wk AS w
    JOIN (SELECT ld.DateKey,
                 SUM(CASE WHEN u.UserKey IS NOT NULL AND (@GroupCount = 'All' OR u.AccountEnabled = 1) THEN 1 ELSE 0 END) AS Holders
          FROM (SELECT CONVERT(INT, CONVERT(CHAR(8), x.WeekEnding, 112)) AS DateKey FROM #wk AS x
                WHERE x.GroupsCounted IS NULL AND (@firstCounted IS NULL OR x.WeekEnding < @firstCounted)) AS k
          INNER LOOP JOIN bi.FactLicensedDay AS ld ON ld.DateKey = k.DateKey      -- a seek on each last day's rows
          LEFT HASH JOIN bi.DimUser AS u ON u.UserKey = ld.UserKey                -- then one read of the people
          GROUP BY ld.DateKey) AS h ON h.DateKey = CONVERT(INT, CONVERT(CHAR(8), w.WeekEnding, 112))
    WHERE w.GroupsCounted IS NULL
      AND (@firstCounted IS NULL OR w.WeekEnding < @firstCounted);

    /* ---- the footnote: who used Copilot outside the group of their column ---- */

    /* The groups' names on the day they were counted, for the definitions under the table. */
    DECLARE @m365Group NVARCHAR(256), @chatGroup NVARCHAR(256);
    DECLARE @groupsDay DATE = (SELECT GroupsCounted FROM #wk WHERE WeekEnding = @WeekEnding);
    IF @hasGroups = 1 AND @groupsDay IS NOT NULL
        EXEC sys.sp_executesql N'
        SELECT @m = (SELECT GroupName FROM audit.ReportGroupDay WHERE SnapshotDate = @d AND Role = ''CopilotLicense''),
               @c = (SELECT GroupName FROM audit.ReportGroupDay WHERE SnapshotDate = @d AND Role = ''CopilotChat'');',
            N'@d DATE, @m NVARCHAR(256) OUTPUT, @c NVARCHAR(256) OUTPUT', @d = @groupsDay, @m = @m365Group OUTPUT, @c = @chatGroup OUTPUT;

    /* Counted only when a group's members are listed (audit.ReportGroupMember): from the reported week's people
       alone, read again for that week (a seventh of the trend's rows, or less). */
    DECLARE @m365Outside INT, @chatOutside INT, @m365Listed BIT = 0, @chatListed BIT = 0;
    IF @hasGroups = 1
        EXEC sys.sp_executesql N'
        SELECT @m = CASE WHEN EXISTS (SELECT 1 FROM audit.ReportGroupMember WHERE Role = ''CopilotLicense'') THEN 1 ELSE 0 END,
               @c = CASE WHEN EXISTS (SELECT 1 FROM audit.ReportGroupMember WHERE Role = ''CopilotChat'') THEN 1 ELSE 0 END;',
            N'@m BIT OUTPUT, @c BIT OUTPUT', @m = @m365Listed OUTPUT, @c = @chatListed OUTPUT;
    IF @m365Listed = 1 OR @chatListed = 1
    BEGIN
        CREATE TABLE #weekUse
        (
            UserKey  INT  NOT NULL,
            IsLic    BIT  NOT NULL,
            Enabled  BIT  NOT NULL,
            PRIMARY KEY (UserKey, IsLic)
        );
        INSERT INTO #weekUse (UserKey, IsLic, Enabled)
        SELECT f.UserKey,
               CASE WHEN f.LicenseStatusKey = 1 THEN 1 ELSE 0 END,
               MAX(CASE WHEN u.AccountEnabled = 1 THEN 1 ELSE 0 END)
        FROM bi.FactInteraction AS f
        JOIN bi.DimUser AS u ON u.UserKey = f.UserKey
        WHERE f.DateKey BETWEEN @startKey AND @endKey
        GROUP BY f.UserKey, CASE WHEN f.LicenseStatusKey = 1 THEN 1 ELSE 0 END;

        EXEC sys.sp_executesql N'
        SELECT @m = CASE WHEN @ml = 1 THEN
                        (SELECT COUNT(*) FROM #weekUse AS x JOIN bi.DimUser AS u ON u.UserKey = x.UserKey
                         WHERE x.IsLic = 1 AND (@g = ''All'' OR x.Enabled = 1)
                           AND NOT EXISTS (SELECT 1 FROM audit.ReportGroupMember AS g
                                           WHERE g.Role = ''CopilotLicense'' AND g.UserPrincipalName = u.UserPrincipalName)) END,
               @c = CASE WHEN @cl = 1 THEN
                        (SELECT COUNT(*) FROM #weekUse AS x JOIN bi.DimUser AS u ON u.UserKey = x.UserKey
                         WHERE x.IsLic = 0 AND (@g = ''All'' OR x.Enabled = 1)
                           AND NOT EXISTS (SELECT 1 FROM audit.ReportGroupMember AS g
                                           WHERE g.Role = ''CopilotChat'' AND g.UserPrincipalName = u.UserPrincipalName)) END;',
            N'@g VARCHAR(8), @ml BIT, @cl BIT, @m INT OUTPUT, @c INT OUTPUT',
            @g = @GroupCount, @ml = @m365Listed, @cl = @chatListed, @m = @m365Outside OUTPUT, @c = @chatOutside OUTPUT;
    END;

    /* ---- 1. the week -------------------------------------------------- */

    SELECT @weekStart                                                        AS WeekStart,
           @WeekEnding                                                       AS WeekEnding,
           CONCAT(FORMAT(@weekStart, 'M/d'), N' ' + NCHAR(8211) + N' ', FORMAT(@WeekEnding, 'M/d/yyyy')) AS WeekLabel,
           CONVERT(DATE, CONVERT(CHAR(8), @lastKey), 112)                    AS DataThrough,
           CAST(CASE WHEN @lastKey >= @mondayKey THEN 1 ELSE 0 END AS BIT)   AS DataComplete,
           (SELECT GroupsCounted FROM #wk WHERE WeekEnding = @WeekEnding)    AS GroupsCounted,
           @GroupCount                                                       AS GroupCount,
           @m365Group                                                        AS M365Group,
           (SELECT M365Estimated FROM #wk WHERE WeekEnding = @WeekEnding)    AS M365Estimated,
           @firstCounted                                                     AS GroupsFirstCounted,
           @chatGroup                                                        AS ChatGroup,
           @zone                                                             AS ReportingTimeZone,
           @m365Outside                                                      AS M365OutsideGroup,
           @chatOutside                                                      AS ChatOutsideGroup;

    /* ---- 2. the table ------------------------------------------------- */

    SELECT m.SortOrder, m.Metric, m.WeekM365, m.WeekChat
    FROM #wk AS w
    CROSS APPLY (VALUES
        (1, N'People given Copilot',    CAST(w.M365Enabled AS BIGINT), CAST(w.ChatEnabled AS BIGINT)),
        (2, N'Active users',            CAST(w.M365Active AS BIGINT),  CAST(w.ChatActive AS BIGINT)),
        (3, N'Interactions',            w.M365Actions,                 w.ChatActions),
        (4, N'Security flags',          w.M365Signals,                 w.ChatSignals)
    ) AS m (SortOrder, Metric, WeekM365, WeekChat)
    WHERE w.WeekEnding = @WeekEnding
    ORDER BY m.SortOrder;

    /* ---- 3. the weeks ------------------------------------------------- */

    SELECT w.WeekStart, w.WeekEnding,
           FORMAT(w.WeekStart, 'M/d')                                          AS WeekLabel,   -- the axis label: the Saturday the week starts
           CONCAT(FORMAT(w.WeekStart, 'M/d'), NCHAR(8211), FORMAT(w.WeekEnding, 'M/d')) AS WeekRange,
           w.M365Enabled, w.M365Active, w.M365Actions, w.M365Signals,
           w.ChatEnabled, w.ChatActive, w.ChatActions, w.ChatSignals,
           w.M365Estimated
    FROM #wk AS w
    ORDER BY w.WeekEnding;
END;
GO
