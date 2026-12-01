<#
.SYNOPSIS
    Loads the Copilot Studio personal (developer) environments list from SharePoint Online into dash.StudioEnvironment.

.DESCRIPTION
    The platform team keeps a SharePoint list of who has a Copilot Studio developer environment: a sign-in per row
    (the Title column), the request's status, the environment's ID, an attestation. A person with an environment ID
    is a Copilot Studio maker on each line of business's seats page in the Workbench.

    1. Reads the list's items as the app the agent workbook uses (its certificate), or an app of its own. The app
       needs SharePoint's Sites.Selected application permission with read on the list's site
       (Grant-PnPAzureADAppSitePermission), or Sites.Read.All.
    2. Finds the columns by their display names (Title, Request Status, Environment ID, Attestation, Created), so
       the list's internal names do not matter.
    3. One row per person: a row with an environment ID wins over one without, then the later request.
    4. The delete guard: a list that came back with far fewer people than the last load left is refused
       (StudioEnvironmentMaxDropPercent, 15% by default; -AllowDrop loads it once), and the table keeps the last load.
    5. Replaces dash.StudioEnvironment whole and records the load in dash.StudioEnvironmentLoad, in one transaction.
    The list's CSV export can be uploaded on Seat groups instead; this replaces it at the next run.

    With no -SiteUrl, everything comes from the settings file beside the scripts (copilot-audit.settings.psd1):
    StudioEnvironmentSiteUrl and StudioEnvironmentList; StudioEnvironmentTenantId, StudioEnvironmentClientId and
    StudioEnvironmentCertificateThumbprint, else the agent workbook's (AgentWorkbookTenantId else TenantId,
    AgentWorkbookClientId, AgentWorkbookCertificateThumbprint); and SqlServer, Database and TrustServerCertificate.

.EXAMPLE
    .\tools\Import-StudioEnvironments.ps1                 # as the nightly run calls it, from the settings file
    .\tools\Import-StudioEnvironments.ps1 -AllowDrop      # the list really has fewer people: load it anyway
#>
#Requires -Version 7.2
param(
    [string] $SiteUrl,                        # the SharePoint Online site the list is on
    [string] $List,                           # the list's name (or its ID)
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

function ConvertTo-StudioEnvironmentRow {
    <#
        The list's items, as hashtables of display name to value, into one row per person: the sign-in (lowercase),
        the environment's ID, the request's status, the attestation and the request date. A row with an environment
        ID wins over one without, then the later request. Rows with no sign-in are counted as skipped. Pure, for the tests.
    #>
    param([object[]] $Item)
    $rows = [System.Collections.Generic.List[object]]::new(); $skipped = 0
    foreach ($i in @($Item)) {
        $upn = "$($i['Title'])".Trim()
        if (-not $upn -or $upn -notmatch '^[^@\s]+@[^@\s]+$' -or $upn.Length -gt 256) { $skipped++; continue }
        $env = "$($i['Environment ID'])".Trim(); if (-not $env) { $env = $null } elseif ($env.Length -gt 100) { $env = $env.Substring(0, 100) }
        $status = "$($i['Request Status'])".Trim(); if (-not $status) { $status = $null } elseif ($status.Length -gt 100) { $status = $status.Substring(0, 100) }
        $att = $i['Attestation']; $attested = if ($null -eq $att -or "$att" -eq '') { $null } elseif ($att -is [bool]) { $att } else { "$att" -in 'Yes', 'True', '1' }
        $created = $i['Created']; $when = if ($created -is [datetime]) { $created.ToUniversalTime() } else { $null }
        $rows.Add([pscustomobject]@{ Upn = $upn.ToLowerInvariant(); EnvironmentId = $env; Status = $status; Attested = $attested; RequestedUtc = $when })
    }
    $one = @($rows | Group-Object Upn | ForEach-Object {
        $_.Group | Sort-Object @{ Expression = { $null -ne $_.EnvironmentId }; Descending = $true }, @{ Expression = { if ($_.RequestedUtc) { $_.RequestedUtc } else { [datetime]::MinValue } }; Descending = $true } |
            Select-Object -First 1 })
    [pscustomobject]@{ Rows = $one; Skipped = $skipped }
}

function Read-StudioEnvironmentList {
    <# The list's items, each as a hashtable keyed by the columns' display names. #>
    param([string] $SiteUrl, [string] $List, [string] $TenantId, [string] $ClientId, [string] $CertificateThumbprint)
    $modules = Join-Path (Split-Path $PSScriptRoot -Parent) 'Modules'
    if (Test-Path $modules) { $env:PSModulePath = "$modules;$env:PSModulePath" }
    Import-Module PnP.PowerShell
    Connect-PnPOnline -Url $SiteUrl -ClientId $ClientId -Tenant $TenantId -Thumbprint $CertificateThumbprint
    try {
        $names = @{}
        foreach ($f in Get-PnPField -List $List) { if (-not $names.ContainsKey($f.Title)) { $names[$f.Title] = $f.InternalName } }
        foreach ($need in 'Title', 'Environment ID') {
            if (-not $names.ContainsKey($need)) { throw "The list $List has no column '$need'. Its columns: $(($names.Keys | Sort-Object) -join ', ')." }
        }
        $wanted = 'Title', 'Request Status', 'Environment ID', 'Attestation', 'Created' | Where-Object { $names.ContainsKey($_) }
        $items = Get-PnPListItem -List $List -PageSize 2000 -Fields @($wanted | ForEach-Object { $names[$_] })
        foreach ($it in $items) {
            $h = @{}
            foreach ($w in $wanted) { $h[$w] = $it.FieldValues[$names[$w]] }
            $h
        }
    }
    finally { Disconnect-PnPOnline -ErrorAction SilentlyContinue }
}

function Invoke-Main {
    $s = if (Test-Path -LiteralPath $SettingsPath) { Import-PowerShellDataFile -LiteralPath $SettingsPath } else { @{} }
    function Setting($k) { if ($s.Contains($k) -and $s[$k]) { $s[$k] } }
    $script:MaxDropPercent = Resolve-MaxDropPercent -What 'Studio environments' -Given $MaxDropPercent -WasGiven $script:Bound.ContainsKey('MaxDropPercent') -Settings $s
    if (-not $SiteUrl) { $script:SiteUrl = Setting 'StudioEnvironmentSiteUrl' }
    if (-not $List) { $script:List = Setting 'StudioEnvironmentList' }
    if (-not $TenantId) { $script:TenantId = @((Setting 'StudioEnvironmentTenantId'), (Setting 'AgentWorkbookTenantId'), (Setting 'TenantId')) | Where-Object { $_ } | Select-Object -First 1 }
    if (-not $ClientId) { $script:ClientId = @((Setting 'StudioEnvironmentClientId'), (Setting 'AgentWorkbookClientId')) | Where-Object { $_ } | Select-Object -First 1 }
    if (-not $CertificateThumbprint) { $script:CertificateThumbprint = @((Setting 'StudioEnvironmentCertificateThumbprint'), (Setting 'AgentWorkbookCertificateThumbprint')) | Where-Object { $_ } | Select-Object -First 1 }
    if (-not $SqlServer) { $script:SqlServer = Setting 'SqlServer' }
    if (-not $script:Bound.ContainsKey('Database') -and (Setting 'Database')) { $script:Database = Setting 'Database' }
    if (Setting 'TrustServerCertificate') { $script:TrustServerCertificate = $true }
    if (-not $SiteUrl -or -not $List) { throw "Give -SiteUrl and -List, or StudioEnvironmentSiteUrl and StudioEnvironmentList in $SettingsPath." }
    if (-not ($ClientId -and $CertificateThumbprint -and $TenantId)) {
        throw 'Reading the list needs an app: StudioEnvironmentClientId and StudioEnvironmentCertificateThumbprint, or the agent workbook''s (AgentWorkbookClientId, AgentWorkbookCertificateThumbprint), in the settings.'
    }
    if (-not $SqlServer -and -not $ConnectionString) { throw 'Give -SqlServer, or SqlServer in the settings file.' }

    $read = ConvertTo-StudioEnvironmentRow -Item @(Read-StudioEnvironmentList -SiteUrl $SiteUrl -List $List -TenantId $TenantId -ClientId $ClientId -CertificateThumbprint $CertificateThumbprint)
    $with = @($read.Rows | Where-Object { $_.EnvironmentId }).Count
    Write-Host ("{0}: {1:N0} people, {2:N0} with an environment, {3:N0} rows without a sign-in left out." -f $List, $read.Rows.Count, $with, $read.Skipped)
    Save-StudioEnvironment -Read $read -Source 'SharePoint' -LoadedBy $ClientId -FileName $List
}

function Save-StudioEnvironment {
    <# The delete guard, then the list replaced whole and the load recorded, in one transaction. #>
    param($Read, [string] $Source, [string] $LoadedBy, [string] $FileName)
    $cs = if ($ConnectionString) { $ConnectionString } else { "Server=$SqlServer;Database=$Database;Integrated Security=true;Encrypt=true;TrustServerCertificate=$([bool] $TrustServerCertificate)" }
    $conn = [System.Data.SqlClient.SqlConnection]::new($cs); $conn.Open()
    try {
        $c = $conn.CreateCommand()
        $c.CommandText = "SELECT CASE WHEN OBJECT_ID(N'dash.StudioEnvironment', N'U') IS NULL THEN -1 ELSE (SELECT COUNT_BIG(*) FROM dash.StudioEnvironment) END"
        $before = [long] $c.ExecuteScalar()
        if ($before -lt 0) { throw 'dash.StudioEnvironment is not installed: run Install-CopilotAudit.ps1 -Dashboard first.' }
        Assert-DropGuard -What 'Studio environments' -Before $before -After $Read.Rows.Count -MaxDropPercent $script:MaxDropPercent -Setting 'StudioEnvironmentMaxDropPercent' -AllowDrop:$AllowDrop

        $dt = [System.Data.DataTable]::new()
        foreach ($col in 'UserPrincipalName', 'EnvironmentId', 'RequestStatus') { [void] $dt.Columns.Add($col, [string]) }
        [void] $dt.Columns.Add('Attested', [bool]); [void] $dt.Columns.Add('RequestedUtc', [datetime])
        foreach ($r in $Read.Rows) {
            [void] $dt.Rows.Add($r.Upn, $(if ($r.EnvironmentId) { $r.EnvironmentId } else { [DBNull]::Value }), $(if ($r.Status) { $r.Status } else { [DBNull]::Value }),
                $(if ($null -ne $r.Attested) { [bool] $r.Attested } else { [DBNull]::Value }), $(if ($r.RequestedUtc) { $r.RequestedUtc } else { [DBNull]::Value }))
        }
        $tx = $conn.BeginTransaction()
        try {
            $d = $conn.CreateCommand(); $d.Transaction = $tx; $d.CommandText = 'DELETE FROM dash.StudioEnvironment;'; [void] $d.ExecuteNonQuery()
            $bulk = [System.Data.SqlClient.SqlBulkCopy]::new($conn, [System.Data.SqlClient.SqlBulkCopyOptions]::Default, $tx)
            $bulk.DestinationTableName = 'dash.StudioEnvironment'
            foreach ($col in 'UserPrincipalName', 'EnvironmentId', 'RequestStatus', 'Attested', 'RequestedUtc') { [void] $bulk.ColumnMappings.Add($col, $col) }
            $bulk.WriteToServer($dt)
            $l = $conn.CreateCommand(); $l.Transaction = $tx
            $l.CommandText = 'INSERT INTO dash.StudioEnvironmentLoad (Source, LoadedBy, FileName, RowsRead, WithEnvironment, RowsSkipped) VALUES (@s, @b, @f, @r, @w, @k);'
            [void] $l.Parameters.AddWithValue('@s', $Source); [void] $l.Parameters.AddWithValue('@b', $(if ($LoadedBy) { $LoadedBy } else { [DBNull]::Value }))
            [void] $l.Parameters.AddWithValue('@f', $(if ($FileName) { $FileName } else { [DBNull]::Value })); [void] $l.Parameters.AddWithValue('@r', $Read.Rows.Count)
            [void] $l.Parameters.AddWithValue('@w', @($Read.Rows | Where-Object { $_.EnvironmentId }).Count); [void] $l.Parameters.AddWithValue('@k', [int] $Read.Skipped)
            [void] $l.ExecuteNonQuery()
            $tx.Commit()
        }
        catch { $tx.Rollback(); throw }
        Write-Host ("Personal environments loaded: {0:N0} people." -f $Read.Rows.Count)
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
