<#
.SYNOPSIS
    Keeps tools/Send-CopilotWeeklyReport.ps1 honest about the copy it keeps of each week it sends
    (audit.WeeklyReportSnapshot), which the dashboard's Weekly report shows.

.DESCRIPTION
    The script needs Windows PowerShell 5.1, the Copilot database and a mail server, so these tests run its own
    pieces without them. Its functions are taken from the script itself, by its syntax tree, so a change to the
    script is a change to what is tested:

      1. Which runs keep a copy: a send that went and is recorded, scheduled or by hand (with -Force too); never a
         preview, a send with -To, or a send that failed.
      2. The copy's JSON: one object per row named by the result set's columns, dates as yyyy-MM-dd, numbers as
         numbers, NULL as null, a bit as true or false, text escaped and ASCII only; read back, it is the same rows.
      3. The order in the script: the copy is kept only after the send is recorded as sent, and a copy that cannot
         be kept is a warning that leaves the week sent.

.EXAMPLE
    pwsh -NoProfile -File tests/Test-WeeklyReport.ps1
#>
#Requires -Version 7.2
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$root = Split-Path $PSScriptRoot -Parent
. (Join-Path $PSScriptRoot 'TestHelpers.ps1')

$scriptPath = Join-Path $root 'tools' 'Send-CopilotWeeklyReport.ps1'
$text = [System.IO.File]::ReadAllText($scriptPath)
$tokens = $null; $parseErrors = $null
$ast = [System.Management.Automation.Language.Parser]::ParseFile($scriptPath, [ref] $tokens, [ref] $parseErrors)
Assert-That ($parseErrors.Count -eq 0) "the script parses ($($parseErrors.Count) error(s))"
foreach ($name in 'Test-SnapshotWanted', 'ConvertTo-JsonText', 'ConvertTo-JsonValue', 'ConvertTo-ReportJson') {
    $found = $ast.Find({ param($node) $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq $name }, $true)
    if (-not $found) { throw "function $name is not in $scriptPath" }
    . ([scriptblock]::Create($found.Extent.Text))
}

# ---------------------------------------------------------------------------
Write-Host "`n1. Only a real send keeps a copy" -ForegroundColor Cyan

Assert-That (Test-SnapshotWanted -Preview $false -To $null -Sent $true) 'a scheduled send that went keeps a copy'
Assert-That (Test-SnapshotWanted -Preview $false -To @() -Sent $true) 'a send by hand (or with -Force) that went keeps a copy'
Assert-That (-not (Test-SnapshotWanted -Preview $true -To $null -Sent $true)) 'a preview keeps none'
Assert-That (-not (Test-SnapshotWanted -Preview $false -To @('avery.morgan@contoso.com') -Sent $true)) 'a send with -To keeps none'
Assert-That (-not (Test-SnapshotWanted -Preview $false -To $null -Sent $false)) 'a send that was not recorded as sent keeps none'
Assert-That (-not (Test-SnapshotWanted -Preview $true -To @('avery.morgan@contoso.com') -Sent $false)) 'none of them together'

# ---------------------------------------------------------------------------
Write-Host "`n2. The copy's JSON" -ForegroundColor Cyan

$week = New-Object System.Data.DataTable
foreach ($c in @(@('WeekStart', [datetime]), @('WeekEnding', [datetime]), @('WeekLabel', [string]), @('DataThrough', [datetime]), @('DataComplete', [bool]),
                 @('GroupsCounted', [datetime]), @('GroupCount', [string]), @('M365Estimated', [bool]), @('ReportingTimeZone', [string]), @('M365OutsideGroup', [int]))) {
    [void] $week.Columns.Add($c[0], $c[1])
}
[void] $week.Rows.Add([datetime] '2026-11-21', [datetime] '2026-11-27', '11/21 - 11/27/2026', [datetime] '2026-12-03', $true, [DBNull]::Value, 'Enabled', $false, 'Eastern Standard Time', 3)
$json = ConvertTo-ReportJson $week
Assert-That ($json -eq '[{"WeekStart":"2026-11-21","WeekEnding":"2026-11-27","WeekLabel":"11/21 - 11/27/2026","DataThrough":"2026-12-03","DataComplete":true,"GroupsCounted":null,"GroupCount":"Enabled","M365Estimated":false,"ReportingTimeZone":"Eastern Standard Time","M365OutsideGroup":3}]') "the week is one object, dates as days ($json)"

$table = New-Object System.Data.DataTable
foreach ($c in @(@('SortOrder', [int]), @('Metric', [string]), @('WeekM365', [long]), @('WeekChat', [long]))) { [void] $table.Columns.Add($c[0], $c[1]) }
[void] $table.Rows.Add(1, 'Number of Users Enabled', 2655, [DBNull]::Value)
[void] $table.Rows.Add(4, "Say ""what"" \ and caf$([char] 0x00E9)$([char] 0x2013)`ttab", 9007199254740993, 0)
$tj = ConvertTo-ReportJson $table
Assert-That ($tj -notmatch '[^\x20-\x7E]') 'the JSON is printable ASCII only'
Assert-That ($tj.Contains('"WeekM365":9007199254740993')) 'a big count is written whole, not rounded'
Assert-That ($tj.Contains('Say \"what\" \\ and caf\u00e9\u2013\u0009tab')) "text is escaped ($tj)"
$back = @($tj | ConvertFrom-Json)
Assert-That ($back.Count -eq 2 -and $back[0].SortOrder -eq 1 -and $null -eq $back[0].WeekChat -and $back[1].WeekChat -eq 0) 'read back, the rows are the same, NULL as null'
Assert-That ($back[1].Metric -eq "Say ""what"" \ and caf$([char] 0x00E9)$([char] 0x2013)`ttab") 'read back, the text is the same'

$empty = New-Object System.Data.DataTable
[void] $empty.Columns.Add('WeekEnding', [datetime])
Assert-That ((ConvertTo-ReportJson $empty) -eq '[]') 'a result set with no rows is an empty array'
Assert-That ((ConvertTo-JsonValue ([double]::NaN)) -eq 'null' -and (ConvertTo-JsonValue 1.5) -eq '1.5' -and (ConvertTo-JsonValue ([decimal] 2.25)) -eq '2.25') 'numbers as JSON has them'
Assert-That ((ConvertTo-JsonValue ([datetime] '2026-11-24 13:02:05')) -eq '"2026-11-24T13:02:05.0000000"') 'a time of day is kept'

# ---------------------------------------------------------------------------
Write-Host "`n3. The copy is kept after the send is recorded, and never undoes it" -ForegroundColor Cyan

$sent = $text.IndexOf("if (`$keepRecord) { Set-SendRecord -Connection `$conn -Week `$week -Status 'Sent'")
$wanted = $text.IndexOf('if (Test-SnapshotWanted -Preview ([bool] $Preview) -To $To -Sent $keepRecord) {')
$save = $text.IndexOf('$kept = Save-ReportSnapshot -Connection $conn -Week $week -Data $ds')
$failed = $text.IndexOf("Set-SendRecord -Connection `$conn -Week `$week -Status 'Failed'")
$previewExit = $text.IndexOf("Write-ReportLog `"Preview of the week ending `${stamp}: `$htmlPath`"")
Assert-That ($previewExit -gt 0 -and $previewExit -lt $failed -and $failed -lt $sent -and $sent -lt $wanted -and $wanted -lt $save) 'a preview has left, and a failed send has exited, before the copy is kept after the Sent record'
$tail = $text.Substring($save, 600)
Assert-That ($tail -match "catch \{ Write-ReportLog `"The figures sent were not kept for the dashboard, which works the week out again from the data instead: \`$\(\`$_\.Exception\.Message\)`" 'WARN' \}") 'a copy that cannot be kept is a warning, inside its own try'
Assert-That ($text -match "MERGE audit\.WeeklyReportSnapshot AS t") 'a week sent again (-Force) replaces its copy'
Assert-That ($text -match "OBJECT_ID\(N'audit\.WeeklyReportSnapshot', N'U'\) IS NULL") 'a database without the table is left alone'
Assert-That ($text -notmatch '[^\x00-\x7F]') 'the script stays ASCII'

Write-Host ''
if ($script:Failures.Count) { Write-Host "$($script:Failures.Count) assertion(s) failed." -ForegroundColor Red; exit 1 }
Write-Host 'All weekly report tests passed.' -ForegroundColor Green
