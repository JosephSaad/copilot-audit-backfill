<#
.SYNOPSIS
    Loads the agent onboarding tracker (a SharePoint Online list the center of excellence keeps) into dash.AgentTracker,
    and links each row to every copy of its agent in dash.AgentInventory.

.DESCRIPTION
    The center of excellence keeps a list of the agents it onboards: an agent per row, who answers for it, where its
    onboarding stands, the reviews it went through, its value. The list stays the place people edit; this reads it.

    1. Reads from the database which list column each field comes from (dash.AgentTrackerColumn, by display name,
       set on Admin > Agent tracker), the review columns (dash.AgentTrackerControlColumn), the reuse catalog's columns
       (AgentReuseAssetColumns), the production environments (AgentTrackerProductionEnvironments) and the agent
       inventory (dash.AgentInventory, loaded by tools\Import-AgentWorkbook.ps1 before this).
    2. Reads the list's items as the app the agent workbook uses (its certificate), or an app of its own. The app
       needs SharePoint's Sites.Selected application permission with read on the list's site
       (Grant-PnPAzureADAppSitePermission), or Sites.Read.All. Or reads the list's CSV export (-Path). A mapped
       column the list does not have is left empty and recorded; only the agent's name is required.
    3. Links each row to the agents it names: by the IDs in its agent ID column (onboarding copies an agent from one
       environment to the next, and each copy has its own ID), else by the agent's name in each environment (with
       the owner where several agents share the name). The copy that counts is the one in a production environment.
    4. The delete guard: a list that came back with far fewer rows than the last load left is refused
       (AgentTrackerMaxDropPercent, 15% by default; -AllowDrop loads it once), and the tables keep the last load.
    5. Replaces dash.AgentTracker, dash.AgentTrackerAgent and dash.AgentTrackerControl whole (and dash.AgentReuseAsset
       where the reuse catalog was read), and records the load in dash.AgentTrackerLoad, in one transaction.

    With no -SiteUrl, everything comes from the settings file beside the scripts (copilot-audit.settings.psd1):
    AgentTrackerSiteUrl, AgentTrackerList and AgentTrackerAssetList; AgentTrackerTenantId, AgentTrackerClientId and
    AgentTrackerCertificateThumbprint, else the agent workbook's (AgentWorkbookTenantId else TenantId,
    AgentWorkbookClientId, AgentWorkbookCertificateThumbprint); and SqlServer, Database and TrustServerCertificate.

.EXAMPLE
    .\tools\Import-AgentTracker.ps1                                  # as the nightly run calls it, from the settings file
    .\tools\Import-AgentTracker.ps1 -Path .\tracker.csv              # the list's CSV export, when SharePoint cannot be read
    .\tools\Import-AgentTracker.ps1 -AllowDrop                       # the list really has fewer rows: load it anyway
#>
#Requires -Version 7.2
param(
    [string] $SiteUrl,                        # the SharePoint Online site the list is on
    [string] $List,                           # the tracker list's name (or its ID)
    [string] $AssetList,                      # the reuse catalog list, on the same site (optional)
    [string] $Path,                           # the tracker list's CSV export, read in place of SharePoint
    [string] $AssetPath,                      # the reuse catalog's CSV export (optional)
    [string] $TenantId, [string] $ClientId, [string] $CertificateThumbprint,
    [string] $SqlServer,
    [string] $Database = 'CopilotAudit',
    [switch] $TrustServerCertificate,
    [string] $ConnectionString,               # for the tests: used as it is, in place of -SqlServer and -Database
    [string] $SettingsPath = (Join-Path (Split-Path $PSScriptRoot -Parent) 'copilot-audit.settings.psd1'),
    [ValidateRange(0, 100)][double] $MaxDropPercent = 15,   # the delete guard: the most the list may shrink, in %; 0 is off
    [switch] $AllowDrop                                      # load a list the guard would refuse, once
)
$ErrorActionPreference = 'Stop'
$script:Bound = $PSBoundParameters
. (Join-Path $PSScriptRoot 'DropGuard.ps1')

# The text columns of dash.AgentTracker and their lengths (sql\Create-CopilotDashboardSchema.sql): a value is cut to fit.
$script:TrackerTextLength = @{
    AgentName = 400; TrackerAgentId = 2000; Environment = 400; TechnicalOwner = 256; BusinessOwner = 256; BusinessArea = 200
    UseCase = 2000; Category = 200; LifecycleStage = 100; Wave = 100; AssignedTo = 256; ValueMeasure = 400; BenefitType = 100
    ValidatedBy = 256; ReusedAsset = 400; NextAction = 200; ActionOwner = 256; GovernanceStatus = 100; ExceptionApprover = 256
    ExceptionReason = 1000
}
$script:TrackerDateField = 'QualifiedIntakeDate', 'ProductionDate', 'ValidatedDate', 'LastReviewDate', 'NextReviewDate', 'DueDate', 'ExceptionExpires'
$script:TrackerNumberField = 'ExpectedHours', 'ValidatedHours', 'ValidatedAmount', 'EstimatedBuildHours', 'ActualBuildHours'
$script:TrackerEmailField = 'TechnicalOwner', 'BusinessOwner', 'AssignedTo', 'ValidatedBy', 'ActionOwner', 'ExceptionApprover'
# Every field, in dash.AgentTracker's column order (AgentId is its TrackerAgentId).
$script:TrackerField = 'AgentName', 'TrackerAgentId', 'Environment', 'TechnicalOwner', 'BusinessOwner', 'BusinessArea', 'UseCase', 'Category',
    'LifecycleStage', 'Wave', 'AssignedTo', 'SharedUsers', 'QualifiedIntakeDate', 'ProductionDate', 'ExpectedHours', 'ValueMeasure',
    'ValidatedHours', 'ValidatedAmount', 'BenefitType', 'ValidatedBy', 'ValidatedDate', 'ReusedAsset', 'EstimatedBuildHours',
    'ActualBuildHours', 'LastReviewDate', 'NextReviewDate', 'NextAction', 'ActionOwner', 'DueDate', 'GovernanceStatus',
    'ExceptionApproved', 'ExceptionApprover', 'ExceptionReason', 'ExceptionExpires'
$script:Invariant = [cultureinfo]::InvariantCulture

function Get-TrackerText {
    <#
        A list value as trimmed text, or $null when empty: a person (its e-mail, else its name), the first of several
        people, a lookup (its value), several choices joined with '; ', Yes or No for a yes/no column.
    #>
    param($Value)
    if ($null -eq $Value -or $Value -is [DBNull]) { return $null }
    if ($Value -is [string]) { $t = $Value.Trim(); if ($t) { return $t } else { return $null } }
    if ($Value -is [bool]) { if ($Value) { return 'Yes' } else { return 'No' } }
    if ($Value -is [datetime]) { return $Value.ToString('yyyy-MM-dd HH:mm:ss', $script:Invariant) }
    if ($Value -is [System.Collections.IEnumerable] -and $Value -isnot [System.Collections.IDictionary]) {
        $all = @($Value)
        if ($all.Count -and $null -ne $all[0] -and $all[0].PSObject.Properties['Email']) { return (Get-TrackerText $all[0]) }
        $parts = @(foreach ($x in $all) { $p = Get-TrackerText $x; if ($p) { $p } })
        if ($parts.Count) { return ($parts -join '; ') } else { return $null }
    }
    $props = $Value.PSObject.Properties
    if ($props['Email'] -and "$($Value.Email)".Trim()) { return "$($Value.Email)".Trim() }
    if ($props['LookupValue']) { $l = "$($Value.LookupValue)".Trim(); if ($l) { return $l } else { return $null } }
    $t = ([string] $Value).Trim()
    if ($t) { $t } else { $null }
}

function Get-TrackerNumber {
    <# A number from a number, or from text such as 1,200 or 1200.5; $null when it is not one or does not fit DECIMAL(19, 2). #>
    param($Value)
    if ($null -eq $Value -or $Value -is [DBNull]) { return $null }
    $d = [decimal] 0
    if ($Value -is [byte] -or $Value -is [int16] -or $Value -is [int] -or $Value -is [long] -or $Value -is [double] -or $Value -is [single] -or $Value -is [decimal]) {
        try { $d = [decimal] $Value } catch { return $null }
    }
    else {
        $t = Get-TrackerText $Value
        if (-not $t) { return $null }
        $t = ($t -replace '[\s,]', '').TrimStart('$')
        if (-not [decimal]::TryParse($t, [System.Globalization.NumberStyles]::Number, $script:Invariant, [ref] $d)) { return $null }
    }
    if ([math]::Abs($d) -ge 100000000000000000) { return $null }
    [math]::Round($d, 2)
}

function Get-TrackerDate {
    <# A date from a date or from text; $null when it is not one. A date SharePoint gives in UTC is the local day. #>
    param($Value)
    if ($null -eq $Value -or $Value -is [DBNull]) { return $null }
    if ($Value -is [datetime]) { if ($Value.Kind -eq [DateTimeKind]::Utc) { return $Value.ToLocalTime().Date } else { return $Value.Date } }
    if ($Value -is [datetimeoffset]) { return $Value.LocalDateTime.Date }
    $t = Get-TrackerText $Value
    if (-not $t) { return $null }
    $d = [datetime]::MinValue
    foreach ($c in $script:Invariant, [cultureinfo]::CurrentCulture) {
        if ([datetime]::TryParse($t, $c, [System.Globalization.DateTimeStyles]::AllowWhiteSpaces, [ref] $d)) { return $d.Date }
    }
    $null
}

function Get-TrackerTime {
    <# The item's Created or Modified, in UTC; text is read as local time. #>
    param($Value)
    if ($null -eq $Value -or $Value -is [DBNull]) { return $null }
    if ($Value -is [datetime]) { return $Value.ToUniversalTime() }
    $t = Get-TrackerText $Value
    if (-not $t) { return $null }
    $d = [datetime]::MinValue
    foreach ($c in $script:Invariant, [cultureinfo]::CurrentCulture) {
        if ([datetime]::TryParse($t, $c, [System.Globalization.DateTimeStyles]::AllowWhiteSpaces, [ref] $d)) { return $d.ToUniversalTime() }
    }
    $null
}

function Get-TrackerBit {
    <# Yes or no from a yes/no column, or from Yes, No, True, False, 1 or 0; $null otherwise. #>
    param($Value)
    if ($null -eq $Value -or $Value -is [DBNull]) { return $null }
    if ($Value -is [bool]) { return $Value }
    $t = Get-TrackerText $Value
    if ($t -in 'Yes', 'Y', 'True', '1') { return $true }
    if ($t -in 'No', 'N', 'False', '0') { return $false }
    $null
}

function Split-TrackerAgentId {
    <# The distinct agent IDs in the list's agent ID column: separated by semicolons, commas, spaces or new lines. #>
    param([string] $Text)
    $seen = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    $ids = [System.Collections.Generic.List[string]]::new()
    foreach ($p in ("$Text" -split '[;,\s]+')) { if ($p -and $seen.Add($p)) { $ids.Add($p) } }
    , $ids.ToArray()
}

function ConvertTo-AgentTrackerRow {
    <#
        The list's items (hashtables of column display name to value, with ID, Created and Modified) into rows of
        dash.AgentTracker and the answers to the review columns. -ColumnMap is field to display name (dash.AgentTrackerColumn;
        AgentId is the agent ID column); -ControlName the review columns. A row with no agent name and no agent ID, or
        no item ID, is skipped and counted. Pure, for the tests.
    #>
    param([object[]] $Item, [System.Collections.IDictionary] $ColumnMap, [string[]] $ControlName)
    $rows = [System.Collections.Generic.List[object]]::new()
    $controls = [System.Collections.Generic.List[object]]::new()
    $skipped = 0
    $seenItem = [System.Collections.Generic.HashSet[int]]::new()
    $seenControl = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    $controlNames = @(foreach ($c in @($ControlName)) { $n = "$c".Trim(); if ($n -and $seenControl.Add($n)) { $n } })
    foreach ($i in @($Item)) {
        if ($null -eq $i) { continue }
        $id = 0
        if (-not [int]::TryParse("$($i['ID'])".Trim(), [ref] $id) -or $id -le 0 -or -not $seenItem.Add($id)) { $skipped++; continue }
        $r = [ordered]@{ ItemId = $id }
        foreach ($f in $script:TrackerField) { $r[$f] = $null }
        foreach ($field in @($ColumnMap.Keys)) {
            $col = "$($ColumnMap[$field])".Trim()
            if (-not $col -or -not $i.Contains($col)) { continue }
            $name = if ($field -eq 'AgentId') { 'TrackerAgentId' } else { [string] $field }
            if ($name -notin $script:TrackerField) { continue }
            $v = $i[$col]
            if ($name -in $script:TrackerDateField) { $r[$name] = Get-TrackerDate $v }
            elseif ($name -in $script:TrackerNumberField) { $r[$name] = Get-TrackerNumber $v }
            elseif ($name -eq 'SharedUsers') {
                $n = Get-TrackerNumber $v
                $r[$name] = if ($null -ne $n -and $n -ge 0 -and $n -le [int]::MaxValue) { [int] [math]::Round($n) } else { $null }
            }
            elseif ($name -eq 'ExceptionApproved') { $r[$name] = Get-TrackerBit $v }
            else {
                $t = Get-TrackerText $v
                if ($t -and $name -in $script:TrackerEmailField -and $t.Contains('@')) { $t = $t.ToLowerInvariant() }
                if ($t -and $t.Length -gt $script:TrackerTextLength[$name]) { $t = $t.Substring(0, $script:TrackerTextLength[$name]).TrimEnd() }
                $r[$name] = $t
            }
        }
        $ids = [string[]] @(); if ($r.TrackerAgentId) { $ids = Split-TrackerAgentId $r.TrackerAgentId }
        if (-not $r.AgentName -and $ids.Count -eq 0) { $skipped++; continue }
        $r.ItemCreatedUtc = Get-TrackerTime $i['Created']
        $r.ItemModifiedUtc = Get-TrackerTime $i['Modified']
        $r.AgentIds = $ids
        $r.InventoryAgentId = $null
        $r.MatchKind = 'None'
        $rows.Add([pscustomobject] $r)
        foreach ($c in $controlNames) {
            if (-not $i.Contains($c)) { continue }
            $t = Get-TrackerText $i[$c]
            if ($t -and $t.Length -gt 200) { $t = $t.Substring(0, 200).TrimEnd() }
            $controls.Add([pscustomobject]@{ ItemId = $id; ControlName = $c; Value = $t })
        }
    }
    [pscustomobject]@{ Rows = $rows.ToArray(); Controls = $controls.ToArray(); Skipped = $skipped }
}

function Get-AgentTrackerLink {
    <#
        Each tracker row's links to the agent inventory: every ID the row gives that is an inventory agent (Id); then,
        by the agent's name, one agent in each environment that has no ID link yet (NameOwner where its owner is the
        row's technical owner, else Name); a name several agents share in one environment links the one with the row's
        owner, else none (Ambiguous). The copy that counts is the first link by: in production, the kind (Id,
        NameOwner, Name), the latest published, the ID. A link is in production when its environment is one of
        -ProductionEnvironment, or, with none given, when the inventory says the agent is. Pure, for the tests.
    #>
    param([object[]] $Row, [object[]] $Inventory, [string[]] $ProductionEnvironment)
    $byId = [System.Collections.Generic.Dictionary[string, object]]::new([System.StringComparer]::OrdinalIgnoreCase)
    $byName = [System.Collections.Generic.Dictionary[string, object]]::new([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($a in @($Inventory)) {
        if ($null -eq $a -or -not "$($a.InventoryAgentId)") { continue }
        if (-not $byId.ContainsKey("$($a.InventoryAgentId)")) { $byId["$($a.InventoryAgentId)"] = $a }
        $nm = "$($a.AgentName)".Trim()
        if ($nm) {
            if (-not $byName.ContainsKey($nm)) { $byName[$nm] = [System.Collections.Generic.List[object]]::new() }
            $byName[$nm].Add($a)
        }
    }
    $prod = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($p in @($ProductionEnvironment)) { $t = "$p".Trim(); if ($t) { [void] $prod.Add($t) } }
    $noEnv = [string] [char] 0   # the key of the agents with no environment
    $envKey = { param($e) $t = "$e".Trim(); if ($t) { $t } else { $noEnv } }
    $isProd = {
        param($a)
        if ($prod.Count) { $t = "$($a.Environment)".Trim(); return [bool] ($t -and $prod.Contains($t)) }
        [bool] ($a.InProduction -and $a.InProduction -isnot [DBNull])
    }
    $rank = @{ Id = 0; NameOwner = 1; Name = 2 }
    foreach ($r in @($Row)) {
        $links = [System.Collections.Generic.List[object]]::new()
        $linked = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
        $idEnv = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
        $agentOf = @{}
        $addLink = {
            param($a, $kind)
            $links.Add([pscustomobject]@{ InventoryAgentId = [string] $a.InventoryAgentId; Environment = $(if ("$($a.Environment)".Trim()) { [string] $a.Environment } else { $null })
                                          IsProduction = (& $isProd $a); MatchKind = $kind })
            $agentOf[[string] $a.InventoryAgentId] = $a
        }
        foreach ($id in @($r.AgentIds)) {
            if ($id -and $byId.ContainsKey($id)) {
                $a = $byId[$id]
                if ($linked.Add([string] $a.InventoryAgentId)) { & $addLink $a 'Id'; [void] $idEnv.Add((& $envKey $a.Environment)) }
            }
        }
        $ambiguous = $false
        $name = "$($r.AgentName)".Trim()
        $owner = "$($r.TechnicalOwner)".Trim()
        if ($name -and $byName.ContainsKey($name)) {
            $cands = @($byName[$name] | Where-Object { -not $linked.Contains([string] $_.InventoryAgentId) })
            $groups = [ordered]@{}
            foreach ($c in $cands) {
                $k = (& $envKey $c.Environment).ToLowerInvariant()
                if (-not $groups.Contains($k)) { $groups[$k] = [System.Collections.Generic.List[object]]::new() }
                $groups[$k].Add($c)
            }
            foreach ($k in @($groups.Keys)) {
                $g = $groups[$k]
                if ($idEnv.Contains((& $envKey $g[0].Environment))) { continue }
                $owned = @($g | Where-Object { $owner -and "$($_.OwnerUpn)".Trim() -and [string]::Equals("$($_.OwnerUpn)".Trim(), $owner, [System.StringComparison]::OrdinalIgnoreCase) })
                if ($g.Count -eq 1) {
                    [void] $linked.Add([string] $g[0].InventoryAgentId)
                    & $addLink $g[0] $(if ($owned.Count) { 'NameOwner' } else { 'Name' })
                }
                elseif ($owned.Count -eq 1) {
                    [void] $linked.Add([string] $owned[0].InventoryAgentId)
                    & $addLink $owned[0] 'NameOwner'
                }
                else { $ambiguous = $true }
            }
        }
        $kinds = @($links | ForEach-Object MatchKind)
        $kind = if ('Id' -in $kinds) { 'Id' } elseif ('NameOwner' -in $kinds) { 'NameOwner' } elseif ('Name' -in $kinds) { 'Name' } elseif ($ambiguous) { 'Ambiguous' } else { 'None' }
        $first = $links | Sort-Object @{ Expression = { $_.IsProduction }; Descending = $true },
                                      @{ Expression = { $rank[$_.MatchKind] } },
                                      @{ Expression = { $p = $agentOf[$_.InventoryAgentId].LastPublishedAt; if ($p -is [datetime]) { $p } else { [datetime]::MinValue } }; Descending = $true },
                                      @{ Expression = { $_.InventoryAgentId } } | Select-Object -First 1
        [pscustomobject]@{ ItemId = $r.ItemId; Links = $links.ToArray(); MatchKind = $kind; InventoryAgentId = $(if ($first) { $first.InventoryAgentId } else { $null }) }
    }
}

function ConvertTo-AgentReuseAssetRow {
    <# The reuse catalog's items into rows: the list item's ID, then the name, category and status by -ColumnMap (field to display name). Pure. #>
    param([object[]] $Item, [System.Collections.IDictionary] $ColumnMap)
    $len = @{ Name = 400; Category = 200; Status = 100 }
    $seen = [System.Collections.Generic.HashSet[int]]::new()
    foreach ($i in @($Item)) {
        if ($null -eq $i) { continue }
        $id = 0
        if (-not [int]::TryParse("$($i['ID'])".Trim(), [ref] $id) -or $id -le 0 -or -not $seen.Add($id)) { continue }
        $r = [ordered]@{ ItemId = $id; Name = $null; Category = $null; Status = $null }
        foreach ($f in 'Name', 'Category', 'Status') {
            $col = if ($ColumnMap.Contains($f)) { "$($ColumnMap[$f])".Trim() } else { '' }
            if (-not $col -or -not $i.Contains($col)) { continue }
            $t = Get-TrackerText $i[$col]
            if ($t -and $t.Length -gt $len[$f]) { $t = $t.Substring(0, $len[$f]).TrimEnd() }
            $r[$f] = $t
        }
        [pscustomobject] $r
    }
}

function ConvertFrom-AssetColumnSetting {
    <# AgentReuseAssetColumns ('Name=Title;Category=Category;Status=Status') into field to column display name. #>
    param([string] $Text)
    $m = @{}
    foreach ($pair in ("$Text" -split ';')) {
        $k, $v = $pair -split '=', 2
        if ($k -and $null -ne $v -and $k.Trim() -and $v.Trim()) { $m[$k.Trim()] = $v.Trim() }
    }
    if (-not $m.Count) { $m = @{ Name = 'Title'; Category = 'Category'; Status = 'Status' } }
    $m
}

function Read-SharePointListItem {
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

function Read-CsvListItem {
    <# A list's CSV export: each row as a hashtable keyed by the headers (the columns' display names); and the headers. #>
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

function Get-TrackerConnectionString {
    if ($ConnectionString) { return $ConnectionString }
    "Server=$SqlServer;Database=$Database;Integrated Security=true;Encrypt=true;TrustServerCertificate=$([bool] $TrustServerCertificate)"
}

function Invoke-TrackerQuery {
    <# A query's rows, as a DataTable. #>
    param($Connection, [string] $Sql, $Transaction)
    $c = $Connection.CreateCommand(); $c.CommandText = $Sql; $c.CommandTimeout = 600
    if ($Transaction) { $c.Transaction = $Transaction }
    $t = [System.Data.DataTable]::new()
    [void] [System.Data.SqlClient.SqlDataAdapter]::new($c).Fill($t)
    , $t
}

function Read-AgentTrackerSetup {
    <# What the load needs from the database: the column map, the review columns, the two settings, and the inventory. #>
    param($Connection)
    $installed = [int] (Invoke-TrackerQuery $Connection "SELECT CASE WHEN OBJECT_ID(N'dash.AgentTracker', N'U') IS NULL OR OBJECT_ID(N'dash.AgentTrackerColumn', N'U') IS NULL THEN 0 ELSE 1 END AS Installed;").Rows[0].Installed
    if (-not $installed) { throw 'dash.AgentTracker is not installed: run Install-CopilotAudit.ps1 -Dashboard first.' }
    $map = [ordered]@{}
    foreach ($r in (Invoke-TrackerQuery $Connection 'SELECT Field, ColumnName FROM dash.AgentTrackerColumn ORDER BY SortOrder, Field;').Rows) {
        if ($r.ColumnName -isnot [DBNull] -and "$($r.ColumnName)".Trim()) { $map[[string] $r.Field] = "$($r.ColumnName)".Trim() }
    }
    $controls = @(foreach ($r in (Invoke-TrackerQuery $Connection 'SELECT ColumnName FROM dash.AgentTrackerControlColumn ORDER BY ColumnName;').Rows) { "$($r.ColumnName)".Trim() })
    $set = @{}
    foreach ($r in (Invoke-TrackerQuery $Connection "SELECT Name, Value FROM dash.Setting WHERE Name IN (N'AgentReuseAssetColumns', N'AgentTrackerProductionEnvironments');").Rows) {
        $set[[string] $r.Name] = if ($r.Value -is [DBNull]) { '' } else { [string] $r.Value }
    }
    $prodEnv = @("$($set['AgentTrackerProductionEnvironments'])" -split ';' | ForEach-Object { $_.Trim() } | Where-Object { $_ })
    $inv = @(foreach ($r in (Invoke-TrackerQuery $Connection 'SELECT InventoryAgentId, AgentName, OwnerUpn, Environment, InProduction, LastPublishedAt FROM dash.AgentInventory;').Rows) {
        [pscustomobject]@{
            InventoryAgentId = [string] $r.InventoryAgentId
            AgentName = $(if ($r.AgentName -is [DBNull]) { $null } else { [string] $r.AgentName })
            OwnerUpn = $(if ($r.OwnerUpn -is [DBNull]) { $null } else { [string] $r.OwnerUpn })
            Environment = $(if ($r.Environment -is [DBNull]) { $null } else { [string] $r.Environment })
            InProduction = [bool] $r.InProduction
            LastPublishedAt = $(if ($r.LastPublishedAt -is [DBNull]) { $null } else { [datetime] $r.LastPublishedAt })
        }
    })
    [pscustomobject]@{ ColumnMap = $map; Controls = $controls; AssetColumns = (ConvertFrom-AssetColumnSetting $set['AgentReuseAssetColumns']); ProductionEnvironments = $prodEnv; Inventory = $inv }
}

function Get-MissingColumn {
    <# The mapped and review columns the list does not have; throws when the agent name's column is one of them. #>
    param($Setup, [string[]] $Columns, [string] $ListName)
    $have = [System.Collections.Generic.HashSet[string]]::new([string[]] @($Columns), [System.StringComparer]::OrdinalIgnoreCase)
    if (-not $Setup.ColumnMap.Contains('AgentName')) { throw 'No list column is mapped to the agent''s name (AgentName): set it on Admin > Agent tracker.' }
    if (-not $have.Contains($Setup.ColumnMap['AgentName'])) {
        throw "$ListName has no column '$($Setup.ColumnMap['AgentName'])', which is mapped to the agent's name on Admin > Agent tracker. Its columns: $((@($Columns) | Sort-Object) -join ', ')."
    }
    @(@($Setup.ColumnMap.Values) + @($Setup.Controls) | Where-Object { $_ -and -not $have.Contains($_) } | Select-Object -Unique)
}

function Invoke-Main {
    $s = if (Test-Path -LiteralPath $SettingsPath) { Import-PowerShellDataFile -LiteralPath $SettingsPath } else { @{} }
    function Setting($k) { if ($s.Contains($k) -and $s[$k]) { $s[$k] } }
    $script:MaxDropPercent = Resolve-MaxDropPercent -What 'Agent tracker' -Given $MaxDropPercent -WasGiven $script:Bound.ContainsKey('MaxDropPercent') -Settings $s
    if (-not $SqlServer) { $script:SqlServer = Setting 'SqlServer' }
    if (-not $script:Bound.ContainsKey('Database') -and (Setting 'Database')) { $script:Database = Setting 'Database' }
    if (Setting 'TrustServerCertificate') { $script:TrustServerCertificate = $true }
    if (-not $SqlServer -and -not $ConnectionString) { throw 'Give -SqlServer, or SqlServer in the settings file.' }
    $fromFile = [bool] $Path
    if (-not $fromFile) {
        if (-not $SiteUrl) { $script:SiteUrl = Setting 'AgentTrackerSiteUrl' }
        if (-not $List) { $script:List = Setting 'AgentTrackerList' }
        if (-not $AssetList -and -not $script:Bound.ContainsKey('SiteUrl')) { $script:AssetList = Setting 'AgentTrackerAssetList' }
        if (-not $TenantId) { $script:TenantId = @((Setting 'AgentTrackerTenantId'), (Setting 'AgentWorkbookTenantId'), (Setting 'TenantId')) | Where-Object { $_ } | Select-Object -First 1 }
        if (-not $ClientId) { $script:ClientId = @((Setting 'AgentTrackerClientId'), (Setting 'AgentWorkbookClientId')) | Where-Object { $_ } | Select-Object -First 1 }
        if (-not $CertificateThumbprint) { $script:CertificateThumbprint = @((Setting 'AgentTrackerCertificateThumbprint'), (Setting 'AgentWorkbookCertificateThumbprint')) | Where-Object { $_ } | Select-Object -First 1 }
        if (-not $SiteUrl -or -not $List) { throw "Give -SiteUrl and -List (or -Path, the list's CSV export), or AgentTrackerSiteUrl and AgentTrackerList in $SettingsPath." }
        if (-not ($ClientId -and $CertificateThumbprint -and $TenantId)) {
            throw 'Reading the list needs an app: AgentTrackerClientId and AgentTrackerCertificateThumbprint, or the agent workbook''s (AgentWorkbookClientId, AgentWorkbookCertificateThumbprint), in the settings.'
        }
    }

    $conn = [System.Data.SqlClient.SqlConnection]::new((Get-TrackerConnectionString)); $conn.Open()
    try { $setup = Read-AgentTrackerSetup -Connection $conn }
    finally { $conn.Dispose() }
    $columns = @($setup.ColumnMap.Values) + @($setup.Controls)

    $assets = $null
    if ($fromFile) {
        $listName = Split-Path -Leaf $Path
        $read = Read-CsvListItem -Path $Path
        $missing = @(Get-MissingColumn -Setup $setup -Columns $read.Columns -ListName $listName)
        if ($AssetPath) {
            $ar = Read-CsvListItem -Path $AssetPath
            $assets = @(ConvertTo-AgentReuseAssetRow -Item $ar.Items -ColumnMap $setup.AssetColumns)
            $am = @($setup.AssetColumns.Values | Where-Object { $ar.Columns -notcontains $_ })
            if ($am.Count) { Write-Warning "$(Split-Path -Leaf $AssetPath) has no column $($am -join ', '): left empty." }
        }
        $source = 'File'; $loadedBy = "$env:USERDOMAIN\$env:USERNAME"; $fileName = $listName
    }
    else {
        $listName = $List
        $modules = Join-Path (Split-Path $PSScriptRoot -Parent) 'Modules'
        if (Test-Path $modules) { $env:PSModulePath = "$modules;$env:PSModulePath" }
        Import-Module PnP.PowerShell
        Connect-PnPOnline -Url $SiteUrl -ClientId $ClientId -Tenant $TenantId -Thumbprint $CertificateThumbprint
        try {
            $read = Read-SharePointListItem -List $List -Column $columns
            $missing = @(Get-MissingColumn -Setup $setup -Columns $read.Columns -ListName "The list $List")
            if ($AssetList) {
                $ar = Read-SharePointListItem -List $AssetList -Column @($setup.AssetColumns.Values)
                $assets = @(ConvertTo-AgentReuseAssetRow -Item $ar.Items -ColumnMap $setup.AssetColumns)
                $am = @($setup.AssetColumns.Values | Where-Object { $ar.Columns -notcontains $_ })
                if ($am.Count) { Write-Warning "The list $AssetList has no column $($am -join ', '): left empty." }
            }
        }
        finally { Disconnect-PnPOnline -ErrorAction SilentlyContinue }
        $source = 'SharePoint'; $loadedBy = $ClientId; $fileName = $List
    }
    if ($AssetPath -and -not $fromFile) {
        $ar = Read-CsvListItem -Path $AssetPath
        $assets = @(ConvertTo-AgentReuseAssetRow -Item $ar.Items -ColumnMap $setup.AssetColumns)
    }

    $conv = ConvertTo-AgentTrackerRow -Item $read.Items -ColumnMap $setup.ColumnMap -ControlName $setup.Controls
    $links = @(Get-AgentTrackerLink -Row $conv.Rows -Inventory $setup.Inventory -ProductionEnvironment $setup.ProductionEnvironments)
    $byItem = @{}; foreach ($l in $links) { $byItem[$l.ItemId] = $l }
    foreach ($r in $conv.Rows) { $l = $byItem[$r.ItemId]; $r.MatchKind = $l.MatchKind; $r.InventoryAgentId = $l.InventoryAgentId }

    $count = @{ Id = 0; Name = 0; Ambiguous = 0; None = 0 }
    foreach ($r in $conv.Rows) { $k = if ($r.MatchKind -in 'NameOwner', 'Name') { 'Name' } else { $r.MatchKind }; $count[$k]++ }
    $copies = @($links | ForEach-Object { $_.Links }).Count
    Write-Host ("{0}: {1:N0} agents, {2:N0} matched by ID, {3:N0} by name, {4:N0} with a name several agents share, {5:N0} not matched, {6:N0} agents linked in all, {7:N0} rows without a name or an ID left out." -f
        $listName, $conv.Rows.Count, $count.Id, $count.Name, $count.Ambiguous, $count.None, $copies, $conv.Skipped)
    if ($missing.Count) { Write-Host ("Columns the list does not have, left empty: {0}." -f ($missing -join ', ')) }
    if ($null -ne $assets) { Write-Host ("Reuse catalog: {0:N0} assets." -f $assets.Count) }

    Save-AgentTracker -Read $conv -Link $links -Asset $assets -ColumnsMissing $missing -Source $source -LoadedBy $loadedBy -FileName $fileName
}

function Save-AgentTracker {
    <# The delete guard, then the tracker's tables replaced whole and the load recorded, in one transaction. #>
    param($Read, [object[]] $Link, [object[]] $Asset, [string[]] $ColumnsMissing, [string] $Source, [string] $LoadedBy, [string] $FileName)
    function Db($v) { if ($null -eq $v) { [DBNull]::Value } else { $v } }
    $conn = [System.Data.SqlClient.SqlConnection]::new((Get-TrackerConnectionString)); $conn.Open()
    try {
        $c = $conn.CreateCommand()
        $c.CommandText = "SELECT CASE WHEN OBJECT_ID(N'dash.AgentTracker', N'U') IS NULL THEN -1 ELSE (SELECT COUNT_BIG(*) FROM dash.AgentTracker) END"
        $before = [long] $c.ExecuteScalar()
        if ($before -lt 0) { throw 'dash.AgentTracker is not installed: run Install-CopilotAudit.ps1 -Dashboard first.' }
        Assert-DropGuard -What 'Agent tracker' -Before $before -After $Read.Rows.Count -MaxDropPercent $script:MaxDropPercent -Setting 'AgentTrackerMaxDropPercent' -AllowDrop:$AllowDrop

        $tracker = [System.Data.DataTable]::new()
        [void] $tracker.Columns.Add('ItemId', [int])
        foreach ($f in $script:TrackerField) {
            $type = if ($f -in $script:TrackerDateField) { [datetime] } elseif ($f -in $script:TrackerNumberField) { [decimal] } elseif ($f -eq 'SharedUsers') { [int] } elseif ($f -eq 'ExceptionApproved') { [bool] } else { [string] }
            [void] $tracker.Columns.Add($f, $type)
        }
        foreach ($col in 'ItemCreatedUtc', 'ItemModifiedUtc') { [void] $tracker.Columns.Add($col, [datetime]) }
        [void] $tracker.Columns.Add('InventoryAgentId', [string]); [void] $tracker.Columns.Add('MatchKind', [string])
        foreach ($r in $Read.Rows) {
            $dr = $tracker.NewRow()
            foreach ($col in $tracker.Columns) { $dr[$col.ColumnName] = Db $r.($col.ColumnName) }
            $tracker.Rows.Add($dr)
        }
        $agents = [System.Data.DataTable]::new()
        [void] $agents.Columns.Add('ItemId', [int]); [void] $agents.Columns.Add('InventoryAgentId', [string]); [void] $agents.Columns.Add('Environment', [string])
        [void] $agents.Columns.Add('IsProduction', [bool]); [void] $agents.Columns.Add('MatchKind', [string])
        foreach ($l in @($Link)) { foreach ($a in @($l.Links)) { [void] $agents.Rows.Add($l.ItemId, $a.InventoryAgentId, (Db $a.Environment), [bool] $a.IsProduction, $a.MatchKind) } }
        $controls = [System.Data.DataTable]::new()
        [void] $controls.Columns.Add('ItemId', [int]); [void] $controls.Columns.Add('ControlName', [string]); [void] $controls.Columns.Add('Value', [string])
        foreach ($x in @($Read.Controls)) { [void] $controls.Rows.Add($x.ItemId, $x.ControlName, (Db $x.Value)) }
        $assets = $null
        if ($null -ne $Asset) {
            $assets = [System.Data.DataTable]::new()
            [void] $assets.Columns.Add('ItemId', [int]); foreach ($col in 'Name', 'Category', 'Status') { [void] $assets.Columns.Add($col, [string]) }
            foreach ($x in @($Asset)) { if ($x) { [void] $assets.Rows.Add($x.ItemId, (Db $x.Name), (Db $x.Category), (Db $x.Status)) } }
        }

        $tx = $conn.BeginTransaction()
        try {
            $d = $conn.CreateCommand(); $d.Transaction = $tx; $d.CommandTimeout = 600
            $d.CommandText = 'DELETE FROM dash.AgentTrackerAgent; DELETE FROM dash.AgentTrackerControl; DELETE FROM dash.AgentTracker;' + $(if ($null -ne $assets) { ' DELETE FROM dash.AgentReuseAsset;' } else { '' })
            [void] $d.ExecuteNonQuery()
            foreach ($pair in @(@('dash.AgentTracker', $tracker), @('dash.AgentTrackerAgent', $agents), @('dash.AgentTrackerControl', $controls), @('dash.AgentReuseAsset', $assets))) {
                $table = $pair[1]
                if ($null -eq $table -or $table.Rows.Count -eq 0) { continue }
                $bulk = [System.Data.SqlClient.SqlBulkCopy]::new($conn, [System.Data.SqlClient.SqlBulkCopyOptions]::Default, $tx)
                $bulk.DestinationTableName = $pair[0]; $bulk.BulkCopyTimeout = 0
                foreach ($col in $table.Columns) { [void] $bulk.ColumnMappings.Add($col.ColumnName, $col.ColumnName) }
                $bulk.WriteToServer($table)
            }
            $kinds = @($Read.Rows | ForEach-Object MatchKind)
            $missing = (@($ColumnsMissing) | Where-Object { $_ }) -join '; '
            if ($missing.Length -gt 2000) { $missing = $missing.Substring(0, 2000) }
            $l = $conn.CreateCommand(); $l.Transaction = $tx
            $l.CommandText = 'INSERT INTO dash.AgentTrackerLoad (Source, LoadedBy, FileName, RowsRead, RowsSkipped, MatchedById, MatchedByName, Ambiguous, Unmatched, Copies, Assets, ColumnsMissing) ' +
                             'VALUES (@s, @b, @f, @r, @k, @i, @n, @a, @u, @c, @x, @m);'
            $p = @{
                '@s' = $Source; '@b' = (Db $(if ($LoadedBy) { $LoadedBy } else { $null })); '@f' = (Db $(if ($FileName) { $FileName } else { $null }))
                '@r' = [int] $Read.Rows.Count; '@k' = [int] $Read.Skipped
                '@i' = @($kinds | Where-Object { $_ -eq 'Id' }).Count; '@n' = @($kinds | Where-Object { $_ -in 'NameOwner', 'Name' }).Count
                '@a' = @($kinds | Where-Object { $_ -eq 'Ambiguous' }).Count; '@u' = @($kinds | Where-Object { $_ -eq 'None' }).Count
                '@c' = [int] $agents.Rows.Count; '@x' = (Db $(if ($null -ne $assets) { [int] $assets.Rows.Count } else { $null })); '@m' = (Db $(if ($missing) { $missing } else { $null }))
            }
            foreach ($k in $p.Keys) { [void] $l.Parameters.AddWithValue($k, $p[$k]) }
            [void] $l.ExecuteNonQuery()
            $tx.Commit()
        }
        catch { $tx.Rollback(); throw }
        Write-Host ("Agent tracker loaded: {0:N0} agents, {1:N0} copies linked." -f $Read.Rows.Count, $agents.Rows.Count)
    }
    finally { $conn.Dispose() }
}

# Dot-sourcing (tests) loads the functions without running anything. Refused by the delete guard, the tables keep
# the last load: a code of its own, which the nightly run records and goes on from.
if ($MyInvocation.InvocationName -ne '.') {
    try { Invoke-Main }
    catch {
        if (-not (Test-DropRefusal $_)) { throw }
        Write-Error $_.Exception.Message -ErrorAction Continue
        exit $script:DropRefusedExitCode
    }
}
