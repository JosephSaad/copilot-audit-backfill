<#
.SYNOPSIS
    Tests tools/Deploy-CopilotWebFarm.ps1 without a web server: the functions it is built from, a whole
    deployment played out between folders on this machine, and what it prints when nothing answers.

.DESCRIPTION
    The script is dot-sourced, which loads its functions and stops short of running. The steps that run
    on a web server through a remote session are run here on folders under the temporary folder, through
    a stand-in for the session: the same script blocks, the same order, a made-up health answer.

    What this cannot test is the session itself: New-PSSession and Copy-Item -ToSession against a real
    web server, an application pool stopping and starting, a site letting go of its files, and what IIS
    says of the folders it serves.

    Runs in PowerShell 7 and in Windows PowerShell 5.1: the script must work in both.

.EXAMPLE
    pwsh -NoProfile -File tests/Test-DeployWebFarm.ps1

.EXAMPLE
    powershell.exe -NoProfile -File tests\Test-DeployWebFarm.ps1
#>
#Requires -Version 5.1
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$root = Split-Path $PSScriptRoot -Parent
$scriptPath = Join-Path (Join-Path $root 'tools') 'Deploy-CopilotWebFarm.ps1'
$script:Failures = 0
function Assert-That([bool] $Condition, [string] $Message) {
    if ($Condition) { Write-Host "  PASS  $Message" } else { Write-Host "  FAIL  $Message" -ForegroundColor Red; $script:Failures++ }
}
function Assert-Equal($Expected, $Actual, [string] $Message) {
    Assert-That ([string] $Expected -ceq [string] $Actual) "$Message (expected '$Expected', got '$Actual')"
}

# ---------------------------------------------------------------------------
Write-Host "`n1. The script parses, here and in Windows PowerShell" -ForegroundColor Cyan
$tokens = $null; $errors = $null
$ast = [System.Management.Automation.Language.Parser]::ParseFile($scriptPath, [ref] $tokens, [ref] $errors)
Assert-That (@($errors).Count -eq 0) "it parses in PowerShell $($PSVersionTable.PSVersion) ($(@($errors | ForEach-Object { $_.Message }) -join '; '))"
$windowsPowerShell = Get-Command -Name powershell.exe -ErrorAction SilentlyContinue
if ($windowsPowerShell) {
    $env:DEPLOY_FARM_PARSE = $scriptPath
    $out = & $windowsPowerShell.Source -NoProfile -Command '$e = $null; $t = $null; [void] [System.Management.Automation.Language.Parser]::ParseFile($env:DEPLOY_FARM_PARSE, [ref] $t, [ref] $e); $e | ForEach-Object { $_.Message }; exit @($e).Count' 2>&1
    Assert-That ($LASTEXITCODE -eq 0) "it parses in Windows PowerShell 5.1 ($($out -join '; '))"
    Remove-Item Env:\DEPLOY_FARM_PARSE
}
else { Write-Host '  SKIP  powershell.exe is not on this machine.' -ForegroundColor Yellow }
$bytes = [System.IO.File]::ReadAllBytes($scriptPath)
Assert-That (@($bytes | Where-Object { $_ -gt 127 }).Count -eq 0) 'it is ASCII throughout'

# ---------------------------------------------------------------------------
Write-Host "`n2. Only a remote session: nothing else reaches a web server, and no setting is changed" -ForegroundColor Cyan
$text = [System.IO.File]::ReadAllText($scriptPath)
$commands = @($ast.FindAll({ param($n) $n -is [System.Management.Automation.Language.CommandAst] }, $true))
$names = @($commands | ForEach-Object { $_.GetCommandName() } | Where-Object { $_ })
Assert-That ('New-PSSession' -in $names -and 'Copy-Item' -in $names -and $text -match 'Copy-Item[^\r\n]*-ToSession') 'it uses New-PSSession and Copy-Item -ToSession'
$credSsp = @($commands | Where-Object { $_.Extent.Text -match '(?i)credssp' })
$code = ($tokens | Where-Object { $_.Kind -ne 'Comment' -and $_.Kind -ne 'StringLiteral' -and $_.Kind -ne 'StringExpandable' } | ForEach-Object { $_.Text }) -join ' '
Assert-That ($credSsp.Count -eq 0 -and $code -notmatch '(?i)credssp' -and 'Enable-WSManCredSSP' -notin $names -and $code -notmatch '(?i)-Authentication\b') 'no command uses CredSSP or picks an authentication'
Assert-That ($text -match '(?i)no CredSSP') 'and the help says it is not needed'
Assert-That ($text -notmatch '\\\\[^\\\s''"]+\\[A-Za-z]\$') 'no administrative share (\\name\X$) anywhere in it'
$changing = @('Enable-PSRemoting', 'Set-NetFirewallRule', 'New-NetFirewallRule', 'Disable-NetFirewallRule', 'Set-WSManQuickConfig', 'Set-WSManInstance', 'winrm', 'winrm.cmd', 'netsh', 'Add-LocalGroupMember', 'Enable-WSManCredSSP')
Assert-That (@($names | Where-Object { $_ -in $changing }).Count -eq 0) 'it runs no command that changes WinRM, the firewall or a group: those are printed only'
Assert-That ($text -match '(?m)^\$preserve = @\(') 'the files it leaves alone are listed in $preserve'
$help = $ast.GetHelpContent()
foreach ($word in 'appsettings.json', 'appsettings.*.json', 'appsettings.Production.json', 'web.config', 'logs', 'keys', 'precache', 'Invoke-InsightsPrecache.ps1', 'Grant-CopilotInsightsAccess.sql') {
    Assert-That ($help.Description.Contains($word)) "and the help names $word"
}
Assert-That ($help.Description -match 'must be\s+installed with the installer' -and $help.Description -match 'installer writes appsettings\.json and web\.config') 'the help says when the installer must be used instead'
Assert-That ($help.Description -match 'must not be one IIS serves' -and $help.Description.Contains('-BackupRoot')) 'the help says the backup folder must not be one IIS serves'
$stepCopy = $help.Description.IndexOf('copied through the session to a staging folder')
$stepOffline = $help.Description.IndexOf('app_offline.htm is put in the site folder')
Assert-That ($stepCopy -gt 0 -and $stepOffline -gt $stepCopy) 'the help lists the copy before the site goes offline'
$params = @($ast.ParamBlock.Parameters | ForEach-Object { $_.Name.VariablePath.UserPath })
$helped = @($help.Parameters.Keys)
Assert-That (@($params | Where-Object { $_.ToUpperInvariant() -notin $helped }).Count -eq 0 -and $params.Count -eq 17) "every parameter has its .PARAMETER help ($($params.Count))"
foreach ($p in 'NewSite', 'BackupRoot', 'AllowUnhealthyStart') { Assert-That ($p -in $params) "-$p is a parameter" }
$examples = @($help.Examples) -join "`n"
Assert-That ($examples -notmatch 'out\\dashboard' -and $text -notmatch 'out\\dashboard' -and ([regex]::Matches($examples, 'D:\\CopilotAudit\\out\\CopilotInsights')).Count -eq 3) 'the examples use the build guide''s folder, D:\CopilotAudit\out\CopilotInsights'

# ---------------------------------------------------------------------------
Write-Host "`n3. Dot-sourced, it loads its functions and runs nothing" -ForegroundColor Cyan
. $scriptPath
foreach ($f in 'Get-DeployPlan', 'Test-DeployNode', 'Invoke-DeployNode', 'Invoke-DeployPlan', 'Read-HealthBody', 'Test-HealthAnswer', 'Get-PreservedFile', 'Get-BackupToRemove', 'Get-WinRmPort',
    'Get-SiteFolderCheck', 'Get-HealthStartCheck', 'Get-BuildVersionCheck', 'Get-DeploySummary', 'Get-NodeFolderCheck') {
    Assert-That ([bool] (Get-Command -Name $f -CommandType Function -ErrorAction SilentlyContinue)) "$f is defined"
}

# ---------------------------------------------------------------------------
Write-Host "`n4. The health answer" -ForegroundColor Cyan
$h = Read-HealthBody '{"status":"ok","version":"3.9.17"}'
Assert-That ($h.Healthy -and $h.Version -eq '3.9.17') 'JSON with a version: ok, and the version read'
$h = Read-HealthBody '{"status":"Healthy","version":"3.9.17","node":"WEBSERVER1"}'
Assert-That ($h.Healthy -and $h.Version -eq '3.9.17') 'JSON saying Healthy counts as ok'
$h = Read-HealthBody '{"status":"ok"}'
Assert-That ($h.Healthy -and $null -eq $h.Version) 'JSON without a version: ok, no version'
$h = Read-HealthBody 'ok'
Assert-That ($h.Healthy -and $null -eq $h.Version) 'plain ok'
$h = Read-HealthBody "Healthy`r`n"
Assert-That ($h.Healthy -and $null -eq $h.Version) 'plain Healthy, with a line end'
$h = Read-HealthBody 'unavailable'
Assert-That (-not $h.Healthy -and $h.Status -eq 'unavailable') 'plain unavailable is not healthy'
$h = Read-HealthBody '{"status":"unavailable","version":"3.9.17"}'
Assert-That (-not $h.Healthy -and $h.Version -eq '3.9.17') 'JSON unavailable is not healthy, and still names its version'
$h = Read-HealthBody 'Unhealthy'
Assert-That (-not $h.Healthy) 'Unhealthy is not healthy'
foreach ($garbage in '', '   ', '{not json', '<html><body>Sign in</body></html>', '[1,2]', '{"version":"1.0.0"}', '"ok', ('x' * 500)) {
    $h = Read-HealthBody $garbage
    $shown = if ($garbage.Length -gt 20) { $garbage.Substring(0, 20) + '...' } else { $garbage }
    Assert-That (-not $h.Healthy) "not healthy, and no error: '$shown'"
}

$a = Test-HealthAnswer -StatusCode 200 -Body '{"status":"ok","version":"3.9.17"}' -ExpectedVersion '3.9.17'
Assert-That ($a.Ok -and $a.Level -eq 'OK' -and $a.Version -eq '3.9.17') '200, ok, the expected version: OK'
$a = Test-HealthAnswer -StatusCode 200 -Body '{"status":"ok","version":"3.9.16"}' -ExpectedVersion '3.9.17'
Assert-That (-not $a.Ok -and $a.Version -eq '3.9.16' -and $a.Detail -match '3\.9\.16.*3\.9\.17') '200, ok, another version: fails, naming both'
$a = Test-HealthAnswer -StatusCode 200 -Body 'ok' -HeaderVersion '3.9.17' -ExpectedVersion '3.9.17'
Assert-That ($a.Ok -and $a.Level -eq 'OK' -and $a.Version -eq '3.9.17') 'plain ok with the X-Insights-Version header: the header is the version'
$a = Test-HealthAnswer -StatusCode 200 -Body '{"status":"ok","version":"3.9.17"}' -HeaderVersion '1.0.0' -ExpectedVersion '3.9.17'
Assert-That ($a.Ok -and $a.Version -eq '3.9.17') 'the JSON version comes before the header'
$a = Test-HealthAnswer -StatusCode 200 -Body 'ok' -HeaderVersion '3.9.16' -ExpectedVersion '3.9.17'
Assert-That (-not $a.Ok) 'a header naming another version fails'
$a = Test-HealthAnswer -StatusCode 200 -Body 'ok' -ExpectedVersion '3.9.17' -RequireVersion $false
Assert-That ($a.Ok -and $a.Level -eq 'WARN' -and $a.Detail.Contains('version not reported (older build)')) 'no version, default expected version: a warning, "version not reported (older build)"'
$a = Test-HealthAnswer -StatusCode 200 -Body 'ok' -ExpectedVersion '3.9.17' -RequireVersion $true
Assert-That (-not $a.Ok -and $a.Level -eq 'FAIL' -and $a.Detail.Contains('version not reported (older build)')) 'no version, -ExpectedVersion given: fails'
$a = Test-HealthAnswer -StatusCode 200 -Body '{"status":"ok","version":"3.9.17"}' -ExpectedVersion ''
Assert-That ($a.Ok -and $a.Version -eq '3.9.17') 'nothing to compare with: any version is accepted'
$a = Test-HealthAnswer -StatusCode 503 -Body '{"status":"unavailable","version":"3.9.17"}' -ExpectedVersion '3.9.17'
Assert-That (-not $a.Ok -and $a.Detail -match '503') '503 fails'
$a = Test-HealthAnswer -StatusCode 200 -Body 'unavailable' -ExpectedVersion '3.9.17'
Assert-That (-not $a.Ok) '200 that does not say ok fails'
$a = Test-HealthAnswer -StatusCode 0 -Body '' -ExpectedVersion '3.9.17' -ErrorText 'refused'
Assert-That (-not $a.Ok -and $a.Detail -match 'no answer.*refused') 'no answer fails, with the reason'

# Before a deployment: anything but 200 and ok is a failed check, unless allowed.
function New-Answer([int] $Code, [string] $Body, [string] $Header = '', [string] $Problem = '') { @{ StatusCode = $Code; Body = $Body; HeaderVersion = $Header; Error = $Problem } }
Assert-Equal 'OK' (Get-HealthStartCheck -Answer (New-Answer 200 '{"status":"ok","version":"3.9.16"}') -AllowUnhealthyStart $false).Result 'health before: 200 and ok on any version is OK'
Assert-Equal 'OK' (Get-HealthStartCheck -Answer (New-Answer 200 'ok') -AllowUnhealthyStart $false).Result 'health before: 200 and ok from an older build is OK'
$s = Get-HealthStartCheck -Answer (New-Answer 404 'Not Found') -AllowUnhealthyStart $false
Assert-That ($s.Result -eq 'FAIL' -and $s.Detail -match '404' -and $s.Detail.Contains('-AllowUnhealthyStart')) 'health before: 404 (a host-name binding) fails, and names the switch'
$s = Get-HealthStartCheck -Answer (New-Answer 0 '' '' 'The SSL connection could not be established') -AllowUnhealthyStart $false
Assert-That ($s.Result -eq 'FAIL' -and $s.Detail -match 'SSL connection') 'health before: a refused certificate fails, with the reason'
Assert-Equal 'FAIL' (Get-HealthStartCheck -Answer (New-Answer 503 'unavailable') -AllowUnhealthyStart $false).Result 'health before: 503 fails'
Assert-Equal 'FAIL' (Get-HealthStartCheck -Answer (New-Answer 200 '<html>Sign in</html>') -AllowUnhealthyStart $false).Result 'health before: 200 with another page fails'
Assert-Equal 'WARN' (Get-HealthStartCheck -Answer (New-Answer 404 'Not Found') -AllowUnhealthyStart $true).Result 'health before: with -AllowUnhealthyStart it is a warning'
Assert-Equal 'WARN' (Get-HealthStartCheck -Answer (New-Answer 0 '' '' 'refused') -AllowUnhealthyStart $true).Result 'and so is no answer'

$listPath = Join-Path (Join-Path $root 'tools') 'upgrade-check.psd1'
$listed = [string] (Import-PowerShellDataFile -LiteralPath $listPath)['Version']
Assert-That ($listed -match '^\d+\.\d+\.\d+$' -and (Get-ExpectedVersion -ListPath $listPath) -eq $listed) "the expected version comes from tools/upgrade-check.psd1 ($listed)"
Assert-Equal '' (Get-ExpectedVersion -ListPath (Join-Path $root 'no-such-file.psd1')) 'and is empty when that file is not there'
$defaultUrl = ($ast.ParamBlock.Parameters | Where-Object { $_.Name.VariablePath.UserPath -eq 'HealthUrl' }).DefaultValue.Value
Assert-Equal 'http://{0}/healthz?v=1' $defaultUrl 'the default health address asks for the JSON answer'

# The process-wide TLS setting Windows PowerShell needs changed is put back after the request.
$protocolWas = [System.Net.ServicePointManager]::SecurityProtocol
try {
    [System.Net.ServicePointManager]::SecurityProtocol = [System.Net.SecurityProtocolType]::Tls11
    $nothing = Get-HealthAnswer -Url 'http://127.0.0.1:1/healthz' -SkipCertificateCheck $true -TimeoutSeconds 3
    Assert-That ($nothing.StatusCode -eq 0 -and $nothing.Error) 'an address nothing listens on: no answer, a reason, no error thrown'
    Assert-Equal 'Tls11' ([System.Net.ServicePointManager]::SecurityProtocol) 'the TLS setting of the process is as it was after the request'
}
finally { [System.Net.ServicePointManager]::SecurityProtocol = $protocolWas }
Assert-That ($text -match '(?s)finally \{[^}]*ServerCertificateValidationCallback = \$callbackBefore[^}]*\}[^}]*SecurityProtocol = \$protocolBefore') 'both are put back in the finally block'

# ---------------------------------------------------------------------------
Write-Host "`n5. Files a deployment leaves alone" -ForegroundColor Cyan
$kept = @('appsettings.json', 'appsettings.Production.json', 'APPSETTINGS.JSON', 'web.config', 'Web.config', 'logs\stdout_1.log', 'logs\2026\a.log', 'Logs\b.log',
    'keys\key-1.xml', 'App_Data\keys\key-2.xml', 'sub\appsettings.json', 'keys/key-3.xml', 'precache\leadership.json', 'precache\sub\x.json',
    'Invoke-InsightsPrecache.ps1', 'Grant-CopilotInsightsAccess.sql')
$replaced = @('CopilotInsights.dll', 'CopilotInsights.deps.json', 'appsettings.json.bak', 'appsettings.txt', 'web.config.old', 'logs', 'keys', 'precache', 'logs.txt', 'keystore\a.xml',
    'wwwroot\site.js', 'wwwroot\logs.css', 'CopilotInsights.runtimeconfig.json', 'app_offline.htm', 'myappsettings.json', 'Invoke-InsightsPrecache.ps1.bak', 'precache.json')
foreach ($k in $kept) { Assert-That (Test-PreservedPath -RelativePath $k -Preserve $preserve) "kept: $k" }
foreach ($r in $replaced) { Assert-That (-not (Test-PreservedPath -RelativePath $r -Preserve $preserve)) "replaced: $r" }
$picked = @(Get-PreservedFile -RelativePath ($kept + $replaced))
Assert-That ($picked.Count -eq $kept.Count -and @($picked | Where-Object { $_ -notin $kept }).Count -eq 0) "Get-PreservedFile picks those $($kept.Count) and no other, with the script's own list"
Assert-Equal 'appsettings.json|appsettings.*.json|web.config|Invoke-InsightsPrecache.ps1|Grant-CopilotInsightsAccess.sql|logs\*|keys\*|precache\*' ($preserve -join '|') 'the list itself'

# Everything the installer keeps in the site folder, this keeps too: read from the installer.
$installer = [System.IO.File]::ReadAllText((Join-Path (Join-Path $root 'dashboard') 'Install-CopilotInsights.ps1'))
$keptLine = [regex]::Match($installer, '(?m)^\$kept = (.+)$')
$installerKeeps = @([regex]::Matches($keptLine.Groups[1].Value, "'([^']+)'") | ForEach-Object { $_.Groups[1].Value })
Assert-That ($keptLine.Success -and $installerKeeps.Count -ge 5) "found the installer's own keep list ($($installerKeeps -join ', '))"
$excluded = [regex]::Match($installer, 'robocopy [^\r\n]*/XF ([^/\r\n]+)/XD ([^/\r\n]+)')
$installerKeeps += @(($excluded.Groups[1].Value + ' ' + $excluded.Groups[2].Value) -split '\s+' | Where-Object { $_ })
Assert-That $excluded.Success 'and what its mirror copy leaves out'
foreach ($name in @($installerKeeps | Sort-Object -Unique)) {
    if ($name -eq 'app_offline.htm') { continue }   # put there and taken away by the deployment itself, never copied or deleted by the swap
    $asPath = if ($name -match '\.\w+$') { $name } else { "$name\anything.txt" }
    Assert-That (Test-PreservedPath -RelativePath $asPath -Preserve $preserve) "the installer keeps $name, and so does `$preserve"
}

# ---------------------------------------------------------------------------
Write-Host "`n6. Which backups are removed" -ForegroundColor Cyan
$folders = @('CopilotInsights', 'CopilotInsights.backup-20260101-010101Z', 'CopilotInsights.backup-20260301-010101Z', 'CopilotInsights.backup-20260201-010101Z',
    'CopilotInsights.backup-20260301-235959Z', 'CopilotInsights.backup-2026Z', 'CopilotInsights.backup-20260101-010101Z.keep', 'CopilotInsights.backup-notes',
    'CopilotInsights.backup-20200101-010101', 'Other.backup-20200101-010101Z', 'XCopilotInsights.backup-20200101-010101Z', 'CopilotInsights.staging-20200101-010101Z',
    'CopilotInsightsXbackup-20200101-010101Z')
$gone = @(Get-BackupToRemove -Name $folders -SiteName 'CopilotInsights' -Keep 2)
Assert-Equal 'CopilotInsights.backup-20260201-010101Z|CopilotInsights.backup-20260101-010101Z' ($gone -join '|') 'keep 2: the two oldest that match exactly, and nothing else'
Assert-Equal 0 @(Get-BackupToRemove -Name $folders -SiteName 'CopilotInsights' -Keep 4).Count 'keep 4 of 4: none'
Assert-Equal 0 @(Get-BackupToRemove -Name $folders -SiteName 'CopilotInsights' -Keep 10).Count 'keep more than there are: none'
Assert-Equal 4 @(Get-BackupToRemove -Name $folders -SiteName 'CopilotInsights' -Keep 0).Count 'keep 0: all four that match, and only those (a name without the Z of a UTC stamp is not one)'
Assert-Equal 0 @(Get-BackupToRemove -Name @() -SiteName 'CopilotInsights' -Keep 2).Count 'no folders: none'
Assert-Equal 'Site (1).backup-20200101-000000Z' (@(Get-BackupToRemove -Name 'Site (1).backup-20200101-000000Z', 'Site (1).backup-20200102-000000Z', 'Site 11.backup-20190101-000000Z' -SiteName 'Site (1)' -Keep 1) -join '|') 'a site name with brackets is matched as written'
Assert-That ($text -match "UtcNow\.ToString\('yyyyMMdd-HHmmss'\)" -and $text -notmatch "Get-Date\)\.ToString\('yyyyMMdd") 'the stamp in a backup folder''s name is UTC'

# ---------------------------------------------------------------------------
Write-Host "`n7. The WinRM port, the plan and the printed requirements" -ForegroundColor Cyan
Assert-Equal 5985 (Get-WinRmPort -UseSSL $false -Port 0) 'HTTP: 5985'
Assert-Equal 5986 (Get-WinRmPort -UseSSL $true -Port 0) '-UseSSL: 5986'
Assert-Equal 8443 (Get-WinRmPort -UseSSL $true -Port 8443) '-Port wins over -UseSSL'
Assert-Equal 8080 (Get-WinRmPort -UseSSL $false -Port 8080) '-Port wins without it'

$farm = @('WEBSERVER3', 'WEBSERVER1', 'WEBSERVER2')
$plan = @(Get-DeployPlan -ComputerName $farm -SitePath 'C:\inetpub\CopilotInsights\' -BackupRoot '' -AppPool '' -HealthUrl 'http://{0}/healthz?v=1' -UseSSL $false -Port 0)
Assert-Equal 'WEBSERVER3|WEBSERVER1|WEBSERVER2' (($plan | ForEach-Object { $_.ComputerName }) -join '|') 'the plan lists the web servers in the order given, not sorted'
Assert-Equal '1|2|3' (($plan | ForEach-Object { $_.Order }) -join '|') 'numbered in that order'
Assert-Equal 'http://WEBSERVER1/healthz?v=1' $plan[1].HealthUrl 'each has its own health address'
Assert-That ($plan[0].HealthPort -eq 80 -and $plan[0].WinRmPort -eq 5985 -and $plan[0].HealthHost -eq 'webserver3') 'health port 80 and WinRM port 5985'
Assert-Equal 'C:\inetpub\CopilotInsights' $plan[0].SitePath 'the site folder, without its trailing backslash'
Assert-Equal 'C:\inetpub' $plan[0].BackupRoot 'without -BackupRoot the backups go in the folder above the site folder'
Assert-Equal 'C:\inetpub\CopilotInsights' $plan[0].WorkPrefix 'named after the site folder'
Assert-Equal 'app_offline.htm' $plan[0].Offline 'without -AppPool: app_offline.htm'
$one = @(Get-DeployPlan -ComputerName $farm[1] -SitePath 'C:\inetpub\CopilotInsights' -BackupRoot 'D:\Backups\' -AppPool 'CopilotInsights' -HealthUrl 'https://{0}/insights/healthz?v=1' -UseSSL $true -Port 0)
Assert-That ($one[0].HealthPort -eq 443 -and $one[0].WinRmPort -eq 5986 -and $one[0].Offline -match 'CopilotInsights') 'https: health port 443; -UseSSL: 5986; -AppPool: the pool is stopped'
Assert-That ($one[0].BackupRoot -eq 'D:\Backups' -and $one[0].WorkPrefix -eq 'D:\Backups\CopilotInsights' -and $one[0].SiteName -eq 'CopilotInsights') '-BackupRoot D:\Backups: the backups are D:\Backups\CopilotInsights.backup-...'
$top = @(Get-DeployPlan -ComputerName $farm[1] -SitePath 'C:\CopilotInsights' -BackupRoot '' -AppPool '' -HealthUrl 'http://{0}/healthz' -UseSSL $false -Port 0)
Assert-That ($top[0].BackupRoot -eq 'C:\' -and $top[0].WorkPrefix -eq 'C:\CopilotInsights') 'a site folder directly on a drive: the backups go on the drive''s root'
function Test-PlanRefused([hashtable] $With) { try { [void] @(Get-DeployPlan @With); $false } catch { $true } }
$base = @{ ComputerName = @('WEBSERVER1', 'WEBSERVER2'); SitePath = 'C:\inetpub\CopilotInsights'; BackupRoot = ''; AppPool = ''; HealthUrl = 'http://{0}/healthz'; UseSSL = $false; Port = 0 }
foreach ($bad in @(
        @{ Why = 'no web server'; Set = @{ ComputerName = @() } }
        @{ Why = 'a web server named twice'; Set = @{ ComputerName = @('WEBSERVER1', 'webserver1') } }
        @{ Why = 'a drive root as the site folder'; Set = @{ SitePath = 'C:\' } }
        @{ Why = 'a network path as the site folder'; Set = @{ SitePath = ('\\' + 'WEBSERVER1\share\site') } }
        @{ Why = 'a relative site folder'; Set = @{ SitePath = 'inetpub\site' } }
        @{ Why = 'a backup folder inside the site folder'; Set = @{ BackupRoot = 'C:\inetpub\CopilotInsights\backups' } }
        @{ Why = 'the site folder itself as the backup folder'; Set = @{ BackupRoot = 'c:\INETPUB\copilotinsights\' } }
        @{ Why = 'a network path as the backup folder'; Set = @{ BackupRoot = ('\\' + 'WEBSERVER1\share') } }
        @{ Why = 'a relative backup folder'; Set = @{ BackupRoot = 'backups' } }
        @{ Why = 'a backup folder and no site folder'; Set = @{ SitePath = ''; BackupRoot = 'D:\Backups' } }
        @{ Why = 'several web servers and one fixed health address'; Set = @{ HealthUrl = 'http://WEBSERVER1/healthz' } }
        @{ Why = 'a health address that is not http or https'; Set = @{ HealthUrl = 'ftp://{0}/healthz' } }
    )) {
    $with = $base.Clone(); foreach ($k in $bad.Set.Keys) { $with[$k] = $bad.Set[$k] }
    Assert-That (Test-PlanRefused $with) "refused: $($bad.Why)"
}
Assert-That (-not (Test-PlanRefused $base)) 'and the same plan without the fault is accepted'
Assert-That ((Test-PathInside -Path 'C:\inetpub\wwwroot\x' -Root 'c:\inetpub\WWWROOT\') -and (Test-PathInside -Path 'C:\inetpub\wwwroot' -Root 'C:\inetpub\wwwroot') -and
    -not (Test-PathInside -Path 'C:\inetpub\wwwroot2' -Root 'C:\inetpub\wwwroot') -and -not (Test-PathInside -Path 'C:\inetpub' -Root 'C:\inetpub\wwwroot')) 'inside a folder: itself or below it, whatever the case; not a folder whose name only starts the same'

$guide = (Get-WinRmGuidance -WinRmPort 5985 -UseSSL $false) -join "`n"
foreach ($word in 'How to set up WinRM', '5985', '5986', 'Enable-PSRemoting -Force', 'New-NetFirewallRule', '-RemoteAddress <JobServerIP>', 'winrm enumerate winrm/config/listener', 'Test-WSMan',
    'Remote Management Users', 'Administrators', 'certificate', 'ON THE WEB SERVER', 'changes no WinRM or firewall setting', 'not inside a folder IIS serves', '-BackupRoot') {
    Assert-That ($guide.Contains($word)) "the WinRM section has: $word"
}
$printed = @(Get-WinRmGuidance -WinRmPort 5985 -UseSSL $false | Where-Object { $_ -notmatch '^\s*#' })
Assert-That (@($printed | Where-Object { $_ -match 'Set-NetFirewallRule' }).Count -eq 0) 'no printed command narrows the built-in WinRM rule (Set-NetFirewallRule is in no command line)'
Assert-That (@($printed | Where-Object { $_ -match "New-NetFirewallRule .*-LocalPort 5985 -RemoteAddress <JobServerIP>" }).Count -eq 1) 'it prints a new rule for the job server alone'
Assert-That ($guide -match 'WARNING: do not narrow the built-in rule' -and $guide -match 'Monitoring, patching and management tools') 'with a warning about what the built-in rule serves'
Assert-That ($guide -match 'Enable-PSRemoting also opens 5985' -and $guide -match "Disable-NetFirewallRule -Name 'WINRM-HTTP-In-TCP'") 'the HTTPS part says Enable-PSRemoting also opens 5985, and how to turn that rule off'
Assert-That ($printed -contains '  Test-WSMan -ComputerName WEBSERVER1') 'HTTP on 5985: Test-WSMan with no switch'
$printed = @(Get-WinRmGuidance -WinRmPort 5986 -UseSSL $true)
Assert-That ($printed -contains '  Test-WSMan -ComputerName WEBSERVER1 -UseSSL' -and $printed -contains '  Test-NetConnection WEBSERVER1 -Port 5986') '-UseSSL on 5986: Test-WSMan -UseSSL'
$printed = @(Get-WinRmGuidance -WinRmPort 8443 -UseSSL $true)
Assert-That ($printed -contains '  Test-WSMan -ComputerName WEBSERVER1 -UseSSL -Port 8443') '-UseSSL with -Port 8443: Test-WSMan -UseSSL -Port 8443'
Assert-That (@($printed | Where-Object { $_ -match 'New-NetFirewallRule .*HTTPS.*-LocalPort 8443 ' }).Count -eq 1 -and @($printed | Where-Object { $_ -match 'Listener -Transport HTTPS .*-Port 8443$' }).Count -eq 1) 'and the HTTPS listener and its rule are on 8443'
$printed = @(Get-WinRmGuidance -WinRmPort 8080 -UseSSL $false)
Assert-That ($printed -contains '  Test-WSMan -ComputerName WEBSERVER1 -Port 8080' -and @($printed | Where-Object { $_ -match 'New-NetFirewallRule .*HTTP from.*-LocalPort 8080 ' }).Count -eq 1) '-Port 8080 without -UseSSL: Test-WSMan -Port 8080, and the HTTP rule on 8080'

# ---------------------------------------------------------------------------
Write-Host "`n8. The checks made of what a web server says of itself" -ForegroundColor Cyan
function New-FactSet([hashtable] $Set = @{}) {
    $f = @{ SiteExists = $true; HasDll = $true; OtherFile = ''; FreeBytes = [long] 50GB; BackupFreeBytes = [long] 50GB; SameDrive = $true
        BackupRootExists = $true; IsAdmin = $true; PoolExists = $true; PoolError = ''; ServedChecked = $true; ServedBy = ''; ServedError = '' }
    foreach ($k in $Set.Keys) { $f[$k] = $Set[$k] }
    $f
}
$sp = 'C:\inetpub\CopilotInsights'
Assert-Equal 'OK' (Get-SiteFolderCheck -Facts (New-FactSet) -SitePath $sp -NewSite $false).Result 'a site folder holding CopilotInsights.dll: OK'
$s = Get-SiteFolderCheck -Facts (New-FactSet @{ HasDll = $false; OtherFile = 'wwwroot\index.html' }) -SitePath 'C:\inetpub' -NewSite $false
Assert-That ($s.Result -eq 'FAIL' -and $s.Detail -match 'wwwroot\\index\.html') 'a folder with other files and no CopilotInsights.dll (C:\inetpub): refused, naming a file it would remove'
Assert-Equal 'FAIL' (Get-SiteFolderCheck -Facts (New-FactSet @{ HasDll = $false; OtherFile = 'wwwroot\index.html' }) -SitePath 'C:\inetpub' -NewSite $true).Result 'and refused with -NewSite too'
$s = Get-SiteFolderCheck -Facts (New-FactSet @{ HasDll = $false }) -SitePath $sp -NewSite $false
Assert-That ($s.Result -eq 'FAIL' -and $s.Detail.Contains('-NewSite')) 'an empty folder: refused, naming -NewSite'
Assert-Equal 'OK' (Get-SiteFolderCheck -Facts (New-FactSet @{ HasDll = $false }) -SitePath $sp -NewSite $true).Result 'an empty folder with -NewSite: OK'
$s = Get-SiteFolderCheck -Facts (New-FactSet @{ SiteExists = $false; HasDll = $false }) -SitePath $sp -NewSite $false
Assert-That ($s.Result -eq 'FAIL' -and $s.Detail.Contains('-NewSite')) 'a folder that is not there: refused, naming -NewSite'
Assert-Equal 'OK' (Get-SiteFolderCheck -Facts (New-FactSet @{ SiteExists = $false; HasDll = $false }) -SitePath $sp -NewSite $true).Result 'a folder that is not there with -NewSite: OK'

$node = $plan[0]
function Get-Row([object[]] $Rows, [string] $Check) { @($Rows | Where-Object { $_.Check -eq $Check })[0] }
$rows = @(Get-NodeFolderCheck -Node $node -Facts (New-FactSet) -SourceBytes 100MB -NewSite $false)
Assert-That (@($rows | Where-Object { $_.Result -ne 'OK' }).Count -eq 0 -and $rows.Count -eq 4) 'a web server in order: site folder, backup folder, disk and offline method, all OK'
$rows = @(Get-NodeFolderCheck -Node $node -Facts (New-FactSet @{ ServedBy = 'site Default Web Site, C:\inetpub' }) -SourceBytes 100MB -NewSite $false)
Assert-That ((Get-Row $rows 'Backup folder').Result -eq 'FAIL' -and (Get-Row $rows 'Backup folder').Detail.Contains('-BackupRoot')) 'a backup folder inside a folder IIS serves: refused, naming -BackupRoot'
$rows = @(Get-NodeFolderCheck -Node $node -Facts (New-FactSet @{ BackupRootExists = $false }) -SourceBytes 100MB -NewSite $false)
Assert-Equal 'FAIL' (Get-Row $rows 'Backup folder').Result 'a backup folder that is not there: refused'
$rows = @(Get-NodeFolderCheck -Node $node -Facts (New-FactSet @{ ServedChecked = $false; ServedError = 'access denied' }) -SourceBytes 100MB -NewSite $false)
Assert-Equal 'WARN' (Get-Row $rows 'Backup folder').Result 'IIS could not be asked: a warning, not a pass'
$rows = @(Get-NodeFolderCheck -Node $node -Facts (New-FactSet @{ BackupFreeBytes = [long] 150MB }) -SourceBytes 100MB -NewSite $false)
Assert-Equal 'FAIL' (Get-Row $rows 'Free disk space').Result 'less than twice the source free: refused'
$rows = @(Get-NodeFolderCheck -Node $node -Facts (New-FactSet @{ SameDrive = $false; FreeBytes = [long] 50MB }) -SourceBytes 100MB -NewSite $false)
Assert-Equal 'FAIL' (Get-Row $rows 'Free disk space').Result 'backups on another drive, and the site''s own drive short of the source: refused'
$rows = @(Get-NodeFolderCheck -Node $node -Facts (New-FactSet @{ HasDll = $false; OtherFile = 'a.txt' }) -SourceBytes 100MB -NewSite $false)
Assert-Equal 'FAIL' (Get-Row $rows 'Site folder').Result 'and the site folder''s row carries the refusal'

# The summary: a web server that did not report its version is said to be so, and no release is claimed for it.
function New-Result([string] $Computer, [string] $Result, [string] $Version) { [pscustomobject]@{ Computer = $Computer; Result = $Result; Version = $Version; Seconds = 3; Detail = '' } }
$sum = Get-DeploySummary -Result @((New-Result 'WEBSERVER1' 'OK' '9.9.9'), (New-Result 'WEBSERVER2' 'OK' '9.9.9')) -ExpectedVersion '9.9.9' -DryRun $false
Assert-That ($sum.ExitCode -eq 0 -and $sum.Text -eq 'All 2 web server(s) answer ok on release 9.9.9.') 'every web server reporting the release: "on release 9.9.9", exit 0'
$sum = Get-DeploySummary -Result @((New-Result 'WEBSERVER1' 'OK' '9.9.9'), (New-Result 'WEBSERVER2' 'OK' 'not reported')) -ExpectedVersion '9.9.9' -DryRun $false
Assert-That ($sum.Text -notmatch 'on release' -and $sum.Text -notmatch '9\.9\.9' -and $sum.Text -match 'Version not reported by 1 of them \(WEBSERVER2\)') "one that did not report: the last line does not claim the release ($($sum.Text))"
Assert-That ($sum.Rows[1].Version -eq 'version not reported' -and $sum.Rows[0].Version -eq '9.9.9' -and $sum.Level -eq 'WARN' -and $sum.ExitCode -eq 0) 'its row says "version not reported"; a warning, exit 0'
$sum = Get-DeploySummary -Result @((New-Result 'WEBSERVER1' 'OK' '9.9.9'), (New-Result 'WEBSERVER2' 'FAILED, restored' '1.0.0'), (New-Result 'WEBSERVER3' 'not started' '')) -ExpectedVersion '9.9.9' -DryRun $false
Assert-That ($sum.ExitCode -eq 1 -and $sum.Text -match '^2 of 3' -and $sum.Rows[2].Version -eq '-') 'a failure: exit 1, counting the ones not started'
$sum = Get-DeploySummary -Result @((New-Result 'WEBSERVER1' 'skipped' '')) -ExpectedVersion '9.9.9' -DryRun $true
Assert-That ($sum.ExitCode -eq 0 -and $sum.Text -match 'WhatIf') '-WhatIf: exit 0, and no claim'
$sum = Get-DeploySummary -Result @((New-Result 'WEBSERVER1' 'skipped' '')) -ExpectedVersion '9.9.9' -DryRun $false
Assert-Equal 1 $sum.ExitCode 'a web server declined at the prompt: exit 1'

# ---------------------------------------------------------------------------
Write-Host "`n9. A deployment played out between folders on this machine" -ForegroundColor Cyan
$work = Join-Path ([System.IO.Path]::GetTempPath()) ('deployfarm-' + [guid]::NewGuid().ToString('N'))
$source = Join-Path $work 'source'
$site = Join-Path $work 'CopilotInsights'
function Set-TestFile([string] $Folder, [string] $Relative, [string] $Content) {
    $path = Join-Path $Folder $Relative
    $dir = Split-Path -Parent $path
    if (-not (Test-Path -LiteralPath $dir)) { [void] (New-Item -ItemType Directory -Path $dir -Force) }
    [System.IO.File]::WriteAllText($path, $Content)
}
function Get-TestFile([string] $Folder, [string] $Relative) {
    $path = Join-Path $Folder $Relative
    if (Test-Path -LiteralPath $path) { [System.IO.File]::ReadAllText($path) } else { '(missing)' }
}
function Get-WorkFolder([string] $Like) { @(Get-ChildItem -LiteralPath $work -Directory | Where-Object { $_.Name -like $Like } | ForEach-Object { $_.Name } | Sort-Object) }
$oldFolders = @('CopilotInsights.backup-20200101-000000Z', 'CopilotInsights.backup-20200102-000000Z', 'CopilotInsights.backup-notes', 'CopilotInsights.backup-20200101-000000Z.keep', 'CopilotInsights.backup-20200103-000000')
function Reset-TestSite([switch] $NoSite) {
    if (Test-Path -LiteralPath $work) { Remove-Item -LiteralPath $work -Recurse -Force }
    Set-TestFile $source 'CopilotInsights.dll' 'new build'
    Set-TestFile $source 'appsettings.json' 'from the build'
    Set-TestFile $source 'appsettings.Development.json' 'from the build'
    Set-TestFile $source 'web.config' 'from the build'
    Set-TestFile $source 'wwwroot\site.js' 'new script'
    Set-TestFile $source 'wwwroot\lib\new.js' 'new file'
    if ($NoSite) { return }
    Set-TestFile $site 'CopilotInsights.dll' 'old build'
    Set-TestFile $site 'appsettings.json' 'the site''s own'
    Set-TestFile $site 'appsettings.Production.json' 'the site''s own'
    Set-TestFile $site 'web.config' 'the site''s own'
    Set-TestFile $site 'Invoke-InsightsPrecache.ps1' 'the pre-cache script'
    Set-TestFile $site 'Grant-CopilotInsightsAccess.sql' 'the grants'
    Set-TestFile $site 'logs\stdout.log' 'a log'
    Set-TestFile $site 'keys\key-1.xml' 'a key'
    Set-TestFile $site 'Removed.dll' 'only in the old build'
    Set-TestFile $site 'wwwroot\site.js' 'old script'
    Set-TestFile $site 'wwwroot\old\gone.js' 'only in the old build'
    # Preserved folders with nothing in them: they stay.
    [void] (New-Item -ItemType Directory -Path (Join-Path $site 'precache'), (Join-Path $site 'logs\archive') -Force)
    foreach ($d in $oldFolders) { Set-TestFile (Join-Path $work $d) 'marker.txt' $d }
}
# The stand-in for the session: the same script blocks, run here; a copy between folders; a made-up answer.
# It notes what was asked of it, and can be told to fail one step.
function New-TestTransport([scriptblock] $Health) {
    @{
        PollSeconds = 1; SettleSeconds = 0; UseSSL = $false; Port = 0
        Opened = (New-Object System.Collections.Generic.List[string])
        Did = (New-Object System.Collections.Generic.List[string])
        Fail = ''
        Open = { param($Transport, $Node) $Transport.Opened.Add($Node.ComputerName); "session to $($Node.ComputerName)" }
        Run = {
            param($Transport, $Handle, [scriptblock] $Block, [object[]] $Arguments)
            $what = if ([object]::ReferenceEquals($Block, $script:RemoteOffline)) { if ($Arguments[2]) { 'offline' } else { 'online' } }
            elseif ([object]::ReferenceEquals($Block, $script:RemoteSwap)) { 'swap' }
            elseif ([object]::ReferenceEquals($Block, $script:RemoteBackup)) { 'backup' }
            elseif ([object]::ReferenceEquals($Block, $script:RemoteRemoveFolder)) { if ($Arguments[0] -like '*.staging-*') { 'remove staging' } else { 'remove backup' } }
            else { '' }
            if ($what) { $Transport.Did.Add($what) }
            if ($what -and $what -eq $Transport.Fail) { throw "made to fail: $what" }
            & $Block @Arguments
        }
        Copy = {
            param($Transport, $Handle, [string] $Source, [string] $Destination)
            $Transport.Did.Add('copy')
            Copy-Item -Path (Join-Path $Source '*') -Destination $Destination -Recurse -Force
        }
        Close = { param($Transport, $Handle) $Transport.Did.Add("closed $Handle") }
        Health = $Health
    }
}
function Get-TestPlan([string[]] $Computer, [string] $Root = '') {
    @(Get-DeployPlan -ComputerName $Computer -SitePath $site -BackupRoot $Root -AppPool '' -HealthUrl 'http://{0}/healthz?v=1' -UseSSL $false -Port 0)
}
$healthy = { param($Transport, $Url) @{ StatusCode = 200; Body = '{"status":"ok","version":"9.9.9"}'; HeaderVersion = '9.9.9'; Error = '' } }
$silent = { param($Transport, $Url) @{ StatusCode = 200; Body = 'ok'; HeaderVersion = ''; Error = '' } }

if ([System.IO.Path]::DirectorySeparatorChar -ne '\') {
    Write-Host '  SKIP  The site folder is a Windows path: this part runs on Windows only.' -ForegroundColor Yellow
}
else {
    try {
        # 9a. A deployment that works.
        Reset-TestSite
        $t = New-TestTransport $healthy
        $node = (Get-TestPlan 'WEBSERVER1')[0]
        $r = Invoke-DeployNode -Node $node -SourcePath $source -ExpectedVersion '9.9.9' -RequireVersion $true -HealthTimeoutSeconds 2 -KeepBackups 2 -Transport $t 6>$null
        Assert-Equal 'OK' $r.Result "a deployment that works ends OK ($($r.Detail))"
        Assert-Equal '9.9.9' $r.Version 'with the version the web server reported'
        Assert-Equal 'new build' (Get-TestFile $site 'CopilotInsights.dll') 'the program is the new one'
        Assert-Equal 'new script' (Get-TestFile $site 'wwwroot\site.js') 'a file in a subfolder is the new one'
        Assert-Equal 'new file' (Get-TestFile $site 'wwwroot\lib\new.js') 'a file in a new subfolder arrived'
        Assert-Equal 'the site''s own' (Get-TestFile $site 'appsettings.json') 'appsettings.json was not overwritten'
        Assert-Equal 'the site''s own' (Get-TestFile $site 'appsettings.Production.json') 'appsettings.Production.json, which the build does not have, was not deleted'
        Assert-Equal 'the site''s own' (Get-TestFile $site 'web.config') 'web.config was not overwritten'
        Assert-Equal 'the pre-cache script' (Get-TestFile $site 'Invoke-InsightsPrecache.ps1') 'Invoke-InsightsPrecache.ps1, which the build does not have, was not deleted'
        Assert-Equal 'the grants' (Get-TestFile $site 'Grant-CopilotInsightsAccess.sql') 'nor Grant-CopilotInsightsAccess.sql'
        Assert-Equal 'a log' (Get-TestFile $site 'logs\stdout.log') 'the logs folder was left alone'
        Assert-Equal 'a key' (Get-TestFile $site 'keys\key-1.xml') 'the keys folder was left alone'
        Assert-That ((Test-Path -LiteralPath (Join-Path $site 'precache') -PathType Container) -and (Test-Path -LiteralPath (Join-Path $site 'logs\archive') -PathType Container)) 'an empty precache folder and an empty folder under logs are still there'
        Assert-Equal 'from the build' (Get-TestFile $site 'appsettings.Development.json') 'a settings file the site did not have yet came from the build'
        Assert-That (-not (Test-Path -LiteralPath (Join-Path $site 'Removed.dll'))) 'a file the new build no longer has is gone'
        Assert-That (-not (Test-Path -LiteralPath (Join-Path $site 'wwwroot\old'))) 'and so is a folder it no longer has'
        Assert-That (-not (Test-Path -LiteralPath (Join-Path $site 'app_offline.htm'))) 'app_offline.htm was removed again'
        Assert-Equal 0 @(Get-WorkFolder '*.staging-*').Count 'the staging folder is gone'
        $backup = $r.BackupPath
        Assert-That ((Split-Path -Leaf $backup) -match '^CopilotInsights\.backup-\d{8}-\d{6}Z$' -and (Split-Path -Parent $backup) -eq $work) "the backup is beside the site folder, named with a UTC stamp ($(Split-Path -Leaf $backup))"
        $stamp = [DateTime]::ParseExact((Split-Path -Leaf $backup).Substring('CopilotInsights.backup-'.Length, 15), 'yyyyMMdd-HHmmss', [System.Globalization.CultureInfo]::InvariantCulture)
        Assert-That ([Math]::Abs(([DateTime]::UtcNow - $stamp).TotalMinutes) -lt 5) 'and the stamp is the time in UTC'
        Assert-Equal 'old build' (Get-TestFile $backup 'CopilotInsights.dll') 'the backup holds the old program'
        Assert-Equal 'only in the old build' (Get-TestFile $backup 'Removed.dll') 'and the file that was removed'
        Assert-Equal 'the site''s own' (Get-TestFile $backup 'appsettings.json') 'and the settings'
        Assert-That (-not (Test-Path -LiteralPath (Join-Path $backup 'logs'))) 'but not the logs'
        $left = @(Get-WorkFolder 'CopilotInsights.backup-*' | Where-Object { $_ -ne (Split-Path -Leaf $backup) })
        Assert-Equal 'CopilotInsights.backup-20200101-000000Z.keep|CopilotInsights.backup-20200102-000000Z|CopilotInsights.backup-20200103-000000|CopilotInsights.backup-notes' ($left -join '|') 'keep 2: the oldest backup was removed; folders that only look like backups were not'
        Assert-That ($t.Did -contains 'closed session to WEBSERVER1') 'the session was closed'
        $order = @($t.Did | Where-Object { $_ -in 'copy', 'backup', 'offline', 'swap', 'online' }) -join ' > '
        Assert-Equal 'copy > backup > offline > swap > online' $order 'the copy and the backup come before the site goes offline'

        # 9b. The web server comes back on another version: it is put back.
        Reset-TestSite
        $t = New-TestTransport { param($Transport, $Url) @{ StatusCode = 200; Body = '{"status":"ok","version":"1.0.0"}'; HeaderVersion = ''; Error = '' } }
        $r = Invoke-DeployNode -Node (Get-TestPlan 'WEBSERVER1')[0] -SourcePath $source -ExpectedVersion '9.9.9' -RequireVersion $false -HealthTimeoutSeconds 2 -KeepBackups 2 -Transport $t 6>$null
        Assert-Equal 'FAILED, restored' $r.Result 'a web server answering with another version: failed, and put back'
        Assert-That ($r.Detail -match '1\.0\.0' -and $r.Detail -match 'Put back from') "the result says why and what was done ($($r.Detail))"
        Assert-Equal 'old build' (Get-TestFile $site 'CopilotInsights.dll') 'the old program is back'
        Assert-Equal 'old script' (Get-TestFile $site 'wwwroot\site.js') 'and the old script'
        Assert-Equal 'only in the old build' (Get-TestFile $site 'Removed.dll') 'and the file the new build did not have'
        Assert-That (-not (Test-Path -LiteralPath (Join-Path $site 'wwwroot\lib\new.js'))) 'the new build''s file is gone again'
        Assert-Equal 'the site''s own' (Get-TestFile $site 'appsettings.json') 'the settings were never touched'
        Assert-Equal 'a log' (Get-TestFile $site 'logs\stdout.log') 'nor the logs'
        Assert-That (-not (Test-Path -LiteralPath (Join-Path $site 'app_offline.htm'))) 'it was started again (no app_offline.htm)'
        Assert-That ($r.BackupPath -and (Test-Path -LiteralPath $r.BackupPath)) 'the backup is kept'
        Assert-That (Test-Path -LiteralPath (Join-Path $work 'CopilotInsights.backup-20200101-000000Z')) 'and no older backup was removed after a failure'

        # 9c. No version reported: a warning by default, a failure when -ExpectedVersion was given.
        Reset-TestSite
        $r = Invoke-DeployNode -Node (Get-TestPlan 'WEBSERVER1')[0] -SourcePath $source -ExpectedVersion '9.9.9' -RequireVersion $false -HealthTimeoutSeconds 2 -Transport (New-TestTransport $silent) 6>$null
        Assert-That ($r.Result -eq 'OK' -and $r.Version -eq 'not reported' -and $r.Detail.Contains('version not reported (older build)')) 'plain ok and no version: accepted, as "version not reported (older build)"'
        $sum = Get-DeploySummary -Result @($r) -ExpectedVersion '9.9.9' -DryRun $false
        Assert-That ($sum.Text -notmatch 'on release' -and $sum.Rows[0].Version -eq 'version not reported') 'and the summary does not say it is on the release'
        Reset-TestSite
        $r = Invoke-DeployNode -Node (Get-TestPlan 'WEBSERVER1')[0] -SourcePath $source -ExpectedVersion '9.9.9' -RequireVersion $true -HealthTimeoutSeconds 2 -Transport (New-TestTransport $silent) 6>$null
        Assert-That ($r.Result -eq 'FAILED, restored' -and (Get-TestFile $site 'CopilotInsights.dll') -eq 'old build') 'the same with -ExpectedVersion given: failed, and put back'
        Reset-TestSite
        $header = { param($Transport, $Url) @{ StatusCode = 200; Body = 'ok'; HeaderVersion = '9.9.9'; Error = '' } }
        $r = Invoke-DeployNode -Node (Get-TestPlan 'WEBSERVER1')[0] -SourcePath $source -ExpectedVersion '9.9.9' -RequireVersion $true -HealthTimeoutSeconds 2 -Transport (New-TestTransport $header) 6>$null
        Assert-That ($r.Result -eq 'OK' -and $r.Version -eq '9.9.9') 'plain ok with the version in the header: OK'

        # 9d. The copy fails: the site never went offline, and nothing is left behind.
        Reset-TestSite
        $t = New-TestTransport $healthy
        $t.Copy = { param($Transport, $Handle, [string] $Source, [string] $Destination) throw 'the connection dropped' }
        $r = Invoke-DeployNode -Node (Get-TestPlan 'WEBSERVER1')[0] -SourcePath $source -ExpectedVersion '9.9.9' -HealthTimeoutSeconds 2 -Transport $t 6>$null
        Assert-Equal 'FAILED, unchanged' $r.Result "a copy that fails: failed, the site's files unchanged ($($r.Detail))"
        Assert-That ($t.Did -notcontains 'offline' -and $t.Did -notcontains 'backup') 'the site never went offline, and no backup was started'
        Assert-That ((Get-TestFile $site 'CopilotInsights.dll') -eq 'old build' -and @(Get-WorkFolder '*.staging-*').Count -eq 0 -and @(Get-WorkFolder 'CopilotInsights.backup-2*').Count -eq 4) 'old program in place, staging folder removed, the older backups as they were'

        # 9e. The session does not open: nothing at all happened.
        Reset-TestSite
        $t = New-TestTransport $healthy
        $t.Open = { param($Transport, $Node) throw 'access is denied' }
        $r = Invoke-DeployNode -Node (Get-TestPlan 'WEBSERVER1')[0] -SourcePath $source -ExpectedVersion '9.9.9' -HealthTimeoutSeconds 2 -Transport $t 6>$null
        Assert-That ($r.Result -eq 'FAILED, unchanged' -and $r.Detail -match 'access is denied' -and $t.Did.Count -eq 0) 'a session that does not open: failed, nothing asked of the web server'

        # 9f. A copy that arrives short of the count: caught while the site still serves.
        Reset-TestSite
        $t = New-TestTransport $healthy
        $t.Copy = { param($Transport, $Handle, [string] $Source, [string] $Destination) Copy-Item -LiteralPath (Join-Path $Source 'web.config') -Destination $Destination }
        $r = Invoke-DeployNode -Node (Get-TestPlan 'WEBSERVER1')[0] -SourcePath $source -ExpectedVersion '9.9.9' -HealthTimeoutSeconds 2 -Transport $t 6>$null
        Assert-That ($r.Result -eq 'FAILED, unchanged' -and $r.Detail -match '1 of 6 file' -and (Get-TestFile $site 'CopilotInsights.dll') -eq 'old build') "a copy that arrives incomplete is caught ($($r.Detail))"
        Assert-That ($t.Did -notcontains 'offline' -and $t.Did -notcontains 'swap' -and @(Get-WorkFolder '*.staging-*').Count -eq 0) 'before the site goes offline, and the staging folder is removed'

        # 9g. The staging folder will not go away after the files are in place: a note, not a rollback.
        Reset-TestSite
        $t = New-TestTransport $healthy
        $t.Fail = 'remove staging'
        $r = Invoke-DeployNode -Node (Get-TestPlan 'WEBSERVER1')[0] -SourcePath $source -ExpectedVersion '9.9.9' -HealthTimeoutSeconds 2 -Transport $t 6>$null
        Assert-That ($r.Result -eq 'OK' -and (Get-TestFile $site 'CopilotInsights.dll') -eq 'new build') "a staging folder that cannot be removed after the swap: still OK, the new build in place ($($r.Result))"
        Assert-That ($r.Detail -match 'staging folder could not be removed' -and @($t.Did | Where-Object { $_ -eq 'swap' }).Count -eq 1 -and @(Get-WorkFolder '*.staging-*').Count -eq 1) 'reported as a note, with no second swap (nothing was put back)'

        # 9h. A folder that is not the dashboard's: refused before anything is copied or removed.
        Reset-TestSite
        Remove-Item -LiteralPath (Join-Path $site 'CopilotInsights.dll')
        foreach ($asNew in $false, $true) {
            $t = New-TestTransport $healthy
            $r = Invoke-DeployNode -Node (Get-TestPlan 'WEBSERVER1')[0] -SourcePath $source -ExpectedVersion '9.9.9' -NewSite $asNew -HealthTimeoutSeconds 2 -Transport $t 6>$null
            Assert-That ($r.Result -eq 'FAILED, unchanged' -and $r.Detail -match 'not the dashboard''s folder' -and $t.Did -notcontains 'copy' -and $t.Did -notcontains 'offline') "a folder with files and no CopilotInsights.dll is refused (-NewSite: $asNew)"
            Assert-That ((Get-TestFile $site 'Removed.dll') -eq 'only in the old build' -and (Get-TestFile $site 'wwwroot\site.js') -eq 'old script' -and @(Get-WorkFolder '*.staging-*').Count -eq 0) 'and every file in it is still there'
        }
        $found = & $RemoteFacts $site '' $work $preserve ${function:Test-PreservedPath}.ToString() ${function:Test-PathInside}.ToString() $false
        Assert-That ($found.SiteExists -and -not $found.HasDll -and $found.OtherFile -and $found.BackupRootExists -and -not $found.ServedChecked) "what the web server says of that folder: there, no dll, a file that would be removed ($($found.OtherFile))"

        # 9i. A new site: allowed only with -NewSite, for a folder that is missing or holds only kept files.
        Reset-TestSite -NoSite
        $t = New-TestTransport $healthy
        $r = Invoke-DeployNode -Node (Get-TestPlan 'WEBSERVER1')[0] -SourcePath $source -ExpectedVersion '9.9.9' -NewSite $false -HealthTimeoutSeconds 2 -Transport $t 6>$null
        Assert-That ($r.Result -eq 'FAILED, unchanged' -and -not (Test-Path -LiteralPath $site)) 'a site folder that is not there, without -NewSite: refused, and not made'
        $r = Invoke-DeployNode -Node (Get-TestPlan 'WEBSERVER1')[0] -SourcePath $source -ExpectedVersion '9.9.9' -NewSite $true -HealthTimeoutSeconds 2 -Transport (New-TestTransport $healthy) 6>$null
        Assert-That ($r.Result -eq 'OK' -and (Get-TestFile $site 'CopilotInsights.dll') -eq 'new build' -and (Get-TestFile $site 'appsettings.json') -eq 'from the build') "with -NewSite it is made and filled, settings from the build ($($r.Detail))"
        Reset-TestSite -NoSite
        Set-TestFile $site 'appsettings.Production.json' 'written ahead'
        Set-TestFile $site 'logs\stdout.log' 'a log'
        $r = Invoke-DeployNode -Node (Get-TestPlan 'WEBSERVER1')[0] -SourcePath $source -ExpectedVersion '9.9.9' -NewSite $true -HealthTimeoutSeconds 2 -Transport (New-TestTransport $healthy) 6>$null
        Assert-That ($r.Result -eq 'OK' -and (Get-TestFile $site 'appsettings.Production.json') -eq 'written ahead' -and (Get-TestFile $site 'CopilotInsights.dll') -eq 'new build') 'a prepared folder holding only kept files is a new site too, and they stay'

        # 9j. -BackupRoot: the backup and staging folders go there, and nothing beside the site.
        Reset-TestSite
        $elsewhere = Join-Path $work 'backups'
        [void] (New-Item -ItemType Directory -Path $elsewhere)
        Set-TestFile (Join-Path $elsewhere 'CopilotInsights.backup-20200101-000000Z') 'marker.txt' 'old'
        Set-TestFile (Join-Path $elsewhere 'CopilotInsights.backup-20200102-000000Z') 'marker.txt' 'old'
        $before = @(Get-WorkFolder 'CopilotInsights.*')
        $r = Invoke-DeployNode -Node (Get-TestPlan 'WEBSERVER1' $elsewhere)[0] -SourcePath $source -ExpectedVersion '9.9.9' -HealthTimeoutSeconds 2 -KeepBackups 2 -Transport (New-TestTransport $healthy) 6>$null
        Assert-That ($r.Result -eq 'OK' -and (Split-Path -Parent $r.BackupPath) -eq $elsewhere -and (Get-TestFile $r.BackupPath 'CopilotInsights.dll') -eq 'old build') "-BackupRoot: the backup is made there ($($r.BackupPath))"
        Assert-Equal ($before -join '|') (@(Get-WorkFolder 'CopilotInsights.*') -join '|') 'nothing was made or removed beside the site folder'
        Assert-Equal 2 @(Get-ChildItem -LiteralPath $elsewhere -Directory).Count 'and the older backups there were pruned to the newest two'

        # 9k. A backup folder already there under this second's name is another run's: never removed.
        Reset-TestSite
        $now = [DateTime]::UtcNow
        $theirs = @(0..3 | ForEach-Object { 'CopilotInsights.backup-{0}Z' -f $now.AddSeconds($_).ToString('yyyyMMdd-HHmmss') })
        foreach ($d in $theirs) { Set-TestFile (Join-Path $work $d) 'marker.txt' 'another run' }
        $t = New-TestTransport $healthy
        $t.Fail = 'offline'
        $r = Invoke-DeployNode -Node (Get-TestPlan 'WEBSERVER1')[0] -SourcePath $source -ExpectedVersion '9.9.9' -HealthTimeoutSeconds 2 -Transport $t 6>$null
        Assert-That ($r.Result -eq 'FAILED, unchanged' -and $t.Did -contains 'remove backup') "a run that fails after its backup removes the backup it made ($($r.Detail))"
        Assert-That (@($theirs | Where-Object { (Get-TestFile (Join-Path $work $_) 'marker.txt') -ne 'another run' }).Count -eq 0) 'and not one of the folders that were already there under the same seconds'' names'
        Assert-That (@(Get-WorkFolder 'CopilotInsights.backup-2*').Count -eq (4 + $theirs.Count) -and -not (Test-Path -LiteralPath (Join-Path $site 'app_offline.htm'))) 'no folder more and none fewer; the site was left serving'

        # 9l. Three web servers, the second fails: the third is not started.
        Reset-TestSite
        $t = New-TestTransport { param($Transport, $Url)
            if ($Url -match 'WEBSERVER2') { @{ StatusCode = 503; Body = '{"status":"unavailable","version":"9.9.9"}'; HeaderVersion = ''; Error = '' } }
            else { @{ StatusCode = 200; Body = '{"status":"ok","version":"9.9.9"}'; HeaderVersion = ''; Error = '' } } }
        $results = @(Invoke-DeployPlan -Plan (Get-TestPlan 'WEBSERVER1', 'WEBSERVER2', 'WEBSERVER3') -SourcePath $source -ExpectedVersion '9.9.9' -HealthTimeoutSeconds 2 -KeepBackups 5 -Transport $t 6>$null)
        Assert-Equal 'WEBSERVER1|WEBSERVER2|WEBSERVER3' (($results | ForEach-Object { $_.Computer }) -join '|') 'a result for every web server, in order'
        Assert-Equal 'OK|FAILED, put back but not healthy|not started' (($results | ForEach-Object { $_.Result }) -join '|') 'first OK, second failed (and still unhealthy after being put back), third not started'
        Assert-Equal 'WEBSERVER1|WEBSERVER2' ($t.Opened -join '|') 'no session was opened to the third'
        Assert-Equal 1 (Get-DeploySummary -Result $results -ExpectedVersion '9.9.9' -DryRun $false).ExitCode 'and the exit code is 1'
        $t = New-TestTransport $healthy
        Reset-TestSite
        $results = @(Invoke-DeployPlan -Plan (Get-TestPlan 'WEBSERVER2', 'WEBSERVER1') -SourcePath $source -ExpectedVersion '9.9.9' -HealthTimeoutSeconds 2 -KeepBackups 5 -Transport $t 6>$null)
        Assert-That (($results | ForEach-Object { $_.Result }) -join '|' -eq 'OK|OK' -and ($t.Opened -join '|') -eq 'WEBSERVER2|WEBSERVER1') 'when all work: all OK, deployed in the order given'

        # 9m. -WhatIf: nothing is opened and nothing is changed.
        Reset-TestSite
        $t = New-TestTransport $healthy
        $results = @(Invoke-DeployPlan -Plan (Get-TestPlan 'WEBSERVER1', 'WEBSERVER2') -SourcePath $source -ExpectedVersion '9.9.9' -HealthTimeoutSeconds 2 -Transport $t -WhatIf 6>$null)
        Assert-That (($results | ForEach-Object { $_.Result }) -join '|' -eq 'skipped|skipped' -and $t.Opened.Count -eq 0 -and (Get-TestFile $site 'CopilotInsights.dll') -eq 'old build') '-WhatIf: every web server skipped, no session opened, the site as it was'

        # 9n. The build in the source folder, read from the program file without loading it.
        function Set-FakeBuild([string] $Name, [string[]] $Texts) {
            $path = Join-Path $work $Name
            $all = New-Object System.Collections.Generic.List[byte]
            $all.AddRange([byte[]] (1..7))   # an odd place in the file, as in a real one
            foreach ($x in $Texts) { $all.AddRange([System.Text.Encoding]::Unicode.GetBytes($x)); $all.AddRange([byte[]] (0, 0, 9)) }
            [System.IO.File]::WriteAllBytes($path, $all.ToArray())
            $path
        }
        $c = Get-BuildVersionCheck -DllPath (Set-FakeBuild 'match.dll' 'X-Insights-Version', '9.9.9') -ExpectedVersion '9.9.9' -RequireVersion $false
        Assert-That ($c.Result -eq 'OK' -and $c.State -eq 'Match') 'a build that reports its release and names the expected one: OK'
        $c = Get-BuildVersionCheck -DllPath (Set-FakeBuild 'other.dll' 'X-Insights-Version', '9.9.8') -ExpectedVersion '9.9.9' -RequireVersion $false
        Assert-That ($c.Result -eq 'FAIL' -and $c.State -eq 'Other' -and $c.Detail -match 'older or newer build') 'a build that reports another release: a failed check'
        $c = Get-BuildVersionCheck -DllPath (Set-FakeBuild 'old.dll' 'something', 'else') -ExpectedVersion '9.9.9' -RequireVersion $false
        Assert-That ($c.Result -eq 'WARN' -and $c.State -eq 'Unreported' -and $c.Detail -match 'cannot be told') 'an older build that reports no release: a warning that says it cannot be told'
        $c = Get-BuildVersionCheck -DllPath (Set-FakeBuild 'old.dll' 'something', '9.9.9') -ExpectedVersion '9.9.9' -RequireVersion $true
        Assert-That ($c.Result -eq 'FAIL' -and $c.State -eq 'Unreported') 'the same when -ExpectedVersion was given: a failed check, even if the number is somewhere in the file'
        $c = Get-BuildVersionCheck -DllPath (Set-FakeBuild 'match.dll' 'X-Insights-Version', '9.9.9') -ExpectedVersion '' -RequireVersion $false
        Assert-That ($c.Result -eq 'WARN' -and $c.State -eq 'Unknown') 'no expected release: not checked, and nothing claimed'
    }
    finally {
        if (Test-Path -LiteralPath $work) { Remove-Item -LiteralPath $work -Recurse -Force }
    }
}

# ---------------------------------------------------------------------------
Write-Host "`n10. Run as a script" -ForegroundColor Cyan
$shell = (Get-Process -Id $PID).Path
$nobody = 'nosuchhost.invalid'
$out = (& $shell -NoProfile -File $scriptPath -ShowRequirements 2>&1 | Out-String)
Assert-That ($LASTEXITCODE -eq 0) "-ShowRequirements exits 0 (got $LASTEXITCODE)"
Assert-That ($out.Contains('5985') -and $out.Contains('5986') -and $out.Contains('How to set up WinRM')) '-ShowRequirements prints the section, with ports 5985 and 5986'
Assert-That ($out.Contains('not inside a folder IIS serves')) 'and that the backup folder must not be one IIS serves'
$out = (& $shell -NoProfile -File $scriptPath -ShowRequirements -UseSSL -Port 8443 2>&1 | Out-String)
Assert-That ($LASTEXITCODE -eq 0 -and $out.Contains('Test-WSMan -ComputerName WEBSERVER1 -UseSSL -Port 8443')) '-ShowRequirements -UseSSL -Port 8443 prints the test command for that port'

$watch = [System.Diagnostics.Stopwatch]::StartNew()
$out = (& $shell -NoProfile -File $scriptPath -CheckOnly -ComputerName $nobody 2>&1 | Out-String)
$exit = $LASTEXITCODE
$watch.Stop()
Assert-That ($exit -ne 0) "-CheckOnly against a name that does not exist exits non-zero (got $exit)"
Assert-That ($watch.Elapsed.TotalSeconds -lt 90) ("and quickly ({0:N0} s)" -f $watch.Elapsed.TotalSeconds)
Assert-That ($out.Contains('How to set up WinRM') -and $out.Contains('Enable-PSRemoting -Force')) 'it prints the WinRM section'
Assert-That ($out -match 'nosuchhost\.invalid\s+Name resolves\s+FAIL') 'the table has the failed check for that name'
Assert-That ($out.Contains('Nothing was changed on any web server')) 'and says nothing was changed'
Assert-That ($out -notmatch 'CategoryInfo|FullyQualifiedErrorId|At line:\d+|\.ps1:\d+ char:\d+|Exception calling') "without throwing$(if ($out -match 'CategoryInfo|Exception calling') { ":`n$out" })"

$out = (& $shell -NoProfile -File $scriptPath 2>&1 | Out-String)
Assert-That ($LASTEXITCODE -eq 1 -and $out -match 'Give -SourcePath' -and $out -notmatch 'CategoryInfo') 'with no arguments it says what to give, and exits 1'
$out = (& $shell -NoProfile -File $scriptPath -ComputerName $nobody -SourcePath $PSScriptRoot -SitePath 'C:\inetpub\CopilotInsights' 2>&1 | Out-String)
Assert-That ($LASTEXITCODE -eq 1 -and $out.Contains('Nothing was changed on any web server') -and $out -notmatch '== Summary ==') 'a deployment whose checks fail stops before the first web server'
$out = (& $shell -NoProfile -File $scriptPath -CheckOnly -ComputerName $nobody -SitePath 'C:\inetpub\CopilotInsights' -BackupRoot 'C:\inetpub\CopilotInsights\b' 2>&1 | Out-String)
Assert-That ($LASTEXITCODE -eq 1 -and $out -match '-BackupRoot must be outside the site folder' -and $out -notmatch 'CategoryInfo') 'a -BackupRoot inside the site folder is refused at once'

Write-Host ''
if ($script:Failures) { Write-Host "$($script:Failures) check(s) failed." -ForegroundColor Red; exit 1 }
Write-Host 'The web farm deployment helper does what its help says, as far as it can be tested without a web server.' -ForegroundColor Green
