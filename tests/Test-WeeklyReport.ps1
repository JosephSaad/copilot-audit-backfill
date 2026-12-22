<#
.SYNOPSIS
    Keeps tools/Send-CopilotWeeklyReport.ps1 honest about the copy it keeps of each week it sends
    (audit.WeeklyReportSnapshot), which the dashboard's Weekly report shows.

.DESCRIPTION
    The script needs Windows PowerShell 5.1, the Copilot database and a mail server, so these tests run its own
    pieces without them. Its functions are taken from the script itself, by its syntax tree, so a change to the
    script is a change to what is tested:

      1. Which runs keep a copy: the scheduled send that went and is recorded as the week's first send; never a
         preview, a send with -To, a -Force resend, another run by hand, or a send that failed.
      2. The copy's JSON: one object per row named by the result set's columns, dates as yyyy-MM-dd, numbers as
         numbers, NULL as null, a bit as true or false, text escaped and ASCII only; read back, it is the same rows.
      3. The order in the script: the copy is kept only after the send is recorded as sent, and a copy that cannot
         be kept is a warning that leaves the week sent.
      4. The email of one week (tests/WeeklyEmail.fixture.json): from its three result sets the script writes the
         week, the notice, the table, the line, the notes and the charts' axes and legend that the fixture's Expected
         holds, in the glossary's words (docs/glossary.json), with one link to what they mean when the dashboard's
         address is set. Release3919WeeklyReportTests renders the dashboard's Weekly report
         from the same result sets and holds it to the same Expected, so the page and the email cannot drift apart.
      5. A week emailed before copies were kept: the workbook its send left (tests/WeeklyEmail.fixture.xlsx, saved by
         Excel) is read back, with no module, into the same three result sets, line, notes and notice (-ImportKept),
         in the words that email went in (ExpectedBefore), and the copy is never written over one already kept.
      6. The scheduled send alone: which files and which saved email (.eml) are the scheduled send's (by its line in
         the log, the files' times, the email's Date, recipients and run header), what a test or a resend writes and
         records, the email kept with its images in it, how a send counted, and the workbook reader's limits.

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
                  'Get-ReportWord', 'Set-ReportMetricName', 'Get-ReportTermsUrl', 'New-ReportText',
                  'Get-ReportNoteRow', 'Get-StoryDetail', 'New-ReportHtml', 'Get-NiceMax', 'Read-XlsxPart', 'Read-XlsxSheet', 'Get-XlsxModifiedUtc',
                  'Test-KeptWorkbookLayout', 'ConvertFrom-KeptWorkbook', 'Write-ReportLog', 'Get-KeptGroupCount', 'ConvertTo-InlineEmail', 'Get-ScheduledSend',
                  'Test-KeptFileTime', 'ConvertFrom-EncodedWord', 'ConvertFrom-QuotedPrintable', 'ConvertFrom-MimePart', 'Read-KeptEml') {
    $found = $ast.Find({ param($node) $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq $name }, $true)
    if (-not $found) { throw "function $name is not in $scriptPath" }
    . ([scriptblock]::Create($found.Extent.Text))
}
# The email's colors, as the script sets them.
$palette = $ast.Find({ param($node) $node -is [System.Management.Automation.Language.AssignmentStatementAst] -and $node.Left.Extent.Text -eq '$script:Palette' }, $true)
. ([scriptblock]::Create($palette.Extent.Text))

# ---------------------------------------------------------------------------
Write-Host "`n1. Only a real send keeps a copy" -ForegroundColor Cyan

Assert-That (Test-SnapshotWanted -Preview $false -To $null -Sent $true -Scheduled $true) 'the scheduled send that went keeps a copy'
Assert-That (Test-SnapshotWanted -Preview $false -To @() -Sent $true -Scheduled $true) 'an empty -To is no test'
Assert-That (-not (Test-SnapshotWanted -Preview $false -To $null -Sent $true -Scheduled $false)) 'a send run by hand keeps none'
Assert-That (-not (Test-SnapshotWanted -Preview $true -To $null -Sent $true -Scheduled $true)) 'a preview keeps none'
Assert-That (-not (Test-SnapshotWanted -Preview $false -To @('avery.morgan@contoso.com') -Sent $true -Scheduled $true)) 'a send with -To keeps none'
Assert-That (-not (Test-SnapshotWanted -Preview $false -To $null -Sent $false -Scheduled $true)) 'a send that was not recorded as sent keeps none'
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

$sent = $text.IndexOf("Set-SendRecord -Connection `$conn -Week `$week -Status 'Sent'")
$wanted = $text.IndexOf('if (Test-SnapshotWanted -Preview ([bool] $Preview) -To $To -Sent ($keepRecord -and -not $alreadySent) -Scheduled ([bool] $Scheduled)) {')
$save = $text.IndexOf('$kept = Save-ReportSnapshot -Connection $conn -Week $week -Data $ds')
$failed = $text.IndexOf("Set-SendRecord -Connection `$conn -Week `$week -Status 'Failed'")
$previewExit = $text.IndexOf("Write-ReportLog `"Preview of the week ending `${stamp}: `$htmlPath`"")
Assert-That ($previewExit -gt 0 -and $previewExit -lt $failed -and $failed -lt $sent -and $sent -lt $wanted -and $wanted -lt $save) 'a preview has left, and a failed send has exited, before the copy is kept after the Sent record'
$tail = $text.Substring($save, 900)
Assert-That ($tail -match "catch \{ Write-ReportLog `"The figures sent were not kept for the dashboard, which works the week out again from the data instead: \`$\(\`$_\.Exception\.Message\)`" 'WARN' \}") 'a copy that cannot be kept is a warning, inside its own try'
Assert-That ($text -match "MERGE audit\.WeeklyReportSnapshot WITH \(HOLDLOCK\) AS t") 'the copy is written in one statement'
Assert-That ($text.Contains('-HasCharts ([bool] $images.Count) -HasWorkbook ([bool] $workbook) -KeepExisting')) 'the send never writes over a copy already kept'
$emailSave = $text.IndexOf('try { [void] (Save-ReportEmail -Connection $conn -Week $week -Html (ConvertTo-InlineEmail -Html $html -Images $cidFiles) -KeepExisting) }')
Assert-That ($emailSave -gt $save -and $text.Substring($emailSave, 300).Contains("catch { Write-ReportLog `"The email sent was not kept for the dashboard: `$(`$_.Exception.Message)`" 'WARN' }")) 'the email itself is kept after the figures, inside its own try, never over one kept'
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
# The rows in the email's words, whatever the procedure called them, before the email is written and its copy kept.
Set-ReportMetricName $tbl
Assert-That ((@($tbl.Rows | ForEach-Object { $_.Metric }) -join '|') -eq 'People given Copilot|Active users|Interactions|Security flags') 'the rows are named in the email''s words'
$set = $text.IndexOf('Set-ReportMetricName $table'); $keep = $text.IndexOf('$kept = Save-ReportSnapshot')
Assert-That ($set -gt 0 -and $set -lt $text.IndexOf('$html = New-ReportHtml -Meta $meta') -and $set -lt $keep) 'the send names them so before it writes the email and keeps its copy'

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

# Each figure's note starts with its glossary term's meaning (docs/glossary.json): the email and the dashboard say the same.
$glossary = Get-Content -Raw (Join-Path $root 'docs' 'glossary.json') | ConvertFrom-Json
$short = @{}; foreach ($t in $glossary.terms) { $short[$t.key] = $t.short }
foreach ($pair in @(@('With a license', 'use-with-a-license'), @('Without a license', 'use-without-a-license'), @('People given Copilot', 'people-given-copilot'),
                    @('Active users', 'active-user'), @('Interactions', 'interaction'), @('Security flags', 'flag'))) {
    $s = [string] $short[$pair[1]]
    if ($s.StartsWith('In the weekly email: ')) { $s = $s.Substring(21, 1).ToUpperInvariant() + $s.Substring(22) }
    $row = @($notes | Where-Object { $_[0] -eq $pair[0] })
    Assert-That ($s -and $row.Count -eq 1 -and ([string] $row[0][1]).StartsWith($s, [StringComparison]::Ordinal)) "the note on $($pair[0]) starts with the term $($pair[1])'s meaning"
    $words = @(@($glossary.terms | Where-Object { $_.key -eq $pair[1] })[0].words)
    Assert-That ($words -contains $pair[0]) "$($pair[0]) is a word of the term $($pair[1])"
}

# One link to what the words mean, to the dashboard's Weekly report, only when the dashboard's address is set.
Assert-That ($html -notmatch '<a ' -and $html -notmatch 'What these words mean') 'no dashboard address, no link'
Assert-That ($null -eq (Get-ReportTermsUrl '') -and $null -eq (Get-ReportTermsUrl 'not an address') -and $null -eq (Get-ReportTermsUrl 'ftp://insights.contoso.com')) 'no link without a web address'
$url = Get-ReportTermsUrl 'https://insights.contoso.com/CopilotDashboard/'
Assert-That ($url -eq 'https://insights.contoso.com/CopilotDashboard/weekly-report#terms') "the link opens the Weekly report's terms ($url)"
$linked = New-ReportHtml -Meta $meta -Table $tbl -Images @{} -Warnings $warnings -Stories @() -HasWorkbook $true -TermsUrl $url
Assert-That (([regex]::Matches($linked, '<a ')).Count -eq 1 -and $linked.Contains('<a href="https://insights.contoso.com/CopilotDashboard/weekly-report#terms"') -and $linked.Contains('>What these words mean</a>')) 'the email has one link, What these words mean'
Assert-That ($linked -match '<div style="[^"]*padding:4px 0 0 0;"><a href="[^"]+"[^>]*>What these words mean</a></div></td></tr></table></body></html>$') 'the link is a line of its own, the email''s last'
$plainText = New-ReportText -Meta $meta -Table $tbl -Warnings $warnings -HasWorkbook $true -TermsUrl $url
Assert-That ($plainText.EndsWith("What these words mean: $url") -and (New-ReportText -Meta $meta -Table $tbl -Warnings $warnings) -notmatch 'What these words mean') 'the plain-text email has it too, and only then'
Assert-That ($text.Contains('$termsUrl = Get-ReportTermsUrl (Get-DashboardUrl $conn)') -and $text.Contains('-HasWorkbook ([bool] $workbook) -TermsUrl $termsUrl')) 'the send links to the dashboard''s address when it is set'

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
# That week went in the words the email used then, and is read back in them: its history is not rewritten.
$before = $fixture.ExpectedBefore
Assert-That ($book.Line -eq $before.Line) 'the line read back, in the words it went in'
Assert-That ((ConvertTo-NoteJson $book.Notes) -eq (ConvertTo-NoteJson @($before.Notes | ForEach-Object { , @($_.Label, $_.Text) }))) 'the notes read back, in the words they went in'
Assert-That ((@($book.Warnings) -join '|') -eq (@($before.Warnings) -join '|')) 'the notice read back'
Assert-That ((@($book.Data.Tables[1].Rows | ForEach-Object { $_.Metric }) -join '|') -eq 'Number of Users Enabled|Active Users|Number of actions taken|Security Alerts') 'the table''s rows keep the names they went with'
Assert-That ($null -ne $book.Stories -and @($book.Stories).Count -eq 0) 'no Stories sheet: no stories quoted'
$import = $ast.Find({ param($node) $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'Import-KeptReport' }, $true).Extent.Text
Assert-That ($import.Contains("[string] `$record.Status -ne 'Sent'") -and $import.Contains("-Source 'Workbook' ``") -and ([regex]::Matches($import, '-KeepExisting')).Count -eq 3) 'only a week recorded as sent, and never over a copy already kept (figures, files, .eml)'
$bad = Join-Path ([IO.Path]::GetTempPath()) "weekly-not-a-workbook-$PID.xlsx"
[IO.File]::WriteAllText($bad, 'not a workbook')
try { ConvertFrom-KeptWorkbook -Path $bad; Assert-That $false 'a file that is not a workbook is refused' } catch { Assert-That $true 'a file that is not a workbook is refused' }
finally { Remove-Item -LiteralPath $bad -Force }

# ---------------------------------------------------------------------------
Write-Host "`n6. The scheduled send alone, the email itself, and the workbook reader's limits" -ForegroundColor Cyan

$scratch = Join-Path ([IO.Path]::GetTempPath()) "weekly-report-test-$PID"
[void] (New-Item -ItemType Directory -Force -Path $scratch)
try {
    # Only the workbook laid out as the email's workbook is now gives figures; an earlier one is kept as its email.
    $sheets = Read-XlsxSheet (Join-Path $PSScriptRoot 'WeeklyEmail.fixture.xlsx')
    Assert-That ($null -eq (Test-KeptWorkbookLayout $sheets)) 'the current workbook is laid out as the email''s'
    $copy = @{ Summary = $sheets['Summary'].Clone(); Notes = $sheets['Notes'].Clone() }
    $copy.Summary['B3'] = [string] $sheets['Summary']['B3'] + ' (sent Tuesday)'
    Assert-That ((Test-KeptWorkbookLayout $copy) -eq 'its Summary sheet gives the week in an earlier layout') 'an earlier week line is refused'
    $copy.Summary['B3'] = $sheets['Summary']['B3']; $copy.Summary['B12'] = 'Users and Actions taken by week.'
    Assert-That ((Test-KeptWorkbookLayout $copy) -eq 'its Summary sheet has an earlier line under the table') 'an earlier line under the table is refused'
    $copy.Summary['B12'] = $sheets['Summary']['B12']
    foreach ($k in @($copy.Notes.Keys)) { if ([string] $copy.Notes[$k] -like '*(M365 Copilot: *') { $copy.Notes[$k] = 'Members of the two groups.' } }
    Assert-That ((Test-KeptWorkbookLayout $copy) -eq 'its Notes sheet is in an earlier layout') 'an earlier Users Enabled note is refused'
    # A workbook in the email's words now is read as well as one in the words it used before.
    $now = @{ Summary = $sheets['Summary'].Clone(); Notes = $sheets['Notes'].Clone() }
    foreach ($k in @($now.Notes.Keys)) {
        if ([string] $now.Notes[$k] -eq 'Users Enabled') { $now.Notes[$k] = 'People given Copilot' }
        elseif ([string] $now.Notes[$k] -like '*(M365 Copilot: *') { $now.Notes[$k] = ([string] $now.Notes[$k]).Replace('(M365 Copilot: ', '(With a license: ').Replace('; Copilot Chat: ', '; Without a license: ') }
    }
    Assert-That ($null -eq (Test-KeptWorkbookLayout $now)) 'a workbook in the words the email uses now is laid out as the email''s'

    # The reader: no DTD, nothing resolved, and a string's text without its phonetic guide.
    $make = {
        param([string] $Path, [hashtable] $Parts)
        Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
        $zip = [IO.Compression.ZipFile]::Open($Path, 'Create')
        try { foreach ($k in $Parts.Keys) { $w = New-Object IO.StreamWriter(($zip.CreateEntry($k)).Open()); $w.Write($Parts[$k]); $w.Dispose() } } finally { $zip.Dispose() }
    }
    $m = 'xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"'
    $parts = @{
        'xl/workbook.xml' = "<workbook $m xmlns:r=`"http://schemas.openxmlformats.org/officeDocument/2006/relationships`"><sheets><sheet name=`"Summary`" sheetId=`"1`" r:id=`"rId1`"/></sheets></workbook>"
        'xl/_rels/workbook.xml.rels' = '<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Target="worksheets/sheet1.xml"/></Relationships>'
        'xl/sharedStrings.xml' = "<sst $m><si><r><t>Week of </t></r><r><t>11/28</t></r><rPh sb=`"0`" eb=`"1`"><t>PHONETIC</t></rPh></si></sst>"
        'xl/worksheets/sheet1.xml' = "<worksheet $m><sheetData><row r=`"3`"><c r=`"B3`" t=`"s`"><v>0</v></c><c r=`"C3`" t=`"inlineStr`"><is><t>inline</t><rPh><t>X</t></rPh></is></c></row></sheetData></worksheet>"
    }
    $ok = Join-Path $scratch 'phonetic.xlsx'; & $make $ok $parts
    $read = Read-XlsxSheet $ok
    Assert-That ($read['Summary']['B3'] -eq 'Week of 11/28' -and $read['Summary']['C3'] -eq 'inline') 'a string is its runs, not its phonetic guide'
    $parts['xl/workbook.xml'] = '<?xml version="1.0"?><!DOCTYPE workbook [<!ENTITY x "y">]>' + $parts['xl/workbook.xml']
    $dtd = Join-Path $scratch 'dtd.xlsx'; & $make $dtd $parts
    try { [void] (Read-XlsxSheet $dtd); Assert-That $false 'a workbook with a DTD is refused' } catch { Assert-That $true 'a workbook with a DTD is refused' }
    Assert-That ($text -match "DtdProcessing = \[Xml\.DtdProcessing\]::Prohibit" -and $text -match '\$settings\.XmlResolver = \$null' -and $text -match 'MaxCharactersInDocument = 64MB' -and $text -match '\$e\.Length -gt 32MB') 'the reader sets its limits'

    # How a send counted, in its own words, in every version's wording.
    Assert-That ((Get-KeptGroupCount @('x', 'This report counts everyone: Users Enabled every member')) -eq 'All') 'the Notes sheet''s words for everyone'
    Assert-That ((Get-KeptGroupCount @('This report counts disabled accounts and people who have left in every row.')) -eq 'All') 'the box''s words for everyone'
    Assert-That ((Get-KeptGroupCount @('Users include disabled accounts and people who have left.')) -eq 'All') 'the line''s words for everyone'
    Assert-That ((Get-KeptGroupCount @('This report and the dashboard count only accounts enabled today')) -eq 'Enabled') 'the Notes sheet''s words for enabled accounts'
    Assert-That ((Get-KeptGroupCount @('Disabled accounts and people who have left are counted differently in each row.')) -eq 'Enabled') 'the box''s words for enabled accounts'
    Assert-That ((Get-KeptGroupCount @('Users leave out disabled accounts.')) -eq 'Enabled') 'the line''s words for enabled accounts'
    Assert-That ($null -eq (Get-KeptGroupCount @('nothing about it'))) 'no words, no answer'

    # The email kept with its charts in it.
    $png = [byte[]] (0x89, 0x50, 0x4E, 0x47, 1, 2, 3)
    $pngPath = Join-Path $scratch 'chart.png'; [IO.File]::WriteAllBytes($pngPath, $png)
    $inline = ConvertTo-InlineEmail -Html '<img src="cid:chartChat"><img src="cid:chartM365">' -Images @{ chartChat = $pngPath; chartM365 = $png }
    Assert-That ($inline -eq ('<img src="data:image/png;base64,{0}"><img src="data:image/png;base64,{0}">' -f [Convert]::ToBase64String($png))) 'each chart is put in the email, from its file or its bytes'
    try { [void] (ConvertTo-InlineEmail -Html '<img src="cid:chartM365">' -Images @{}); Assert-That $false 'a chart that is not there is refused' } catch { Assert-That ($_.Exception.Message -eq 'the chart image it shows (chartM365) is not there.') 'a chart that is not there is refused' }

    # Which send is the scheduled one: the first "sent to" the recorded recipients in the log, at or after the send time.
    $week = [datetime] '2026-12-04'
    $table = New-Object Data.DataTable
    foreach ($c in 'Status', 'Attempts', 'SentUtc', 'Recipients', 'Scheduled') { [void] $table.Columns.Add($c, [object]) }
    $row = $table.NewRow(); $row.Status = 'Sent'; $row.Attempts = 1; $row.SentUtc = [datetime] '2026-12-08 13:07:40'; $row.Recipients = 'avery.morgan@contoso.com; jordan.lee@contoso.com'; $row.Scheduled = [DBNull]::Value
    $log = Join-Path $scratch 'weekly-report.log'
    [IO.File]::WriteAllLines($log, @(
        '2026-12-07 16:00:01 INFO  Week ending 2026-12-04: sent to avery.morgan@contoso.com.',
        '2026-12-08 08:07:12 WARN  Week ending 2026-12-04: sent to avery.morgan@contoso.com; jordan.lee@contoso.com.',
        '2026-12-08 08:07:38 INFO  Week ending 2026-12-04: sent to avery.morgan@contoso.com; jordan.lee@contoso.com.',
        '2026-12-08 10:30:00 INFO  Week ending 2026-12-04: test sent to avery.morgan@contoso.com; jordan.lee@contoso.com (-To; not recorded, nothing kept).',
        '2026-12-09 11:00:00 INFO  Week ending 2026-12-04: sent to avery.morgan@contoso.com; jordan.lee@contoso.com.'), (New-Object Text.UTF8Encoding($true)))
    $at = [datetime]::ParseExact('2026-12-08 08:07:38', 'yyyy-MM-dd HH:mm:ss', $null).ToUniversalTime()
    $due = [datetime]::ParseExact('2026-12-08 08:00:00', 'yyyy-MM-dd HH:mm:ss', $null).ToUniversalTime()
    $s = Get-ScheduledSend -Week $week -Record $row -LogPath $log -DueUtc $due
    Assert-That ($s.Utc -eq $at -and $s.From -eq 'the log' -and -not $s.Why) 'the first send to the list after the send time, not a test to another address, a warning line or a later resend'
    $s = Get-ScheduledSend -Week $week -Record $row -LogPath $log -DueUtc $due.AddHours(1)
    Assert-That ($s.Why -like 'its first send, at * went before the week''s send time *: a run by hand, not the scheduled send') 'a first send before the send time was a run by hand'
    $row.Scheduled = $false
    Assert-That ((Get-ScheduledSend -Week $week -Record $row -LogPath $log -DueUtc $due).Why -eq 'its send was run by hand, not by the scheduled task') 'a send recorded as run by hand is not the scheduled one'
    $row.Scheduled = $true
    $s = Get-ScheduledSend -Week $week -Record $row -LogPath (Join-Path $scratch 'none.log') -DueUtc $due
    Assert-That ($s.Utc -eq [datetime] '2026-12-08 13:07:40' -and $s.From -eq 'the send record') 'with no log, the recorded time of a week tried once'
    $row.Attempts = 2
    Assert-That ($null -eq (Get-ScheduledSend -Week $week -Record $row -LogPath (Join-Path $scratch 'none.log') -DueUtc $due)) 'with no log and more than one try, it cannot be told'
    Assert-That (Test-KeptFileTime -FileUtc @($at.AddMinutes(-3)) -SendUtc $at) 'a file written just before the send is the send''s'
    Assert-That (-not (Test-KeptFileTime -FileUtc @($at.AddSeconds(30)) -SendUtc $at)) 'a file written after the send is a test''s or a resend''s'
    Assert-That (-not (Test-KeptFileTime -FileUtc @($at.AddMinutes(-31)) -SendUtc $at)) 'a file written long before is another run''s'
    Assert-That (Test-KeptFileTime -FileUtc @($at.AddHours(5), $at.AddMinutes(-1)) -SendUtc $at) 'any of a workbook''s times will do'

    # The email as a mailbox saved it (.eml): quoted-printable HTML, a base64 image by Content-ID, an encoded subject.
    $b64 = [Convert]::ToBase64String($png)
    $subject = '=?utf-8?B?' + [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes("Copilot weekly report: week of 11/28 $([char] 0x2013) 12/4/2026")) + '?='
    $eml = @"
From: "Copilot report" <weekly-report@contoso.com>
To: avery.morgan@contoso.com
Cc: jordan.lee@contoso.com
Date: Tue, 8 Dec 2026 08:07:37 -0500
Subject: $subject
X-Copilot-Weekly-Run: scheduled
MIME-Version: 1.0
Content-Type: multipart/related; boundary="--b1"

----b1
Content-Type: text/html; charset=utf-8
Content-Transfer-Encoding: quoted-printable

<div>Week of 11/28 =E2=80=93 12/4/2026</div><img src=3D"cid:chartChat"><p>a long line that the mail=
 client broke</p>
----b1
Content-Type: image/png
Content-Transfer-Encoding: base64
Content-ID: <chartChat>

$b64
----b1--
"@
    $emlPath = Join-Path $scratch 'week.eml'; [IO.File]::WriteAllText($emlPath, ($eml -replace "`r?`n", "`r`n"), [Text.Encoding]::ASCII)
    $got = Read-KeptEml -Path $emlPath
    Assert-That ($got.From -eq 'weekly-report@contoso.com' -and (@($got.To) -join ',') -eq 'avery.morgan@contoso.com,jordan.lee@contoso.com') 'its sender and the addresses it went to'
    Assert-That ($got.SentUtc -eq [datetime] '2026-12-08 13:07:37' -and $got.Run -eq 'scheduled') 'when it says it was sent, in UTC, and which run sent it'
    Assert-That ($got.Subject -eq "Copilot weekly report: week of 11/28 $([char] 0x2013) 12/4/2026") 'its subject, decoded'
    Assert-That ($got.Html -eq "<div>Week of 11/28 $([char] 0x2013) 12/4/2026</div><img src=`"cid:chartChat`"><p>a long line that the mail client broke</p>") 'its HTML, decoded from quoted-printable'
    Assert-That ([Linq.Enumerable]::SequenceEqual([byte[]] $got.Images['chartChat'], $png)) 'its chart, by Content-ID'
    $plainPath = Join-Path $scratch 'plain.eml'; [IO.File]::WriteAllText($plainPath, "From: a@contoso.com`r`nSubject: Lunch`r`nContent-Type: text/plain`r`n`r`nhi`r`n")
    try { [void] (Read-KeptEml -Path $plainPath); Assert-That $false 'a message with no HTML is refused' } catch { Assert-That ($_.Exception.Message -eq 'it has no HTML part: it is not an email saved as .eml.') 'a message with no HTML is refused' }
}
finally { Remove-Item -LiteralPath $scratch -Recurse -Force -ErrorAction SilentlyContinue }

# The checks -ImportKept -Email makes, and what each run writes and records.
$import = $ast.Find({ param($node) $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'Import-KeptReport' }, $true).Extent.Text
Assert-That ($import.Contains("is not the weekly email's.") -and $import.Contains('not from the weekly email''s sender') -and $import.Contains('whom the scheduled send did not address: a test.')) 'a saved email must be the weekly email, from its sender, to its list'
Assert-That ($import.Contains('$eml.SentUtc -lt $send.Utc.AddMinutes(-2) -or $eml.SentUtc -gt $send.Utc.AddSeconds(1)') -and $import.Contains("if (`$eml.Run -and `$eml.Run -ne 'scheduled')")) 'a saved email dated after the scheduled send, or sent by another run, is refused'
Assert-That ($import.Contains("-Source 'Mailbox' -KeepExisting") -and $import.Contains('run -ImportKept -Email <file.eml>')) 'kept as the week''s email, never over a copy; the refusal says how to save one'
Assert-That ($text.Contains("`$runKind = if (`$Preview) { 'preview' } elseif (`$To) { 'test' } elseif (`$alreadySent) { 'resend' } elseif (`$Scheduled) { 'scheduled' } else { 'manual' }")) 'each run knows what it is'
Assert-That ($text.Contains('elseif ($To -or $alreadySent -or -not $Scheduled) {') -and $text.Contains('(Join-Path $stamp ("$runKind-" + (Get-Date).ToString(''yyyyMMdd-HHmmss''')) 'a test, a resend or a run by hand writes its own folder, never over the scheduled send''s files'
Assert-That ($text.Contains("if (`$Run) { `$msg.Headers.Add('X-Copilot-Weekly-Run', `$Run) }") -and $text.Contains('-BccList $bccList -Run $runKind')) 'each email says which run sent it'
Assert-That ($text.Contains('Write-ReportLog "Week ending ${stamp}: test sent to $who (-To; not recorded, nothing kept)."') -and $text.Contains('Write-ReportLog "Week ending ${stamp}: sent again to $who')) 'a test and a resend are logged in their own words'
$record = $ast.Find({ param($node) $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'Set-SendRecord' }, $true).Extent.Text
Assert-That ($record.Contains("'UPDATE audit.WeeklyReportSend SET ResentUtc = SYSUTCDATETIME() WHERE WeekEnding = @w;'") -and $record.IndexOf('if ($Resend) {') -lt $record.IndexOf('MERGE')) 'a resend records only when it went again, never the send of record'
Assert-That ($record.Contains("', Scheduled = @sch'") -and $record.Contains("', GroupCount = @g'")) 'a send records whether it was the scheduled one and how it counted'
Assert-That ($text.Contains("-GroupCount `$(if (Test-GroupCountAll `$meta) { 'All' } else { 'Enabled' }) -Scheduled ([bool] `$Scheduled) -Resend:`$alreadySent")) 'every send attempt records how it counted'
Assert-That ($text -match "\[Alias\('IncludeDisabledUsers'\)\]\s*\[switch\]\s*\`$IncludeDisabled") '-IncludeDisabledUsers is -IncludeDisabled'
$chart = $ast.Find({ param($node) $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'New-WeeklyChartPng' }, $true).Extent.Text
Assert-That ($chart -match '\[Threading\.Thread\]::CurrentThread\.CurrentCulture = \[Globalization\.CultureInfo\]::InvariantCulture' -and $chart -match 'finally \{[^}]*CurrentCulture = \$culture') 'the charts'' numbers are drawn the same on every server, and the culture is put back'

Write-Host ''
if ($script:Failures.Count) { Write-Host "$($script:Failures.Count) assertion(s) failed." -ForegroundColor Red; exit 1 }
Write-Host 'All weekly report tests passed.' -ForegroundColor Green
