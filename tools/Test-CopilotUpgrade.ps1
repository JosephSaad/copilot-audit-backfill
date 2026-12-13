<#
.SYNOPSIS
    Checks that an upgrade landed: the release's files are in the source folder, its tables, views, columns
    and procedures are in the Copilot database, and the built dashboard is this release's.

.DESCRIPTION
    Read-only: it reads files and runs SELECT statements, and changes nothing. Run it on the job server
    after the installer and the build, and on a web server against the installed dashboard's folder.

    What it looks for is listed in tools\upgrade-check.psd1, which each release rewrites: the release
    number, the database objects the release (and the few before it) added, files with a text only this
    release has, the number of guides Help is built from, and a text only this release's dashboard has.

    Each line says OK or MISSING, and the last line says how many checks failed. It exits with code 0
    when every check passed, 1 when one did not, so a deployment script can stop on it.

    A part is skipped, and said to be, only when it is not asked for: the database without -SqlServer,
    the built dashboard with -SkipDashboard, both with -SourceOnly. A dashboard folder with no
    CopilotInsights.dll in it is MISSING: the build did not happen.

    Run the database part as an account that may see the objects and read their definitions: the
    account that ran the installer, or a member of db_owner.

.PARAMETER Root
    The source folder (the one that holds CHANGELOG.md and tools\). Default: the folder above this script.

.PARAMETER SqlServer
    The SQL Server of the Copilot database. Left out: the database is not checked.

.PARAMETER Database
    The Copilot database. Default CopilotAudit.

.PARAMETER DashboardPath
    A folder holding the built or installed dashboard (CopilotInsights.dll). Default: out\CopilotInsights
    under -Root, where the build guide publishes it. On a web server, give the site's folder.

.PARAMETER SkipDashboard
    Do not check the built dashboard: for a server installed from the release's zip, where nothing is built.

.PARAMETER SourceOnly
    Check the source folder alone.

.EXAMPLE
    .\tools\Test-CopilotUpgrade.ps1 -SqlServer SQLPROD01 -Database CopilotAudit

.EXAMPLE
    .\tools\Test-CopilotUpgrade.ps1 -Root C:\CopilotAudit-kit -DashboardPath D:\Sites\AIInsights
#>
[CmdletBinding()]
param(
    [string] $Root,
    [string] $SqlServer,
    [string] $Database = 'CopilotAudit',
    [switch] $TrustServerCertificate,
    [string] $DashboardPath,
    [switch] $SkipDashboard,
    [switch] $SourceOnly,
    [int]    $TimeoutSeconds = 60
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if (-not $Root) { $Root = Split-Path -Parent $PSScriptRoot }
# Full paths: the file reads below do not follow the shell's current folder.
$Root = $PSCmdlet.GetUnresolvedProviderPathFromPSPath($Root)
if ($DashboardPath) { $DashboardPath = $PSCmdlet.GetUnresolvedProviderPathFromPSPath($DashboardPath) }
$script:Failed = 0
$script:Passed = 0
function Write-Pass([string] $Text) { $script:Passed++; Write-Host "  OK       $Text" -ForegroundColor Green }
function Write-Miss([string] $Text) { $script:Failed++; Write-Host "  MISSING  $Text" -ForegroundColor Red }
function Write-Skip([string] $Text) { Write-Host "  SKIPPED  $Text" -ForegroundColor Yellow }
function Test-That([bool] $Ok, [string] $Text) { if ($Ok) { Write-Pass $Text } else { Write-Miss $Text } }

$listPath = Join-Path $PSScriptRoot 'upgrade-check.psd1'
if (-not (Test-Path -LiteralPath $listPath)) {
    Write-Host "  MISSING  tools\upgrade-check.psd1: the list of what to check. The change bundle did not land here." -ForegroundColor Red
    exit 1
}
$want = Import-PowerShellDataFile -LiteralPath $listPath
$version = [string] $want['Version']
Write-Host "Upgrade check for release $version. Source folder: $Root. Read only."

# ---- 1. The source folder -------------------------------------------------------------------
Write-Host ''
Write-Host '== 1. The source folder ==' -ForegroundColor Cyan
$log = Join-Path $Root 'CHANGELOG.md'
$newest = $null
if (Test-Path -LiteralPath $log) {
    foreach ($line in [IO.File]::ReadLines($log)) {
        $m = [regex]::Match($line, '^## \[(\d+\.\d+\.\d+)\]')
        if ($m.Success) { $newest = $m.Groups[1].Value; break }
    }
}
Test-That ($newest -eq $version) ("The changelog's newest release is {0} (found: {1})." -f $version, $(if ($newest) { $newest } else { 'none' }))
foreach ($f in @($want['Files'])) {
    $path = Join-Path $Root ([string] $f['Path'])
    $ok = (Test-Path -LiteralPath $path) -and [IO.File]::ReadAllText($path).Contains([string] $f['Contains'])
    Test-That $ok ("{0} is this release's." -f $f['Path'])
}
$guides = @(Get-ChildItem -LiteralPath (Join-Path $Root 'docs') -Filter *.md -ErrorAction SilentlyContinue).Count + [int] (Test-Path -LiteralPath (Join-Path $Root 'RUNBOOK.md'))
Test-That ($guides -ge [int] $want['Guides']) ("{0} guides for Help (found {1}): docs\*.md and RUNBOOK.md." -f $want['Guides'], $guides)

# ---- 2. The Copilot database ----------------------------------------------------------------
Write-Host ''
Write-Host "== 2. The Copilot database ==" -ForegroundColor Cyan
if ($SourceOnly -or -not $SqlServer) {
    Write-Skip 'Not checked: give -SqlServer (and -Database) to check it.'
}
else {
    $conn = $null
    try {
        $b = New-Object System.Data.SqlClient.SqlConnectionStringBuilder
        $b['Data Source'] = $SqlServer
        $b['Initial Catalog'] = $Database
        $b['Integrated Security'] = $true
        $b['Application Name'] = 'Copilot upgrade check (read only)'
        if ($TrustServerCertificate) { $b['TrustServerCertificate'] = $true }
        $conn = New-Object System.Data.SqlClient.SqlConnection $b.ConnectionString
        $conn.Open()
        function Get-Scalar([string] $Sql, [hashtable] $With) {
            $cmd = $conn.CreateCommand()
            $cmd.CommandTimeout = $TimeoutSeconds
            $cmd.CommandText = $Sql
            if ($With) { foreach ($k in $With.Keys) { [void] $cmd.Parameters.AddWithValue('@' + $k, [string] $With[$k]) } }
            $v = $cmd.ExecuteScalar()
            if ($v -is [DBNull]) { $null } else { $v }
        }
        foreach ($t in @($want['Tables'])) {
            Test-That ([int] (Get-Scalar "SELECT CASE WHEN OBJECT_ID(@n, N'U') IS NULL THEN 0 ELSE 1 END" @{ n = $t }) -eq 1) "Table $t."
        }
        foreach ($v in @($want['Views'])) {
            Test-That ([int] (Get-Scalar "SELECT CASE WHEN OBJECT_ID(@n, N'V') IS NULL THEN 0 ELSE 1 END" @{ n = $v }) -eq 1) "View $v."
        }
        foreach ($c in @($want['Columns'])) {
            $at = ([string] $c).LastIndexOf('.')
            $ok = [int] (Get-Scalar 'SELECT CASE WHEN COL_LENGTH(@o, @c) IS NULL THEN 0 ELSE 1 END' @{ o = ([string] $c).Substring(0, $at); c = ([string] $c).Substring($at + 1) }) -eq 1
            Test-That $ok "Column $c."
        }
        foreach ($p in @($want['Procedures'])) {
            # 1: this release's. 0: an older one. -1: there, but this account may not read its definition.
            $state = [int] (Get-Scalar "SELECT CASE WHEN OBJECT_ID(@n) IS NOT NULL AND OBJECT_DEFINITION(OBJECT_ID(@n)) IS NULL THEN -1 WHEN OBJECT_DEFINITION(OBJECT_ID(@n)) LIKE N'%' + @t + N'%' THEN 1 ELSE 0 END" @{ n = $p['Name']; t = $p['Contains'] })
            if ($state -eq -1) { Write-Miss ("Procedure {0}: this account may not read its definition, so it cannot be checked. Run the check as the account that ran the installer." -f $p['Name']) }
            else { Test-That ($state -eq 1) ("Procedure {0} is this release's." -f $p['Name']) }
        }
    }
    catch {
        Write-Miss ("The database could not be read: {0}" -f $_.Exception.Message)
    }
    finally { if ($conn) { $conn.Dispose() } }
}

# ---- 3. The built dashboard -----------------------------------------------------------------
Write-Host ''
Write-Host '== 3. The built dashboard ==' -ForegroundColor Cyan
if (-not $DashboardPath) { $DashboardPath = Join-Path $Root 'out\CopilotInsights' }
$dll = Join-Path $DashboardPath 'CopilotInsights.dll'
if ($SourceOnly -or $SkipDashboard) {
    Write-Skip ('Not checked: {0}.' -f $(if ($SourceOnly) { '-SourceOnly' } else { '-SkipDashboard' }))
}
elseif (-not (Test-Path -LiteralPath $dll)) {
    Write-Miss "No CopilotInsights.dll in ${DashboardPath}: the dashboard was not built there. Build it, or give -DashboardPath the folder it was built into or installed in (-SkipDashboard where nothing is built)."
}
else {
    $bytes = [IO.File]::ReadAllBytes($dll)
    $text = [string] $want['DashboardText']
    # A text in the program is stored two bytes a character, from an even or an odd place in the file.
    $found = $false
    foreach ($start in 0, 1) {
        if ([Text.Encoding]::Unicode.GetString($bytes, $start, $bytes.Length - $start).Contains($text)) { $found = $true }
    }
    Test-That $found ("CopilotInsights.dll is release {0}'s (built {1:yyyy-MM-dd HH:mm})." -f $version, (Get-Item -LiteralPath $dll).LastWriteTime)
    Test-That ([Text.Encoding]::ASCII.GetString($bytes).Contains('# How to use AI Insights')) 'The guides are built into Help.'
}

Write-Host ''
if ($script:Failed -eq 0) {
    Write-Host ("Release {0}: all {1} checks passed." -f $version, $script:Passed) -ForegroundColor Green
    exit 0
}
Write-Host ("Release {0}: {1} of {2} checks did not pass. Each MISSING line above says what is not in place." -f $version, $script:Failed, ($script:Failed + $script:Passed)) -ForegroundColor Red
exit 1
