#Requires -Version 5.1
<#
.SYNOPSIS
    The weekly Copilot report: a table and two charts by email, with an Excel workbook.

.DESCRIPTION
    Reads one Saturday-to-Friday week from the Copilot database
    (bi.usp_WeeklyCopilotReport, sql\Create-WeeklyReport.sql) and sends:

      - the table: Users enabled, Active users, Actions taken (prompts) and
        Security alerts, for M365 Copilot (use with a Copilot license) and
        Copilot Chat (use without one), for the week and for all time;
      - two charts over the weeks before it (13 by default, about 90 days):
        Copilot Chat and M365 Copilot users enabled, active users and
        actions taken;
      - an Excel workbook with the same table, the weeks' figures and the two
        charts as native Excel charts that can be edited.

    With -Scheduled (how the task runs it, every hour) it sends each week once,
    on the first run after the send day and time (Tuesday 08:00 by default) in
    the reporting time zone. Before sending it waits up to MaxWaitHours for the
    data to reach the Monday after the week, so records Purview delivers late
    are in. A week already sent is not sent again; a failed send is tried again
    on the next run, up to MaxAttempts. Every send and failure is recorded in
    audit.WeeklyReportSend.
    A week that is sent, scheduled or run by hand, also keeps the figures it
    was made from in audit.WeeklyReportSnapshot (the three result sets as
    JSON, with the number of weeks and who the people rows counted), right
    after the send is recorded. The dashboard's Weekly report shows that copy,
    so a week reads there as it was emailed. A preview, a send with -To and a
    send that failed keep nothing. A copy that cannot be kept is a warning in
    the log; the week stays sent and the dashboard works it out again.
    In their words (3.1.6): not sent while $script:StoriesOffered is off (as
    the dashboard's SuccessStories.Offered is): no story is quoted, the
    workbook has no Stories sheet and no curators' reminder goes. When on:
    the success stories a curator ticked on the
    dashboard's Success stories page, approved, up to StoriesPerReport (3 by
    default, oldest approved first), are quoted in the email and listed in the
    workbook's Stories sheet. A sent report stamps each with the week and
    clears its tick, so a story goes out once unless ticked again. A preview
    or a send with -To quotes them and stamps nothing. On the day before the
    send day, from the send time, the curators named in StoriesReminderTo
    (dashboard setting) get one reminder a week when stories wait for review
    or none is ticked.

    It sends through the mail server the dashboard uses (3.1.3): the way of
    sending, server, port, security, user name, password, certificate check,
    From and Reply-To set in Admin > Email, read from the Copilot database
    (dash.Setting, and the password through dash.usp_GetSecret). Nothing about
    the mail server is in this script's settings or stored on the job server.

    Runs in Windows PowerShell 5.1 (powershell.exe), not PowerShell 7: the
    charts are drawn with the .NET Framework's chart library. The workbook uses
    ImportExcel (the release's Modules folder holds it); without it the email
    goes without the workbook.

.PARAMETER SettingsPath
    The report's settings. Default: CopilotWeeklyReport.settings.psd1 in the
    folder above this script (where copilot-audit.settings.psd1 is).

.PARAMETER WeekEnding
    The Friday that ends the week to report. Default: the last complete week.

.PARAMETER Scheduled
    Send only when due and not yet sent (the scheduled task passes it).

.PARAMETER Preview
    Write the email (HTML), the charts and the workbook to -OutputFolder and
    send nothing. Nothing is recorded and no copy of the figures is kept.

.PARAMETER To
    Send to these addresses instead of the settings' To, Cc and Bcc. For a test;
    nothing is recorded and no copy of the figures is kept, so the scheduled
    send still goes.

.PARAMETER Force
    Send even though the week was already sent. Recorded as a send, and the
    figures it sent replace the copy the dashboard shows.

.PARAMETER OutputFolder
    Where -Preview writes. Default: reports\preview under the scripts' folder.

.PARAMETER ImportKept
    Send nothing: keep a copy, for the dashboard's Weekly report, of each week
    that was emailed before copies were kept, from the workbook its send left
    in reports\<yyyy-MM-dd>\ under the scripts' folder (or the -Workbook files).
    Only a week recorded as sent, and never over a copy already kept. Run it once
    on the job server after the upgrade; running it again keeps nothing twice.

.PARAMETER Workbook
    With -ImportKept: these workbooks only, instead of every one in reports\.

.PARAMETER IncludeDisabled
    For this run only, count disabled accounts and people who have left in the
    two people rows: Users Enabled counts every member of the AD groups, and
    Active Users everyone who used Copilot (3.1.3). Without it, the run follows
    the dashboard's setting (Admin > Alerts and digests > Weekly Copilot
    report), which the scheduled task uses. Actions taken and Security Alerts
    count all use either way.

.EXAMPLE
    powershell.exe -NoProfile -File .\tools\Send-CopilotWeeklyReport.ps1 -Preview

.EXAMPLE
    powershell.exe -NoProfile -File .\tools\Send-CopilotWeeklyReport.ps1 -To me@contoso.com

.EXAMPLE
    powershell.exe -NoProfile -File .\tools\Send-CopilotWeeklyReport.ps1 -Preview -IncludeDisabled

.EXAMPLE
    powershell.exe -NoProfile -File .\tools\Send-CopilotWeeklyReport.ps1 -ImportKept
#>
[CmdletBinding()]
param(
    [string]   $SettingsPath,
    [datetime] $WeekEnding,
    [switch]   $Scheduled,
    [switch]   $Preview,
    [string[]] $To,
    [switch]   $Force,
    [string]   $OutputFolder,
    [switch]   $IncludeDisabled,
    [switch]   $ImportKept,
    [string[]] $Workbook
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0

$script:Root = Split-Path $PSScriptRoot -Parent
$script:EnDash = [string] [char] 0x2013
$script:LogPath = $null
# Success stories are not offered (the dashboard's SuccessStories.Offered): none is quoted, none is stamped, no reminder.
$script:StoriesOffered = $false

$modules = Join-Path $script:Root 'Modules'
if (Test-Path -LiteralPath $modules) { $env:PSModulePath = $modules + [IO.Path]::PathSeparator + $env:PSModulePath }

# ===========================================================================
# Settings and log
# ===========================================================================

function Write-ReportLog {
    param([string] $Message, [string] $Level = 'INFO')
    $line = '{0:yyyy-MM-dd HH:mm:ss} {1,-5} {2}' -f (Get-Date), $Level, $Message
    if ($Level -eq 'ERROR') { Write-Warning $Message } else { Write-Host $line }
    if ($script:LogPath) {
        try { Add-Content -LiteralPath $script:LogPath -Value $line -Encoding UTF8 } catch { Write-Verbose "Log not written: $($_.Exception.Message)" }
    }
}

function Get-ReportSetting {
    param([string] $Path)
    if (-not $Path) { $Path = Join-Path $script:Root 'CopilotWeeklyReport.settings.psd1' }
    if (-not (Test-Path -LiteralPath $Path)) {
        throw "No settings file at $Path. Copy CopilotWeeklyReport.settings.example.psd1 there and fill it in."
    }
    $s = Import-PowerShellDataFile -LiteralPath $Path
    $d = @{
        SqlServer = ''; Database = ''; TrustServerCertificate = $null; ConnectionString = ''
        To = @(); Cc = @(); Bcc = @(); SubjectPrefix = 'Copilot weekly report'
        SendDay = 'Tuesday'; SendTime = '08:00'; MaxWaitHours = 24; MaxAttempts = 8
        Weeks = 13; KeepCopies = $true
    }
    foreach ($k in @($s.Keys)) { $d[$k] = $s[$k] }
    # 3.1.3: the mail server and From come from the dashboard's Admin > Email; 3.1.2's own settings for them are not read.
    # ChatEnabled likewise: Users Enabled comes from the AD groups the nightly load counts.
    $script:UnusedMailSettings = @(@('SmtpServer', 'SmtpPort', 'SmtpUseSsl', 'SmtpUseDefaultCredentials', 'From', 'ChatEnabled') | Where-Object { $s.Contains($_) })

    # The database comes from the pipeline's own settings when this file leaves it out.
    $main = Join-Path $script:Root 'copilot-audit.settings.psd1'
    if ((-not $d.SqlServer -and -not $d.ConnectionString) -and (Test-Path -LiteralPath $main)) {
        $m = Import-PowerShellDataFile -LiteralPath $main
        if ($m.Contains('SqlServer')) { $d.SqlServer = $m.SqlServer }
        if (-not $d.Database -and $m.Contains('Database')) { $d.Database = $m.Database }
        if ($null -eq $d.TrustServerCertificate -and $m.Contains('TrustServerCertificate')) { $d.TrustServerCertificate = $m.TrustServerCertificate }
        if ($m.Contains('ConnectionString') -and $m.ConnectionString) { $d.ConnectionString = $m.ConnectionString }
    }
    if (-not $d.Database) { $d.Database = 'CopilotAudit' }
    if (-not $d.SqlServer -and -not $d.ConnectionString) { throw 'No SqlServer in the settings, and none in copilot-audit.settings.psd1.' }
    $null = [DayOfWeek] $d.SendDay
    $null = [TimeSpan]::Parse($d.SendTime)
    $d
}

# ===========================================================================
# SQL
# ===========================================================================

function Open-ReportConnection {
    param([hashtable] $Setting)
    if ($Setting.ConnectionString) { $cs = [string] $Setting.ConnectionString }
    else {
        $b = New-Object System.Data.SqlClient.SqlConnectionStringBuilder
        $b['Data Source'] = $Setting.SqlServer
        $b['Initial Catalog'] = $Setting.Database
        $b['Integrated Security'] = $true
        $b['Encrypt'] = $true
        $b['TrustServerCertificate'] = [bool] $Setting.TrustServerCertificate
        $cs = $b.ConnectionString
    }
    $b2 = New-Object System.Data.SqlClient.SqlConnectionStringBuilder($cs)
    $b2['Application Name'] = 'Copilot weekly report'
    $c = New-Object System.Data.SqlClient.SqlConnection($b2.ConnectionString)
    $c.Open()
    $c
}

function Invoke-ReportQuery {
    param($Connection, [string] $Sql, [hashtable] $Parameters = @{}, [int] $Timeout = 600)
    $cmd = $Connection.CreateCommand()
    $cmd.CommandText = $Sql
    $cmd.CommandTimeout = $Timeout
    foreach ($k in $Parameters.Keys) {
        $v = $Parameters[$k]
        if ($null -eq $v) { $v = [DBNull]::Value }
        [void] $cmd.Parameters.AddWithValue($k, $v)
    }
    $ds = New-Object System.Data.DataSet
    $da = New-Object System.Data.SqlClient.SqlDataAdapter($cmd)
    [void] $da.Fill($ds)
    $ds
}

function Get-SendRecord {
    param($Connection, [datetime] $Week)
    $ds = Invoke-ReportQuery $Connection 'SELECT Status, Attempts, SentUtc FROM audit.WeeklyReportSend WHERE WeekEnding = @w;' @{ '@w' = $Week.Date }
    if ($ds.Tables[0].Rows.Count) { $ds.Tables[0].Rows[0] } else { $null }
}

function Set-SendRecord {
    param($Connection, [datetime] $Week, [string] $Status, [string] $Recipients, $DataComplete, [string] $Detail)
    $sql = @'
MERGE audit.WeeklyReportSend AS t
USING (SELECT @w AS WeekEnding) AS s ON t.WeekEnding = s.WeekEnding
WHEN MATCHED THEN UPDATE SET
    Status = @st, Attempts = t.Attempts + 1, LastTryUtc = SYSUTCDATETIME(),
    SentUtc = CASE WHEN @st = 'Sent' THEN SYSUTCDATETIME() ELSE t.SentUtc END,
    Recipients = @r, DataComplete = @dc, Detail = @d
WHEN NOT MATCHED THEN INSERT (WeekEnding, Status, Attempts, SentUtc, Recipients, DataComplete, Detail)
    VALUES (@w, @st, 1, CASE WHEN @st = 'Sent' THEN SYSUTCDATETIME() END, @r, @dc, @d);
'@
    if ($Detail -and $Detail.Length -gt 4000) { $Detail = $Detail.Substring(0, 4000) }
    if ($Recipients -and $Recipients.Length -gt 4000) { $Recipients = $Recipients.Substring(0, 4000) }
    [void] (Invoke-ReportQuery $Connection $sql @{ '@w' = $Week.Date; '@st' = $Status; '@r' = $Recipients; '@dc' = $DataComplete; '@d' = $Detail })
}

# ===========================================================================
# The copy kept of what was sent (audit.WeeklyReportSnapshot)
# ===========================================================================

function Test-SnapshotWanted {
    <# Whether this run keeps a copy of the figures it emailed, for the dashboard's Weekly report: a send that went and is
       recorded, scheduled or run by hand (with or without -Force), keeps one. A preview sends nothing, a send with -To is
       a test that is not recorded, and a send that failed sent nothing: none of them keeps one. #>
    param([bool] $Preview, [string[]] $To, [bool] $Sent)
    $Sent -and -not $Preview -and -not @($To | Where-Object { $_ }).Count
}

function ConvertTo-JsonText {
    <# Text as a JSON string, ASCII only: quotes, backslashes, control characters and anything past ASCII as \uXXXX. #>
    param([string] $Text)
    $sb = New-Object System.Text.StringBuilder
    [void] $sb.Append('"')
    foreach ($ch in $Text.ToCharArray()) {
        $n = [int] $ch
        if ($n -eq 34) { [void] $sb.Append('\"') }
        elseif ($n -eq 92) { [void] $sb.Append('\\') }
        elseif ($n -lt 32 -or $n -gt 126) { [void] $sb.Append(('\u{0:x4}' -f $n)) }
        else { [void] $sb.Append($ch) }
    }
    [void] $sb.Append('"')
    $sb.ToString()
}

function ConvertTo-JsonValue {
    <# One value of a result set as JSON: NULL as null, a bit as true or false, a date as yyyy-MM-dd (with its time when it
       has one), a number as the invariant culture writes it, anything else as text. #>
    param($Value)
    $inv = [Globalization.CultureInfo]::InvariantCulture
    if ($null -eq $Value -or $Value -is [DBNull]) { return 'null' }
    if ($Value -is [bool]) { if ($Value) { return 'true' } else { return 'false' } }
    if ($Value -is [datetime]) {
        if ($Value.TimeOfDay.Ticks -eq 0) { return '"' + $Value.ToString('yyyy-MM-dd', $inv) + '"' }
        return '"' + $Value.ToString('yyyy-MM-ddTHH:mm:ss.fffffff', $inv) + '"'
    }
    if ($Value -is [double] -or $Value -is [single]) {
        if ([double]::IsNaN([double] $Value) -or [double]::IsInfinity([double] $Value)) { return 'null' }
        return ([double] $Value).ToString('R', $inv)
    }
    if ($Value -is [byte] -or $Value -is [int16] -or $Value -is [int32] -or $Value -is [int64] -or $Value -is [decimal]) {
        return ([IFormattable] $Value).ToString($null, $inv)
    }
    ConvertTo-JsonText ([string] $Value)
}

function ConvertTo-ReportJson {
    <# A result set as a JSON array of objects named by its columns, as audit.WeeklyReportSnapshot keeps it. Written here
       rather than with ConvertTo-Json, which in Windows PowerShell 5.1 writes a DataRow's own properties and dates as
       \/Date(...)\/. #>
    param([System.Data.DataTable] $Table)
    $rows = New-Object System.Collections.Generic.List[string]
    foreach ($r in $Table.Rows) {
        $fields = New-Object System.Collections.Generic.List[string]
        foreach ($c in $Table.Columns) { $fields.Add((ConvertTo-JsonText $c.ColumnName) + ':' + (ConvertTo-JsonValue $r[$c.ColumnName])) }
        $rows.Add('{' + ($fields -join ',') + '}')
    }
    '[' + ($rows -join ',') + ']'
}

function ConvertTo-TextListJson {
    <# A list of texts as a JSON array of strings. #>
    param([string[]] $Text)
    '[' + ((@($Text) | Where-Object { $null -ne $_ } | ForEach-Object { ConvertTo-JsonText $_ }) -join ',') + ']'
}

function ConvertTo-NoteJson {
    <# The Notes sheet's rows (Get-ReportNoteRow) as a JSON array of {"Label", "Text"}. #>
    param([object[]] $Rows)
    '[' + ((@($Rows) | ForEach-Object { '{"Label":' + (ConvertTo-JsonText ([string] $_[0])) + ',"Text":' + (ConvertTo-JsonText ([string] $_[1])) + '}' }) -join ',') + ']'
}

function ConvertTo-StoryJson {
    <# The success stories an email quoted, as the email shows each: its words, who said it and the detail after them. #>
    param([object[]] $Stories)
    '[' + ((@($Stories) | ForEach-Object { '{"Quote":' + (ConvertTo-JsonText ([string] $_.Quote)) + ',"Who":' + (ConvertTo-JsonText ([string] $_.Who)) + ',"Detail":' + (ConvertTo-JsonText (Get-StoryDetail $_)) + '}' }) -join ',') + ']'
}

function Save-ReportSnapshot {
    <# Keeps the three result sets the email was made from, for the week, in audit.WeeklyReportSnapshot, with the words the
       email said (its line, its notes, the notices above its table and the stories it quoted), so the dashboard's Weekly
       report shows the week as it was emailed rather than as today's data has it. Sending the week again replaces the
       copy; -KeepExisting (a copy taken from a kept workbook) never does. Returns $false, and stores nothing, on a
       database without the table (before the release that added it), or when -KeepExisting finds a copy there. The words
       are left out on a database whose table does not have them yet. $Stories $null: not known. #>
    param($Connection, [datetime] $Week, [System.Data.DataSet] $Data, [string] $GroupCount, [int] $Weeks,
          [string] $Line, [object[]] $Notes, [string[]] $Warnings = @(), [object[]] $Stories, [string] $Source = 'Sent', [switch] $KeepExisting)
    $has = Invoke-ReportQuery $Connection @"
SELECT CASE WHEN OBJECT_ID(N'audit.WeeklyReportSnapshot', N'U') IS NULL THEN 0 ELSE 1 END AS Has,
       CASE WHEN COL_LENGTH(N'audit.WeeklyReportSnapshot', N'Source') IS NULL THEN 0 ELSE 1 END AS Words;
"@
    if ([int] $has.Tables[0].Rows[0].Has -eq 0) { return $false }
    $words = [int] $has.Tables[0].Rows[0].Words -eq 1
    $p = @{
        '@w' = $Week.Date; '@g' = $GroupCount; '@n' = $Weeks
        '@wk' = (ConvertTo-ReportJson $Data.Tables[0]); '@tb' = (ConvertTo-ReportJson $Data.Tables[1]); '@ks' = (ConvertTo-ReportJson $Data.Tables[2]) }
    $set = 'GroupCount = @g, Weeks = @n, WeekJson = @wk, TableJson = @tb, WeeksJson = @ks, StoredUtc = SYSUTCDATETIME()'
    $cols = 'WeekEnding, GroupCount, Weeks, WeekJson, TableJson, WeeksJson'
    $vals = '@w, @g, @n, @wk, @tb, @ks'
    if ($words) {
        $p['@line'] = $Line
        $p['@notes'] = $(if ($null -eq $Notes) { $null } else { ConvertTo-NoteJson $Notes })
        $p['@warn'] = ConvertTo-TextListJson $Warnings
        $p['@stories'] = $(if ($null -eq $Stories) { $null } else { ConvertTo-StoryJson $Stories })
        $p['@src'] = $Source
        $set += ', LineText = @line, NotesJson = @notes, WarningsJson = @warn, StoriesJson = @stories, Source = @src'
        $cols += ', LineText, NotesJson, WarningsJson, StoriesJson, Source'
        $vals += ', @line, @notes, @warn, @stories, @src'
    }
    $matched = if ($KeepExisting) { '' } else { "WHEN MATCHED THEN UPDATE SET $set" }
    $sql = @"
MERGE audit.WeeklyReportSnapshot WITH (HOLDLOCK) AS t
USING (SELECT @w AS WeekEnding) AS s ON t.WeekEnding = s.WeekEnding
$matched
WHEN NOT MATCHED THEN INSERT ($cols)
    VALUES ($vals);
SELECT @@ROWCOUNT AS Stored;
"@
    $r = Invoke-ReportQuery $Connection $sql $p
    [int] $r.Tables[0].Rows[0].Stored -gt 0
}

# ===========================================================================
# A week sent before copies were kept: its copy, from the workbook the send kept
# ===========================================================================

function Read-XlsxSheet {
    <# The cells of an .xlsx file's sheets, by sheet name, as a hashtable of "A1" = value: text as text, a number as a
       double (a date is its serial number, as Excel keeps it). Read with System.IO.Compression and the XML in the file,
       so no module is needed. Sheets in workbook order under '__order'. #>
    param([string] $Path)
    Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
    $zip = [System.IO.Compression.ZipFile]::OpenRead($Path)
    try {
        $read = {
            param([string] $name)
            $e = $zip.GetEntry($name)
            if (-not $e) { return $null }
            $sr = New-Object IO.StreamReader($e.Open())
            try { $x = New-Object Xml.XmlDocument; $x.XmlResolver = $null; $x.LoadXml($sr.ReadToEnd()); $x } finally { $sr.Dispose() }
        }
        $main = 'http://schemas.openxmlformats.org/spreadsheetml/2006/main'
        $rel = 'http://schemas.openxmlformats.org/officeDocument/2006/relationships'
        $ns = New-Object Xml.XmlNamespaceManager((New-Object Xml.NameTable))
        $ns.AddNamespace('m', $main); $ns.AddNamespace('p', 'http://schemas.openxmlformats.org/package/2006/relationships')
        $text = { param($node) (@($node.SelectNodes('.//m:t', $ns) | ForEach-Object { $_.InnerText }) -join '') }
        $shared = @()
        $ss = & $read 'xl/sharedStrings.xml'
        if ($ss) { $shared = @($ss.SelectNodes('/m:sst/m:si', $ns) | ForEach-Object { & $text $_ }) }
        $book = & $read 'xl/workbook.xml'
        $rels = & $read 'xl/_rels/workbook.xml.rels'
        if (-not $book -or -not $rels) { throw "$Path is not an Excel workbook." }
        $out = @{ '__order' = @() }
        foreach ($s in $book.SelectNodes('/m:workbook/m:sheets/m:sheet', $ns)) {
            $id = $s.GetAttribute('id', $rel)
            $target = ($rels.SelectSingleNode("/p:Relationships/p:Relationship[@Id='$id']", $ns)).GetAttribute('Target')
            $part = if ($target.StartsWith('/')) { $target.TrimStart('/') } else { 'xl/' + $target }
            $sheet = & $read $part
            $cells = @{}
            foreach ($c in $sheet.SelectNodes('/m:worksheet/m:sheetData/m:row/m:c', $ns)) {
                $t = $c.GetAttribute('t'); $v = $c.SelectSingleNode('m:v', $ns)
                $value = switch ($t) {
                    's' { if ($v) { $shared[[int] $v.InnerText] } }
                    'inlineStr' { & $text $c }
                    'str' { if ($v) { $v.InnerText } }
                    'b' { if ($v) { $v.InnerText -eq '1' } }
                    default { if ($v -and $v.InnerText -ne '') { [double]::Parse($v.InnerText, [Globalization.CultureInfo]::InvariantCulture) } }
                }
                if ($null -ne $value) { $cells[$c.GetAttribute('r')] = $value }
            }
            $out[$s.GetAttribute('name')] = $cells
            $out['__order'] += $s.GetAttribute('name')
        }
        $out
    }
    finally { $zip.Dispose() }
}

function ConvertFrom-KeptWorkbook {
    <#
        What an emailed week's workbook holds, as the copy the send keeps: the three result sets as the procedure gave them
        (the week, the table, the weeks), the line under the table, the Notes sheet's rows, the notice above the table when
        the data was not complete, and the stories (none when the workbook has no Stories sheet; not known when it has one,
        as that sheet lists every approved story, not those the email quoted). The workbook's layout is the one
        New-ReportWorkbook writes (the same from 3.1.3 on): Summary (the table at B7:D10, the line at B12), Weekly (one row
        a week under twelve headings) and Notes (from row 3). Throws when the file is not that workbook.
    #>
    param([string] $Path)
    $inv = [Globalization.CultureInfo]::InvariantCulture
    $x = Read-XlsxSheet $Path
    foreach ($s in 'Summary', 'Weekly', 'Notes') { if (-not $x.ContainsKey($s)) { throw "$Path has no $s sheet: it is not a weekly report workbook." } }
    $sum = $x['Summary']; $wk = $x['Weekly']; $nt = $x['Notes']
    $heads = 'Week of', 'Week start', 'Week ending',
             'M365 Copilot users enabled', 'M365 Copilot active users', 'M365 Copilot actions taken', 'M365 Copilot security alerts',
             'Copilot Chat users enabled', 'Copilot Chat active users', 'Copilot Chat actions taken', 'Copilot Chat security alerts',
             'M365 Copilot users enabled from'
    $letters = 'ABCDEFGHIJKL'
    for ($c = 0; $c -lt 12; $c++) {
        if ([string] $wk["$($letters[$c])1"] -ne $heads[$c]) { throw "$Path's Weekly sheet does not have the weekly report's headings (column $($letters[$c]))." }
    }
    $day = { param($v) if ($null -eq $v) { [DBNull]::Value } else { [datetime]::FromOADate([double] $v).Date } }
    $num = { param($v) if ($null -eq $v -or "$v" -eq '') { [DBNull]::Value } else { [long] [math]::Round([double] $v) } }

    # The weeks, oldest first, as the procedure's third result set.
    $weeks = New-Object System.Data.DataTable 'Weeks'
    foreach ($c in @(@('WeekStart', [datetime]), @('WeekEnding', [datetime]), @('WeekLabel', [string]), @('WeekRange', [string]),
                     @('M365Enabled', [int]), @('M365Active', [int]), @('M365Actions', [long]), @('M365Signals', [long]),
                     @('ChatEnabled', [int]), @('ChatActive', [int]), @('ChatActions', [long]), @('ChatSignals', [long]), @('M365Estimated', [bool]))) {
        [void] $weeks.Columns.Add($c[0], $c[1])
    }
    for ($r = 2; $wk.ContainsKey("A$r"); $r++) {
        $start = & $day $wk["B$r"]; $end = & $day $wk["C$r"]
        $row = $weeks.NewRow()
        $row.WeekStart = $start; $row.WeekEnding = $end; $row.WeekLabel = [string] $wk["A$r"]
        $row.WeekRange = $start.ToString('M/d', $inv) + [string] [char] 0x2013 + $end.ToString('M/d', $inv)
        $i = 0
        foreach ($name in 'M365Enabled', 'M365Active', 'M365Actions', 'M365Signals', 'ChatEnabled', 'ChatActive', 'ChatActions', 'ChatSignals') {
            $row[$name] = & $num $wk["$($letters[3 + $i])$r"]; $i++
        }
        $row.M365Estimated = [string] $wk["L$r"] -eq 'Estimated from licenses'
        $weeks.Rows.Add($row)
    }
    if ($weeks.Rows.Count -eq 0) { throw "$Path's Weekly sheet has no weeks." }
    $last = $weeks.Rows[$weeks.Rows.Count - 1]

    # The Notes sheet's rows, and what the week's row of the procedure held, read back from them.
    $notes = New-Object System.Collections.Generic.List[object]
    for ($r = 3; $nt.ContainsKey("A$r"); $r++) { $notes.Add(@([string] $nt["A$r"], [string] $nt["B$r"])) }
    $note = { param([string] $label) foreach ($n in $notes) { if ($n[0] -eq $label) { return $n[1] } }; '' }
    $date = { param([string] $text) if ($text) { [datetime]::ParseExact($text, 'M/d/yyyy', $inv) } else { [DBNull]::Value } }
    $through = [regex]::Match((& $note 'Data through'), '^(\d{1,2}/\d{1,2}/\d{4})\. Data is complete when it reaches the Monday after the week: (True|False)\.$')
    if (-not $through.Success) { throw "$Path's Notes sheet does not say what the data reached." }
    $usersEnabled = & $note 'Users Enabled'
    $groups = [regex]::Match($usersEnabled, "\(M365 Copilot: (.*?); Copilot Chat: (.*?); named on the dashboard")
    $counted = [regex]::Match($usersEnabled, '\(counted on (\d{1,2}/\d{1,2}/\d{4})\)')
    $zone = [regex]::Match((& $note 'Week'), 'in the reporting time zone \((.*)\): the weeks')
    $thisWeek = @($notes | Where-Object { $_[0] -eq 'This week' } | ForEach-Object { $_[1] })
    $first = [regex]::Match(($thisWeek -join "`n"), 'the AD groups were first counted on (\d{1,2}/\d{1,2}/\d{4})')
    $outside = {
        param([string] $column)
        foreach ($t in $thisWeek) {
            $m = [regex]::Match($t, "^([\d,]+) (?:person|people) in $([regex]::Escape($column))'s Active Users")
            if ($m.Success) { return [int] ($m.Groups[1].Value -replace ',', '') }
        }
        [DBNull]::Value
    }
    $meta = New-Object System.Data.DataTable 'Week'
    foreach ($c in @(@('WeekStart', [datetime]), @('WeekEnding', [datetime]), @('WeekLabel', [string]), @('DataThrough', [datetime]), @('DataComplete', [bool]),
                     @('GroupsCounted', [datetime]), @('GroupCount', [string]), @('M365Group', [string]), @('M365Estimated', [bool]), @('GroupsFirstCounted', [datetime]),
                     @('ChatGroup', [string]), @('ReportingTimeZone', [string]), @('M365OutsideGroup', [int]), @('ChatOutsideGroup', [int]))) {
        [void] $meta.Columns.Add($c[0], $c[1])
    }
    $m = $meta.NewRow()
    $m.WeekStart = $last.WeekStart; $m.WeekEnding = $last.WeekEnding
    $m.WeekLabel = ([string] $sum['B3']) -replace '^Week of ', ''
    $m.DataThrough = & $date $through.Groups[1].Value
    $m.DataComplete = $through.Groups[2].Value -eq 'True'
    $m.GroupsCounted = $(if ($counted.Success) { & $date $counted.Groups[1].Value } else { [DBNull]::Value })
    $m.GroupCount = $(if ((& $note 'Who is counted').StartsWith('This report counts everyone')) { 'All' } else { 'Enabled' })
    # The Notes sheet names a column's group, or the placeholder Get-ReportNoteRow writes when none was named.
    $m.M365Group = $(if ($groups.Success -and $groups.Groups[1].Value -ne 'CopilotLicenseGroup') { $groups.Groups[1].Value } else { [DBNull]::Value })
    $m.ChatGroup = $(if ($groups.Success -and $groups.Groups[2].Value -ne 'CopilotChatGroup') { $groups.Groups[2].Value } else { [DBNull]::Value })
    $m.M365Estimated = $last.M365Estimated
    $m.GroupsFirstCounted = $(if ($first.Success) { & $date $first.Groups[1].Value } else { [DBNull]::Value })
    $m.ReportingTimeZone = $(if ($zone.Success) { $zone.Groups[1].Value } else { [DBNull]::Value })
    $m.M365OutsideGroup = & $outside 'M365 Copilot'
    $m.ChatOutsideGroup = & $outside 'Copilot Chat'
    $meta.Rows.Add($m)

    # The table, as the Summary sheet has it.
    $table = New-Object System.Data.DataTable 'Table'
    foreach ($c in @(@('SortOrder', [int]), @('Metric', [string]), @('WeekM365', [long]), @('WeekChat', [long]))) { [void] $table.Columns.Add($c[0], $c[1]) }
    for ($r = 7; $r -le 10; $r++) {
        $row = $table.NewRow()
        $row.SortOrder = $r - 6; $row.Metric = [string] $sum["B$r"]; $row.WeekM365 = & $num $sum["C$r"]; $row.WeekChat = & $num $sum["D$r"]
        $table.Rows.Add($row)
    }
    $ds = New-Object System.Data.DataSet
    $ds.Tables.Add($meta); $ds.Tables.Add($table); $ds.Tables.Add($weeks)

    $line = ([string] $sum['B12']) -replace ' The Notes sheet says how each figure is counted\.$', ''
    # The notice the email had above its table when it went before the data was complete, in the script's words.
    $warnings = @(if (-not $m.DataComplete) { "The data reaches $($through.Groups[1].Value) so far, so the last days of the week may be low." })
    $stories = [object[]] @()
    if ($x.ContainsKey('Stories')) { $stories = $null }
    [pscustomobject] @{
        Week = [datetime] $last.WeekEnding; Data = $ds; GroupCount = [string] $m.GroupCount; Weeks = $weeks.Rows.Count
        Line = $line; Notes = $notes.ToArray(); Warnings = $warnings; Stories = $stories
    }
}

function Import-KeptWorkbook {
    <#
        Keeps a copy of each emailed week that has none, from the workbook its send kept (reports\<yyyy-MM-dd>\Copilot
        weekly report <yyyy-MM-dd>.xlsx under the scripts' folder, or the -Workbook files named): only a week recorded as
        Sent in audit.WeeklyReportSend, and never over a copy already kept. One line a workbook, and a total.
    #>
    param($Connection, [string[]] $Files)
    $kept = 0; $skipped = 0
    foreach ($f in $Files) {
        $name = [IO.Path]::GetFileNameWithoutExtension($f)
        $stampMatch = [regex]::Match($name, '(\d{4}-\d{2}-\d{2})$')
        try {
            $book = ConvertFrom-KeptWorkbook -Path $f
            $stamp = $book.Week.ToString('yyyy-MM-dd')
            if ($stampMatch.Success -and $stampMatch.Groups[1].Value -ne $stamp) { throw "it holds the week ending $stamp, not the week its name gives." }
            $record = Get-SendRecord -Connection $Connection -Week $book.Week
            if (-not $record -or [string] $record.Status -ne 'Sent') { Write-ReportLog "${stamp}: not kept, no send of this week is recorded ($f)."; $skipped++; continue }
            $stored = Save-ReportSnapshot -Connection $Connection -Week $book.Week -Data $book.Data -GroupCount $book.GroupCount -Weeks $book.Weeks `
                -Line $book.Line -Notes $book.Notes -Warnings $book.Warnings -Stories $book.Stories -Source 'Workbook' -KeepExisting
            if ($stored) { Write-ReportLog "${stamp}: kept as emailed, from $f."; $kept++ }
            else { Write-ReportLog "${stamp}: not kept, a copy of this week is already kept."; $skipped++ }
        }
        catch { Write-ReportLog "Not kept from ${f}: $($_.Exception.Message)" 'WARN'; $skipped++ }
    }
    Write-ReportLog "Kept $kept emailed $(if ($kept -eq 1) { 'week' } else { 'weeks' }) from $(if ($kept -eq 1) { 'its workbook' } else { 'their workbooks' }); $skipped not."
    $kept
}

# ===========================================================================
# Formatting
# ===========================================================================

function Format-Count {
    param($Value)
    if ($null -eq $Value -or $Value -is [DBNull]) { return [string] $script:EnDash }
    ([long] $Value).ToString('#,##0', [Globalization.CultureInfo]::InvariantCulture)
}

function ConvertTo-Html5Text {
    param([string] $Text)
    [System.Net.WebUtility]::HtmlEncode($Text)
}

$script:Palette = @{
    Navy      = '#1F3B5A'   # enabled line, headings
    Orange    = '#E8743B'   # active line
    AreaFill  = '#BCCFE0'   # actions area
    AreaEdge  = '#8FAAC4'
    HeadDark  = '#1F5C7A'   # table header
    SubHead   = '#BDD7EE'
    RowA      = '#DDEBF7'
    RowB      = '#CFE2F3'
    Label     = '#24607F'
    Grid      = '#E3E8EE'
    Text      = '#1B1B1B'
    Muted     = '#5F6B76'
}

# ===========================================================================
# Charts (PNG, for the email)
# ===========================================================================

function Get-NiceMax {
    <# A round axis maximum at or above Value: 1, 2, 2.5 or 5 times a power of ten. #>
    param([double] $Value)
    if ($Value -le 0) { return 10 }
    $p = [math]::Pow(10, [math]::Floor([math]::Log10($Value)))
    foreach ($m in 1, 2, 2.5, 5, 10) { if ($m * $p -ge $Value) { return $m * $p } }
    10 * $p
}

function New-WeeklyChartPng {
    <#
        One chart: users enabled and active users as lines on the left axis,
        actions taken as an area on the right axis, one point per week.
        Drawn at twice the size it is shown at, so it stays sharp.
    #>
    param(
        [string] $Title, [System.Data.DataTable] $Weeks, [string] $Prefix,
        [string] $EnabledName, [string] $ActiveName, [string] $ActionsName, [string] $Path
    )
    Add-Type -AssemblyName System.Drawing
    Add-Type -AssemblyName System.Windows.Forms
    Add-Type -AssemblyName System.Windows.Forms.DataVisualization
    $ns = 'System.Windows.Forms.DataVisualization.Charting'
    $k = 2
    $font = { param([float] $size, [Drawing.FontStyle] $style = 'Regular') New-Object Drawing.Font('Segoe UI', ($size * $k), $style, [Drawing.GraphicsUnit]::Pixel) }
    $col = { param([string] $hex, [int] $alpha = 255) $c = [Drawing.ColorTranslator]::FromHtml($hex); [Drawing.Color]::FromArgb($alpha, $c) }

    $chart = New-Object "$ns.Chart"
    $chart.Width = 900 * $k
    $chart.Height = 380 * $k
    $chart.BackColor = [Drawing.Color]::White
    $chart.AntiAliasing = [System.Windows.Forms.DataVisualization.Charting.AntiAliasingStyles]::All
    $chart.TextAntiAliasingQuality = [System.Windows.Forms.DataVisualization.Charting.TextAntiAliasingQuality]::High

    $t = New-Object "$ns.Title"
    $t.Text = $Title
    $t.Font = & $font 17 ([Drawing.FontStyle]::Bold)
    $t.ForeColor = & $col $script:Palette.Navy
    $t.Alignment = [Drawing.ContentAlignment]::TopLeft
    [void] $chart.Titles.Add($t)

    $area = New-Object "$ns.ChartArea" 'main'
    $area.BackColor = [Drawing.Color]::White
    $area.Position.Auto = $false
    $area.Position.X = 1; $area.Position.Y = 9; $area.Position.Width = 98; $area.Position.Height = 78

    $enabledMax = 0.0; $activeMax = 0.0; $actionsMax = 0.0
    foreach ($r in $Weeks.Rows) {
        if (-not ($r["${Prefix}Enabled"] -is [DBNull])) { $enabledMax = [math]::Max($enabledMax, [double] $r["${Prefix}Enabled"]) }
        $activeMax = [math]::Max($activeMax, [double] $r["${Prefix}Active"])
        $actionsMax = [math]::Max($actionsMax, [double] $r["${Prefix}Actions"])
    }
    # Lines in the upper part, the area in the lower part, so their labels stay apart.
    $yMax = Get-NiceMax ([math]::Max($enabledMax, $activeMax) * 1.12)
    $y2Max = Get-NiceMax ($actionsMax * 1.55)

    foreach ($ax in $area.AxisY, $area.AxisY2) {
        $ax.Minimum = 0
        $ax.LabelStyle.Format = '#,##0'
        $ax.LabelStyle.Font = & $font 11
        $ax.LabelStyle.ForeColor = & $col $script:Palette.Muted
        $ax.LineColor = [Drawing.Color]::Transparent
        $ax.MajorTickMark.Enabled = $false
        $ax.IsLabelAutoFit = $false
    }
    $area.AxisY.Maximum = $yMax
    $area.AxisY.Interval = $yMax / 5
    $area.AxisY.MajorGrid.LineColor = & $col $script:Palette.Grid
    $area.AxisY.MajorGrid.LineDashStyle = [System.Windows.Forms.DataVisualization.Charting.ChartDashStyle]::Solid
    $area.AxisY.Title = 'Users'
    $area.AxisY.TitleFont = & $font 11
    $area.AxisY.TitleForeColor = & $col $script:Palette.Muted
    $area.AxisY2.Enabled = [System.Windows.Forms.DataVisualization.Charting.AxisEnabled]::True
    $area.AxisY2.Maximum = $y2Max
    $area.AxisY2.Interval = $y2Max / 5
    $area.AxisY2.MajorGrid.Enabled = $false
    $area.AxisY2.Title = 'Actions taken'
    $area.AxisY2.TitleFont = & $font 11
    $area.AxisY2.TitleForeColor = & $col $script:Palette.Muted

    $area.AxisX.Interval = 1
    $area.AxisX.MajorGrid.Enabled = $false
    $area.AxisX.MajorTickMark.Enabled = $false
    $area.AxisX.LineColor = & $col '#B8C2CC'
    $area.AxisX.LabelStyle.Font = & $font 10.5
    $area.AxisX.LabelStyle.ForeColor = & $col $script:Palette.Muted
    $area.AxisX.IsLabelAutoFit = $false
    $area.AxisX.IsMarginVisible = $true
    $area.AxisX.Title = 'Week of (Saturday)'
    $area.AxisX.TitleFont = & $font 11
    $area.AxisX.TitleForeColor = & $col $script:Palette.Muted
    [void] $chart.ChartAreas.Add($area)

    $legend = New-Object "$ns.Legend"
    $legend.Docking = [System.Windows.Forms.DataVisualization.Charting.Docking]::Bottom
    $legend.Alignment = [Drawing.StringAlignment]::Center
    $legend.Font = & $font 12
    $legend.ForeColor = & $col $script:Palette.Text
    $legend.IsTextAutoFit = $false
    [void] $chart.Legends.Add($legend)

    $sArea = New-Object "$ns.Series" $ActionsName
    $sArea.ChartType = [System.Windows.Forms.DataVisualization.Charting.SeriesChartType]::Area
    $sArea.YAxisType = [System.Windows.Forms.DataVisualization.Charting.AxisType]::Secondary
    $sArea.Color = & $col $script:Palette.AreaFill 190
    $sArea.BorderColor = & $col $script:Palette.AreaEdge
    $sArea.BorderWidth = 2 * $k
    $sArea.IsValueShownAsLabel = $true
    $sArea.LabelFormat = '#,##0'
    $sArea.Font = & $font 10.5
    $sArea.LabelForeColor = & $col '#46586A'

    $sEnabled = New-Object "$ns.Series" $EnabledName
    $sActive = New-Object "$ns.Series" $ActiveName
    foreach ($pair in @(@($sEnabled, $script:Palette.Navy, 'Top'), @($sActive, $script:Palette.Orange, 'Bottom'))) {
        $s = $pair[0]
        $s.ChartType = [System.Windows.Forms.DataVisualization.Charting.SeriesChartType]::Line
        $s.Color = & $col $pair[1]
        $s.BorderWidth = 3 * $k
        $s.MarkerStyle = [System.Windows.Forms.DataVisualization.Charting.MarkerStyle]::Circle
        $s.MarkerSize = 7 * $k
        $s.MarkerColor = [Drawing.Color]::White
        $s.MarkerBorderColor = & $col $pair[1]
        $s.MarkerBorderWidth = 2 * $k
        $s.IsValueShownAsLabel = $true
        $s.LabelFormat = '#,##0'
        $s.Font = & $font 10.5 ([Drawing.FontStyle]::Bold)
        $s.LabelForeColor = & $col $pair[1]
        $s['LabelStyle'] = $pair[2]
    }

    # The values go in as objects: with a number as the second argument, Windows
    # PowerShell picks AddXY(double, double[]) and cannot turn the label "7/25"
    # into the X number. As an object the label becomes the point's axis label.
    foreach ($r in $Weeks.Rows) {
        $x = [object] [string] $r['WeekLabel']
        [void] $sArea.Points.AddXY($x, [object[]] @([double] $r["${Prefix}Actions"]))
        # A week before the nightly AD load counted the groups has no Users Enabled: a gap, not a zero.
        if ($r["${Prefix}Enabled"] -is [DBNull]) {
            $i = $sEnabled.Points.AddXY($x, [object[]] @([double] 0))
            $sEnabled.Points[$i].IsEmpty = $true
        }
        else { [void] $sEnabled.Points.AddXY($x, [object[]] @([double] $r["${Prefix}Enabled"])) }
        [void] $sActive.Points.AddXY($x, [object[]] @([double] $r["${Prefix}Active"]))
    }
    $sEnabled.EmptyPointStyle.Color = [Drawing.Color]::Transparent
    $sEnabled.EmptyPointStyle.MarkerStyle = [System.Windows.Forms.DataVisualization.Charting.MarkerStyle]::None
    $sEnabled.EmptyPointStyle.IsValueShownAsLabel = $false
    # Only the last week's value is bold and larger: the one the table reports.
    foreach ($s in $sArea, $sEnabled, $sActive) {
        $last = $s.Points[$s.Points.Count - 1]
        if (-not $last.IsEmpty) { $last.Font = & $font 12 ([Drawing.FontStyle]::Bold) }
    }

    [void] $chart.Series.Add($sArea)
    [void] $chart.Series.Add($sEnabled)
    [void] $chart.Series.Add($sActive)
    $chart.SaveImage($Path, [System.Windows.Forms.DataVisualization.Charting.ChartImageFormat]::Png)
    $chart.Dispose()
}

# ===========================================================================
# The email (HTML)
# ===========================================================================

function Test-GroupCountAll {
    <# True when Users Enabled counts every group member, disabled accounts included (the dashboard's
       WeeklyReportGroupCount, Admin > Alerts and digests; 3.1.3). An older procedure has no GroupCount: enabled only. #>
    param($Meta)
    $Meta.Table.Columns.Contains('GroupCount') -and -not ($Meta.GroupCount -is [DBNull]) -and [string] $Meta.GroupCount -eq 'All'
}

function Get-MetaText {
    <# A text column of the week's row, or '' when it is NULL or an older procedure does not return it. #>
    param($Meta, [string] $Name)
    if (-not $Meta.Table.Columns.Contains($Name) -or $Meta.$Name -is [DBNull]) { return '' }
    ([string] $Meta.$Name).Trim()
}

function Get-ReportLine {
    <# The one line under the table: who the two people rows count, that the other two count all use, and a gap in this week's Users Enabled. The workbook's Notes sheet has the rest. #>
    param($Meta, [System.Data.DataTable] $Table)
    $line = if (Test-GroupCountAll $Meta) { 'Users include disabled accounts and people who have left.' } else { 'Users leave out disabled accounts.' }
    $line += ' Actions and alerts count all use in the week.'
    $noM365 = $Table.Rows[0].WeekM365 -is [DBNull]; $noChat = $Table.Rows[0].WeekChat -is [DBNull]
    if (Test-M365Estimated $Meta) { $line += " M365 Copilot users enabled is an estimate this week$(if ($noChat) { ', and Copilot Chat''s was not counted' })." }
    elseif ($noM365 -and $noChat) { $line += ' Users enabled was not counted this week.' }
    elseif ($noM365 -or $noChat) { $line += " $(if ($noChat) { 'Copilot Chat' } else { 'M365 Copilot' }) users enabled was not counted this week." }
    $line
}

function Test-M365Estimated {
    <# True when the reported week is before the groups were first counted, so M365 Copilot's Users Enabled is the license holders (3.1.3). #>
    param($Meta)
    $Meta.Table.Columns.Contains('M365Estimated') -and -not ($Meta.M365Estimated -is [DBNull]) -and [bool] $Meta.M365Estimated
}

function Get-ReportNote {
    <# For the workbook's Notes sheet: what is estimated or not counted, and who is in Active Users and not in Users Enabled. #>
    param($Meta, [System.Data.DataTable] $Weeks)
    $notes = New-Object System.Collections.Generic.List[string]
    if ($Weeks -and $Weeks.Columns.Contains('M365Estimated')) {
        $est = @($Weeks.Rows | Where-Object { -not ($_.M365Estimated -is [DBNull]) -and [bool] $_.M365Estimated })
        if ($est.Count -gt 0) {
            $first = Get-MetaText $Meta 'GroupsFirstCounted'
            $since = if ($first) { ' (the AD groups were first counted on ' + ([datetime] $Meta.GroupsFirstCounted).ToString('M/d/yyyy', [Globalization.CultureInfo]::InvariantCulture) + ')' } else { '' }
            $notes.Add("M365 Copilot Users Enabled is estimated for $($est.Count) of the weeks shown$since, from the people holding a Microsoft 365 Copilot license on each week's last day. Copilot Chat Users Enabled has no such history and is blank for those weeks.")
        }
    }
    if ($Meta.GroupsCounted -is [DBNull] -and -not (Test-M365Estimated $Meta)) {
        $notes.Add('Users Enabled was not counted this week: the nightly AD load counts the two groups named on the dashboard (Admin > Directory quality) or in copilot-audit.settings.psd1, from the night they are set.')
    }
    foreach ($o in @(@('M365OutsideGroup', 'the Copilot license group', 'M365 Copilot'), @('ChatOutsideGroup', 'the Copilot Chat group', 'Copilot Chat'))) {
        if ($Meta.($o[0]) -is [DBNull] -or [int] $Meta.($o[0]) -le 0) { continue }
        if ($o[0] -eq 'M365OutsideGroup' -and (Test-M365Estimated $Meta)) { continue }   # that week's Users Enabled is the license holders, not the group
        $one = [int] $Meta.($o[0]) -eq 1
        $notes.Add("$(Format-Count $Meta.($o[0])) $(if ($one) { 'person' } else { 'people' }) in $($o[2])'s Active Users $(if ($one) { 'was' } else { 'were' }) not found among the members of $($o[1]), so $(if ($one) { 'is' } else { 'are' }) not in its Users Enabled.")
    }
    , $notes.ToArray()
}

function Get-ReportNoteRow {
    <# The workbook's Notes sheet, row by row: each figure's definition, then this week's notes (Get-ReportNote). The copy
       kept for the dashboard keeps these rows as they were written, so its Weekly report shows the same words. #>
    param($Meta, [System.Data.DataTable] $Weeks)
    $through = ([datetime] $Meta.DataThrough).ToString('M/d/yyyy', [Globalization.CultureInfo]::InvariantCulture)
    $groupsDay = if ($Meta.GroupsCounted -is [DBNull]) { 'not counted this week' } else { 'counted on ' + ([datetime] $Meta.GroupsCounted).ToString('M/d/yyyy', [Globalization.CultureInfo]::InvariantCulture) }
    $members = if (Test-GroupCountAll $Meta) { 'Every member, disabled accounts included,' } else { 'The members whose AD account is enabled' }
    $countAll = Test-GroupCountAll $Meta
    $whoCounted = if ($countAll) { 'This report counts everyone: Users Enabled every member of the groups, and Active Users everyone who used Copilot, including accounts since disabled and people who have left (the dashboard setting, or -IncludeDisabled). Actions taken and Security Alerts count all use.' }
                  else { 'Users Enabled and Active Users count only accounts enabled today: accounts since disabled and people who have left are not among them. Actions taken and Security Alerts count all use, theirs included. To count everyone, set the dashboard (Admin > Alerts and digests) or run with -IncludeDisabled.' }
    $activeText = if ($countAll) { 'Everyone who used Copilot in the week' } else { 'People whose AD account is enabled today who used Copilot in the week' }
    $notes = @(
        @('Week', "Saturday 00:00 to Friday 23:59:59.9999 in the reporting time zone ($($Meta.ReportingTimeZone)): the weeks the dashboard and Power BI model use."),
        @('M365 Copilot', 'Use made with a Microsoft 365 Copilot license at the time of use.'),
        @('Copilot Chat', 'Use made without a Copilot license (including use the license history could not place).'),
        @('Who is counted', $whoCounted),
        @('Users Enabled', "$members of each column's AD group (M365 Copilot: $(if ($g = Get-MetaText $Meta 'M365Group') { $g } else { 'CopilotLicenseGroup' }); Copilot Chat: $(if ($g = Get-MetaText $Meta 'ChatGroup') { $g } else { 'CopilotChatGroup' }); named on the dashboard, Admin > Directory quality, or in copilot-audit.settings.psd1), nested groups included, as the nightly AD load counted them on the last day it ran in the week ($groupsDay). Blank for a week before the groups were counted."),
        @('Active Users', "$activeText, with a license (M365 Copilot) or without one (Copilot Chat). Someone licensed part-way through a week can be in both."),
        @('Actions taken', 'Interactions: one for each Copilot audit record, a prompt and its answer. Not sessions.'),
        @('Security Alerts', 'One per flag: jailbreak attempts, plus prompt injections in content Copilot read, plus resources a Purview policy blocked (an outcome other than None). An interaction with two flags counts two; a resource that only failed to load is not counted.'),
        @('Data through', "$through. Data is complete when it reaches the Monday after the week: $([bool] $Meta.DataComplete)."),
        @('Source', 'bi.usp_WeeklyCopilotReport in the Copilot database.')
    )
    foreach ($note in (Get-ReportNote $Meta $Weeks)) { $notes += , @('This week', $note) }
    , $notes
}

function Format-StoryAttribution {
    <#
        Who said it, as the dashboard's Success stories page shows it (SuccessStories.Attribution): the name where the
        person agreed and privacy mode is off; else "A colleague in <department>" where the department has at least the
        minimum group size; else "A colleague".
    #>
    param([string] $DisplayName, [string] $Unit, [bool] $MayName, [bool] $PrivacyMode, [int] $UnitSize, [int] $MinGroupSize)
    if ($MayName -and -not $PrivacyMode -and $DisplayName.Trim()) {
        if ($Unit.Trim()) { return $DisplayName.Trim() + ', ' + $Unit.Trim() }
        return $DisplayName.Trim()
    }
    if ($Unit.Trim() -and $UnitSize -ge [Math]::Max(1, $MinGroupSize)) { return 'A colleague in ' + $Unit.Trim() }
    'A colleague'
}

function Get-ReportStory {
    <#
        The success stories for this report: approved or sent, ticked, not deleted, oldest approved first, up to
        StoriesPerReport. -All instead gives every approved or sent story, for the workbook's Stories sheet. None when the
        database has no dash.SuccessStory (before 3.1.6) or StoriesPerReport is 0.
    #>
    param($Connection, [switch] $All)
    if (-not $script:StoriesOffered) { return }
    $sql = @"
IF OBJECT_ID(N'dash.SuccessStory', N'U') IS NULL BEGIN SELECT TOP (0) 1 AS StoryId; RETURN; END;
DECLARE @n INT = TRY_CAST((SELECT Value FROM dash.Setting WHERE Name = N'StoriesPerReport') AS INT);
IF @n IS NULL SET @n = 3;
IF @n < 0 SET @n = 0;
IF @n > 10 SET @n = 10;
IF @all = 1 SET @n = 100000;
DECLARE @min INT = ISNULL(TRY_CAST((SELECT Value FROM dash.Setting WHERE Name = N'MinGroupSize') AS INT), 5);
DECLARE @privacy BIT = 0;
IF OBJECT_ID(N'audit.PipelineSetting', N'U') IS NOT NULL
    SELECT @privacy = CASE WHEN Value = N'Pseudonymize' THEN 1 ELSE 0 END FROM audit.PipelineSetting WHERE Name = N'PrivacyMode';
SELECT TOP (@n) s.StoryId, s.Quote, s.App, s.UseCase, s.MinutesSaved, s.DisplayName, s.Unit, s.MayName, s.Status, s.ApprovedUtc,
       @privacy AS PrivacyMode, @min AS MinGroupSize,
       (SELECT COUNT(*) FROM dash.Person AS p WHERE p.AccountEnabled = 1 AND p.Department = s.Unit) AS UnitSize,
       (SELECT STRING_AGG(CONVERT(NVARCHAR(10), x.SentWeek, 23), N', ') FROM dash.SuccessStorySend AS x WHERE x.StoryId = s.StoryId) AS Sends
FROM dash.SuccessStory AS s
WHERE s.Deleted = 0 AND s.Status IN ('Approved', 'Sent') AND (@all = 1 OR s.IncludeNext = 1)
ORDER BY s.ApprovedUtc, s.StoryId;
"@
    $ds = Invoke-ReportQuery $Connection $sql @{ '@all' = [bool] $All }
    $out = New-Object System.Collections.Generic.List[object]
    foreach ($r in $ds.Tables[0].Rows) {
        if (-not $ds.Tables[0].Columns.Contains('Quote')) { break }
        $text = { param($v) if ($v -is [DBNull] -or $null -eq $v) { '' } else { [string] $v } }
        $out.Add([pscustomobject]@{
            StoryId = [int] $r.StoryId
            Quote = [string] $r.Quote
            Who = Format-StoryAttribution -DisplayName (& $text $r.DisplayName) -Unit (& $text $r.Unit) -MayName ([bool] $r.MayName) `
                -PrivacyMode ([bool] $r.PrivacyMode) -UnitSize ([int] $r.UnitSize) -MinGroupSize ([int] $r.MinGroupSize)
            App = & $text $r.App
            UseCase = & $text $r.UseCase
            MinutesSaved = if ($r.MinutesSaved -is [DBNull]) { $null } else { [int] $r.MinutesSaved }
            Status = [string] $r.Status
            Sends = & $text $r.Sends
        })
    }
    , $out.ToArray()
}

function Complete-ReportStory {
    <# After a send: each story quoted is stamped with the week, set to Sent, and its tick cleared. #>
    param($Connection, [object[]] $Stories, [datetime] $Week)
    foreach ($s in $Stories) {
        [void] (Invoke-ReportQuery $Connection @'
IF NOT EXISTS (SELECT 1 FROM dash.SuccessStorySend WHERE StoryId = @id AND SentWeek = @w)
    INSERT INTO dash.SuccessStorySend (StoryId, SentWeek) VALUES (@id, @w);
UPDATE dash.SuccessStory SET Status = 'Sent', IncludeNext = 0, UpdatedBy = N'weekly report', UpdatedUtc = SYSUTCDATETIME()
WHERE StoryId = @id AND Status IN ('Approved', 'Sent');
'@ @{ '@id' = $s.StoryId; '@w' = $Week.Date })
    }
}

function Get-StoryDetail {
    param($Story)
    $parts = @($Story.App, $Story.UseCase) | Where-Object { $_ }
    if ($null -ne $Story.MinutesSaved) { $parts += ('{0:N0} minutes saved a week' -f $Story.MinutesSaved) }
    $parts -join ' - '
}

function Send-StoryReminder {
    <#
        The day before the send day, from the send time: one reminder a week to StoriesReminderTo (dashboard setting) when
        stories wait for review or none is ticked. Recorded in dash.Setting StoriesReminderWeek, so it goes once a week.
    #>
    param($Connection, [datetime] $Week)
    if (-not $script:StoriesOffered) { return }
    $ds = Invoke-ReportQuery $Connection @'
IF OBJECT_ID(N'dash.SuccessStory', N'U') IS NULL BEGIN SELECT CAST(NULL AS NVARCHAR(400)) AS ToList, 0 AS Waiting, 0 AS Ticked, CAST(NULL AS NVARCHAR(400)) AS Done; RETURN; END;
SELECT (SELECT Value FROM dash.Setting WHERE Name = N'StoriesReminderTo') AS ToList,
       (SELECT COUNT(*) FROM dash.SuccessStory WHERE Deleted = 0 AND Status = 'Entered') AS Waiting,
       (SELECT COUNT(*) FROM dash.SuccessStory WHERE Deleted = 0 AND IncludeNext = 1 AND Status IN ('Approved', 'Sent')) AS Ticked,
       (SELECT Value FROM dash.Setting WHERE Name = N'StoriesReminderWeek') AS Done;
'@
    $r = $ds.Tables[0].Rows[0]
    $to = if ($r.ToList -is [DBNull]) { @() } else { @(([string] $r.ToList) -split '[;,]' | ForEach-Object { $_.Trim() } | Where-Object { $_ }) }
    $stamp = $Week.ToString('yyyy-MM-dd')
    if ($to.Count -eq 0 -or (($r.Done -isnot [DBNull]) -and [string] $r.Done -eq $stamp)) { return }
    $waiting = [int] $r.Waiting; $ticked = [int] $r.Ticked
    if ($waiting -eq 0 -and $ticked -gt 0) { return }
    $lines = @()
    if ($waiting -gt 0) { $lines += "$waiting success $(if ($waiting -eq 1) { 'story waits' } else { 'stories wait' }) for review." }
    $lines += if ($ticked -eq 0) { 'No story is ticked for tomorrow''s weekly report, so it will have no "In their words".' } else { "$ticked $(if ($ticked -eq 1) { 'story is' } else { 'stories are' }) ticked for tomorrow's weekly report." }
    $lines += 'Review them on the dashboard: Success stories.'
    $text = $lines -join "`r`n"
    $html = '<div style="font-family:''Segoe UI'',Arial,sans-serif;font-size:14px;">' + (($lines | ForEach-Object { ConvertTo-Html5Text $_ }) -join '<br>') + '</div>'
    try {
        $mail = Get-DashboardMail $Connection
        Send-ReportMail -Mail $mail -Subject 'Success stories for tomorrow''s Copilot weekly report' -Html $html -Text $text -ImageFiles @{} -Workbook $null -ToList $to -CcList @() -BccList @()
        [void] (Invoke-ReportQuery $Connection @'
UPDATE dash.Setting SET Value = @w, UpdatedBy = N'weekly report', UpdatedUtc = SYSUTCDATETIME() WHERE Name = N'StoriesReminderWeek';
IF @@ROWCOUNT = 0 INSERT INTO dash.Setting (Name, Value, Description, UpdatedBy)
    VALUES (N'StoriesReminderWeek', @w, N'The week the success stories reminder last went for (the weekly report keeps it).', N'weekly report');
'@ @{ '@w' = $stamp })
        Write-ReportLog "Success stories reminder sent to $($to -join '; ') ($waiting waiting, $ticked ticked)."
    }
    catch { Write-ReportLog "The success stories reminder was not sent: $($_.Exception.Message)" 'WARN' }
}

function New-ReportHtml {
    param($Meta, [System.Data.DataTable] $Table, [hashtable] $Images, [string[]] $Warnings, [object[]] $Stories = @(), [bool] $HasWorkbook = $true)
    $p = $script:Palette
    $f = "font-family:'Segoe UI',Arial,sans-serif;"
    $weekLabel = ConvertTo-Html5Text ([string] $Meta.WeekLabel)

    $sb = New-Object System.Text.StringBuilder
    [void] $sb.Append("<!DOCTYPE html><html><head><meta charset=`"utf-8`"></head><body style=`"margin:0;padding:0;background:#ffffff;`">")
    [void] $sb.Append("<table role=`"presentation`" cellpadding=`"0`" cellspacing=`"0`" border=`"0`" width=`"920`" style=`"$f color:$($p.Text);`"><tr><td style=`"padding:16px 10px;`">")
    [void] $sb.Append("<div style=`"$f font-size:20px;font-weight:700;color:$($p.Navy);`">Copilot Chat and M365 Copilot: Adoption and Security</div>")
    [void] $sb.Append("<div style=`"$f font-size:13px;color:$($p.Muted);padding:4px 0 14px 0;`">Week of $weekLabel</div>")

    foreach ($w in $Warnings) {
        [void] $sb.Append("<div style=`"$f font-size:13px;background:#FFF4CE;border-left:4px solid #E3A400;padding:8px 12px;margin:0 0 12px 0;`">$(ConvertTo-Html5Text $w)</div>")
    }

    $th = "$f font-size:14px;font-weight:700;padding:9px 12px;text-align:center;border:1px solid #ffffff;"
    $td = "$f font-size:15px;padding:9px 12px;text-align:center;border:1px solid #ffffff;"
    [void] $sb.Append("<table cellpadding=`"0`" cellspacing=`"0`" border=`"0`" style=`"border-collapse:collapse;width:640px;`">")
    [void] $sb.Append("<tr><td rowspan=`"2`" style=`"$th background:$($p.HeadDark);width:260px;`"></td>")
    [void] $sb.Append("<td colspan=`"2`" style=`"$th background:$($p.HeadDark);color:#ffffff;font-size:16px;`">Week of $weekLabel</td></tr>")
    [void] $sb.Append("<tr><td style=`"$th background:$($p.SubHead);color:$($p.Text);`">M365 Copilot</td><td style=`"$th background:$($p.SubHead);color:$($p.Text);`">Copilot Chat</td></tr>")
    $i = 0
    foreach ($r in $Table.Rows) {
        $bg = if ($i % 2 -eq 0) { $p.RowA } else { $p.RowB }
        [void] $sb.Append("<tr><td style=`"$td background:$($p.Label);color:#ffffff;text-align:left;font-size:15px;`">$(ConvertTo-Html5Text ([string] $r.Metric))</td>")
        [void] $sb.Append("<td style=`"$td background:$bg;font-weight:600;`">$(Format-Count $r.WeekM365)</td><td style=`"$td background:$bg;font-weight:600;`">$(Format-Count $r.WeekChat)</td></tr>")
        $i++
    }
    [void] $sb.Append('</table>')

    $n = "$f font-size:12px;color:$($p.Muted);line-height:1.5;"
    [void] $sb.Append("<div style=`"$n padding:8px 0 0 0;`">$(ConvertTo-Html5Text (Get-ReportLine $Meta $Table))</div>")

    foreach ($key in 'Chat', 'M365') {
        if ($Images -and $Images.ContainsKey($key)) {
            [void] $sb.Append("<div style=`"padding:22px 0 0 0;`"><img src=`"$($Images[$key])`" width=`"900`" height=`"380`" alt=`"$key chart`" style=`"display:block;border:1px solid #E3E8EE;`"></div>")
        }
    }

    if ($Stories.Count) {
        [void] $sb.Append("<div style=`"$f font-size:16px;font-weight:700;color:$($p.Navy);padding:24px 0 6px 0;`">In their words</div>")
        foreach ($s in $Stories) {
            $detail = Get-StoryDetail $s
            [void] $sb.Append("<div style=`"$f border-left:4px solid $($p.Orange);background:$($p.RowA);padding:10px 14px;margin:0 0 10px 0;width:870px;`">")
            [void] $sb.Append("<div style=`"$f font-size:15px;line-height:1.5;color:$($p.Text);`">$([char] 0x201C)$(ConvertTo-Html5Text $s.Quote)$([char] 0x201D)</div>")
            [void] $sb.Append("<div style=`"$f font-size:12px;color:$($p.Muted);padding:4px 0 0 0;`">$([char] 0x2014) $(ConvertTo-Html5Text $s.Who)$(if ($detail) { ' &middot; ' + (ConvertTo-Html5Text $detail) })</div></div>")
        }
    }

    if ($HasWorkbook) { [void] $sb.Append("<div style=`"$n padding:18px 0 0 0;`">Definitions and weekly figures are in the attached workbook.</div>") }
    [void] $sb.Append('</td></tr></table></body></html>')
    $sb.ToString()
}

function New-ReportText {
    param($Meta, [System.Data.DataTable] $Table, [object[]] $Stories = @(), [bool] $HasWorkbook = $true, [string[]] $Warnings = @())
    $lines = New-Object System.Collections.Generic.List[string]
    $lines.Add("Copilot weekly report, week of $($Meta.WeekLabel)")
    foreach ($w in $Warnings) { if ($w) { $lines.Add(''); $lines.Add("Note: $w") } }
    $lines.Add('')
    $lines.Add(('{0,-26}{1,14}{2,14}' -f '', 'M365 Copilot', 'Copilot Chat'))
    foreach ($r in $Table.Rows) {
        $lines.Add(('{0,-26}{1,14}{2,14}' -f $r.Metric, (Format-Count $r.WeekM365), (Format-Count $r.WeekChat)))
    }
    $lines.Add('')
    $lines.Add((Get-ReportLine $Meta $Table))
    if ($Stories.Count) {
        $lines.Add('')
        $lines.Add('IN THEIR WORDS')
        foreach ($s in $Stories) {
            $detail = Get-StoryDetail $s
            $lines.Add('')
            $lines.Add('"' + $s.Quote + '"')
            $lines.Add('  - ' + $s.Who + $(if ($detail) { " ($detail)" }))
        }
    }
    if ($HasWorkbook) { $lines.Add(''); $lines.Add('Definitions and weekly figures are in the attached workbook.') }
    $lines -join "`r`n"
}

# ===========================================================================
# The workbook (EPPlus, through ImportExcel)
# ===========================================================================

function New-ComboChartXml {
    <#
        A complete chart part: users enabled and active users as lines on the
        left axis, actions taken as an area on the right axis. Written out in
        full, in the schema's element order, because this EPPlus writes a
        series' fill after its values and categories as numbers, which Excel
        repairs on open.
    #>
    param([string] $Title, [string] $Sheet, [string] $Categories,
          [string] $Enabled, [string] $EnabledName, [string] $Active, [string] $ActiveName,
          [string] $Actions, [string] $ActionsName, [double] $UsersMax, [double] $ActionsMax)
    $e = { param([string] $t) [System.Security.SecurityElement]::Escape($t) }
    $ref = { param([string] $r) "'" + $Sheet + "'!" + ((($r -split ':') | ForEach-Object { '$' + ($_ -replace '(\d+)', '$$$1') }) -join ':') }
    $font = { param([int] $size, [string] $hex, [bool] $bold)
        $b = if ($bold) { ' b="1"' } else { ' b="0"' }
        "<c:txPr><a:bodyPr/><a:lstStyle/><a:p><a:pPr><a:defRPr sz=`"$size`"$b><a:solidFill><a:srgbClr val=`"$hex`"/></a:solidFill><a:latin typeface=`"Segoe UI`"/></a:defRPr></a:pPr><a:endParaRPr lang=`"en-US`"/></a:p></c:txPr>" }
    $axTitle = { param([string] $t)
        "<c:title><c:tx><c:rich><a:bodyPr rot=`"-5400000`" vert=`"horz`"/><a:lstStyle/><a:p><a:pPr><a:defRPr sz=`"900`" b=`"0`"><a:solidFill><a:srgbClr val=`"5F6B76`"/></a:solidFill></a:defRPr></a:pPr><a:r><a:rPr lang=`"en-US`" sz=`"900`" b=`"0`"><a:solidFill><a:srgbClr val=`"5F6B76`"/></a:solidFill></a:rPr><a:t>$(& $e $t)</a:t></a:r></a:p></c:rich></c:tx><c:overlay val=`"0`"/></c:title>" }
    $axTitleH = { param([string] $t)
        "<c:title><c:tx><c:rich><a:bodyPr/><a:lstStyle/><a:p><a:pPr><a:defRPr sz=`"900`" b=`"0`"><a:solidFill><a:srgbClr val=`"5F6B76`"/></a:solidFill></a:defRPr></a:pPr><a:r><a:rPr lang=`"en-US`" sz=`"900`" b=`"0`"><a:solidFill><a:srgbClr val=`"5F6B76`"/></a:solidFill></a:rPr><a:t>$(& $e $t)</a:t></a:r></a:p></c:rich></c:tx><c:overlay val=`"0`"/></c:title>" }
    $cat = "<c:cat><c:strRef><c:f>$(& $e (& $ref $Categories))</c:f></c:strRef></c:cat>"
    $lineSer = { param([int] $i, [string] $range, [string] $name, [string] $hex, [string] $pos)
        "<c:ser><c:idx val=`"$i`"/><c:order val=`"$i`"/><c:tx><c:v>$(& $e $name)</c:v></c:tx>" +
        "<c:spPr><a:ln w=`"31750`" cap=`"rnd`"><a:solidFill><a:srgbClr val=`"$hex`"/></a:solidFill><a:round/></a:ln></c:spPr>" +
        "<c:marker><c:symbol val=`"circle`"/><c:size val=`"6`"/><c:spPr><a:solidFill><a:srgbClr val=`"FFFFFF`"/></a:solidFill><a:ln w=`"19050`"><a:solidFill><a:srgbClr val=`"$hex`"/></a:solidFill></a:ln></c:spPr></c:marker>" +
        "<c:dLbls><c:numFmt formatCode=`"#,##0`" sourceLinked=`"0`"/><c:spPr><a:noFill/><a:ln><a:noFill/></a:ln></c:spPr>$(& $font 800 $hex $true)" +
        "<c:dLblPos val=`"$pos`"/><c:showLegendKey val=`"0`"/><c:showVal val=`"1`"/><c:showCatName val=`"0`"/><c:showSerName val=`"0`"/><c:showPercent val=`"0`"/><c:showBubbleSize val=`"0`"/></c:dLbls>" +
        $cat + "<c:val><c:numRef><c:f>$(& $e (& $ref $range))</c:f></c:numRef></c:val><c:smooth val=`"0`"/></c:ser>" }

    $xml = '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>' +
        '<c:chartSpace xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart" xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">' +
        '<c:roundedCorners val="0"/><c:chart>' +
        "<c:title><c:tx><c:rich><a:bodyPr/><a:lstStyle/><a:p><a:pPr><a:defRPr sz=`"1300`" b=`"1`"/></a:pPr><a:r><a:rPr lang=`"en-US`" sz=`"1300`" b=`"1`"><a:solidFill><a:srgbClr val=`"1F3B5A`"/></a:solidFill><a:latin typeface=`"Segoe UI`"/></a:rPr><a:t>$(& $e $Title)</a:t></a:r></a:p></c:rich></c:tx><c:overlay val=`"0`"/></c:title>" +
        '<c:autoTitleDeleted val="0"/><c:plotArea><c:layout/>' +
        # the area first, so it is drawn behind the lines
        '<c:areaChart><c:grouping val="standard"/><c:varyColors val="0"/>' +
        "<c:ser><c:idx val=`"2`"/><c:order val=`"2`"/><c:tx><c:v>$(& $e $ActionsName)</c:v></c:tx>" +
        '<c:spPr><a:solidFill><a:srgbClr val="BCCFE0"><a:alpha val="85000"/></a:srgbClr></a:solidFill><a:ln w="19050"><a:solidFill><a:srgbClr val="8FAAC4"/></a:solidFill></a:ln></c:spPr>' +
        "<c:dLbls><c:numFmt formatCode=`"#,##0`" sourceLinked=`"0`"/><c:spPr><a:noFill/><a:ln><a:noFill/></a:ln></c:spPr>$(& $font 800 '46586A' $false)" +
        '<c:showLegendKey val="0"/><c:showVal val="1"/><c:showCatName val="0"/><c:showSerName val="0"/><c:showPercent val="0"/><c:showBubbleSize val="0"/></c:dLbls>' +
        $cat + "<c:val><c:numRef><c:f>$(& $e (& $ref $Actions))</c:f></c:numRef></c:val></c:ser>" +
        '<c:axId val="30"/><c:axId val="40"/></c:areaChart>' +
        '<c:lineChart><c:grouping val="standard"/><c:varyColors val="0"/>' +
        (& $lineSer 0 $Enabled $EnabledName '1F3B5A' 't') + (& $lineSer 1 $Active $ActiveName 'E8743B' 'b') +
        '<c:marker val="1"/><c:axId val="10"/><c:axId val="20"/></c:lineChart>' +
        # users: the visible category axis and the left value axis
        '<c:catAx><c:axId val="10"/><c:scaling><c:orientation val="minMax"/></c:scaling><c:delete val="0"/><c:axPos val="b"/>' +
        (& $axTitleH 'Week of (Saturday)') + '<c:numFmt formatCode="General" sourceLinked="1"/><c:majorTickMark val="none"/><c:minorTickMark val="none"/><c:tickLblPos val="nextTo"/>' +
        '<c:spPr><a:ln w="9525"><a:solidFill><a:srgbClr val="B8C2CC"/></a:solidFill></a:ln></c:spPr>' + (& $font 800 '5F6B76' $false) +
        '<c:crossAx val="20"/><c:crosses val="autoZero"/><c:auto val="1"/><c:lblAlgn val="ctr"/><c:lblOffset val="100"/><c:noMultiLvlLbl val="0"/></c:catAx>' +
        "<c:valAx><c:axId val=`"20`"/><c:scaling><c:orientation val=`"minMax`"/><c:max val=`"$UsersMax`"/><c:min val=`"0`"/></c:scaling><c:delete val=`"0`"/><c:axPos val=`"l`"/>" +
        '<c:majorGridlines><c:spPr><a:ln w="9525"><a:solidFill><a:srgbClr val="E3E8EE"/></a:solidFill></a:ln></c:spPr></c:majorGridlines>' +
        (& $axTitle 'Users') + '<c:numFmt formatCode="#,##0" sourceLinked="0"/><c:majorTickMark val="none"/><c:minorTickMark val="none"/><c:tickLblPos val="nextTo"/>' +
        '<c:spPr><a:ln><a:noFill/></a:ln></c:spPr>' + (& $font 800 '5F6B76' $false) +
        "<c:crossAx val=`"10`"/><c:crosses val=`"autoZero`"/><c:crossBetween val=`"between`"/><c:majorUnit val=`"$($UsersMax / 5)`"/></c:valAx>" +
        # actions: a hidden category axis and the right value axis
        '<c:catAx><c:axId val="30"/><c:scaling><c:orientation val="minMax"/></c:scaling><c:delete val="1"/><c:axPos val="b"/><c:majorTickMark val="none"/><c:minorTickMark val="none"/><c:tickLblPos val="nextTo"/>' +
        '<c:crossAx val="40"/><c:crosses val="autoZero"/><c:auto val="1"/><c:lblAlgn val="ctr"/><c:lblOffset val="100"/><c:noMultiLvlLbl val="0"/></c:catAx>' +
        "<c:valAx><c:axId val=`"40`"/><c:scaling><c:orientation val=`"minMax`"/><c:max val=`"$ActionsMax`"/><c:min val=`"0`"/></c:scaling><c:delete val=`"0`"/><c:axPos val=`"r`"/>" +
        (& $axTitle 'Actions taken') + '<c:numFmt formatCode="#,##0" sourceLinked="0"/><c:majorTickMark val="none"/><c:minorTickMark val="none"/><c:tickLblPos val="nextTo"/>' +
        '<c:spPr><a:ln><a:noFill/></a:ln></c:spPr>' + (& $font 800 '5F6B76' $false) +
        "<c:crossAx val=`"30`"/><c:crosses val=`"max`"/><c:crossBetween val=`"between`"/><c:majorUnit val=`"$($ActionsMax / 5)`"/></c:valAx>" +
        '<c:spPr><a:noFill/><a:ln><a:noFill/></a:ln></c:spPr></c:plotArea>' +
        '<c:legend><c:legendPos val="b"/><c:overlay val="0"/>' + (& $font 900 '1B1B1B' $false) + '</c:legend>' +
        '<c:plotVisOnly val="1"/><c:dispBlanksAs val="gap"/></c:chart>' +
        '<c:spPr><a:solidFill><a:srgbClr val="FFFFFF"/></a:solidFill><a:ln w="9525"><a:solidFill><a:srgbClr val="E3E8EE"/></a:solidFill></a:ln></c:spPr>' +
        '<c:txPr><a:bodyPr/><a:lstStyle/><a:p><a:pPr><a:defRPr><a:latin typeface="Segoe UI"/></a:defRPr></a:pPr><a:endParaRPr lang="en-US"/></a:p></c:txPr>' +
        '</c:chartSpace>'
    $xml
}

function New-ReportWorkbook {
    param($Meta, [System.Data.DataTable] $Table, [System.Data.DataTable] $Weeks, [string] $Path, [object[]] $Library = @())
    Import-Module ImportExcel -ErrorAction Stop
    $color = { param([string] $hex) [Drawing.ColorTranslator]::FromHtml($hex) }
    $p = $script:Palette

    $pkg = New-Object OfficeOpenXml.ExcelPackage
    try {
        $ws = $pkg.Workbook.Worksheets.Add('Summary')
        $wd = $pkg.Workbook.Worksheets.Add('Weekly')
        $wn = $pkg.Workbook.Worksheets.Add('Notes')
        foreach ($sheet in $ws, $wd, $wn) { $sheet.Cells.Style.Font.Name = 'Segoe UI'; $sheet.Cells.Style.Font.Size = 10 }

        # ---- Weekly: one row per week ------------------------------------------
        $heads = 'Week of', 'Week start', 'Week ending',
                 'M365 Copilot users enabled', 'M365 Copilot active users', 'M365 Copilot actions taken', 'M365 Copilot security alerts',
                 'Copilot Chat users enabled', 'Copilot Chat active users', 'Copilot Chat actions taken', 'Copilot Chat security alerts',
                 'M365 Copilot users enabled from'
        $cols = 'WeekLabel', 'WeekStart', 'WeekEnding', 'M365Enabled', 'M365Active', 'M365Actions', 'M365Signals',
                'ChatEnabled', 'ChatActive', 'ChatActions', 'ChatSignals', 'M365Source'
        for ($c = 0; $c -lt $heads.Count; $c++) { $wd.Cells[1, ($c + 1)].Value = $heads[$c] }
        $row = 2
        foreach ($r in $Weeks.Rows) {
            for ($c = 0; $c -lt $cols.Count; $c++) {
                if ($cols[$c] -eq 'M365Source') {
                    # Where the week's M365 Copilot users enabled comes from (3.1.3): the AD group, or the license holders before it was counted.
                    $v = if ($r['M365Enabled'] -is [DBNull]) { $null }
                         elseif ($Weeks.Columns.Contains('M365Estimated') -and -not ($r['M365Estimated'] -is [DBNull]) -and [bool] $r['M365Estimated']) { 'Estimated from licenses' }
                         else { 'AD group' }
                    $wd.Cells[$row, ($c + 1)].Value = $v
                    continue
                }
                $v = $r[$cols[$c]]
                if ($v -is [DBNull]) { $v = $null }
                elseif ($c -ge 3) { $v = [double] $v }
                $wd.Cells[$row, ($c + 1)].Value = $v
            }
            $row++
        }
        $lastRow = $row - 1
        $wd.Cells["B2:C$lastRow"].Style.Numberformat.Format = 'm/d/yyyy'
        $wd.Cells["D2:K$lastRow"].Style.Numberformat.Format = '#,##0'
        $tbl = $wd.Tables.Add($wd.Cells["A1:L$lastRow"], 'WeeklyFigures')
        $tbl.TableStyle = [OfficeOpenXml.Table.TableStyles]::Medium2
        $wd.Column(1).Width = 14; $wd.Column(2).Width = 12; $wd.Column(3).Width = 12
        for ($c = 4; $c -le 11; $c++) { $wd.Column($c).Width = 17 }
        $wd.Column(12).Width = 22
        $wd.Row(1).Height = 32
        $wd.Cells['A1:L1'].Style.WrapText = $true
        $wd.View.FreezePanes(2, 2)

        # ---- Summary: the table, as in the email -----------------------------
        $ws.View.ShowGridLines = $false
        $ws.Column(1).Width = 2
        $ws.Column(2).Width = 30
        for ($c = 3; $c -le 4; $c++) { $ws.Column($c).Width = 34 }
        $ws.Cells['B2'].Value = 'Copilot Chat and M365 Copilot: Adoption and Security'
        $ws.Cells['B2'].Style.Font.Size = 15
        $ws.Cells['B2'].Style.Font.Bold = $true
        $ws.Cells['B2'].Style.Font.Color.SetColor((& $color $p.Navy))
        $ws.Cells['B3'].Value = "Week of $($Meta.WeekLabel)"
        $ws.Cells['B3'].Style.Font.Color.SetColor((& $color $p.Muted))

        $ws.Cells['C5:D5'].Merge = $true; $ws.Cells['C5'].Value = "Week of $($Meta.WeekLabel)"
        $ws.Cells['B5:B6'].Merge = $true
        $ws.Cells['C6'].Value = 'M365 Copilot'; $ws.Cells['D6'].Value = 'Copilot Chat'
        $fill = {
            param($range, [string] $hex, [string] $fontHex, [bool] $bold)
            $range.Style.Fill.PatternType = [OfficeOpenXml.Style.ExcelFillStyle]::Solid
            $range.Style.Fill.BackgroundColor.SetColor((& $color $hex))
            $range.Style.Font.Color.SetColor((& $color $fontHex))
            $range.Style.Font.Bold = $bold
        }
        & $fill $ws.Cells['B5:D5'] $p.HeadDark '#FFFFFF' $true
        & $fill $ws.Cells['B6'] $p.HeadDark '#FFFFFF' $true
        & $fill $ws.Cells['C6:D6'] $p.SubHead $p.Text $true
        $ws.Cells['C5:D5'].Style.Font.Size = 12
        $row = 7; $i = 0
        foreach ($r in $Table.Rows) {
            $ws.Cells[$row, 2].Value = [string] $r.Metric
            foreach ($pair in @(@(3, $r.WeekM365), @(4, $r.WeekChat))) {
                $ws.Cells[$row, $pair[0]].Value = $(if ($pair[1] -is [DBNull]) { $null } else { [double] $pair[1] })
            }
            $bg = if ($i % 2 -eq 0) { $p.RowA } else { $p.RowB }
            & $fill $ws.Cells[$row, 2] $p.Label '#FFFFFF' $false
            $ws.Cells[$row, 2].Style.Indent = 1
            & $fill $ws.Cells[$row, 3, $row, 4] $bg $p.Text $true
            $row++; $i++
        }
        $ws.Cells['C7:D10'].Style.Numberformat.Format = '#,##0'
        $ws.Cells['C5:D10'].Style.HorizontalAlignment = [OfficeOpenXml.Style.ExcelHorizontalAlignment]::Center
        $ws.Cells['B5:D10'].Style.VerticalAlignment = [OfficeOpenXml.Style.ExcelVerticalAlignment]::Center
        $ws.Cells['B7:D10'].Style.Font.Size = 12
        for ($rr = 5; $rr -le 10; $rr++) { $ws.Row($rr).Height = 24 }
        $border = $ws.Cells['B5:D10'].Style.Border
        foreach ($b in $border.Top, $border.Bottom, $border.Left, $border.Right) {
            $b.Style = [OfficeOpenXml.Style.ExcelBorderStyle]::Thin
            $b.Color.SetColor([Drawing.Color]::White)
        }
        # Under the table, the email's one line; how each figure is counted is on the Notes sheet.
        $row = 12
        $ws.Cells[$row, 2, $row, 4].Merge = $true
        $ws.Cells[$row, 2].Value = (Get-ReportLine $Meta $Table) + ' The Notes sheet says how each figure is counted.'
        $ws.Cells[$row, 2].Style.WrapText = $true
        $ws.Cells[$row, 2].Style.Font.Color.SetColor((& $color $p.Muted))
        $ws.Row($row).Height = 30
        $chartTop = $row + 2

        # ---- the two charts: native Excel charts over the Weekly sheet -------
        $specs = @(
            @{ Name = 'ChatChart'; Prefix = 'Chat'; Title = 'Copilot Chat Enabled vs. Active vs. Actions Taken'; Top = $chartTop
               Enabled = "H2:H$lastRow"; Active = "I2:I$lastRow"; Actions = "J2:J$lastRow"
               EnabledName = 'Chat Users Enabled'; ActiveName = 'Chat Users Active'; ActionsName = 'Chat Actions Taken' },
            @{ Name = 'M365Chart'; Prefix = 'M365'; Title = 'M365 Copilot Users Enabled vs. Active vs. Actions Taken'; Top = ($chartTop + 23)
               Enabled = "D2:D$lastRow"; Active = "E2:E$lastRow"; Actions = "F2:F$lastRow"
               EnabledName = 'M365 Copilot Users Enabled'; ActiveName = 'M365 Copilot Users Active'; ActionsName = 'M365 Copilot Actions Taken' }
        )
        foreach ($sp in $specs) {
            $usersPeak = 0.0; $actionsPeak = 0.0
            foreach ($r in $Weeks.Rows) {
                $usersPeak = [math]::Max($usersPeak, [double] $r["$($sp.Prefix)Active"])
                if (-not ($r["$($sp.Prefix)Enabled"] -is [DBNull])) { $usersPeak = [math]::Max($usersPeak, [double] $r["$($sp.Prefix)Enabled"]) }
                $actionsPeak = [math]::Max($actionsPeak, [double] $r["$($sp.Prefix)Actions"])
            }
            $ch = $ws.Drawings.AddChart($sp.Name, [OfficeOpenXml.Drawing.Chart.eChartType]::LineMarkers)
            $ch.SetPosition($sp.Top - 1, 0, 1, 0)
            $ch.SetSize(900, 400)
            $ch.ChartXml.LoadXml((New-ComboChartXml -Title $sp.Title -Sheet 'Weekly' -Categories "A2:A$lastRow" `
                -Enabled $sp.Enabled -EnabledName $sp.EnabledName -Active $sp.Active -ActiveName $sp.ActiveName `
                -Actions $sp.Actions -ActionsName $sp.ActionsName `
                -UsersMax (Get-NiceMax ($usersPeak * 1.12)) -ActionsMax (Get-NiceMax ($actionsPeak * 1.55))))
        }

        # ---- Notes -------------------------------------------------------------
        $notes = Get-ReportNoteRow $Meta $Weeks
        $wn.Column(1).Width = 18; $wn.Column(2).Width = 110
        $wn.Cells['A1'].Value = 'How the figures are counted'
        $wn.Cells['A1'].Style.Font.Bold = $true; $wn.Cells['A1'].Style.Font.Size = 13
        $row = 3
        foreach ($n in $notes) {
            $wn.Cells[$row, 1].Value = $n[0]; $wn.Cells[$row, 1].Style.Font.Bold = $true
            $wn.Cells[$row, 2].Value = $n[1]; $wn.Cells[$row, 2].Style.WrapText = $true
            $row++
        }

        # ---- Stories: every approved story to date, as the email quotes them ---
        if ($Library.Count) {
            $st = $pkg.Workbook.Worksheets.Add('Stories')
            $st.Cells.Style.Font.Name = 'Segoe UI'; $st.Cells.Style.Font.Size = 10
            $heads = 'Story', 'Who', 'App or agent', 'Kind of work', 'Minutes saved a week', 'Sent'
            for ($c = 0; $c -lt $heads.Count; $c++) {
                $cell = $st.Cells[1, $c + 1]
                $cell.Value = $heads[$c]; $cell.Style.Font.Bold = $true
                $cell.Style.Fill.PatternType = [OfficeOpenXml.Style.ExcelFillStyle]::Solid
                $cell.Style.Fill.BackgroundColor.SetColor((& $color $p.SubHead))
            }
            $row = 2
            foreach ($s in $Library) {
                $st.Cells[$row, 1].Value = $s.Quote; $st.Cells[$row, 1].Style.WrapText = $true
                $st.Cells[$row, 2].Value = $s.Who
                $st.Cells[$row, 3].Value = $s.App
                $st.Cells[$row, 4].Value = $s.UseCase
                if ($null -ne $s.MinutesSaved) { $st.Cells[$row, 5].Value = $s.MinutesSaved }
                $st.Cells[$row, 6].Value = if ($s.Sends) { $s.Sends } else { 'Not yet' }
                $row++
            }
            $st.Column(1).Width = 80; $st.Column(2).Width = 30; $st.Column(3).Width = 18; $st.Column(4).Width = 20; $st.Column(5).Width = 12; $st.Column(6).Width = 24
            $st.View.FreezePanes(2, 1)
        }

        $ws.PrinterSettings.Orientation = [OfficeOpenXml.eOrientation]::Landscape
        $ws.PrinterSettings.FitToPage = $true
        $ws.PrinterSettings.FitToWidth = 1
        $ws.PrinterSettings.FitToHeight = 0
        $ws.Select()
        $pkg.SaveAs((New-Object IO.FileInfo($Path)))
    }
    finally { $pkg.Dispose() }
}

# ===========================================================================
# Sending
# ===========================================================================

function Get-DashboardMail {
    <#
        How to send, as the dashboard sends (Admin > Email): from dash.Setting, and the password from dash.Secret
        through dash.usp_GetSecret. Follows the dashboard's own rules (Infrastructure/Mail.cs, MailConfig): Exchange
        Online is smtp.office365.com:587 with STARTTLS, signing in as the user name or else the From address; a
        stored password is used only while the mode, server, port, security, certificate check and user name are
        those it was typed in with. Throws, in words an administrator can act on, what stops it sending.
    #>
    param($Connection)
    $hasDash = Invoke-ReportQuery $Connection "SELECT CASE WHEN OBJECT_ID(N'dash.Setting', N'U') IS NULL OR OBJECT_ID(N'dash.usp_GetSecret', N'P') IS NULL THEN 0 ELSE 1 END AS Has;"
    if (-not [int] $hasDash.Tables[0].Rows[0].Has) {
        throw 'The weekly report sends through the mail server set in the dashboard (Admin > Email), and this database has no dashboard settings: install with Install-CopilotAudit.ps1 -Dashboard and set up email there.'
    }
    $rows = (Invoke-ReportQuery $Connection "SELECT Name, Value FROM dash.Setting WHERE Name IN ('MailMode', 'MailFrom', 'MailReplyTo', 'SmtpHost', 'SmtpPort', 'SmtpSecurity', 'SmtpUser', 'SmtpAcceptAnyCertificate', 'ExoAuth');").Tables[0]
    $v = @{}
    foreach ($r in $rows.Rows) { if (-not ($r.Value -is [DBNull]) -and ([string] $r.Value).Trim()) { $v[[string] $r.Name] = ([string] $r.Value).Trim() } }
    $get = { param([string] $k) if ($v.ContainsKey($k)) { $v[$k] } else { $null } }

    $mode = 'Off'
    foreach ($m in 'Off', 'ExchangeOnline', 'Smtp') { if ((& $get 'MailMode') -and $m -eq (& $get 'MailMode')) { $mode = $m } }
    if ($mode -eq 'Off') { throw 'Email is off in the dashboard (Admin > Email): turn it on there; the weekly report sends through the same server.' }
    $from = & $get 'MailFrom'
    if (-not $from) { throw 'Set the From address in the dashboard (Admin > Email).' }
    $exoAuth = if ((& $get 'ExoAuth') -eq 'OAuth') { 'OAuth' } else { 'Password' }
    if ($mode -eq 'ExchangeOnline' -and $exoAuth -eq 'OAuth') {
        throw 'Admin > Email signs in to Exchange Online with OAuth, which the weekly report cannot do: it needs the SMTP server mode, or Exchange Online with a password.'
    }
    $acceptAny = (& $get 'SmtpAcceptAnyCertificate') -eq '1'

    if ($mode -eq 'ExchangeOnline') { $hostName = 'smtp.office365.com'; $port = 587; $tls = 'StartTls'; $user = & $get 'SmtpUser'; if (-not $user) { $user = $from } }
    else {
        $hostName = & $get 'SmtpHost'
        if (-not $hostName) { throw 'Set the SMTP server in the dashboard (Admin > Email).' }
        $port = 587; $parsed = 0
        if ([int]::TryParse([string] (& $get 'SmtpPort'), [ref] $parsed)) { $port = $parsed }
        if ($port -lt 1 -or $port -gt 65535) { throw 'The SMTP port in Admin > Email is not 1 to 65535.' }
        $security = 'StartTls'
        foreach ($c in 'StartTls', 'Implicit', 'Auto', 'None') { if ((& $get 'SmtpSecurity') -and $c -eq (& $get 'SmtpSecurity')) { $security = $c } }
        # The names the dashboard's PasswordTarget writes (MailKit's SecureSocketOptions).
        $tls = switch ($security) { 'Implicit' { 'SslOnConnect' } 'Auto' { 'Auto' } 'None' { 'None' } default { 'StartTls' } }
        $user = & $get 'SmtpUser'
    }
    # The .NET mail client the report uses speaks STARTTLS or plain text, not TLS from the first byte.
    if ($tls -eq 'SslOnConnect' -or ($tls -eq 'Auto' -and $port -eq 465)) {
        throw "Admin > Email uses TLS from the first byte (Implicit, port $port), which the weekly report cannot send with: choose StartTls (port 587 or 25) there if the server offers it."
    }

    $password = $null
    if ($user) {
        $password = Get-DashboardSecret -Connection $Connection -Name 'SmtpPassword'
        if (-not $password) { throw 'A user name is set in Admin > Email but no password is stored: type it there.' }
        $target = '{0}|{1}|{2}|{3}|{4}|{5}' -f $mode, $hostName.ToLowerInvariant(), $port, $tls, $user.ToLowerInvariant(), $(if ($acceptAny) { 'any certificate' } else { 'checked' })
        $savedFor = Get-DashboardSecret -Connection $Connection -Name 'SmtpPasswordFor'
        if ($savedFor -and $savedFor -ne $target) {
            throw 'The server, port, security or user name changed after the password was stored: type the password again in Admin > Email.'
        }
    }
    @{ Mode = $mode; Host = $hostName; Port = $port; Ssl = ($tls -ne 'None'); User = $user; Password = $password
       AcceptAnyCertificate = $acceptAny; From = $from; ReplyTo = (& $get 'MailReplyTo') }
}

function Get-DashboardSecret {
    <# One secret the dashboard stored (dash.Secret), decrypted by its own procedure; $null when there is none. #>
    param($Connection, [string] $Name)
    $cmd = $Connection.CreateCommand()
    $cmd.CommandText = 'dash.usp_GetSecret'
    $cmd.CommandType = [System.Data.CommandType]::StoredProcedure
    [void] $cmd.Parameters.Add('@Name', [System.Data.SqlDbType]::VarChar, 64)
    $cmd.Parameters['@Name'].Value = $Name
    $out = $cmd.Parameters.Add('@Value', [System.Data.SqlDbType]::NVarChar, 2000)
    $out.Direction = [System.Data.ParameterDirection]::Output
    [void] $cmd.ExecuteNonQuery()
    if ($out.Value -is [DBNull]) { $null } else { [string] $out.Value }
}

function Get-AcceptAnyCertificateCallback {
    <# A certificate check that accepts any certificate, for a mail server whose certificate Admin > Email says not to check. #>
    if (-not ('CopilotWeeklyReportTls' -as [type])) {
        Add-Type -TypeDefinition @'
public static class CopilotWeeklyReportTls
{
    static bool Any(object sender, System.Security.Cryptography.X509Certificates.X509Certificate certificate,
                    System.Security.Cryptography.X509Certificates.X509Chain chain, System.Net.Security.SslPolicyErrors errors) { return true; }
    public static System.Net.Security.RemoteCertificateValidationCallback Callback { get { return Any; } }
}
'@
    }
    [CopilotWeeklyReportTls]::Callback
}

function Send-ReportMail {
    param([hashtable] $Mail, [string] $Subject, [string] $Html, [string] $Text,
          [hashtable] $ImageFiles, [string] $Workbook, [string[]] $ToList, [string[]] $CcList, [string[]] $BccList)
    $msg = New-Object System.Net.Mail.MailMessage
    $disposables = New-Object System.Collections.Generic.List[IDisposable]
    try {
        $msg.From = New-Object System.Net.Mail.MailAddress($Mail.From)
        if ($Mail.ReplyTo) { $msg.ReplyToList.Add($Mail.ReplyTo) }
        foreach ($a in $ToList) { if ($a) { $msg.To.Add($a) } }
        foreach ($a in $CcList) { if ($a) { $msg.CC.Add($a) } }
        foreach ($a in $BccList) { if ($a) { $msg.Bcc.Add($a) } }
        if (($msg.To.Count + $msg.CC.Count + $msg.Bcc.Count) -eq 0) { throw 'No recipients.' }
        $msg.Subject = $Subject
        $msg.SubjectEncoding = [Text.Encoding]::UTF8
        $msg.HeadersEncoding = [Text.Encoding]::UTF8

        $plain = [System.Net.Mail.AlternateView]::CreateAlternateViewFromString($Text, [Text.Encoding]::UTF8, 'text/plain')
        $htmlView = [System.Net.Mail.AlternateView]::CreateAlternateViewFromString($Html, [Text.Encoding]::UTF8, 'text/html')
        foreach ($k in $ImageFiles.Keys) {
            $lr = New-Object System.Net.Mail.LinkedResource($ImageFiles[$k], 'image/png')
            $lr.ContentId = $k
            $lr.TransferEncoding = [System.Net.Mime.TransferEncoding]::Base64
            $htmlView.LinkedResources.Add($lr)
        }
        $msg.AlternateViews.Add($plain)
        $msg.AlternateViews.Add($htmlView)
        if ($Workbook) {
            $att = New-Object System.Net.Mail.Attachment($Workbook, 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet')
            $att.Name = [IO.Path]::GetFileName($Workbook)
            $msg.Attachments.Add($att)
        }

        $smtp = New-Object System.Net.Mail.SmtpClient($Mail.Host, [int] $Mail.Port)
        $disposables.Add($smtp)
        $smtp.EnableSsl = [bool] $Mail.Ssl
        $smtp.UseDefaultCredentials = $false
        if ($Mail.User) { $smtp.Credentials = New-Object System.Net.NetworkCredential($Mail.User, $Mail.Password) }
        $smtp.Timeout = 120000
        # The .NET Framework's mail client checks certificates through ServicePointManager: replaced for this send
        # alone, when Admin > Email says not to check (a relay whose certificate does not match its name, say).
        $previousCheck = [System.Net.ServicePointManager]::ServerCertificateValidationCallback
        if ($Mail.AcceptAnyCertificate) { [System.Net.ServicePointManager]::ServerCertificateValidationCallback = Get-AcceptAnyCertificateCallback }
        try { $smtp.Send($msg) }
        finally { [System.Net.ServicePointManager]::ServerCertificateValidationCallback = $previousCheck }
    }
    finally {
        $msg.Dispose()
        foreach ($d in $disposables) { $d.Dispose() }
    }
}

# ===========================================================================
# Main
# ===========================================================================

$setting = Get-ReportSetting -Path $SettingsPath
$logDir = Join-Path $script:Root 'logs'
if (-not (Test-Path -LiteralPath $logDir)) { [void] (New-Item -ItemType Directory -Path $logDir) }
$script:LogPath = Join-Path $logDir 'weekly-report.log'

$conn = Open-ReportConnection -Setting $setting
try {
    # ---- the weeks emailed before copies were kept: from their workbooks, then stop ---
    if ($ImportKept) {
        $kept = Join-Path $script:Root 'reports'
        $files = @(if ($Workbook) { $Workbook | ForEach-Object { (Resolve-Path -LiteralPath $_).ProviderPath } }
                   elseif (Test-Path -LiteralPath $kept) {
                       Get-ChildItem -LiteralPath $kept -Directory | Where-Object { $_.Name -match '^\d{4}-\d{2}-\d{2}$' } | Sort-Object Name |
                           ForEach-Object { Join-Path $_.FullName "Copilot weekly report $($_.Name).xlsx" } | Where-Object { Test-Path -LiteralPath $_ }
                   })
        if (-not $files.Count) { Write-ReportLog "No workbook of an emailed week in $(if ($Workbook) { 'the files named' } else { Join-Path $script:Root 'reports' }): nothing to keep." }
        else { [void] (Import-KeptWorkbook -Connection $conn -Files $files) }
        exit 0
    }

    # ---- which week, and is it due --------------------------------------------
    $zoneId = [string] (Invoke-ReportQuery $conn 'SELECT audit.ReportingTimeZone() AS Zone;').Tables[0].Rows[0].Zone
    $tz = [TimeZoneInfo]::FindSystemTimeZoneById($zoneId)
    $nowLocal = [TimeZoneInfo]::ConvertTimeFromUtc([DateTime]::UtcNow, $tz)

    if ($PSBoundParameters.ContainsKey('WeekEnding')) {
        $week = $WeekEnding.Date
        if ($week.DayOfWeek -ne [DayOfWeek]::Friday) { throw "-WeekEnding must be a Friday; $($week.ToString('yyyy-MM-dd')) is a $($week.DayOfWeek)." }
    }
    else {
        $week = $nowLocal.Date.AddDays(-1)
        while ($week.DayOfWeek -ne [DayOfWeek]::Friday) { $week = $week.AddDays(-1) }
    }

    $sendDay = [DayOfWeek] $setting.SendDay
    $offset = (([int] $sendDay - [int] [DayOfWeek]::Friday) + 7) % 7
    if ($offset -eq 0) { $offset = 7 }
    $due = $week.AddDays($offset).Add([TimeSpan]::Parse($setting.SendTime))

    $record = $null
    if ($Scheduled) {
        # The day before the send, from the send time: the success stories reminder, once a week.
        if ($nowLocal -lt $due -and $nowLocal -ge $due.AddDays(-1)) { Send-StoryReminder -Connection $conn -Week $week }
        if ($nowLocal -lt $due) { exit 0 }   # not yet: quiet, the task runs every hour
        $record = Get-SendRecord -Connection $conn -Week $week
        if ($record -and $record.Status -eq 'Sent') { exit 0 }
        if ($record -and [int] $record.Attempts -ge [int] $setting.MaxAttempts) { exit 0 }
    }
    elseif (-not $Preview -and -not $To -and -not $Force) {
        $record = Get-SendRecord -Connection $conn -Week $week
        if ($record -and $record.Status -eq 'Sent') {
            Write-ReportLog "The week ending $($week.ToString('yyyy-MM-dd')) was already sent ($($record.SentUtc) UTC). -Force sends it again."
            exit 0
        }
    }

    # ---- the figures -----------------------------------------------------------
    # The people rows follow the dashboard's setting unless -IncludeDisabled asks for everyone, for this run only.
    $peopleCount = if ($IncludeDisabled) { 'All' } else { $null }
    if ($IncludeDisabled) { Write-ReportLog 'This run counts disabled accounts and people who have left in Users Enabled and Active Users (-IncludeDisabled).' }
    $ds = Invoke-ReportQuery $conn 'EXEC bi.usp_WeeklyCopilotReport @WeekEnding = @w, @Weeks = @n, @GroupCount = @g;' @{
        '@w' = $week; '@n' = [int] $setting.Weeks; '@g' = $peopleCount }
    $meta = $ds.Tables[0].Rows[0]
    $table = $ds.Tables[1]
    $weeks = $ds.Tables[2]
    $complete = [bool] $meta.DataComplete

    $warnings = New-Object System.Collections.Generic.List[string]
    if ($script:UnusedMailSettings.Count) {
        Write-ReportLog "Not read from 3.1.3, and safe to delete from the settings file: $($script:UnusedMailSettings -join ', '). The mail server and From address come from the dashboard (Admin > Email), and Users Enabled from the AD groups." 'WARN'
    }
    if (-not $complete) {
        $through = ([datetime] $meta.DataThrough).ToString('M/d/yyyy', [Globalization.CultureInfo]::InvariantCulture)
        if ($Scheduled -and $nowLocal -lt $due.AddHours([double] $setting.MaxWaitHours)) {
            Write-ReportLog "Week ending $($week.ToString('yyyy-MM-dd')): data reaches $through, not yet the Monday after the week. Waiting (up to $($setting.MaxWaitHours) hours after the send time)."
            exit 0
        }
        Write-ReportLog "The data is not complete: it reaches $through, not yet the Monday after the week. Check that the nightly run is succeeding." 'WARN'
        $warnings.Add("The data reaches $through so far, so the last days of the week may be low.")
    }

    # ---- build -----------------------------------------------------------------
    $stamp = $week.ToString('yyyy-MM-dd')
    if ($Preview) {
        $outDir = if ($OutputFolder) { $OutputFolder } else { Join-Path $script:Root (Join-Path 'reports' 'preview') }
    }
    else {
        $outDir = Join-Path $script:Root (Join-Path 'reports' $stamp)
    }
    if (-not (Test-Path -LiteralPath $outDir)) { [void] (New-Item -ItemType Directory -Path $outDir -Force) }

    $images = @{}
    $chatPng = Join-Path $outDir "copilot-chat-$stamp.png"
    $m365Png = Join-Path $outDir "m365-copilot-$stamp.png"
    try {
        New-WeeklyChartPng -Title 'Copilot Chat Enabled vs. Active vs. Actions Taken' -Weeks $weeks -Prefix 'Chat' `
            -EnabledName 'Chat Users Enabled' -ActiveName 'Chat Users Active' -ActionsName 'Chat Actions Taken' -Path $chatPng
        New-WeeklyChartPng -Title 'M365 Copilot Users Enabled vs. Active vs. Actions Taken' -Weeks $weeks -Prefix 'M365' `
            -EnabledName 'M365 Copilot Users Enabled' -ActiveName 'M365 Copilot Users Active' -ActionsName 'M365 Copilot Actions Taken' -Path $m365Png
        $images['Chat'] = $chatPng
        $images['M365'] = $m365Png
    }
    catch {
        Write-ReportLog "Charts not drawn, the email goes without them: $($_.Exception.Message)" 'WARN'
        $images = @{}
    }

    # In their words: the stories ticked on the dashboard (none before 3.1.6, or when StoriesPerReport is 0).
    $stories = @(); $library = @()
    try {
        $stories = @(Get-ReportStory -Connection $conn)
        $library = @(Get-ReportStory -Connection $conn -All)
        if ($stories.Count) { Write-ReportLog "In their words: $($stories.Count) success $(if ($stories.Count -eq 1) { 'story' } else { 'stories' }) (ids $(($stories | ForEach-Object { $_.StoryId }) -join ', '))." }
    }
    catch {
        Write-ReportLog "Success stories not read, the email goes without them: $($_.Exception.Message)" 'WARN'
        $stories = @(); $library = @()
    }

    $workbook = Join-Path $outDir "Copilot weekly report $stamp.xlsx"
    try { New-ReportWorkbook -Meta $meta -Table $table -Weeks $weeks -Path $workbook -Library $library }
    catch {
        Write-ReportLog "Workbook not written, the email goes without it: $($_.Exception.Message)" 'WARN'
        # The notes are on the workbook's Notes sheet alone, so without it they go to the log.
        foreach ($note in (Get-ReportNote $meta $weeks)) { Write-ReportLog $note }
        $workbook = $null
    }

    $subject = "$($setting.SubjectPrefix): week of $($meta.WeekLabel)"
    $text = New-ReportText -Meta $meta -Table $table -Warnings $warnings -Stories $stories -HasWorkbook ([bool] $workbook)

    if ($Preview) {
        $fileRefs = @{}
        foreach ($k in $images.Keys) { $fileRefs[$k] = [IO.Path]::GetFileName($images[$k]) }
        $htmlPath = Join-Path $outDir "Copilot weekly report $stamp.html"
        $html = New-ReportHtml -Meta $meta -Table $table -Images $fileRefs -Warnings $warnings -Stories $stories -HasWorkbook ([bool] $workbook)
        [IO.File]::WriteAllText($htmlPath, $html, (New-Object Text.UTF8Encoding($false)))
        Write-ReportLog "Preview of the week ending ${stamp}: $htmlPath"
        if ($workbook) { Write-ReportLog "Workbook: $workbook" }
        Write-ReportLog "Subject would be: $subject"
        try { $previewMail = Get-DashboardMail $conn; Write-ReportLog "It would go from $($previewMail.From) through $($previewMail.Host):$($previewMail.Port) (Admin > Email)." }
        catch { Write-ReportLog "It could not be sent as things stand: $($_.Exception.Message)" 'WARN' }
        exit 0
    }

    $cids = @{}; $cidFiles = @{}
    foreach ($k in $images.Keys) { $cids[$k] = "cid:chart$k"; $cidFiles["chart$k"] = $images[$k] }
    $html = New-ReportHtml -Meta $meta -Table $table -Images $cids -Warnings $warnings -Stories $stories -HasWorkbook ([bool] $workbook)
    if ($setting.KeepCopies) {
        [IO.File]::WriteAllText((Join-Path $outDir "Copilot weekly report $stamp.html"), $html, (New-Object Text.UTF8Encoding($false)))
    }

    if ($To) { $toList = $To; $ccList = @(); $bccList = @() }
    else { $toList = @($setting.To); $ccList = @($setting.Cc); $bccList = @($setting.Bcc) }
    $who = (@($toList) + @($ccList) + @($bccList) | Where-Object { $_ }) -join '; '
    $keepRecord = -not $To

    try {
        $mail = Get-DashboardMail $conn
        Send-ReportMail -Mail $mail -Subject $subject -Html $html -Text $text -ImageFiles $cidFiles -Workbook $workbook `
            -ToList $toList -CcList $ccList -BccList $bccList
    }
    catch {
        $err = $_.Exception
        while ($err.InnerException) { $err = $err.InnerException }
        Write-ReportLog "Week ending ${stamp}: the email was not sent: $($err.Message)" 'ERROR'
        if ($keepRecord) { Set-SendRecord -Connection $conn -Week $week -Status 'Failed' -Recipients $who -DataComplete $complete -Detail $err.Message }
        exit 1
    }
    $note = if ($warnings.Count) { 'Sent before the data was complete.' } else { $null }
    if ($keepRecord) { Set-SendRecord -Connection $conn -Week $week -Status 'Sent' -Recipients $who -DataComplete $complete -Detail $note }
    # What was sent, kept for the dashboard's Weekly report. After the send is marked sent, never in its place: a copy
    # that cannot be kept leaves the week sent, and the dashboard works it out again from the data.
    if (Test-SnapshotWanted -Preview ([bool] $Preview) -To $To -Sent $keepRecord) {
        try {
            $kept = Save-ReportSnapshot -Connection $conn -Week $week -Data $ds -GroupCount $(if (Test-GroupCountAll $meta) { 'All' } else { 'Enabled' }) -Weeks ([int] $setting.Weeks) `
                -Line (Get-ReportLine $meta $table) -Notes (Get-ReportNoteRow $meta $weeks) -Warnings $warnings.ToArray() -Stories $stories
            if (-not $kept) { Write-ReportLog 'The figures sent were not kept for the dashboard: audit.WeeklyReportSnapshot is not in the database. Run Install-CopilotAudit.ps1 -Dashboard from the current release.' 'WARN' }
        }
        catch { Write-ReportLog "The figures sent were not kept for the dashboard, which works the week out again from the data instead: $($_.Exception.Message)" 'WARN' }
    }
    if ($keepRecord -and $stories.Count) {
        try { Complete-ReportStory -Connection $conn -Stories $stories -Week $week }
        catch { Write-ReportLog "The stories quoted were not marked sent; untick them on the dashboard so they are not sent again: $($_.Exception.Message)" 'WARN' }
    }
    if (-not $setting.KeepCopies -and -not $To) { Remove-Item -LiteralPath $outDir -Recurse -Force -ErrorAction SilentlyContinue }
    Write-ReportLog "Week ending ${stamp}: sent to $who."
}
catch {
    Write-ReportLog "The weekly report failed: $($_.Exception.Message)" 'ERROR'
    exit 1
}
finally {
    if ($conn) { $conn.Dispose() }
}
