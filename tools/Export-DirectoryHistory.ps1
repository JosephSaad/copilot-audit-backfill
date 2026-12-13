<#
.SYNOPSIS
    Reads the directory's history the dashboard keeps: the directory as it was on a day, the changes
    between two days, one person's history, or the days that were compared.

.DESCRIPTION
    Read-only: it runs SELECT statements against the Copilot database and changes nothing.

    From the first nightly refresh after the tables exist, dash.usp_RefreshDashboard keeps every change it
    finds in the user directory (dash.PersonHistory) and a count of each day it compared
    (dash.DirectoryDay). History begins on that first day kept: a day before it cannot be read back.

    Give one of:

      -AsOf <date>          the directory as it was that day: one row for each person in it, with their
                            manager, department, job title and account status (dash.DirectoryAsOf).
      -ChangesFrom <date>   each change from that day to -ChangesTo (or to the last day compared): who
                            joined, left, was disabled or enabled, and whose manager, department or job
                            title changed, with the value before and after (dash.DirectoryChange). A
                            change is dated the day the nightly comparison first saw it.
      -Upn <sign-in>        one person's history, oldest first: each stretch of days over which the
                            directory held them the same way.
      -Summary              the days compared, with what each found, and the first day kept.

    The rows go to the pipeline as objects, or to a CSV file with -OutCsv. Dates are written yyyy-MM-dd.

    These are the directory's own history. The dashboard's figures count the accounts enabled in the
    directory today, and are not worked out from them.

    Run it as an account that may read the dash schema: a member of the CopilotInsightsApp role, the
    account that ran the installer, or a member of db_owner.

.PARAMETER SqlServer
    The SQL Server of the Copilot database.

.PARAMETER Database
    The Copilot database. Default CopilotAudit.

.PARAMETER TrustServerCertificate
    Trust the server's certificate without checking it: for a server with a self-signed certificate.

.PARAMETER AsOf
    A day. Gives the directory as it was that day. A day before the first day kept is refused; a day
    after the last day compared gives the directory as last seen, and says so.

.PARAMETER ChangesFrom
    The first day of changes to give. A day before the first day kept gives the changes from the day
    after it, and says so: on the first day kept everyone was new, and that is not a change.

.PARAMETER ChangesTo
    The last day of changes to give. Default: the last day compared.

.PARAMETER Upn
    A person's sign-in (name@domain). Gives that person's history.

.PARAMETER Summary
    Gives the days compared: people in the directory, accounts enabled, added, changed and left, with
    the first day kept on every row and marked.

.PARAMETER OutCsv
    A file to write the rows to, as CSV (UTF-8). Left out: the rows go to the pipeline.

.PARAMETER TimeoutSeconds
    How long a query may run. Default 120.

.EXAMPLE
    .\tools\Export-DirectoryHistory.ps1 -SqlServer SQLPROD01 -Database CopilotAudit -Summary

.EXAMPLE
    .\tools\Export-DirectoryHistory.ps1 -SqlServer SQLPROD01 -AsOf 2026-01-31 -OutCsv C:\Temp\directory-2026-01-31.csv

.EXAMPLE
    .\tools\Export-DirectoryHistory.ps1 -SqlServer SQLPROD01 -ChangesFrom 2026-01-01 -ChangesTo 2026-01-31 |
        Where-Object Kind -eq 'Left'

.EXAMPLE
    .\tools\Export-DirectoryHistory.ps1 -SqlServer SQLPROD01 -Upn avery.morgan@contoso.com
#>
[CmdletBinding(DefaultParameterSetName = 'Summary')]
param(
    [Parameter(Mandatory)] [string] $SqlServer,
    [string] $Database = 'CopilotAudit',
    [switch] $TrustServerCertificate,
    [Parameter(Mandatory, ParameterSetName = 'AsOf')] [datetime] $AsOf,
    [Parameter(Mandatory, ParameterSetName = 'Changes')] [datetime] $ChangesFrom,
    [Parameter(ParameterSetName = 'Changes')] [datetime] $ChangesTo,
    [Parameter(Mandatory, ParameterSetName = 'Upn')] [string] $Upn,
    [Parameter(ParameterSetName = 'Summary')] [switch] $Summary,
    [string] $OutCsv,
    [int]    $TimeoutSeconds = 120
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$howTo = 'Run Install-CopilotAudit.ps1 -Dashboard against this database, then the nightly refresh: history begins on the first day it keeps, and cannot be read back before it.'

function Read-Query {
    # Runs one SELECT and gives its rows as objects. Values go as parameters, never into the statement's text.
    param([System.Data.SqlClient.SqlConnection] $Connection, [string] $Sql, [hashtable] $With = @{})
    $cmd = $Connection.CreateCommand()
    $cmd.CommandTimeout = $TimeoutSeconds
    $cmd.CommandText = $Sql
    foreach ($k in $With.Keys) {
        $v = $With[$k]
        if ($v -is [datetime]) { $cmd.Parameters.Add('@' + $k, [System.Data.SqlDbType]::Date).Value = $v.Date }
        else { $cmd.Parameters.Add('@' + $k, [System.Data.SqlDbType]::NVarChar, 512).Value = [string] $v }
    }
    $table = New-Object System.Data.DataTable
    $reader = $cmd.ExecuteReader()
    try { $table.Load($reader) } finally { $reader.Dispose() }
    foreach ($row in $table.Rows) {
        $o = [ordered] @{}
        foreach ($col in $table.Columns) {
            $value = $row[$col]
            $o[$col.ColumnName] = if ($value -is [DBNull]) { $null } else { $value }
        }
        [pscustomobject] $o
    }
}

function Format-Day([datetime] $Day) { $Day.ToString('yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture) }

$conn = $null
$rows = @()
try {
    $b = New-Object System.Data.SqlClient.SqlConnectionStringBuilder
    $b['Data Source'] = $SqlServer
    $b['Initial Catalog'] = $Database
    $b['Integrated Security'] = $true
    $b['Application Name'] = 'Copilot directory history export (read only)'
    $b['ApplicationIntent'] = 'ReadOnly'
    if ($TrustServerCertificate) { $b['TrustServerCertificate'] = $true }
    $conn = New-Object System.Data.SqlClient.SqlConnection $b.ConnectionString
    $conn.Open()

    # What is there: the tables, the function and the view, and the days kept.
    $have = @(Read-Query $conn @"
SELECT CASE WHEN OBJECT_ID(N'dash.PersonHistory', N'U') IS NULL OR OBJECT_ID(N'dash.DirectoryDay', N'U') IS NULL THEN 0 ELSE 1 END AS Tables,
       CASE WHEN OBJECT_ID(N'dash.DirectoryAsOf', N'IF') IS NULL THEN 0 ELSE 1 END AS AsOfFunction,
       CASE WHEN OBJECT_ID(N'dash.DirectoryChange', N'V') IS NULL THEN 0 ELSE 1 END AS ChangeView;
"@)[0]
    if ([int] $have.Tables -ne 1) {
        throw "The directory's history is not in the $Database database on ${SqlServer}: dash.PersonHistory and dash.DirectoryDay are not there, or this account may not see them. $howTo"
    }
    $kept = @(Read-Query $conn 'SELECT CONVERT(CHAR(10), MIN([Day]), 120) AS FirstDay, CONVERT(CHAR(10), MAX([Day]), 120) AS LastDay, COUNT(*) AS Days FROM dash.DirectoryDay;')[0]
    if ([int] $kept.Days -eq 0) {
        throw "No day of the directory has been kept yet in $Database on ${SqlServer}: the nightly refresh keeps the first one. $howTo"
    }
    $first = [datetime]::ParseExact([string] $kept.FirstDay, 'yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture)
    $last = [datetime]::ParseExact([string] $kept.LastDay, 'yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture)
    $began = "History begins on $(Format-Day $first), the first day kept."

    switch ($PSCmdlet.ParameterSetName) {
        'AsOf' {
            if ([int] $have.AsOfFunction -ne 1) { throw "dash.DirectoryAsOf is not in the $Database database. Run Install-CopilotAudit.ps1 -Dashboard from this release against it." }
            if ($AsOf.Date -lt $first) {
                throw "The directory as it was on $(Format-Day $AsOf) cannot be read: $began Nothing before it was kept."
            }
            if ($AsOf.Date -gt $last) {
                Write-Warning "The directory was last compared on $(Format-Day $last): this is the directory as last seen then, not as it was on $(Format-Day $AsOf)."
            }
            $rows = @(Read-Query $conn @"
SELECT CONVERT(CHAR(10), @day, 120) AS AsOf, a.Upn, a.DisplayName, a.ManagerUpn, a.Department, a.Division, a.JobTitle, a.EmployeeType,
       a.Company, a.Office, a.City, a.Country, a.AccountEnabled, CONVERT(CHAR(10), a.ValidFrom, 120) AS SameSince
FROM dash.DirectoryAsOf(@day) AS a
WHERE a.InDirectory = 1
ORDER BY a.Upn;
"@ @{ day = $AsOf })
        }
        'Changes' {
            if ([int] $have.ChangeView -ne 1) { throw "dash.DirectoryChange is not in the $Database database. Run Install-CopilotAudit.ps1 -Dashboard from this release against it." }
            $to = if ($PSBoundParameters.ContainsKey('ChangesTo')) { $ChangesTo.Date } else { $last }
            if ($to -lt $ChangesFrom.Date) { throw "-ChangesTo ($(Format-Day $to)) is before -ChangesFrom ($(Format-Day $ChangesFrom))." }
            if ($to -lt $first) { throw "No change can be read for days up to $(Format-Day $to): $began Nothing before it was kept." }
            if ($ChangesFrom.Date -le $first) {
                Write-Warning "$began The changes are given from the day after it: on the first day kept everyone was new, which is not a change."
            }
            $rows = @(Read-Query $conn @"
SELECT CONVERT(CHAR(10), c.[Day], 120) AS [Day], c.Upn, h.DisplayName, c.Kind, c.FromValue, c.ToValue
FROM dash.DirectoryChange AS c
JOIN dash.PersonHistory AS h ON h.Upn = c.Upn AND h.ValidFrom = c.[Day]
WHERE c.[Day] BETWEEN @from AND @to
ORDER BY c.[Day], c.Upn, c.Kind;
"@ @{ from = $ChangesFrom; to = $to })
        }
        'Upn' {
            $rows = @(Read-Query $conn @"
SELECT h.Upn, CONVERT(CHAR(10), h.ValidFrom, 120) AS ValidFrom, CONVERT(CHAR(10), h.ValidTo, 120) AS ValidTo, h.InDirectory, h.AccountEnabled,
       h.DisplayName, h.ManagerUpn, h.Department, h.Division, h.JobTitle, h.EmployeeType, h.Company, h.Office, h.City, h.Country
FROM dash.PersonHistory AS h
WHERE h.Upn = @upn
ORDER BY h.ValidFrom;
"@ @{ upn = $Upn.Trim() })
            if ($rows.Count -eq 0) { Write-Warning "The directory's history holds no row for $($Upn.Trim()). $began" }
        }
        default {
            $rows = @(Read-Query $conn @"
SELECT CONVERT(CHAR(10), d.[Day], 120) AS [Day], d.People, d.Enabled, d.Added, d.Changed, d.[Left],
       CAST(CASE WHEN d.[Day] = @first THEN 1 ELSE 0 END AS BIT) AS FirstDayKept, CONVERT(CHAR(10), @first, 120) AS HistoryBegins
FROM dash.DirectoryDay AS d
ORDER BY d.[Day];
"@ @{ first = $first })
        }
    }
}
finally { if ($conn) { $conn.Dispose() } }

if ($OutCsv) {
    $path = $PSCmdlet.GetUnresolvedProviderPathFromPSPath($OutCsv)
    if ($rows.Count -eq 0) { Write-Warning "Nothing to write: $path was not written." }
    else {
        $rows | Export-Csv -LiteralPath $path -NoTypeInformation -Encoding UTF8
        Write-Host ("{0:N0} rows written to {1}." -f $rows.Count, $path)
    }
}
else { $rows }
