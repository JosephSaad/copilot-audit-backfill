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
      4. The email of one week (tests/WeeklyEmail.fixture.json): from its three result sets the script writes the
         week, the notice, the table, the line, the notes and the charts' axes and legend that the fixture's Expected
         holds, which is what the email showed. Release3919WeeklyReportTests renders the dashboard's Weekly report
         from the same result sets and holds it to the same Expected, so the page and the email cannot drift apart.
      5. A week emailed before copies were kept: the workbook its send left (tests/WeeklyEmail.fixture.xlsx, saved by
         Excel) is read back, with no module, into the same three result sets, line, notes and notice (-ImportKept),
         and the copy is never written over one already kept.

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
foreach ($name in 'Test-SnapshotWanted', 'ConvertTo-JsonText', 'ConvertTo-JsonValue', 'ConvertTo-ReportJson', 'ConvertTo-TextListJson', 'ConvertTo-NoteJson',
                  'Format-Count', 'ConvertTo-Html5Text', 'Test-GroupCountAll', 'Get-MetaText', 'Get-ReportLine', 'Test-M365Estimated', 'Get-ReportNote',
                  'Get-ReportNoteRow', 'Get-StoryDetail', 'New-ReportHtml', 'Get-NiceMax', 'Read-XlsxSheet', 'ConvertFrom-KeptWorkbook', 'Write-ReportLog') {
    $found = $ast.Find({ param($node) $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq $name }, $true)
    if (-not $found) { throw "function $name is not in $scriptPath" }
    . ([scriptblock]::Create($found.Extent.Text))
}
# The email's colors, as the script sets them.
$palette = $ast.Find({ param($node) $node -is [System.Management.Automation.Language.AssignmentStatementAst] -and $node.Left.Extent.Text -eq '$script:Palette' }, $true)
. ([scriptblock]::Create($palette.Extent.Text))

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
$tail = $text.Substring($save, 900)
Assert-That ($tail -match "catch \{ Write-ReportLog `"The figures sent were not kept for the dashboard, which works the week out again from the data instead: \`$\(\`$_\.Exception\.Message\)`" 'WARN' \}") 'a copy that cannot be kept is a warning, inside its own try'
Assert-That ($text -match "MERGE audit\.WeeklyReportSnapshot WITH \(HOLDLOCK\) AS t") 'a week sent again (-Force) replaces its copy'
Assert-That ($text -match "OBJECT_ID\(N'audit\.WeeklyReportSnapshot', N'U'\) IS NULL") 'a database without the table is left alone'
Assert-That ($text -notmatch '[^\x00-\x7F]') 'the script stays ASCII'
$tail = $text.Substring($save, 400)
Assert-That ($tail.Contains("-Line (Get-ReportLine `$meta `$table) -Notes (Get-ReportNoteRow `$meta `$weeks) -Warnings `$warnings.ToArray() -Stories `$stories")) 'the copy keeps the words the email said: its line, its notes, its notices and its stories'
$store = $ast.Find({ param($node) $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'Save-ReportSnapshot' }, $true).Extent.Text
Assert-That ($store.Contains("COL_LENGTH(N'audit.WeeklyReportSnapshot', N'Source')") -and $store.Contains('if ($words) {')) 'a table without the word columns still takes the figures'
Assert-That ($store.Contains("`$matched = if (`$KeepExisting) { '' } else { `"WHEN MATCHED THEN UPDATE SET `$set`" }")) 'a copy from a workbook (-KeepExisting) never writes over one already kept'

# ---------------------------------------------------------------------------
Write-Host "`n4. The email of one week, from its result sets" -ForegroundColor Cyan

$fixture = Get-Content -Raw (Join-Path $PSScriptRoot 'WeeklyEmail.fixture.json') | ConvertFrom-Json
$expected = $fixture.Expected

function ConvertTo-FixtureTable {
    <# A result set of the fixture as the procedure returns it: dates as dates, bits as booleans, counts as numbers. #>
    param([object[]] $Rows, [string] $Name)
    $t = New-Object System.Data.DataTable $Name
    foreach ($p in $Rows[0].PSObject.Properties) {
        $type = if ($p.Name -match '(Start|Ending|Through|Counted)$') { [datetime] } elseif ($p.Name -in 'DataComplete', 'M365Estimated') { [bool] }
                elseif ($p.Name -in 'WeekLabel', 'WeekRange', 'Metric', 'GroupCount', 'M365Group', 'ChatGroup', 'ReportingTimeZone') { [string] } else { [long] }
        [void] $t.Columns.Add($p.Name, $type)
    }
    foreach ($r in $Rows) {
        $row = $t.NewRow()
        foreach ($p in $r.PSObject.Properties) {
            $row[$p.Name] = if ($null -eq $p.Value) { [DBNull]::Value } elseif ($t.Columns[$p.Name].DataType -eq [datetime]) { [datetime]::ParseExact([string] $p.Value, 'yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture) } else { $p.Value }
        }
        $t.Rows.Add($row)
    }
    , $t
}
$ds = New-Object System.Data.DataSet
$ds.Tables.Add((ConvertTo-FixtureTable $fixture.WeekJson 'Week')); $ds.Tables.Add((ConvertTo-FixtureTable $fixture.TableJson 'Table')); $ds.Tables.Add((ConvertTo-FixtureTable $fixture.WeeksJson 'Weeks'))
$meta = $ds.Tables[0].Rows[0]; $tbl = $ds.Tables[1]; $wks = $ds.Tables[2]
Assert-That ((ConvertTo-ReportJson $ds.Tables[2]) -eq ($fixture.WeeksJson | ConvertTo-Json -Depth 4 -Compress -EscapeHandling EscapeNonAscii)) 'the fixture''s result sets are the procedure''s, as the copy keeps them'

# The notice above the table, as the send writes it when the data has not reached the Monday after the week.
$through = ([datetime] $meta.DataThrough).ToString('M/d/yyyy', [Globalization.CultureInfo]::InvariantCulture)
$warnings = @(if (-not [bool] $meta.DataComplete) { "The data reaches $through so far, so the last days of the week may be low." })
Assert-That ($text.Contains('$warnings.Add("The data reaches $through so far, so the last days of the week may be low.")')) 'the send writes that notice'
Assert-That ((@($warnings) -join '|') -eq (@($expected.Warnings) -join '|')) "the notice: $(@($expected.Warnings) -join '|')"

$html = New-ReportHtml -Meta $meta -Table $tbl -Images @{} -Warnings $warnings -Stories @() -HasWorkbook $true
$plain = { param([string] $s) [System.Net.WebUtility]::HtmlDecode(($s -replace '<[^>]+>', '')).Trim() }
$title = [regex]::Match($html, '<div style="[^"]*font-size:20px[^"]*">(.*?)</div>').Groups[1].Value
Assert-That ((& $plain $title) -eq $expected.Title) "the title: $($expected.Title)"
$weekOf = [regex]::Match($html, '<div style="[^"]*padding:4px 0 14px 0;">(.*?)</div>').Groups[1].Value
Assert-That ((& $plain $weekOf) -eq $expected.WeekOf) "the week: $($expected.WeekOf)"
$shown = @([regex]::Matches($html, '<div style="[^"]*#FFF4CE[^"]*">(.*?)</div>') | ForEach-Object { & $plain $_.Groups[1].Value })
Assert-That (($shown -join '|') -eq (@($expected.Warnings) -join '|')) 'the notice in the email'
$tableHtml = [regex]::Match($html, '<table cellpadding="0" cellspacing="0" border="0" style="border-collapse:collapse;width:640px;">(.*?)</table>').Groups[1].Value
$cells = @([regex]::Matches($tableHtml, '<tr>(.*?)</tr>') | ForEach-Object { , @([regex]::Matches($_.Groups[1].Value, '<td[^>]*>(.*?)</td>') | ForEach-Object { & $plain $_.Groups[1].Value }) })
$want = @($expected.Table | ForEach-Object { , @($_) })
Assert-That ($cells.Count -eq $want.Count) "the table has $($want.Count) rows"
for ($i = 0; $i -lt [math]::Min($cells.Count, $want.Count); $i++) {
    Assert-That ((@($cells[$i]) -join '|') -eq (@($want[$i]) -join '|')) "table row $($i + 1): $(@($want[$i]) -join ' | ')"
}
$line = [regex]::Match($html, '<div style="[^"]*padding:8px 0 0 0;">(.*?)</div>').Groups[1].Value
Assert-That ((& $plain $line) -eq $expected.Line) 'the line under the table'
Assert-That ((Get-ReportLine $meta $tbl) + ' The Notes sheet says how each figure is counted.' -eq $expected.SummaryB12) 'the workbook''s Summary line'
Assert-That ($text.Contains("`$ws.Cells[`$row, 2].Value = (Get-ReportLine `$Meta `$Table) + ' The Notes sheet says how each figure is counted.'")) 'the workbook writes that line'
$notes = Get-ReportNoteRow $meta $wks
Assert-That ($notes.Count -eq @($expected.Notes).Count) "the Notes sheet has $(@($expected.Notes).Count) rows"
for ($i = 0; $i -lt [math]::Min($notes.Count, @($expected.Notes).Count); $i++) {
    Assert-That ($notes[$i][0] -eq $expected.Notes[$i].Label -and $notes[$i][1] -eq $expected.Notes[$i].Text) "note $($i + 1): $($expected.Notes[$i].Label)"
}
Assert-That ($text.Contains('$notes = Get-ReportNoteRow $Meta $Weeks')) 'the workbook''s Notes sheet is those rows'

# The charts' axes and legend, as New-WeeklyChartPng draws them.
$chart = $ast.Find({ param($node) $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'New-WeeklyChartPng' }, $true).Extent.Text
$k1 = [double] [regex]::Match($chart, 'Get-NiceMax \(\[math\]::Max\(\$enabledMax, \$activeMax\) \* ([\d.]+)\)').Groups[1].Value
$k2 = [double] [regex]::Match($chart, 'Get-NiceMax \(\$actionsMax \* ([\d.]+)\)').Groups[1].Value
Assert-That ($chart.Contains('$area.AxisY.Interval = $yMax / 5') -and $chart.Contains('$area.AxisY2.Interval = $y2Max / 5')) 'each axis in five steps'
Assert-That (($chart.IndexOf('$chart.Series.Add($sArea)') -lt $chart.IndexOf('$chart.Series.Add($sEnabled)')) -and ($chart.IndexOf('$chart.Series.Add($sEnabled)') -lt $chart.IndexOf('$chart.Series.Add($sActive)'))) 'the legend: actions taken, users enabled, users active'
foreach ($c in @(@('Chat', $expected.Charts.Chat), @('M365', $expected.Charts.M365))) {
    $p = $c[0]; $e = $c[1]
    $users = @($wks.Rows | ForEach-Object { $_["${p}Enabled"]; $_["${p}Active"] } | Where-Object { $_ -isnot [DBNull] } | ForEach-Object { [double] $_ }) + 0 | Measure-Object -Maximum
    $acts = @($wks.Rows | ForEach-Object { [double] $_["${p}Actions"] }) + 0 | Measure-Object -Maximum
    $top = Get-NiceMax ($users.Maximum * $k1); $top2 = Get-NiceMax ($acts.Maximum * $k2)
    Assert-That ($top -eq $e.Top -and $top / 5 -eq $e.Step -and $top2 -eq $e.Top2 -and $top2 / 5 -eq $e.Step2) "$p chart: users axis to $($e.Top) by $($e.Step), actions axis to $($e.Top2) by $($e.Step2)"
    Assert-That ((@($wks.Rows | ForEach-Object { $_.WeekLabel }) -join ',') -eq (@($e.X) -join ',')) "$p chart: every week labeled, oldest first"
}

# ---------------------------------------------------------------------------
Write-Host "`n5. A week emailed before copies were kept, from the workbook its send left" -ForegroundColor Cyan

$book = ConvertFrom-KeptWorkbook -Path (Join-Path $PSScriptRoot 'WeeklyEmail.fixture.xlsx')
Assert-That ($book.Week -eq [datetime] '2026-12-04' -and $book.Weeks -eq $fixture.Weeks -and $book.GroupCount -eq $fixture.GroupCount) 'the week, the weeks in the charts and who is counted'
foreach ($i in 0, 1, 2) {
    $name = @('WeekJson', 'TableJson', 'WeeksJson')[$i]
    $want = $fixture.$name | ConvertTo-Json -Depth 4 -Compress -EscapeHandling EscapeNonAscii
    if ($want -notmatch '^\[') { $want = "[$want]" }
    $got = ConvertTo-ReportJson $book.Data.Tables[$i]
    Assert-That ($got -eq $want) "the $name read back is the one the send kept"
}
Assert-That ($book.Line -eq $expected.Line) 'the line read back'
Assert-That ((ConvertTo-NoteJson $book.Notes) -eq (ConvertTo-NoteJson @($expected.Notes | ForEach-Object { , @($_.Label, $_.Text) }))) 'the notes read back'
Assert-That ((@($book.Warnings) -join '|') -eq (@($expected.Warnings) -join '|')) 'the notice read back'
Assert-That ($null -ne $book.Stories -and @($book.Stories).Count -eq 0) 'no Stories sheet: no stories quoted'
$import = $ast.Find({ param($node) $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'Import-KeptWorkbook' }, $true).Extent.Text
Assert-That ($import.Contains("[string] `$record.Status -ne 'Sent'") -and $import.Contains("-Source 'Workbook' -KeepExisting")) 'only a week recorded as sent, and never over a copy already kept'
$bad = Join-Path ([IO.Path]::GetTempPath()) "weekly-not-a-workbook-$PID.xlsx"
[IO.File]::WriteAllText($bad, 'not a workbook')
try { ConvertFrom-KeptWorkbook -Path $bad; Assert-That $false 'a file that is not a workbook is refused' } catch { Assert-That $true 'a file that is not a workbook is refused' }
finally { Remove-Item -LiteralPath $bad -Force }

Write-Host ''
if ($script:Failures.Count) { Write-Host "$($script:Failures.Count) assertion(s) failed." -ForegroundColor Red; exit 1 }
Write-Host 'All weekly report tests passed.' -ForegroundColor Green
