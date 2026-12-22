<#
.SYNOPSIS
    Loads the business wins (a SharePoint Online list the business keeps, a win per row) into dash.BusinessWin, and
    matches each win's agent to dash.AgentInventory.

.DESCRIPTION
    A team says what Copilot changed for it on a list: the win, the team, the agent or Copilot app, the outcome, an
    amount in hours, a count or a percent, the metrics it bears on. The center of excellence validates it there. The
    list stays the place people edit; this reads it.

    1. Reads from the database which list column each field comes from (dash.BusinessWinColumn, by display name, set
       on Admin > Business wins list), the words that mean validated, under review and rejected (BusinessWinValidatedWords,
       BusinessWinReviewWords, BusinessWinRejectedWords) and the agent inventory's IDs (dash.AgentInventory, loaded by
       tools\Import-AgentWorkbook.ps1 before this).
    2. Reads the list's items as the app the agent onboarding tracker uses (else the agent workbook's), or an app of
       its own. The app needs SharePoint's Sites.Selected application permission with read on the list's site
       (Grant-PnPAzureADAppSitePermission), or Sites.Read.All. Or reads the list's CSV export (-Path). A mapped column
       the list does not have is left empty and recorded; only the title is required.
    3. Reads each win: its status by the words (a win called validated with no validation date counts as claimed),
       its amount only in hours a year, hours once, a count or a percent (no money amount is read), its metrics as
       M-210 and the like (checked against docs\metrics.json where it is there), and its agent by the first of its
       agent IDs the inventory has.
    4. The delete guard: a list that came back with far fewer rows than the last load left is refused
       (BusinessWinsMaxDropPercent, 15% by default; -AllowDrop loads it once), and the table keeps the last load.
    5. Replaces dash.BusinessWin whole and records the load in dash.BusinessWinLoad, in one transaction.

    With no -SiteUrl, everything comes from the settings file beside the scripts (copilot-audit.settings.psd1):
    BusinessWinsList, and BusinessWinsSiteUrl else the tracker's AgentTrackerSiteUrl; BusinessWinsTenantId,
    BusinessWinsClientId and BusinessWinsCertificateThumbprint, else the tracker's (AgentTrackerTenantId,
    AgentTrackerClientId, AgentTrackerCertificateThumbprint), else the agent workbook's (AgentWorkbookTenantId else
    TenantId, AgentWorkbookClientId, AgentWorkbookCertificateThumbprint); and SqlServer, Database and
    TrustServerCertificate.

.EXAMPLE
    .\tools\Import-BusinessWins.ps1                                  # as the nightly run calls it, from the settings file
    .\tools\Import-BusinessWins.ps1 -Path .\wins.csv                 # the list's CSV export, when SharePoint cannot be read
    .\tools\Import-BusinessWins.ps1 -AllowDrop                       # the list really has fewer rows: load it anyway
    .\tools\Import-BusinessWins.ps1 -SiteUrl https://contoso.sharepoint.com/sites/CoE -List 'Business Wins'
#>
#Requires -Version 7.2
param(
    [string] $SiteUrl,                        # the SharePoint Online site the list is on
    [string] $List,                           # the list's name (or its ID)
    [string] $Path,                           # the list's CSV export, read in place of SharePoint
    [string] $TenantId, [string] $ClientId, [string] $CertificateThumbprint,
    [string] $SqlServer,
    [string] $Database = 'CopilotAudit',
    [switch] $TrustServerCertificate,
    [string] $ConnectionString,               # for the tests: used as it is, in place of -SqlServer and -Database
    [string] $SettingsPath = (Join-Path (Split-Path $PSScriptRoot -Parent) 'copilot-audit.settings.psd1'),
    [string] $MetricsPath = (Join-Path (Split-Path $PSScriptRoot -Parent) 'docs' 'metrics.json'),   # the metric directory: its refs are the known ones
    [ValidateRange(0, 100)][double] $MaxDropPercent = 15,   # the delete guard: the most the list may shrink, in %; 0 is off
    [switch] $AllowDrop                                      # load a list the guard would refuse, once
)
$ErrorActionPreference = 'Stop'
$script:Bound = $PSBoundParameters
. (Join-Path $PSScriptRoot 'DropGuard.ps1')

# The text columns of dash.BusinessWin and their lengths (sql\Create-CopilotDashboardSchema.sql): a value is cut to fit.
$script:WinTextLength = @{
    Title = 400; UseCase = 400; Team = 200; AgentIdText = 400; CopilotApp = 200; Outcome = 4000; ValueType = 100; UnitText = 100
    ListStatus = 100; ValidatedBy = 256; Evidence = 2000; MetricRefs = 400; SubmittedBy = 256
}
$script:WinDateField = 'AchievedDate', 'ValidatedDate'
$script:WinEmailField = 'ValidatedBy', 'SubmittedBy'
# The fields as dash.BusinessWinColumn names them, and the column of dash.BusinessWin each is read into.
$script:WinFieldColumn = [ordered]@{
    Title = 'Title'; UseCase = 'UseCase'; Team = 'Team'; AgentId = 'AgentIdText'; CopilotApp = 'CopilotApp'; Outcome = 'Outcome'
    ValueType = 'ValueType'; Amount = 'Amount'; Unit = 'UnitText'; AchievedDate = 'AchievedDate'; Status = 'ListStatus'
    ValidatedBy = 'ValidatedBy'; ValidatedDate = 'ValidatedDate'; Evidence = 'Evidence'; MetricRefs = 'MetricRefs'; SubmittedBy = 'SubmittedBy'
}
# Every column of dash.BusinessWin after ItemId, in its order.
$script:WinColumn = 'Title', 'UseCase', 'Team', 'AgentIdText', 'CopilotApp', 'Outcome', 'ValueType', 'Amount', 'UnitText', 'Unit', 'AchievedDate',
    'ListStatus', 'Status', 'ValidatedBy', 'ValidatedDate', 'Evidence', 'MetricRefs', 'SubmittedBy', 'ItemCreatedUtc', 'ItemModifiedUtc', 'InventoryAgentId'
# The words of each unit the list may give (compared without case, spaces trimmed); any other unit is not read.
$script:WinUnitWord = [ordered]@{
    HoursYear = 'hours a year', 'hours per year', 'hours/year', 'annual hours', 'hours per annum'
    HoursOnce = 'hours', 'hours once', 'one-time hours', 'one time hours'
    Count     = 'count', 'items', 'number'
    Percent   = 'percent', '%', 'percentage'
}
# The status words as installed, where the settings are missing or empty.
$script:WinStatusDefault = @{ Validated = 'Validated;Approved;Confirmed'; Review = 'Under review;In review;Reviewing'; Rejected = 'Rejected;Declined;Withdrawn' }
$script:Invariant = [cultureinfo]::InvariantCulture

function Get-WinText {
    <#
        A list value as trimmed text, or $null when empty: a person (its e-mail, else its name), the first of several
        people, a lookup (its value), a link (its address), several choices joined with '; ', Yes or No for a yes/no
        column.
    #>
    param($Value)
    if ($null -eq $Value -or $Value -is [DBNull]) { return $null }
    if ($Value -is [string]) { $t = $Value.Trim(); if ($t) { return $t } else { return $null } }
    if ($Value -is [bool]) { if ($Value) { return 'Yes' } else { return 'No' } }
    if ($Value -is [datetime]) { return $Value.ToString('yyyy-MM-dd HH:mm:ss', $script:Invariant) }
    if ($Value -is [System.Collections.IEnumerable] -and $Value -isnot [System.Collections.IDictionary]) {
        $all = @($Value)
        if ($all.Count -and $null -ne $all[0] -and $all[0].PSObject.Properties['Email']) { return (Get-WinText $all[0]) }
        $parts = @(foreach ($x in $all) { $p = Get-WinText $x; if ($p) { $p } })
        if ($parts.Count) { return ($parts -join '; ') } else { return $null }
    }
    $props = $Value.PSObject.Properties
    if ($props['Email'] -and "$($Value.Email)".Trim()) { return "$($Value.Email)".Trim() }
    if ($props['LookupValue']) { $l = "$($Value.LookupValue)".Trim(); if ($l) { return $l } else { return $null } }
    if ($props['Url']) { $u = "$($Value.Url)".Trim(); if ($u) { return $u } else { return $null } }
    $t = ([string] $Value).Trim()
    if ($t) { $t } else { $null }
}

function Get-WinNumber {
    <#
        A number from a number, or from text such as 1,200, 1200.5 or 15%; $null when it is not one or does not fit
        DECIMAL(19, 2). A currency sign is not taken off: an amount of money is not read. A comma is read only as a
        thousands separator (1,200 or 12,500.5): 12,5 is not read, rather than read as 125.
    #>
    param($Value)
    if ($null -eq $Value -or $Value -is [DBNull]) { return $null }
    $d = [decimal] 0
    if ($Value -is [byte] -or $Value -is [int16] -or $Value -is [int] -or $Value -is [long] -or $Value -is [double] -or $Value -is [single] -or $Value -is [decimal]) {
        try { $d = [decimal] $Value } catch { return $null }
    }
    else {
        $t = Get-WinText $Value
        if (-not $t) { return $null }
        $t = ($t -replace '\s', '') -replace '%$', ''
        if ($t.Contains(',')) {
            if ($t -notmatch '^[-+]?\d{1,3}(,\d{3})+(\.\d+)?$') { return $null }
            $t = $t -replace ',', ''
        }
        if (-not [decimal]::TryParse($t, [System.Globalization.NumberStyles]::Number, $script:Invariant, [ref] $d)) { return $null }
    }
    if ([math]::Abs($d) -ge 100000000000000000) { return $null }
    [math]::Round($d, 2)
}

function Get-WinDate {
    <# A date from a date or from text; $null when it is not one. A date SharePoint gives in UTC is the local day. #>
    param($Value)
    if ($null -eq $Value -or $Value -is [DBNull]) { return $null }
    if ($Value -is [datetime]) { if ($Value.Kind -eq [DateTimeKind]::Utc) { return $Value.ToLocalTime().Date } else { return $Value.Date } }
    if ($Value -is [datetimeoffset]) { return $Value.LocalDateTime.Date }
    $t = Get-WinText $Value
    if (-not $t) { return $null }
    $d = [datetime]::MinValue
    foreach ($c in $script:Invariant, [cultureinfo]::CurrentCulture) {
        if ([datetime]::TryParse($t, $c, [System.Globalization.DateTimeStyles]::AllowWhiteSpaces, [ref] $d)) { return $d.Date }
    }
    $null
}

function Get-WinTime {
    <# The item's Created or Modified, in UTC; text is read as local time. #>
    param($Value)
    if ($null -eq $Value -or $Value -is [DBNull]) { return $null }
    if ($Value -is [datetime]) { return $Value.ToUniversalTime() }
    $t = Get-WinText $Value
    if (-not $t) { return $null }
    $d = [datetime]::MinValue
    foreach ($c in $script:Invariant, [cultureinfo]::CurrentCulture) {
        if ([datetime]::TryParse($t, $c, [System.Globalization.DateTimeStyles]::AllowWhiteSpaces, [ref] $d)) { return $d.ToUniversalTime() }
    }
    $null
}

function Split-WinAgentId {
    <# The distinct agent IDs in the list's agent ID column: separated by semicolons, commas, spaces or new lines. #>
    param([string] $Text)
    $seen = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    $ids = [System.Collections.Generic.List[string]]::new()
    foreach ($p in ("$Text" -split '[;,\s]+')) { if ($p -and $seen.Add($p)) { $ids.Add($p) } }
    , $ids.ToArray()
}

function ConvertTo-BusinessWinUnit {
    <# The unit the list gives as HoursYear, HoursOnce, Count or Percent; $null for any other (money included). Pure. #>
    param([string] $Text)
    $t = ("$Text".Trim() -replace '\s+', ' ').ToLowerInvariant()
    if (-not $t) { return $null }
    foreach ($u in $script:WinUnitWord.Keys) { if ($t -in $script:WinUnitWord[$u]) { return $u } }
    $null
}

function Split-BusinessWinWord {
    <# A status words setting ('Validated;Approved') as its words, trimmed; the default where the setting is empty. #>
    param([string] $Text, [string] $Default)
    $w = @("$Text" -split ';' | ForEach-Object { $_.Trim() } | Where-Object { $_ })
    if (-not $w.Count) { $w = @("$Default" -split ';' | ForEach-Object { $_.Trim() } | Where-Object { $_ }) }
    , [string[]] $w
}

function Get-BusinessWinStatus {
    <#
        The win's status from the list's: Validated where it is one of the validated words and the win has a
        validation date, UnderReview, Rejected, else Claimed (an empty status, any other word, and validated with no
        date). -Word holds Validated, Review and Rejected, each a list of words. Pure.
    #>
    param([string] $ListStatus, [bool] $HasValidatedDate, [System.Collections.IDictionary] $Word)
    $t = "$ListStatus".Trim()
    if (-not $t) { return 'Claimed' }
    $is = { param($k) foreach ($w in @($Word[$k])) { if ([string]::Equals("$w".Trim(), $t, [System.StringComparison]::OrdinalIgnoreCase)) { return $true } }; $false }
    if (& $is 'Validated') { if ($HasValidatedDate) { return 'Validated' } else { return 'Claimed' } }
    if (& $is 'Review') { return 'UnderReview' }
    if (& $is 'Rejected') { return 'Rejected' }
    'Claimed'
}

function ConvertTo-BusinessWinMetricRef {
    <# The metric numbers in a text (M-210, M210, m 210) as the directory writes them (M-210), once each, in order. Pure. #>
    param([string] $Text)
    $seen = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    $refs = [System.Collections.Generic.List[string]]::new()
    foreach ($m in [regex]::Matches("$Text", '(?i)(?<![A-Za-z0-9])M\s*-?\s*(\d{1,4})(?![A-Za-z0-9])')) {
        $r = 'M-{0:D3}' -f [int] $m.Groups[1].Value
        if ($seen.Add($r)) { $refs.Add($r) }
    }
    , $refs.ToArray()
}

function ConvertTo-BusinessWinRow {
    <#
        The list's items (hashtables of column display name to value, with ID, Created and Modified) into rows of
        dash.BusinessWin. -ColumnMap is field to display name (dash.BusinessWinColumn); -Word the status words
        (Validated, Review, Rejected); -InventoryAgentId the inventory's agent IDs; -KnownMetric the directory's refs
        ($null: not checked). A row with no item ID, or no title, is skipped and counted. Pure, for the tests.
    #>
    param([object[]] $Item, [System.Collections.IDictionary] $ColumnMap, [System.Collections.IDictionary] $Word,
          [string[]] $InventoryAgentId, [AllowNull()][string[]] $KnownMetric)
    $rows = [System.Collections.Generic.List[object]]::new()
    $skipped = 0; $noDate = 0; $unitsNotRead = 0; $matched = 0; $unmatched = 0
    $seenItem = [System.Collections.Generic.HashSet[int]]::new()
    $inv = [System.Collections.Generic.Dictionary[string, string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($a in @($InventoryAgentId)) { $t = "$a".Trim(); if ($t -and -not $inv.ContainsKey($t)) { $inv[$t] = $t } }
    $known = $null
    if ($null -ne $KnownMetric) { $known = [System.Collections.Generic.HashSet[string]]::new([string[]] @($KnownMetric | Where-Object { $_ }), [System.StringComparer]::OrdinalIgnoreCase) }
    $unknown = [System.Collections.Generic.List[string]]::new()
    $unknownSeen = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($i in @($Item)) {
        if ($null -eq $i) { continue }
        $id = 0
        if (-not [int]::TryParse("$($i['ID'])".Trim(), [ref] $id) -or $id -le 0 -or -not $seenItem.Add($id)) { $skipped++; continue }
        $r = [ordered]@{ ItemId = $id }
        foreach ($c in $script:WinColumn) { $r[$c] = $null }
        $amountGiven = $false; $amount = $null; $metricText = $null
        foreach ($field in @($ColumnMap.Keys)) {
            $col = "$($ColumnMap[$field])".Trim()
            if (-not $col -or -not $i.Contains($col) -or -not $script:WinFieldColumn.Contains([string] $field)) { continue }
            $name = $script:WinFieldColumn[[string] $field]
            $v = $i[$col]
            if ($name -in $script:WinDateField) { $r[$name] = Get-WinDate $v }
            elseif ($name -eq 'Amount') { $amountGiven = [bool] (Get-WinText $v); $amount = Get-WinNumber $v }
            elseif ($name -eq 'MetricRefs') { $metricText = Get-WinText $v }
            else {
                $t = Get-WinText $v
                if ($t -and $name -in $script:WinEmailField -and $t.Contains('@')) { $t = $t.ToLowerInvariant() }
                if ($t -and $t.Length -gt $script:WinTextLength[$name]) { $t = $t.Substring(0, $script:WinTextLength[$name]).TrimEnd() }
                $r[$name] = $t
            }
        }
        if (-not $r.Title) { $skipped++; continue }
        # The amount, only as a number in a unit the dashboard can add up: in any other unit (money too), with no
        # unit, or as text that is not a number (a currency sign too), it is not read, and counted.
        $r.Unit = ConvertTo-BusinessWinUnit $r.UnitText
        if ($r.Unit -and $null -ne $amount) { $r.Amount = $amount }
        elseif ($amountGiven) { $unitsNotRead++ }
        # The status: validated only with a validation date.
        $hasDate = $null -ne $r.ValidatedDate
        $r.Status = Get-BusinessWinStatus -ListStatus $r.ListStatus -HasValidatedDate $hasDate -Word $Word
        if (-not $hasDate -and (Get-BusinessWinStatus -ListStatus $r.ListStatus -HasValidatedDate $true -Word $Word) -eq 'Validated') { $noDate++ }
        # The metrics, as the directory writes them; those it does not have are kept, and named on the load.
        $refs = ConvertTo-BusinessWinMetricRef $metricText
        if ($refs.Count) {
            $m = $refs -join '; '
            if ($m.Length -gt $script:WinTextLength.MetricRefs) { $m = $m.Substring(0, $script:WinTextLength.MetricRefs).TrimEnd(' ', ';') }
            $r.MetricRefs = $m
            if ($null -ne $known) { foreach ($x in $refs) { if (-not $known.Contains($x) -and $unknownSeen.Add($x)) { $unknown.Add($x) } } }
        }
        # The agent: the first of its IDs the inventory has.
        $ids = [string[]] @(); if ($r.AgentIdText) { $ids = Split-WinAgentId $r.AgentIdText }
        foreach ($x in $ids) { if ($inv.ContainsKey($x)) { $r.InventoryAgentId = $inv[$x]; break } }
        if ($r.InventoryAgentId) { $matched++ } elseif ($ids.Count) { $unmatched++ }
        $r.ItemCreatedUtc = Get-WinTime $i['Created']
        $r.ItemModifiedUtc = Get-WinTime $i['Modified']
        $rows.Add([pscustomobject] $r)
    }
    $u = $unknown -join '; '
    if ($u.Length -gt 2000) { $u = $u.Substring(0, 2000).TrimEnd(' ', ';') }
    [pscustomobject]@{
        Rows = $rows.ToArray(); Skipped = $skipped; ValidatedNoDate = $noDate; UnitsNotRead = $unitsNotRead
        AgentsMatched = $matched; AgentsUnmatched = $unmatched; UnknownMetrics = $(if ($u) { $u } else { $null })
    }
}

function Read-BusinessWinListItem {
    <#
        The items of a list on the site PnP is connected to, each as a hashtable keyed by the columns' display names
        (only -Column, where the list has them), plus ID, Created and Modified; and the list's columns.
    #>
    param([string] $List, [string[]] $Column)
    $names = @{}
    foreach ($f in Get-PnPField -List $List) { if (-not $names.ContainsKey($f.Title)) { $names[$f.Title] = $f.InternalName } }
    $wanted = @($Column + 'Created', 'Modified' | Where-Object { $_ -and $names.ContainsKey($_) } | Select-Object -Unique)
    $items = Get-PnPListItem -List $List -PageSize 2000 -Fields @($wanted | ForEach-Object { $names[$_] })
    $rows = foreach ($it in $items) {
        $h = @{}
        foreach ($w in $wanted) { $h[$w] = $it.FieldValues[$names[$w]] }
        $h['ID'] = $it.Id
        $h
    }
    [pscustomobject]@{ Items = @($rows); Columns = @($names.Keys) }
}

function Read-BusinessWinCsv {
    <# The list's CSV export: each row as a hashtable keyed by the headers (the columns' display names); and the headers. #>
    param([string] $Path)
    if (-not (Test-Path -LiteralPath $Path)) { throw "There is no file $Path." }
    $data = @(Import-Csv -LiteralPath $Path -Encoding utf8)
    $first = Get-Content -LiteralPath $Path -TotalCount 1 -Encoding utf8
    $cols = if ($first) { @(@(@($first, $first) | ConvertFrom-Csv)[0].PSObject.Properties.Name) } else { @() }
    $rows = foreach ($d in $data) {
        $h = @{}
        foreach ($p in $d.PSObject.Properties) { $h[$p.Name] = $p.Value }
        $h
    }
    if ($cols -notcontains 'ID') { throw "$Path has no ID column: add the ID column to the list's view, then export it to CSV again." }
    [pscustomobject]@{ Items = @($rows); Columns = $cols }
}

function Read-BusinessWinMetric {
    <# The metric directory's refs (docs\metrics.json, metrics[].ref); $null when the file is not there, so nothing is checked. #>
    param([string] $Path)
    if (-not $Path -or -not (Test-Path -LiteralPath $Path)) { return $null }
    $doc = Get-Content -LiteralPath $Path -Raw -Encoding utf8 | ConvertFrom-Json
    , [string[]] @($doc.metrics | ForEach-Object { "$($_.ref)".Trim() } | Where-Object { $_ })
}

function Get-WinConnectionString {
    if ($ConnectionString) { return $ConnectionString }
    "Server=$SqlServer;Database=$Database;Integrated Security=true;Encrypt=true;TrustServerCertificate=$([bool] $TrustServerCertificate)"
}

function Invoke-WinQuery {
    <# A query's rows, as a DataTable. #>
    param($Connection, [string] $Sql, $Transaction)
    $c = $Connection.CreateCommand(); $c.CommandText = $Sql; $c.CommandTimeout = 600
    if ($Transaction) { $c.Transaction = $Transaction }
    $t = [System.Data.DataTable]::new()
    [void] [System.Data.SqlClient.SqlDataAdapter]::new($c).Fill($t)
    , $t
}

function Read-BusinessWinSetup {
    <# What the load needs from the database: the column map, the status words, and the inventory's agent IDs. #>
    param($Connection)
    $installed = [int] (Invoke-WinQuery $Connection ("SELECT CASE WHEN OBJECT_ID(N'dash.BusinessWin', N'U') IS NULL OR OBJECT_ID(N'dash.BusinessWinColumn', N'U') IS NULL " +
                                                     "OR OBJECT_ID(N'dash.BusinessWinLoad', N'U') IS NULL THEN 0 ELSE 1 END AS Installed;")).Rows[0].Installed
    if (-not $installed) { throw 'dash.BusinessWin is not installed: run Install-CopilotAudit.ps1 -Dashboard first.' }
    $map = [ordered]@{}
    foreach ($r in (Invoke-WinQuery $Connection 'SELECT Field, ColumnName FROM dash.BusinessWinColumn ORDER BY SortOrder, Field;').Rows) {
        if ($r.ColumnName -isnot [DBNull] -and "$($r.ColumnName)".Trim()) { $map[[string] $r.Field] = "$($r.ColumnName)".Trim() }
    }
    $set = @{}
    foreach ($r in (Invoke-WinQuery $Connection "SELECT Name, Value FROM dash.Setting WHERE Name IN (N'BusinessWinValidatedWords', N'BusinessWinReviewWords', N'BusinessWinRejectedWords');").Rows) {
        $set[[string] $r.Name] = if ($r.Value -is [DBNull]) { '' } else { [string] $r.Value }
    }
    $word = @{
        Validated = Split-BusinessWinWord $set['BusinessWinValidatedWords'] $script:WinStatusDefault.Validated
        Review    = Split-BusinessWinWord $set['BusinessWinReviewWords'] $script:WinStatusDefault.Review
        Rejected  = Split-BusinessWinWord $set['BusinessWinRejectedWords'] $script:WinStatusDefault.Rejected
    }
    $inv = @(foreach ($r in (Invoke-WinQuery $Connection "IF OBJECT_ID(N'dash.AgentInventory', N'U') IS NOT NULL SELECT InventoryAgentId FROM dash.AgentInventory; ELSE SELECT CAST(NULL AS NVARCHAR(100)) AS InventoryAgentId WHERE 1 = 0;").Rows) {
        if ($r.InventoryAgentId -isnot [DBNull]) { [string] $r.InventoryAgentId }
    })
    [pscustomobject]@{ ColumnMap = $map; Word = $word; Inventory = $inv }
}

function Get-BusinessWinMissingColumn {
    <# The mapped columns the list does not have; throws when the title's column is one of them. #>
    param($Setup, [string[]] $Columns, [string] $ListName)
    $have = [System.Collections.Generic.HashSet[string]]::new([string[]] @($Columns), [System.StringComparer]::OrdinalIgnoreCase)
    if (-not $Setup.ColumnMap.Contains('Title')) { throw 'No list column is mapped to the win''s title (Title): set it on Admin > Business wins list.' }
    if (-not $have.Contains($Setup.ColumnMap['Title'])) {
        throw "$ListName has no column '$($Setup.ColumnMap['Title'])', which is mapped to the win's title on Admin > Business wins list. Its columns: $((@($Columns) | Sort-Object) -join ', ')."
    }
    @(@($Setup.ColumnMap.Values) | Where-Object { $_ -and -not $have.Contains($_) } | Select-Object -Unique)
}

function Invoke-Main {
    $s = if (Test-Path -LiteralPath $SettingsPath) { Import-PowerShellDataFile -LiteralPath $SettingsPath } else { @{} }
    function Setting($k) { if ($s.Contains($k) -and $s[$k]) { $s[$k] } }
    function FirstSetting { foreach ($k in $args) { $v = Setting $k; if ($v) { return $v } } }
    $script:MaxDropPercent = Resolve-MaxDropPercent -What 'Business wins' -Given $MaxDropPercent -WasGiven $script:Bound.ContainsKey('MaxDropPercent') -Settings $s
    if (-not $SqlServer) { $script:SqlServer = Setting 'SqlServer' }
    if (-not $script:Bound.ContainsKey('Database') -and (Setting 'Database')) { $script:Database = Setting 'Database' }
    if (Setting 'TrustServerCertificate') { $script:TrustServerCertificate = $true }
    if (-not $SqlServer -and -not $ConnectionString) { throw 'Give -SqlServer, or SqlServer in the settings file.' }
    $fromFile = [bool] $Path
    if (-not $fromFile) {
        if (-not $SiteUrl) { $script:SiteUrl = FirstSetting 'BusinessWinsSiteUrl' 'AgentTrackerSiteUrl' }
        if (-not $List) { $script:List = Setting 'BusinessWinsList' }
        if (-not $TenantId) { $script:TenantId = FirstSetting 'BusinessWinsTenantId' 'AgentTrackerTenantId' 'AgentWorkbookTenantId' 'TenantId' }
        if (-not $ClientId) { $script:ClientId = FirstSetting 'BusinessWinsClientId' 'AgentTrackerClientId' 'AgentWorkbookClientId' }
        if (-not $CertificateThumbprint) { $script:CertificateThumbprint = FirstSetting 'BusinessWinsCertificateThumbprint' 'AgentTrackerCertificateThumbprint' 'AgentWorkbookCertificateThumbprint' }
        if (-not $SiteUrl -or -not $List) { throw "Give -SiteUrl and -List (or -Path, the list's CSV export), or BusinessWinsList (and BusinessWinsSiteUrl, else AgentTrackerSiteUrl) in $SettingsPath." }
        if (-not ($ClientId -and $CertificateThumbprint -and $TenantId)) {
            throw 'Reading the list needs an app: BusinessWinsClientId and BusinessWinsCertificateThumbprint, or the agent onboarding tracker''s (AgentTrackerClientId, AgentTrackerCertificateThumbprint), or the agent workbook''s (AgentWorkbookClientId, AgentWorkbookCertificateThumbprint), in the settings.'
        }
    }

    $conn = [System.Data.SqlClient.SqlConnection]::new((Get-WinConnectionString)); $conn.Open()
    try { $setup = Read-BusinessWinSetup -Connection $conn }
    finally { $conn.Dispose() }
    $columns = @($setup.ColumnMap.Values)

    if ($fromFile) {
        $listName = Split-Path -Leaf $Path
        $read = Read-BusinessWinCsv -Path $Path
        $missing = @(Get-BusinessWinMissingColumn -Setup $setup -Columns $read.Columns -ListName $listName)
        $source = 'File'; $loadedBy = "$env:USERDOMAIN\$env:USERNAME"; $fileName = $listName
    }
    else {
        $listName = $List
        $modules = Join-Path (Split-Path $PSScriptRoot -Parent) 'Modules'
        if (Test-Path $modules) { $env:PSModulePath = "$modules;$env:PSModulePath" }
        Import-Module PnP.PowerShell
        Connect-PnPOnline -Url $SiteUrl -ClientId $ClientId -Tenant $TenantId -Thumbprint $CertificateThumbprint
        try {
            $read = Read-BusinessWinListItem -List $List -Column $columns
            $missing = @(Get-BusinessWinMissingColumn -Setup $setup -Columns $read.Columns -ListName "The list $List")
        }
        finally { Disconnect-PnPOnline -ErrorAction SilentlyContinue }
        $source = 'SharePoint'; $loadedBy = $ClientId; $fileName = $List
    }

    $known = Read-BusinessWinMetric -Path $MetricsPath
    $conv = ConvertTo-BusinessWinRow -Item $read.Items -ColumnMap $setup.ColumnMap -Word $setup.Word -InventoryAgentId $setup.Inventory -KnownMetric $known
    $by = @{ Validated = 0; Claimed = 0; Rejected = 0 }
    foreach ($r in $conv.Rows) { $k = if ($r.Status -eq 'UnderReview') { 'Claimed' } else { $r.Status }; $by[$k]++ }
    Write-Host ("{0}: {1:N0} wins, {2:N0} validated, {3:N0} claimed or under review, {4:N0} rejected; {5:N0} called validated with no validation date (counted as claimed); {6:N0} with an amount not read; {7:N0} rows without a title or an ID left out." -f
        $listName, $conv.Rows.Count, $by.Validated, $by.Claimed, $by.Rejected, $conv.ValidatedNoDate, $conv.UnitsNotRead, $conv.Skipped)
    Write-Host ("Agents: {0:N0} wins matched to the inventory, {1:N0} with an agent ID it does not have." -f $conv.AgentsMatched, $conv.AgentsUnmatched)
    if ($null -eq $known) { Write-Host "The metric directory ($MetricsPath) is not there: the metrics were not checked." }
    elseif ($conv.UnknownMetrics) { Write-Host ("Metrics the directory does not have: {0}." -f $conv.UnknownMetrics) }
    if ($missing.Count) { Write-Host ("Columns the list does not have, left empty: {0}." -f ($missing -join ', ')) }

    Save-BusinessWin -Read $conv -Count $by -ColumnsMissing $missing -Source $source -LoadedBy $loadedBy -FileName $fileName
}

function Save-BusinessWin {
    <# The delete guard, then dash.BusinessWin replaced whole and the load recorded, in one transaction. #>
    param($Read, [hashtable] $Count, [string[]] $ColumnsMissing, [string] $Source, [string] $LoadedBy, [string] $FileName)
    function Db($v) { if ($null -eq $v) { [DBNull]::Value } else { $v } }
    $conn = [System.Data.SqlClient.SqlConnection]::new((Get-WinConnectionString)); $conn.Open()
    try {
        $c = $conn.CreateCommand()
        $c.CommandText = "SELECT CASE WHEN OBJECT_ID(N'dash.BusinessWin', N'U') IS NULL THEN -1 ELSE (SELECT COUNT_BIG(*) FROM dash.BusinessWin) END"
        $before = [long] $c.ExecuteScalar()
        if ($before -lt 0) { throw 'dash.BusinessWin is not installed: run Install-CopilotAudit.ps1 -Dashboard first.' }
        Assert-DropGuard -What 'Business wins' -Before $before -After $Read.Rows.Count -MaxDropPercent $script:MaxDropPercent -Setting 'BusinessWinsMaxDropPercent' -AllowDrop:$AllowDrop

        $wins = [System.Data.DataTable]::new()
        [void] $wins.Columns.Add('ItemId', [int])
        foreach ($f in $script:WinColumn) {
            $type = if ($f -in $script:WinDateField -or $f -in 'ItemCreatedUtc', 'ItemModifiedUtc') { [datetime] } elseif ($f -eq 'Amount') { [decimal] } else { [string] }
            [void] $wins.Columns.Add($f, $type)
        }
        foreach ($r in $Read.Rows) {
            $dr = $wins.NewRow()
            foreach ($col in $wins.Columns) { $dr[$col.ColumnName] = Db $r.($col.ColumnName) }
            $wins.Rows.Add($dr)
        }

        $tx = $conn.BeginTransaction()
        try {
            $d = $conn.CreateCommand(); $d.Transaction = $tx; $d.CommandTimeout = 600
            $d.CommandText = 'DELETE FROM dash.BusinessWin;'
            [void] $d.ExecuteNonQuery()
            if ($wins.Rows.Count) {
                $bulk = [System.Data.SqlClient.SqlBulkCopy]::new($conn, [System.Data.SqlClient.SqlBulkCopyOptions]::Default, $tx)
                $bulk.DestinationTableName = 'dash.BusinessWin'; $bulk.BulkCopyTimeout = 0
                foreach ($col in $wins.Columns) { [void] $bulk.ColumnMappings.Add($col.ColumnName, $col.ColumnName) }
                $bulk.WriteToServer($wins)
            }
            $missing = (@($ColumnsMissing) | Where-Object { $_ }) -join '; '
            if ($missing.Length -gt 2000) { $missing = $missing.Substring(0, 2000) }
            $l = $conn.CreateCommand(); $l.Transaction = $tx
            $l.CommandText = 'INSERT INTO dash.BusinessWinLoad (Source, LoadedBy, FileName, RowsRead, RowsSkipped, Validated, Claimed, Rejected, ValidatedNoDate, AgentsMatched, AgentsUnmatched, UnitsNotRead, UnknownMetrics, ColumnsMissing) ' +
                             'VALUES (@s, @b, @f, @r, @k, @v, @c, @x, @n, @am, @au, @u, @um, @m);'
            $p = @{
                '@s' = $Source; '@b' = (Db $(if ($LoadedBy) { $LoadedBy } else { $null })); '@f' = (Db $(if ($FileName) { $FileName } else { $null }))
                '@r' = [int] $Read.Rows.Count; '@k' = [int] $Read.Skipped
                '@v' = [int] $Count.Validated; '@c' = [int] $Count.Claimed; '@x' = [int] $Count.Rejected; '@n' = [int] $Read.ValidatedNoDate
                '@am' = [int] $Read.AgentsMatched; '@au' = [int] $Read.AgentsUnmatched; '@u' = [int] $Read.UnitsNotRead
                '@um' = (Db $Read.UnknownMetrics); '@m' = (Db $(if ($missing) { $missing } else { $null }))
            }
            foreach ($k in $p.Keys) { [void] $l.Parameters.AddWithValue($k, $p[$k]) }
            [void] $l.ExecuteNonQuery()
            $tx.Commit()
        }
        catch { $tx.Rollback(); throw }
        Write-Host ("Business wins loaded: {0:N0} wins." -f $Read.Rows.Count)
    }
    finally { $conn.Dispose() }
}

# Dot-sourcing (tests) loads the functions without running anything. Refused by the delete guard, the table keeps
# the last load: a code of its own, which the nightly run records and goes on from.
if ($MyInvocation.InvocationName -ne '.') {
    try { Invoke-Main }
    catch {
        if (-not (Test-DropRefusal $_)) { throw }
        Write-Error $_.Exception.Message -ErrorAction Continue
        exit $script:DropRefusedExitCode
    }
}
