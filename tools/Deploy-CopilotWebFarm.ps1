<#
.SYNOPSIS
    Optional: pushes the built dashboard folder from the job server to several IIS web servers, one at a
    time, over WinRM, and checks each one answers on the expected release before going on to the next.

.DESCRIPTION
    Run it on the job server, as an account that may open a remote PowerShell session on each web server.

    It uses New-PSSession and Copy-Item -ToSession, and nothing else: no CredSSP, no administrative
    shares, no second hop. Everything a web server needs is copied to it through the session from the
    job server, so the web servers never read from the job server or from each other.

    It never changes WinRM or firewall settings on any machine. When a web server cannot be reached it
    prints what must be true and the commands an administrator runs on the web server; -ShowRequirements
    prints that section alone.

    The checks always run first, for every web server, and nothing is touched when a required one fails:
    the source folder holds the expected release's build, the name resolves, the WinRM port answers,
    Test-WSMan answers, a session opens, the site folder holds the dashboard (CopilotInsights.dll; a new,
    empty folder only with -NewSite), the backup folder is there and not inside a folder IIS serves,
    there is free disk space for twice the source folder's size, the application pool exists (with
    -AppPool), and the health address answers 200 and ok from the job server (-AllowUnhealthyStart for
    a site that is already down). -CheckOnly stops there.

    Then, for each web server in the order given:
      1. The source folder is copied through the session to a staging folder,
         <BackupRoot>\<site folder's name>.staging-<yyyyMMdd-HHmmss>Z, and the files are counted. The
         site is still serving.
      2. The site folder is copied to <BackupRoot>\<site folder's name>.backup-<yyyyMMdd-HHmmss>Z
         (UTC; log files under a logs folder are left out of the copy).
      3. The application pool is stopped (-AppPool), or app_offline.htm is put in the site folder.
      4. The staged files go into the site folder. Files the new build no longer has are removed.
      5. The application pool is started, or app_offline.htm is removed.
      6. The health address is asked until it answers 200 and ok, on the expected release, or the
         time is up. Then older backup folders are removed, keeping the newest -KeepBackups.

    These are never overwritten and never deleted when they are in the site folder, at any depth:
    appsettings.json, appsettings.*.json (appsettings.Production.json among them), web.config,
    Invoke-InsightsPrecache.ps1, Grant-CopilotInsightsAccess.sql, and anything under a folder named
    logs, keys or precache. Such a folder is never removed, even when empty. One of these files that is
    not there yet is copied from the source folder when the source folder has it. This list holds
    everything dashboard\Install-CopilotInsights.ps1 keeps.

    This is not the installer. The installer writes appsettings.json and web.config from the build on
    every run, and brings the pre-cache script with it; this helper keeps each web server's own. A
    release whose notes say appsettings.json, web.config or the pre-cache script changed must be
    installed with the installer on each web server instead.

    The backup and staging folders hold the site's settings and keys. By default they are made beside
    the site folder, in the folder above it: that folder must not be one IIS serves (a site's or an
    application's own folder). The check fails when it is; give -BackupRoot a folder outside every
    web root then.

    When a web server fails at any step, it is put back from the backup just taken and started again,
    what happened is reported, and the script stops: the web servers after it are not started. The
    exit code is 0 only when every web server answers ok and none answers with another release than
    the expected one, 1 otherwise.

    The health address answers 200 with ok, and names its release in the JSON it returns for ?v=1 or in
    the X-Insights-Version header. A build that names no release is accepted with a warning,
    "version not reported (older build)", unless -ExpectedVersion was given on the command line; the
    summary then says so for that web server and does not claim the release for it.

.PARAMETER ComputerName
    The web servers, in the order to deploy them. One at a time, never two at once.

.PARAMETER SourcePath
    The published dashboard folder on this machine (the one holding CopilotInsights.dll).

.PARAMETER SitePath
    The site's folder on each web server, as a local path there. The same on all of them. It must hold
    CopilotInsights.dll already, unless -NewSite is given.

.PARAMETER NewSite
    Allow a site folder that is not there yet, or that holds nothing a deployment would remove. Never
    a folder with other files in it and no CopilotInsights.dll. The IIS site itself is not made here:
    the installer does that. Usually goes with -AllowUnhealthyStart.

.PARAMETER BackupRoot
    A folder on each web server for the backup and staging folders. Default: the folder above the site
    folder. It must exist, be on the web server's own drive, be outside the site folder and outside
    every folder IIS serves.

.PARAMETER AppPool
    The IIS application pool to stop before the files change and start after. Needs an account that is
    an administrator of the web server. Left out: app_offline.htm is put in the site folder instead,
    and removed afterwards.

.PARAMETER HealthUrl
    The health address, with {0} where the web server's name goes. Default http://{0}/healthz?v=1.
    For a site in a virtual directory: https://{0}/insights/healthz?v=1.

.PARAMETER AllowUnhealthyStart
    Deploy to a web server whose health address does not answer 200 and ok before the deployment: a
    site that is already down. Without it, that is a failed check.

.PARAMETER ExpectedVersion
    The release every web server must answer with. Default: Version in tools\upgrade-check.psd1 beside
    this script, when that file is there. Given here, a web server that names no release fails.

.PARAMETER Credential
    The account for the remote sessions. Left out: the account running the script.

.PARAMETER UseSSL
    WinRM over HTTPS (port 5986) rather than HTTP (port 5985).

.PARAMETER Port
    The WinRM port, when it is neither 5985 nor 5986.

.PARAMETER HealthTimeoutSeconds
    How long to wait for a web server to answer healthy after its files are in place. Default 120.

.PARAMETER KeepBackups
    How many backup folders to keep on each web server, the newest first. Default 2.

.PARAMETER CheckOnly
    Run the checks, print the table, and change nothing.

.PARAMETER SkipCertificateCheck
    Do not check the certificate of the health address. The health request only: never WinRM.

.PARAMETER ShowRequirements
    Print the ports and what WinRM needs on a web server, and exit.

.EXAMPLE
    .\tools\Deploy-CopilotWebFarm.ps1 -ShowRequirements

.EXAMPLE
    .\tools\Deploy-CopilotWebFarm.ps1 -ComputerName WEBSERVER1, WEBSERVER2, WEBSERVER3 -SourcePath D:\CopilotAudit\out\CopilotInsights -SitePath C:\inetpub\CopilotInsights -CheckOnly

.EXAMPLE
    .\tools\Deploy-CopilotWebFarm.ps1 -ComputerName WEBSERVER1, WEBSERVER2, WEBSERVER3 -SourcePath D:\CopilotAudit\out\CopilotInsights -SitePath C:\inetpub\CopilotInsights -AppPool CopilotInsights -BackupRoot D:\Backups

.EXAMPLE
    .\tools\Deploy-CopilotWebFarm.ps1 -ComputerName WEBSERVER1 -SourcePath D:\CopilotAudit\out\CopilotInsights -SitePath C:\inetpub\CopilotInsights -HealthUrl 'https://{0}/healthz?v=1' -UseSSL -WhatIf

    Shows what would be deployed after running the checks. With a single web server the address may
    also be given whole, without {0}: -HealthUrl https://WEBSERVER1/healthz?v=1.
#>
#Requires -Version 5.1
[CmdletBinding(SupportsShouldProcess)]
param(
    [string[]] $ComputerName,
    [string] $SourcePath,
    [string] $SitePath,
    [switch] $NewSite,
    [string] $BackupRoot,
    [string] $AppPool,
    [string] $HealthUrl = 'http://{0}/healthz?v=1',
    [switch] $AllowUnhealthyStart,
    [string] $ExpectedVersion,
    [pscredential] $Credential,
    [switch] $UseSSL,
    [ValidateRange(0, 65535)][int] $Port,
    [ValidateRange(5, 3600)][int] $HealthTimeoutSeconds = 120,
    [ValidateRange(0, 50)][int] $KeepBackups = 2,
    [switch] $CheckOnly,
    [switch] $SkipCertificateCheck,
    [switch] $ShowRequirements
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# Never overwritten and never deleted when they are in the site folder. A name is a file's name at any
# depth; "folder\*" is everything under a folder of that name at any depth, and the folder itself.
# Everything dashboard\Install-CopilotInsights.ps1 keeps is here (its $kept list; app_offline.htm is
# handled on its own), and the settings and keys this helper leaves to each web server.
$preserve = @('appsettings.json', 'appsettings.*.json', 'web.config', 'Invoke-InsightsPrecache.ps1', 'Grant-CopilotInsightsAccess.sql',
    'logs\*', 'keys\*', 'precache\*')

# ---- Plain functions: values in, values out ------------------------------------------------------

function Get-WinRmPort {
    param([bool] $UseSSL, [int] $Port)
    if ($Port -gt 0) { return $Port }
    if ($UseSSL) { return 5986 }
    return 5985
}

function Get-ExpectedVersion {
    # The release named in the upgrade check's list, or nothing when the file is not there.
    param([string] $ListPath)
    if (-not $ListPath -or -not (Test-Path -LiteralPath $ListPath)) { return '' }
    $list = Import-PowerShellDataFile -LiteralPath $ListPath
    if ($list.ContainsKey('Version')) { return [string] $list['Version'] }
    return ''
}

function Read-HealthBody {
    # The health address's body as a status and a release. Plain text (ok, Healthy) or JSON with a
    # status and, from newer builds, a version.
    param([string] $Body)
    $text = ([string] $Body).Trim()
    $status = $text
    $version = $null
    if ($text.StartsWith('{')) {
        $status = 'not understood'
        try {
            $o = ConvertFrom-Json -InputObject $text -ErrorAction Stop
            if ($o -is [System.Management.Automation.PSCustomObject]) {
                $s = $o.PSObject.Properties['status']
                $status = if ($s -and $null -ne $s.Value) { [string] $s.Value } else { 'no status' }
                $v = $o.PSObject.Properties['version']
                if ($v -and $null -ne $v.Value -and ([string] $v.Value).Trim()) { $version = ([string] $v.Value).Trim() }
            }
        }
        catch { $status = 'not understood' }
    }
    elseif (-not $text) { $status = 'empty' }
    elseif ($text.Length -gt 60) { $status = 'not understood' }
    [pscustomobject]@{
        Healthy = ($status -in 'ok', 'Healthy')
        Status  = $status
        Version = $version
    }
}

function Test-HealthAnswer {
    # One answer from the health address, judged. Level is OK, WARN (healthy, release not named) or FAIL.
    param(
        [int] $StatusCode,
        [string] $Body,
        [string] $HeaderVersion,
        [string] $ExpectedVersion,
        [bool] $RequireVersion,
        [string] $ErrorText
    )
    $out = [pscustomobject]@{ Ok = $false; Level = 'FAIL'; Version = ''; Detail = '' }
    if ($StatusCode -eq 0) {
        $out.Detail = 'no answer' + $(if ($ErrorText) { ": $ErrorText" } else { '' })
        return $out
    }
    $read = Read-HealthBody $Body
    $version = $read.Version
    if (-not $version -and $HeaderVersion -and $HeaderVersion.Trim()) { $version = $HeaderVersion.Trim() }
    if ($version) { $out.Version = $version }
    if ($StatusCode -ne 200) { $out.Detail = "answered $StatusCode ($($read.Status))"; return $out }
    if (-not $read.Healthy) { $out.Detail = "answered 200 but not ok ($($read.Status))"; return $out }
    if (-not $version) {
        $out.Version = 'not reported'
        if ($RequireVersion) {
            $out.Detail = "ok, but version not reported (older build); -ExpectedVersion $ExpectedVersion was asked for"
            return $out
        }
        $out.Ok = $true; $out.Level = 'WARN'; $out.Detail = 'ok; version not reported (older build)'
        return $out
    }
    if ($ExpectedVersion -and $version -ne $ExpectedVersion) {
        $out.Detail = "ok, but on version $version, not $ExpectedVersion"
        return $out
    }
    $out.Ok = $true; $out.Level = 'OK'; $out.Detail = "ok; version $version"
    $out
}

function Get-HealthStartCheck {
    # The health answer before anything is deployed, as a check: anything but 200 and ok fails (a 404
    # from a host-name binding, a certificate that is refused, a site that is down), unless allowed.
    param([hashtable] $Answer, [bool] $AllowUnhealthyStart)
    $now = Test-HealthAnswer -StatusCode $Answer.StatusCode -Body $Answer.Body -HeaderVersion $Answer.HeaderVersion -ExpectedVersion '' -RequireVersion $false -ErrorText $Answer.Error
    if ($now.Ok) { return [pscustomobject]@{ Result = 'OK'; Detail = $now.Detail } }
    if ($AllowUnhealthyStart) { return [pscustomobject]@{ Result = 'WARN'; Detail = "$($now.Detail). Allowed by -AllowUnhealthyStart." } }
    [pscustomobject]@{ Result = 'FAIL'; Detail = "$($now.Detail). The address must answer 200 and ok before a deployment, or its result could not be told; for a site that is already down give -AllowUnhealthyStart." }
}

function Test-PreservedPath {
    # Kept whole in its body: the same text is sent to each web server and run there.
    param([string] $RelativePath, [string[]] $Preserve)
    $parts = @(([string] $RelativePath).Replace('/', '\').Trim('\') -split '\\')
    $leaf = $parts[$parts.Count - 1]
    foreach ($p in $Preserve) {
        if ($p.EndsWith('\*')) {
            $folder = $p.Substring(0, $p.Length - 2)
            for ($i = 0; $i -lt $parts.Count - 1; $i++) { if ($parts[$i] -ieq $folder) { return $true } }
        }
        elseif ($leaf -like $p) { return $true }
    }
    return $false
}

function Get-PreservedFile {
    # Of these paths (relative to the site folder), the ones a deployment leaves alone.
    param([string[]] $RelativePath, [string[]] $Preserve = $script:preserve)
    foreach ($r in @($RelativePath)) { if ($r -and (Test-PreservedPath -RelativePath $r -Preserve $Preserve)) { $r } }
}

function Test-PathInside {
    # Kept whole in its body: sent to each web server too. Whether $Path is $Root or under it.
    param([string] $Path, [string] $Root)
    if (-not $Path -or -not $Root) { return $false }
    $p = $Path.Replace('/', '\').TrimEnd('\') + '\'
    $r = $Root.Replace('/', '\').TrimEnd('\') + '\'
    return $p.StartsWith($r, [System.StringComparison]::OrdinalIgnoreCase)
}

function Get-BackupToRemove {
    # Kept whole in its body: sent to each web server too. Of these folder names, the backups to delete:
    # only names that are exactly <site>.backup-<yyyyMMdd-HHmmss>Z (UTC, so they sort by age whatever
    # the clock change), less the newest $Keep.
    param([string[]] $Name, [string] $SiteName, [int] $Keep)
    $pattern = '^' + [regex]::Escape($SiteName) + '\.backup-\d{8}-\d{6}Z$'
    $backups = @(@($Name) | Where-Object { $_ -and $_ -match $pattern } | Sort-Object -Descending)
    if ($Keep -lt 0) { $Keep = 0 }
    for ($i = $Keep; $i -lt $backups.Count; $i++) { $backups[$i] }
}

function Get-DeployPlan {
    # One entry per web server, in the order given: where it is reached and which folders are used.
    param(
        [string[]] $ComputerName,
        [string] $SitePath,
        [string] $BackupRoot,
        [string] $AppPool,
        [string] $HealthUrl,
        [bool] $UseSSL,
        [int] $Port
    )
    $names = @(@($ComputerName) | ForEach-Object { ([string] $_).Trim() } | Where-Object { $_ })
    if ($names.Count -eq 0) { throw 'Give -ComputerName: the web servers, in the order to deploy them.' }
    $twice = @($names | Group-Object | Where-Object { $_.Count -gt 1 } | ForEach-Object { $_.Name })
    if ($twice.Count) { throw "-ComputerName names a web server twice: $($twice -join ', ')." }
    $site = ([string] $SitePath).Trim()
    $root = ([string] $BackupRoot).Trim()
    $siteName = ''
    $prefix = ''
    if ($site) {
        $site = $site.TrimEnd('\')
        if ($site -notmatch '^[A-Za-z]:\\[^\\]') {
            throw "-SitePath must be a folder on the web server's own drive, such as C:\inetpub\CopilotInsights, and not a drive's root or a network path: $SitePath"
        }
        $at = $site.LastIndexOf('\')
        $siteName = $site.Substring($at + 1)
        if (-not $root) { $root = $site.Substring(0, $at) }
        if ($root -notmatch '^[A-Za-z]:(\\|$)') { throw "-BackupRoot must be a folder on the web server's own drive, not a network or relative path: $BackupRoot" }
        $root = $root.TrimEnd('\')
        if (Test-PathInside -Path $root -Root $site) { throw "-BackupRoot must be outside the site folder, where a deployment would remove it and IIS would serve it: $BackupRoot" }
        $prefix = "$root\$siteName"
        if ($root.Length -eq 2) { $root = "$root\" }
    }
    elseif ($root) { throw '-BackupRoot needs -SitePath.' }
    if ($names.Count -gt 1 -and $HealthUrl -notmatch '\{0\}') {
        throw '-HealthUrl needs {0} where the web server''s name goes, so that each web server is asked and not a load balancer.'
    }
    $winRmPort = Get-WinRmPort -UseSSL $UseSSL -Port $Port
    $order = 0
    foreach ($n in $names) {
        $order++
        $url = $HealthUrl -f $n
        $uri = $null
        if (-not [uri]::TryCreate($url, [System.UriKind]::Absolute, [ref] $uri) -or $uri.Scheme -notin 'http', 'https') {
            throw "-HealthUrl must be an http or https address: $url"
        }
        [pscustomobject]@{
            Order        = $order
            ComputerName = $n
            WinRmPort    = $winRmPort
            HealthUrl    = $url
            HealthHost   = $uri.Host
            HealthPort   = $uri.Port
            SitePath     = $site
            SiteName     = $siteName
            BackupRoot   = $root
            # The backup and staging folders are this plus .backup-<stamp>Z and .staging-<stamp>Z,
            # named on the web server when they are made.
            WorkPrefix   = $prefix
            AppPool      = [string] $AppPool
            Offline      = $(if ($AppPool) { "stop application pool $AppPool" } else { 'app_offline.htm' })
        }
    }
}

function Get-SiteFolderCheck {
    # Whether the site folder may be deployed into: the dashboard's own, or with -NewSite one that is
    # not there or holds nothing a deployment would remove. Never another folder.
    param([hashtable] $Facts, [string] $SitePath, [bool] $NewSite)
    $result = 'FAIL'
    if ($Facts.HasDll) { $result = 'OK'; $detail = "$SitePath holds the dashboard." }
    elseif (-not $Facts.SiteExists) {
        if ($NewSite) { $result = 'OK'; $detail = "$SitePath is not there yet: it will be made (-NewSite)." }
        else { $detail = "Not there: $SitePath. For a new site give -NewSite." }
    }
    elseif ($Facts.OtherFile) {
        $detail = "No CopilotInsights.dll in $SitePath, and it holds files a deployment would remove ($($Facts.OtherFile), for one): not the dashboard's folder."
    }
    elseif ($NewSite) { $result = 'OK'; $detail = "$SitePath holds nothing a deployment would remove: a new site (-NewSite)." }
    else { $detail = "No CopilotInsights.dll in ${SitePath}: not the dashboard's folder. For a new, empty site folder give -NewSite." }
    [pscustomobject]@{ Result = $result; Detail = $detail }
}

function Get-BuildVersionCheck {
    # Whether the build in the source folder is the expected release, read from the program file
    # without loading it. Its file version is not the release, so the text is looked for: a build
    # that reports a release holds the header's name, and the release as the program would send it.
    # The file says nothing certain beyond that, so nothing more is claimed.
    param([string] $DllPath, [string] $ExpectedVersion, [bool] $RequireVersion)
    if (-not $ExpectedVersion) { return [pscustomobject]@{ State = 'Unknown'; Result = 'WARN'; Detail = 'Not checked: there is no expected release to look for.' } }
    $bytes = [System.IO.File]::ReadAllBytes($DllPath)
    $reports = $false
    $named = $false
    # A text in the program is stored two bytes a character, from an even or an odd place in the file.
    foreach ($start in 0, 1) {
        if ($bytes.Length -le $start) { continue }
        $text = [System.Text.Encoding]::Unicode.GetString($bytes, $start, $bytes.Length - $start)
        if ($text.Contains('X-Insights-Version')) { $reports = $true }
        if ($text.Contains($ExpectedVersion)) { $named = $true }
    }
    if ($reports -and $named) { return [pscustomobject]@{ State = 'Match'; Result = 'OK'; Detail = "The build names release $ExpectedVersion." } }
    if ($reports) {
        return [pscustomobject]@{ State = 'Other'; Result = 'FAIL'; Detail = "The build reports its release, and it is not ${ExpectedVersion}: an older or newer build is in the source folder. Build again, or give -ExpectedVersion the release that was built." }
    }
    if ($RequireVersion) {
        return [pscustomobject]@{ State = 'Unreported'; Result = 'FAIL'; Detail = "The build reports no release (older build), so it is not ${ExpectedVersion}, which -ExpectedVersion asked for." }
    }
    [pscustomobject]@{ State = 'Unreported'; Result = 'WARN'; Detail = "The build reports no release (older build): whether it is $ExpectedVersion cannot be told, before or after the deployment." }
}

function Get-DeploySummary {
    # The summary table's rows, the last line and the exit code. A web server that did not report its
    # version is said to be so, and the release is not claimed for it.
    param([object[]] $Result, [string] $ExpectedVersion, [bool] $DryRun)
    $all = @($Result)
    $rows = @($all | ForEach-Object {
            [pscustomobject]@{
                Computer = $_.Computer
                Result   = $_.Result
                Version  = $(if ($_.Version -eq 'not reported') { 'version not reported' } elseif ($_.Version) { $_.Version } else { '-' })
                Seconds  = $_.Seconds
            }
        })
    $notOk = @($all | Where-Object { $_.Result -ne 'OK' })
    $silent = @($all | Where-Object { $_.Result -eq 'OK' -and $_.Version -eq 'not reported' })
    if ($notOk.Count -eq 0 -and $silent.Count -eq 0) {
        $text = "All $($all.Count) web server(s) answer ok" + $(if ($ExpectedVersion) { " on release $ExpectedVersion." } else { '.' })
        return [pscustomobject]@{ Rows = $rows; Text = $text; ExitCode = 0; Level = 'OK' }
    }
    if ($notOk.Count -eq 0) {
        $text = "All $($all.Count) web server(s) answer ok. Version not reported by $($silent.Count) of them ($(@($silent | ForEach-Object { $_.Computer }) -join ', ')): an older build, so which release they run is not confirmed."
        return [pscustomobject]@{ Rows = $rows; Text = $text; ExitCode = 0; Level = 'WARN' }
    }
    if ($DryRun -and @($notOk | Where-Object { $_.Result -ne 'skipped' }).Count -eq 0) {
        return [pscustomobject]@{ Rows = $rows; Text = '-WhatIf: the checks passed and nothing was deployed.'; ExitCode = 0; Level = 'WARN' }
    }
    $text = "$($notOk.Count) of $($all.Count) web server(s) are not on the new release. The deployment stopped at the first failure."
    [pscustomobject]@{ Rows = $rows; Text = $text; ExitCode = 1; Level = 'FAIL' }
}

function Get-WinRmGuidance {
    # What a web server needs for this script to reach it. Printed, never done.
    param([int] $WinRmPort = 5985, [bool] $UseSSL)
    $custom = $WinRmPort -notin 5985, 5986
    $httpPort = if ($UseSSL) { 5985 } else { $WinRmPort }
    $httpsPort = if ($UseSSL) { $WinRmPort } else { 5986 }
    $test = '  Test-WSMan -ComputerName WEBSERVER1' + $(if ($UseSSL) { ' -UseSSL' } else { '' }) + $(if ($custom) { " -Port $WinRmPort" } else { '' })
    @(
        '== How to set up WinRM =='
        'This script changes no WinRM or firewall setting on any machine. An administrator of each web'
        'server does, once.'
        ''
        'Ports, from the job server to each web server:'
        '  TCP 5985   WinRM over HTTP (the default; Kerberos still encrypts what is sent).'
        '  TCP 5986   WinRM over HTTPS (-UseSSL).'
        '  TCP 80 or 443, or the port in -HealthUrl, for the health address.'
        "  This run uses WinRM port $WinRmPort" + $(if ($UseSSL) { ' over HTTPS (-UseSSL).' } else { ' over HTTP.' })
        ''
        'What must be true on each web server:'
        '  - The Windows Remote Management (WinRM) service is running.'
        '  - It has a listener: HTTP on 5985, or HTTPS on 5986. An HTTPS listener needs a server'
        '    certificate issued to the web server''s name.'
        '  - The firewall lets the job server reach that port.'
        '  - The account that deploys is in the web server''s local Administrators group or its Remote'
        '    Management Users group, and may write to the site folder and to the backup folder (the'
        '    folder above the site folder, or -BackupRoot). With -AppPool it must be an administrator:'
        '    stopping an application pool needs one.'
        '  - The job server and the web server are in the same domain, or in domains that trust each'
        '    other. Nothing more is needed: no CredSSP and no delegation, as nothing is read from a'
        '    third machine.'
        '  - The backup folder is not inside a folder IIS serves: the backups hold the site''s settings'
        '    and keys. The default is the folder above the site folder; give -BackupRoot another when'
        '    that one is a web root.'
        ''
        'Commands, run ON THE WEB SERVER in an elevated PowerShell.'
        ''
        'WinRM over HTTP:'
        '  Enable-PSRemoting -Force'
        '  # Enable-PSRemoting makes the listener and its own firewall rule (WINRM-HTTP-In-TCP). When that'
        '  # rule already lets the job server in, nothing more is needed. When it does not, add a NEW rule'
        '  # for the job server alone:'
        "  New-NetFirewallRule -DisplayName 'WinRM HTTP from the job server' -Direction Inbound -Protocol TCP -LocalPort $httpPort -RemoteAddress <JobServerIP> -Action Allow"
        '  # WARNING: do not narrow the built-in rule to the job server (Set-NetFirewallRule on'
        '  # WINRM-HTTP-In-TCP). Monitoring, patching and management tools reach this server through the'
        '  # same rule, and would be cut off.'
        ''
        'WinRM over HTTPS (-UseSSL):'
        '  Enable-PSRemoting -Force'
        "  New-Item -Path WSMan:\localhost\Listener -Transport HTTPS -Address * -CertificateThumbPrint <Thumbprint> -Force" + $(if ($UseSSL -and $custom) { " -Port $WinRmPort" } else { '' })
        "  New-NetFirewallRule -DisplayName 'WinRM HTTPS from the job server' -Direction Inbound -Protocol TCP -LocalPort $httpsPort -RemoteAddress <JobServerIP> -Action Allow"
        '  # Enable-PSRemoting also opens 5985 (HTTP). When nothing on this server should use WinRM over'
        '  # HTTP, and only then (the same warning applies), turn its rule off:'
        '  #   Disable-NetFirewallRule -Name ''WINRM-HTTP-In-TCP'''
        ''
        'Either way:'
        '  # The account that deploys, when it is not an administrator there:'
        '  Add-LocalGroupMember -Group ''Remote Management Users'' -Member ''<DOMAIN>\<DeployAccount>'''
        '  # See what is listening:'
        '  winrm enumerate winrm/config/listener'
        ''
        'Then, from the job server:'
        "  Test-NetConnection WEBSERVER1 -Port $WinRmPort"
        $test
    )
}

# ---- What runs on a web server, through the session. Each stands alone: nothing from this script is
# ---- defined there. Written for Windows PowerShell 5.1, which is what a web server answers with. ----

$RemoteFacts = {
    # Reads only. $AskIis: also ask IIS which folders it serves (the checks do; the deployment's own
    # last look at the site folder does not).
    param([string] $SitePath, [string] $AppPool, [string] $BackupRoot, [string[]] $Preserve, [string] $TestDefinition, [string] $InsideDefinition, [bool] $AskIis)
    Set-Item -Path function:Test-PreservedPath -Value ([scriptblock]::Create($TestDefinition))
    Set-Item -Path function:Test-PathInside -Value ([scriptblock]::Create($InsideDefinition))
    function Get-Free([string] $Path) {
        try { [long] (New-Object System.IO.DriveInfo ([System.IO.Path]::GetPathRoot($Path))).AvailableFreeSpace } catch { [long] -1 }
    }
    $facts = @{
        SiteExists = $false; HasDll = $false; OtherFile = ''; FreeBytes = [long] -1; BackupFreeBytes = [long] -1; SameDrive = $true
        BackupRootExists = $false; IsAdmin = $false; PoolExists = $false; PoolError = ''; ServedChecked = $false; ServedBy = ''; ServedError = ''
    }
    $facts.SiteExists = Test-Path -LiteralPath $SitePath -PathType Container
    if ($facts.SiteExists) {
        $facts.HasDll = Test-Path -LiteralPath (Join-Path $SitePath 'CopilotInsights.dll') -PathType Leaf
        if (-not $facts.HasDll) {
            # The first file a deployment would remove, if there is one: enough to refuse the folder.
            $site = (Get-Item -LiteralPath $SitePath).FullName.TrimEnd('\', '/')
            $other = Get-ChildItem -LiteralPath $site -Recurse -File -Force -ErrorAction SilentlyContinue |
                Where-Object { $rel = $_.FullName.Substring($site.Length + 1); $rel -ine 'app_offline.htm' -and -not (Test-PreservedPath -RelativePath $rel -Preserve $Preserve) } |
                Select-Object -First 1
            if ($other) { $facts.OtherFile = $other.FullName.Substring($site.Length + 1) }
        }
    }
    $facts.BackupRootExists = Test-Path -LiteralPath $BackupRoot -PathType Container
    $facts.FreeBytes = Get-Free $SitePath
    $facts.BackupFreeBytes = Get-Free $BackupRoot
    $facts.SameDrive = [System.IO.Path]::GetPathRoot($SitePath) -ieq [System.IO.Path]::GetPathRoot($BackupRoot)
    try {
        $who = New-Object System.Security.Principal.WindowsPrincipal ([System.Security.Principal.WindowsIdentity]::GetCurrent())
        $facts.IsAdmin = $who.IsInRole([System.Security.Principal.WindowsBuiltInRole]::Administrator)
    }
    catch { $facts.IsAdmin = $false }
    if ($AppPool) {
        try {
            Import-Module WebAdministration -ErrorAction Stop
            $facts.PoolExists = Test-Path -LiteralPath "IIS:\AppPools\$AppPool"
        }
        catch { $facts.PoolError = $_.Exception.Message }
    }
    if ($AskIis) {
        try {
            Import-Module WebAdministration -ErrorAction Stop
            $served = New-Object System.Collections.Generic.List[object]
            foreach ($s in @(Get-Website)) { $served.Add(@("site $($s.Name)", [string] $s.physicalPath)) }
            foreach ($a in @(Get-WebApplication)) { $served.Add(@("application $($a.path)", [string] $a.PhysicalPath)) }
            foreach ($v in @(Get-WebVirtualDirectory)) { $served.Add(@("virtual directory $($v.path)", [string] $v.physicalPath)) }
            $facts.ServedChecked = $true
            foreach ($x in $served) {
                $path = [System.Environment]::ExpandEnvironmentVariables($x[1])
                if ($path -and (Test-PathInside -Path $BackupRoot -Root $path)) { $facts.ServedBy = "$($x[0]), $path"; break }
            }
        }
        catch { $facts.ServedError = $_.Exception.Message }
    }
    $facts
}

$RemoteEnsureFolder = {
    # A new site's folder. Nothing when it is there.
    param([string] $Path)
    $ErrorActionPreference = 'Stop'
    if (-not (Test-Path -LiteralPath $Path -PathType Container)) { [void] (New-Item -ItemType Directory -Path $Path) }
}

$RemoteNewWorkFolder = {
    # Makes <prefix>.<kind>-<yyyyMMdd-HHmmss>Z, by the web server's clock in UTC, and returns its path.
    # Never a folder that is already there: it waits for the next second instead, so what this run
    # removes again is only ever what this run made.
    param([string] $Prefix, [string] $Kind)
    $ErrorActionPreference = 'Stop'
    for ($try = 0; $try -lt 10; $try++) {
        $path = '{0}.{1}-{2}Z' -f $Prefix, $Kind, [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss')
        if (-not (Test-Path -LiteralPath $path)) {
            [void] (New-Item -ItemType Directory -Path $path)
            return $path
        }
        Start-Sleep -Milliseconds 1100
    }
    throw "No free name for a $Kind folder at $Prefix."
}

$RemoteBackup = {
    # Into a folder this run has just made, empty.
    param([string] $SitePath, [string] $BackupPath)
    $ErrorActionPreference = 'Stop'
    $root = (Get-Item -LiteralPath $SitePath).FullName.TrimEnd('\', '/')
    $count = 0
    foreach ($f in @(Get-ChildItem -LiteralPath $root -Recurse -File -Force)) {
        $rel = $f.FullName.Substring($root.Length + 1)
        $parts = @($rel -split '[\\/]')
        $log = $false
        for ($i = 0; $i -lt $parts.Count - 1; $i++) { if ($parts[$i] -ieq 'logs') { $log = $true } }
        if ($log) { continue }
        $to = Join-Path $BackupPath $rel
        $dir = Split-Path -Parent $to
        if (-not (Test-Path -LiteralPath $dir)) { [void] (New-Item -ItemType Directory -Path $dir -Force) }
        [System.IO.File]::Copy($f.FullName, $to, $true)
        $count++
    }
    $count
}

$RemoteOffline = {
    # $Take true: stop serving. False: serve again.
    param([string] $SitePath, [string] $AppPool, [bool] $Take, [int] $SettleSeconds)
    $ErrorActionPreference = 'Stop'
    if ($AppPool) {
        Import-Module WebAdministration -ErrorAction Stop
        $want = if ($Take) { 'Stopped' } else { 'Started' }
        for ($i = 0; $i -lt 60; $i++) {
            $state = [string] (Get-WebAppPoolState -Name $AppPool).Value
            if ($state -eq $want) { break }
            if ($Take -and $state -eq 'Started') { Stop-WebAppPool -Name $AppPool }
            if (-not $Take -and $state -eq 'Stopped') { Start-WebAppPool -Name $AppPool }
            Start-Sleep -Seconds 1
        }
        $state = [string] (Get-WebAppPoolState -Name $AppPool).Value
        if ($state -ne $want) { throw "Application pool $AppPool is $state, not $want, after a minute." }
        return "application pool $AppPool $($want.ToLower())"
    }
    $file = Join-Path $SitePath 'app_offline.htm'
    if ($Take) {
        [System.IO.File]::WriteAllText($file, '<html><body><p>This site is being updated. Try again in a few minutes.</p></body></html>')
        # The site lets go of its files a moment after it sees the file.
        if ($SettleSeconds -gt 0) { Start-Sleep -Seconds $SettleSeconds }
        return 'app_offline.htm in place'
    }
    if (Test-Path -LiteralPath $file) { Remove-Item -LiteralPath $file -Force }
    'app_offline.htm removed'
}

$RemoteFileCount = {
    param([string] $Path)
    @(Get-ChildItem -LiteralPath $Path -Recurse -File -Force).Count
}

$RemoteSwap = {
    # Makes the site folder hold what $FromPath holds (the staging folder, or a backup when putting a
    # web server back), leaving the preserved files and folders as they are.
    param([string] $SitePath, [string] $FromPath, [string[]] $Preserve, [string] $TestDefinition)
    $ErrorActionPreference = 'Stop'
    Set-Item -Path function:Test-PreservedPath -Value ([scriptblock]::Create($TestDefinition))
    function Invoke-Patiently([scriptblock] $Action) {
        # A file the site has just let go of can stay locked for a few seconds.
        for ($try = 1; ; $try++) {
            try { & $Action; return }
            catch { if ($try -ge 8) { throw } else { Start-Sleep -Seconds 2 } }
        }
    }
    $site = (Get-Item -LiteralPath $SitePath).FullName.TrimEnd('\', '/')
    $from = (Get-Item -LiteralPath $FromPath).FullName.TrimEnd('\', '/')
    $done = @{ Removed = 0; Copied = 0; Kept = 0 }
    foreach ($f in @(Get-ChildItem -LiteralPath $site -Recurse -File -Force)) {
        $rel = $f.FullName.Substring($site.Length + 1)
        if ($rel -ieq 'app_offline.htm') { continue }
        if (Test-PreservedPath -RelativePath $rel -Preserve $Preserve) { continue }
        $path = $f.FullName
        Invoke-Patiently { [System.IO.File]::SetAttributes($path, 'Normal'); [System.IO.File]::Delete($path) }
        $done.Removed++
    }
    foreach ($f in @(Get-ChildItem -LiteralPath $from -Recurse -File -Force)) {
        $rel = $f.FullName.Substring($from.Length + 1)
        if ($rel -ieq 'app_offline.htm') { continue }
        $to = Join-Path $site $rel
        if ((Test-PreservedPath -RelativePath $rel -Preserve $Preserve) -and (Test-Path -LiteralPath $to)) { $done.Kept++; continue }
        $dir = Split-Path -Parent $to
        if (-not (Test-Path -LiteralPath $dir)) { [void] (New-Item -ItemType Directory -Path $dir -Force) }
        $source = $f.FullName
        Invoke-Patiently { [System.IO.File]::Copy($source, $to, $true) }
        $done.Copied++
    }
    # Folders the new build no longer has, deepest first. Never a preserved folder (logs, keys,
    # precache) or one inside it, empty or not.
    $folders = @(Get-ChildItem -LiteralPath $site -Recurse -Directory -Force | Sort-Object { $_.FullName.Length } -Descending)
    foreach ($d in $folders) {
        $rel = $d.FullName.Substring($site.Length + 1)
        if (Test-PreservedPath -RelativePath (Join-Path $rel 'x') -Preserve $Preserve) { continue }
        if (@(Get-ChildItem -LiteralPath $d.FullName -Force).Count -eq 0) { Remove-Item -LiteralPath $d.FullName -Force }
    }
    $done
}

$RemoteRemoveFolder = {
    # Only a staging or backup folder of this site: <prefix>.staging-... or <prefix>.backup-...
    param([string] $Path, [string] $Prefix)
    $ErrorActionPreference = 'Stop'
    $mine = $Path.StartsWith("$Prefix.staging-", [System.StringComparison]::OrdinalIgnoreCase) -or
            $Path.StartsWith("$Prefix.backup-", [System.StringComparison]::OrdinalIgnoreCase)
    if (-not $mine) { throw "Not a staging or backup folder of ${Prefix}: $Path" }
    if (Test-Path -LiteralPath $Path) { Remove-Item -LiteralPath $Path -Recurse -Force }
}

$RemotePrune = {
    param([string] $BackupRoot, [string] $SiteName, [int] $Keep, [string] $PickDefinition)
    $ErrorActionPreference = 'Stop'
    Set-Item -Path function:Get-BackupToRemove -Value ([scriptblock]::Create($PickDefinition))
    $names = @(Get-ChildItem -LiteralPath $BackupRoot -Directory -Force | ForEach-Object { $_.Name })
    $gone = @(Get-BackupToRemove -Name $names -SiteName $SiteName -Keep $Keep)
    foreach ($n in $gone) { Remove-Item -LiteralPath (Join-Path $BackupRoot $n) -Recurse -Force }
    $gone
}

# ---- Reaching a web server -----------------------------------------------------------------------

function Test-TcpPort {
    param([string] $HostName, [int] $Port, [int] $TimeoutMilliseconds = 5000)
    if (Get-Command -Name Test-NetConnection -ErrorAction SilentlyContinue) {
        $ProgressPreference = 'SilentlyContinue'
        try {
            return [bool] (Test-NetConnection -ComputerName $HostName -Port $Port -InformationLevel Quiet -WarningAction SilentlyContinue -ErrorAction Stop)
        }
        catch { Write-Verbose "Test-NetConnection could not be used: $($_.Exception.Message)" }
    }
    $client = New-Object System.Net.Sockets.TcpClient
    try {
        $wait = $client.BeginConnect($HostName, $Port, $null, $null)
        if (-not $wait.AsyncWaitHandle.WaitOne($TimeoutMilliseconds)) { return $false }
        $client.EndConnect($wait)
        return [bool] $client.Connected
    }
    catch { return $false }
    finally { $client.Close() }
}

function Get-HealthAnswer {
    # One request to the health address: the status code (0: no answer, a refused certificate among
    # the reasons), the body and the version header.
    param([string] $Url, [bool] $SkipCertificateCheck, [int] $TimeoutSeconds = 10)
    $answer = @{ StatusCode = 0; Body = ''; HeaderVersion = ''; Error = '' }
    $ProgressPreference = 'SilentlyContinue'
    $ask = @{ Uri = $Url; UseBasicParsing = $true; TimeoutSec = $TimeoutSeconds; ErrorAction = 'Stop' }
    $modern = $PSVersionTable.PSVersion.Major -ge 7
    # Windows PowerShell keeps both of these for the whole process: each is put back after the request.
    $protocolBefore = $null; $protocolSet = $false
    $callbackBefore = $null; $callbackSet = $false
    try {
        if ($modern) {
            $ask['SkipHttpErrorCheck'] = $true
            if ($SkipCertificateCheck) { $ask['SkipCertificateCheck'] = $true }
        }
        else {
            $protocolBefore = [System.Net.ServicePointManager]::SecurityProtocol
            [System.Net.ServicePointManager]::SecurityProtocol = $protocolBefore -bor [System.Net.SecurityProtocolType]::Tls12
            $protocolSet = $true
            if ($SkipCertificateCheck) {
                if (-not ('CopilotDeployAnyCertificate' -as [type])) {
                    Add-Type -TypeDefinition 'public static class CopilotDeployAnyCertificate { public static bool Accept(object sender, System.Security.Cryptography.X509Certificates.X509Certificate certificate, System.Security.Cryptography.X509Certificates.X509Chain chain, System.Net.Security.SslPolicyErrors errors) { return true; } }'
                }
                $callbackBefore = [System.Net.ServicePointManager]::ServerCertificateValidationCallback
                [System.Net.ServicePointManager]::ServerCertificateValidationCallback =
                    [System.Delegate]::CreateDelegate([System.Net.Security.RemoteCertificateValidationCallback], ('CopilotDeployAnyCertificate' -as [type]).GetMethod('Accept'))
                $callbackSet = $true
            }
        }
        $r = Invoke-WebRequest @ask
        $answer.StatusCode = [int] $r.StatusCode
        $answer.Body = if ($r.Content -is [byte[]]) { [System.Text.Encoding]::UTF8.GetString($r.Content) } else { [string] $r.Content }
        if ($r.Headers -and $r.Headers.ContainsKey('X-Insights-Version')) { $answer.HeaderVersion = [string] (@($r.Headers['X-Insights-Version'])[0]) }
    }
    catch {
        # Windows PowerShell throws on 503: the status is on the exception's response.
        $response = if ($_.Exception.PSObject.Properties['Response']) { $_.Exception.Response } else { $null }
        if ($response) { $answer.StatusCode = [int] $response.StatusCode }
        $answer.Error = $_.Exception.Message
    }
    finally {
        if ($callbackSet) { [System.Net.ServicePointManager]::ServerCertificateValidationCallback = $callbackBefore }
        if ($protocolSet) { [System.Net.ServicePointManager]::SecurityProtocol = $protocolBefore }
    }
    $answer
}

function New-WinRmTransport {
    # How a web server is reached. The steps below go through this, so a test can stand in for it with
    # folders on one machine. Each entry is called with the transport first.
    param([pscredential] $Credential, [bool] $UseSSL, [int] $Port, [bool] $SkipCertificateCheck)
    @{
        Credential           = $Credential
        UseSSL               = $UseSSL
        Port                 = $Port
        SkipCertificateCheck = $SkipCertificateCheck
        PollSeconds          = 3
        SettleSeconds        = 5
        Open                 = {
            param($Transport, $Node)
            $with = @{ ComputerName = $Node.ComputerName; ErrorAction = 'Stop' }
            if ($Transport.Credential) { $with['Credential'] = $Transport.Credential }
            if ($Transport.UseSSL) { $with['UseSSL'] = $true }
            if ($Transport.Port -gt 0) { $with['Port'] = $Transport.Port }
            New-PSSession @with
        }
        Run                  = {
            param($Transport, $Handle, [scriptblock] $Block, [object[]] $Arguments)
            Invoke-Command -Session $Handle -ScriptBlock $Block -ArgumentList $Arguments -ErrorAction Stop
        }
        Copy                 = {
            param($Transport, $Handle, [string] $Source, [string] $Destination)
            Copy-Item -Path (Join-Path $Source '*') -Destination $Destination -ToSession $Handle -Recurse -Force -WhatIf:$false -Confirm:$false -ErrorAction Stop
        }
        Close                = {
            param($Transport, $Handle)
            if ($Handle) { Remove-PSSession -Session $Handle -WhatIf:$false -Confirm:$false -ErrorAction SilentlyContinue }
        }
        Health               = {
            param($Transport, [string] $Url)
            Get-HealthAnswer -Url $Url -SkipCertificateCheck $Transport.SkipCertificateCheck
        }
    }
}

function Wait-NodeHealthy {
    # Asks the health address until it is healthy on the expected release, or the time is up.
    param([string] $Url, [string] $ExpectedVersion, [bool] $RequireVersion, [int] $TimeoutSeconds, [hashtable] $Transport)
    $until = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    $last = $null
    do {
        $a = & $Transport.Health $Transport $Url
        $last = Test-HealthAnswer -StatusCode $a.StatusCode -Body $a.Body -HeaderVersion $a.HeaderVersion -ExpectedVersion $ExpectedVersion -RequireVersion $RequireVersion -ErrorText $a.Error
        if ($last.Ok) { return $last }
        if ([DateTime]::UtcNow -ge $until) { break }
        Start-Sleep -Seconds ([Math]::Max(1, [int] $Transport.PollSeconds))
    } while ($true)
    $last.Detail = "$($last.Detail) (after $TimeoutSeconds s)"
    $last
}

function New-CheckRow([string] $Computer, [string] $Check, [string] $Result, [string] $Detail) {
    [pscustomobject]@{ Computer = $Computer; Check = $Check; Result = $Result; Detail = $Detail }
}

function Format-Size([long] $Bytes) { '{0:N0} MB' -f [Math]::Ceiling($Bytes / 1MB) }

function Get-NodeFolderCheck {
    # The rows about a web server's folders, from what it said of itself. Values in, rows out.
    param($Node, [hashtable] $Facts, [long] $SourceBytes = -1, [bool] $NewSite)
    $c = $Node.ComputerName
    $site = Get-SiteFolderCheck -Facts $Facts -SitePath $Node.SitePath -NewSite $NewSite
    New-CheckRow $c 'Site folder' $site.Result $site.Detail

    if (-not $Facts.BackupRootExists) { New-CheckRow $c 'Backup folder' 'FAIL' "Not there: $($Node.BackupRoot). Make it, or give -BackupRoot another." }
    elseif ($Facts.ServedBy) { New-CheckRow $c 'Backup folder' 'FAIL' "$($Node.BackupRoot) is inside a folder IIS serves ($($Facts.ServedBy)): the backups hold settings and keys. Give -BackupRoot a folder outside every web root." }
    elseif (-not $Facts.ServedChecked) { New-CheckRow $c 'Backup folder' 'WARN' "$($Node.BackupRoot). IIS could not be asked which folders it serves$(if ($Facts.ServedError) { " ($($Facts.ServedError))" }): make sure this is not one of them." }
    else { New-CheckRow $c 'Backup folder' 'OK' "$($Node.BackupRoot), outside every folder IIS serves." }

    # The staging folder and the backup are both about the source's size, in the backup folder; the
    # site folder's own drive takes the new files.
    $free = [long] $Facts.BackupFreeBytes
    $siteFree = [long] $Facts.FreeBytes
    if ($free -lt 0 -or $siteFree -lt 0) { New-CheckRow $c 'Free disk space' 'WARN' 'Could not be read.' }
    elseif ($SourceBytes -lt 0) { New-CheckRow $c 'Free disk space' 'WARN' "$(Format-Size $free) free. Not compared: give -SourcePath." }
    elseif ($free -le 2 * $SourceBytes) { New-CheckRow $c 'Free disk space' 'FAIL' "$(Format-Size $free) free for the backup and staging folders; more than twice the source ($(Format-Size $SourceBytes)) is needed." }
    elseif (-not $Facts.SameDrive -and $siteFree -le $SourceBytes) { New-CheckRow $c 'Free disk space' 'FAIL' "$(Format-Size $siteFree) free on the site folder's drive; more than the source ($(Format-Size $SourceBytes)) is needed." }
    else { New-CheckRow $c 'Free disk space' 'OK' "$(Format-Size $free) free; the source is $(Format-Size $SourceBytes)." }

    if ($Node.AppPool) {
        if ($Facts.PoolError) { New-CheckRow $c 'Application pool' 'FAIL' "IIS could not be asked: $($Facts.PoolError)" }
        elseif ($Facts.PoolExists) { New-CheckRow $c 'Application pool' 'OK' $Node.AppPool }
        else { New-CheckRow $c 'Application pool' 'FAIL' "No application pool named $($Node.AppPool)." }
        if (-not $Facts.IsAdmin) { New-CheckRow $c 'Administrator' 'WARN' 'The account is not an administrator there: stopping the application pool may be refused.' }
    }
    else { New-CheckRow $c 'Application pool' 'OK' 'None given: app_offline.htm will be used.' }
}

function Test-DeployNode {
    # The checks for one web server. Reads only. Rows for the table, and whether WinRM got through.
    param(
        $Node,
        [long] $SourceBytes = -1,
        [string[]] $Preserve = $script:preserve,
        [bool] $NewSite,
        [bool] $AllowUnhealthyStart,
        [hashtable] $Transport
    )
    $rows = New-Object System.Collections.Generic.List[object]
    $c = $Node.ComputerName
    $reached = $true
    $resolved = $true

    try {
        $addresses = @([System.Net.Dns]::GetHostAddresses($c))
        if ($addresses.Count -eq 0) { throw 'no address' }
        $rows.Add((New-CheckRow $c 'Name resolves' 'OK' ([string] $addresses[0])))
    }
    catch {
        $reached = $false; $resolved = $false
        $rows.Add((New-CheckRow $c 'Name resolves' 'FAIL' 'DNS has no address for this name. The other checks were not run.'))
    }

    if ($reached) {
        if (Test-TcpPort -HostName $c -Port $Node.WinRmPort) { $rows.Add((New-CheckRow $c "WinRM port $($Node.WinRmPort)" 'OK' 'answers')) }
        else {
            $reached = $false
            $rows.Add((New-CheckRow $c "WinRM port $($Node.WinRmPort)" 'FAIL' 'No answer from the job server: no listener, or a firewall between them.'))
        }
    }

    if ($reached) {
        try {
            if (-not (Get-Command -Name Test-WSMan -ErrorAction SilentlyContinue)) { throw 'Test-WSMan is not on this machine.' }
            $with = @{ ComputerName = $c; ErrorAction = 'Stop' }
            if ($Transport.UseSSL) { $with['UseSSL'] = $true }
            if ($Transport.Port -gt 0) { $with['Port'] = $Transport.Port }
            [void] (Test-WSMan @with)
            $rows.Add((New-CheckRow $c 'Test-WSMan' 'OK' 'answers'))
        }
        catch {
            $reached = $false
            $rows.Add((New-CheckRow $c 'Test-WSMan' 'FAIL' $_.Exception.Message))
        }
    }

    if ($reached) {
        $handle = $null
        try {
            $handle = & $Transport.Open $Transport $Node
            $rows.Add((New-CheckRow $c 'Remote session' 'OK' 'opens'))
        }
        catch {
            $reached = $false
            $rows.Add((New-CheckRow $c 'Remote session' 'FAIL' $_.Exception.Message))
        }
        if ($handle) {
            try {
                if (-not $Node.SitePath) {
                    $rows.Add((New-CheckRow $c 'Site folder' 'WARN' 'Not checked: give -SitePath.'))
                }
                else {
                    $facts = & $Transport.Run $Transport $handle $script:RemoteFacts @($Node.SitePath, $Node.AppPool, $Node.BackupRoot, $Preserve,
                        ${function:Test-PreservedPath}.ToString(), ${function:Test-PathInside}.ToString(), $true)
                    foreach ($row in @(Get-NodeFolderCheck -Node $Node -Facts $facts -SourceBytes $SourceBytes -NewSite $NewSite)) { $rows.Add($row) }
                }
            }
            catch { $rows.Add((New-CheckRow $c 'Site folder' 'FAIL' "The web server could not be asked: $($_.Exception.Message)")) }
            finally { & $Transport.Close $Transport $handle }
        }
    }

    $down = if ($AllowUnhealthyStart) { 'WARN' } else { 'FAIL' }
    if (-not $resolved -and $Node.HealthHost -eq $c) {
        $rows.Add((New-CheckRow $c "Health port $($Node.HealthPort)" 'WARN' 'Not checked: the name does not resolve.'))
    }
    elseif (Test-TcpPort -HostName $Node.HealthHost -Port $Node.HealthPort) {
        $rows.Add((New-CheckRow $c "Health port $($Node.HealthPort)" 'OK' "answers from the job server ($($Node.HealthUrl))"))
        $start = Get-HealthStartCheck -Answer (& $Transport.Health $Transport $Node.HealthUrl) -AllowUnhealthyStart $AllowUnhealthyStart
        $rows.Add((New-CheckRow $c 'Health now' $start.Result $start.Detail))
    }
    else {
        $rows.Add((New-CheckRow $c "Health port $($Node.HealthPort)" $down "No answer from the job server ($($Node.HealthUrl)): the deployment could not tell whether the web server came back.$(if ($AllowUnhealthyStart) { ' Allowed by -AllowUnhealthyStart.' } else { ' For a site that is already down give -AllowUnhealthyStart.' })"))
    }

    [pscustomobject]@{ Rows = $rows.ToArray(); WinRmReached = $reached }
}

function Write-Step([string] $Computer, [string] $Text) { Write-Host ("  [{0}] {1}" -f $Computer, $Text) }

function Invoke-DeployNode {
    # One web server, start to finish. On a failure it is put back and started again. Never throws.
    param(
        $Node,
        [string] $SourcePath,
        [string[]] $Preserve = $script:preserve,
        [string] $ExpectedVersion,
        [bool] $RequireVersion,
        [bool] $NewSite,
        [int] $HealthTimeoutSeconds = 120,
        [int] $KeepBackups = 2,
        [hashtable] $Transport
    )
    $c = $Node.ComputerName
    $watch = [System.Diagnostics.Stopwatch]::StartNew()
    $result = [pscustomobject]@{ Computer = $c; Result = 'FAILED'; Version = ''; Seconds = 0; Detail = ''; BackupPath = '' }
    $testDefinition = ${function:Test-PreservedPath}.ToString()
    $insideDefinition = ${function:Test-PathInside}.ToString()
    $pickDefinition = ${function:Get-BackupToRemove}.ToString()
    $handle = $null
    $step = 'open the remote session'
    # What this run has made or changed so far, so that a failure undoes that and nothing else.
    $staging = ''; $backup = ''; $backedUp = $false; $offline = $false; $touched = $false
    try {
        $handle = & $Transport.Open $Transport $Node

        # Looked at again here, whatever the checks said: the folder is about to have files removed.
        $step = 'make sure the site folder is the dashboard''s'
        if ($NewSite) { [void] (& $Transport.Run $Transport $handle $script:RemoteEnsureFolder @($Node.SitePath)) }
        $facts = & $Transport.Run $Transport $handle $script:RemoteFacts @($Node.SitePath, '', $Node.BackupRoot, $Preserve, $testDefinition, $insideDefinition, $false)
        $site = Get-SiteFolderCheck -Facts $facts -SitePath $Node.SitePath -NewSite $NewSite
        if ($site.Result -ne 'OK') { throw $site.Detail }

        # The slow part first, while the site still serves.
        $step = 'copy the new files to the staging folder'
        $staging = [string] (& $Transport.Run $Transport $handle $script:RemoteNewWorkFolder @($Node.WorkPrefix, 'staging'))
        Write-Step $c "Copying to $staging (the site is still serving)"
        & $Transport.Copy $Transport $handle $SourcePath $staging
        $sent = @(Get-ChildItem -LiteralPath $SourcePath -Recurse -File -Force).Count
        $arrived = [int] (& $Transport.Run $Transport $handle $script:RemoteFileCount @($staging))
        if ($arrived -ne $sent) { throw "$arrived of $sent file(s) arrived in the staging folder." }

        $step = 'back up the site folder'
        $backup = [string] (& $Transport.Run $Transport $handle $script:RemoteNewWorkFolder @($Node.WorkPrefix, 'backup'))
        $result.BackupPath = $backup
        Write-Step $c "Backing up to $backup"
        $count = & $Transport.Run $Transport $handle $script:RemoteBackup @($Node.SitePath, $backup)
        $backedUp = $true
        Write-Step $c "$count file(s) backed up."

        $step = 'take the site offline'
        $offline = $true
        Write-Step $c ([string] (& $Transport.Run $Transport $handle $script:RemoteOffline @($Node.SitePath, $Node.AppPool, $true, [int] $Transport.SettleSeconds)))

        $step = 'put the new files in the site folder'
        $touched = $true
        $swap = & $Transport.Run $Transport $handle $script:RemoteSwap @($Node.SitePath, $staging, $Preserve, $testDefinition)
        Write-Step $c "$($swap.Copied) file(s) in place, $($swap.Removed) old file(s) removed, $($swap.Kept) kept as they were."

        # The files are in place: a staging folder that will not go away is a note, not a failure.
        $leftover = ''
        try { [void] (& $Transport.Run $Transport $handle $script:RemoteRemoveFolder @($staging, $Node.WorkPrefix)) }
        catch {
            $leftover = "The staging folder could not be removed and is still there: $staging ($($_.Exception.Message))."
            Write-Step $c $leftover
        }
        $staging = ''

        $step = 'start the site'
        Write-Step $c ([string] (& $Transport.Run $Transport $handle $script:RemoteOffline @($Node.SitePath, $Node.AppPool, $false, 0)))
        $offline = $false

        $step = 'get a healthy answer'
        Write-Step $c "Asking $($Node.HealthUrl)"
        $health = Wait-NodeHealthy -Url $Node.HealthUrl -ExpectedVersion $ExpectedVersion -RequireVersion $RequireVersion -TimeoutSeconds $HealthTimeoutSeconds -Transport $Transport
        $result.Version = $health.Version
        if (-not $health.Ok) { throw $health.Detail }

        $result.Result = 'OK'
        $result.Detail = (@($health.Detail, $leftover) | Where-Object { $_ }) -join ' '
        try {
            $gone = @(& $Transport.Run $Transport $handle $script:RemotePrune @($Node.BackupRoot, $Node.SiteName, $KeepBackups, $pickDefinition))
            if ($gone.Count) { Write-Step $c "Older backup(s) removed: $($gone -join ', ')" }
        }
        catch { Write-Step $c "Older backups could not be removed (the deployment is in place): $($_.Exception.Message)" }
    }
    catch {
        $why = "Could not ${step}: $($_.Exception.Message)"
        Write-Host ("  [{0}] {1}" -f $c, $why) -ForegroundColor Red
        $notes = New-Object System.Collections.Generic.List[string]
        $restoreFailed = $false; $unhealthy = $false
        if (-not $handle) { $notes.Add('Nothing was changed on it.') }
        else {
            if ($touched) {
                try {
                    [void] (& $Transport.Run $Transport $handle $script:RemoteOffline @($Node.SitePath, $Node.AppPool, $true, [int] $Transport.SettleSeconds))
                    $offline = $true
                    [void] (& $Transport.Run $Transport $handle $script:RemoteSwap @($Node.SitePath, $backup, $Preserve, $testDefinition))
                    $notes.Add("Put back from $backup.")
                }
                catch { $restoreFailed = $true; $notes.Add("COULD NOT be put back from ${backup}: $($_.Exception.Message)") }
            }
            else {
                $notes.Add('Its site files were not changed.')
                # A backup this run made of a site it then did not change: not kept, whole or not.
                if ($backup) {
                    try { [void] (& $Transport.Run $Transport $handle $script:RemoteRemoveFolder @($backup, $Node.WorkPrefix)); $result.BackupPath = '' }
                    catch { $notes.Add("The $(if ($backedUp) { 'unused' } else { 'unfinished' }) backup folder is still there: $backup") }
                }
            }
            if ($staging) {
                try { [void] (& $Transport.Run $Transport $handle $script:RemoteRemoveFolder @($staging, $Node.WorkPrefix)) }
                catch { $notes.Add("The staging folder is still there: $staging") }
            }
            if ($offline) {
                try {
                    [void] (& $Transport.Run $Transport $handle $script:RemoteOffline @($Node.SitePath, $Node.AppPool, $false, 0))
                    $notes.Add('Started again.')
                }
                catch { $restoreFailed = $true; $notes.Add("COULD NOT be started again: $($_.Exception.Message)") }
            }
            if ($touched -or $offline) {
                try {
                    $after = Wait-NodeHealthy -Url $Node.HealthUrl -ExpectedVersion '' -RequireVersion $false -TimeoutSeconds ([Math]::Min(60, $HealthTimeoutSeconds)) -Transport $Transport
                    $notes.Add("Health after that: $($after.Detail).")
                    if (-not $after.Ok) { $unhealthy = $true }
                }
                catch { $notes.Add("Health after that could not be asked: $($_.Exception.Message)") }
            }
        }
        $result.Result = if ($restoreFailed) { 'FAILED, NOT RESTORED' } elseif ($unhealthy) { 'FAILED, put back but not healthy' } elseif ($touched) { 'FAILED, restored' } else { 'FAILED, unchanged' }
        $result.Detail = "$why $($notes -join ' ')"
        foreach ($n in $notes) { Write-Step $c $n }
    }
    finally {
        if ($handle) { try { & $Transport.Close $Transport $handle } catch { Write-Verbose $_.Exception.Message } }
        $result.Seconds = [int] [Math]::Round($watch.Elapsed.TotalSeconds)
    }
    $result
}

function Invoke-DeployPlan {
    # Every web server in order, stopping at the first that fails. The ones after it are "not started".
    # -WhatIf and -Confirm given to the script reach here on their own.
    [CmdletBinding(SupportsShouldProcess)]
    param(
        [object[]] $Plan,
        [string] $SourcePath,
        [string[]] $Preserve = $script:preserve,
        [string] $ExpectedVersion,
        [bool] $RequireVersion,
        [bool] $NewSite,
        [int] $HealthTimeoutSeconds = 120,
        [int] $KeepBackups = 2,
        [hashtable] $Transport
    )
    $stopped = $false
    foreach ($node in $Plan) {
        if ($stopped) {
            [pscustomobject]@{ Computer = $node.ComputerName; Result = 'not started'; Version = ''; Seconds = 0; Detail = 'An earlier web server failed.'; BackupPath = '' }
            continue
        }
        if (-not $PSCmdlet.ShouldProcess($node.ComputerName, "Deploy $SourcePath to $($node.SitePath) ($($node.Offline))")) {
            [pscustomobject]@{ Computer = $node.ComputerName; Result = 'skipped'; Version = ''; Seconds = 0; Detail = 'Not deployed (-WhatIf, or declined).'; BackupPath = '' }
            continue
        }
        Write-Host ''
        Write-Host ("== {0} of {1}: {2} ==" -f $node.Order, @($Plan).Count, $node.ComputerName) -ForegroundColor Cyan
        $r = Invoke-DeployNode -Node $node -SourcePath $SourcePath -Preserve $Preserve -ExpectedVersion $ExpectedVersion -RequireVersion $RequireVersion -NewSite $NewSite `
            -HealthTimeoutSeconds $HealthTimeoutSeconds -KeepBackups $KeepBackups -Transport $Transport
        if ($r.Result -ne 'OK') { $stopped = $true }
        $r
    }
}

function Write-Table {
    # Columns as wide as their longest value; the last one runs on. $Color: column name holding the result.
    param([object[]] $Row, [string[]] $Column, [string] $Color)
    $width = @{}
    foreach ($col in $Column) {
        $width[$col] = $col.Length
        foreach ($r in $Row) { $len = ([string] $r.$col).Length; if ($len -gt $width[$col]) { $width[$col] = $len } }
    }
    $last = $Column[$Column.Count - 1]
    $line = { param($Get) (($Column | ForEach-Object { if ($_ -eq $last) { [string] (& $Get $_) } else { ([string] (& $Get $_)).PadRight($width[$_]) } }) -join '  ') }
    Write-Host ('  ' + (& $line { param($n) $n }))
    Write-Host ('  ' + (& $line { param($n) if ($n -eq $last) { '-' * $n.Length } else { '-' * $width[$n] } }))
    foreach ($r in $Row) {
        $shade = 'Gray'
        if ($Color) {
            $v = [string] $r.$Color
            $shade = if ($v -eq 'OK') { 'Green' } elseif ($v -like 'FAIL*') { 'Red' } else { 'Yellow' }
        }
        Write-Host ('  ' + (& $line { param($n) $r.$n })) -ForegroundColor $shade
    }
}

# ---- The run. Not when the file is dot-sourced: a test loads the functions above and stops here. ----

if ($MyInvocation.InvocationName -ne '.') {
    $winRmPort = Get-WinRmPort -UseSSL $UseSSL.IsPresent -Port $Port
    if ($ShowRequirements) {
        Get-WinRmGuidance -WinRmPort $winRmPort -UseSSL $UseSSL.IsPresent | ForEach-Object { Write-Host $_ }
        exit 0
    }

    $requireVersion = $PSBoundParameters.ContainsKey('ExpectedVersion') -and [bool] $ExpectedVersion
    if (-not $ExpectedVersion) { $ExpectedVersion = Get-ExpectedVersion -ListPath (Join-Path $PSScriptRoot 'upgrade-check.psd1') }
    $plan = $null
    try {
        if (-not $CheckOnly) {
            if (-not $SourcePath) { throw 'Give -SourcePath: the published dashboard folder on this machine.' }
            if (-not $SitePath) { throw 'Give -SitePath: the site''s folder on each web server.' }
        }
        $plan = @(Get-DeployPlan -ComputerName $ComputerName -SitePath $SitePath -BackupRoot $BackupRoot -AppPool $AppPool -HealthUrl $HealthUrl -UseSSL $UseSSL.IsPresent -Port $Port)
    }
    catch {
        Write-Host $_.Exception.Message -ForegroundColor Red
        exit 1
    }
    if ($SourcePath) { $SourcePath = $PSCmdlet.GetUnresolvedProviderPathFromPSPath($SourcePath) }
    $transport = New-WinRmTransport -Credential $Credential -UseSSL $UseSSL.IsPresent -Port $Port -SkipCertificateCheck $SkipCertificateCheck.IsPresent

    Write-Host ("Dashboard to {0} web server(s), one at a time: {1}." -f $plan.Count, (($plan | ForEach-Object { $_.ComputerName }) -join ', '))
    Write-Host ("Expected release: {0}. WinRM port {1}." -f $(if ($ExpectedVersion) { $ExpectedVersion } else { 'none to compare with' }), $winRmPort)
    Write-Host ("Kept as they are in the site folder: {0}." -f ($preserve -join ', '))
    if ($plan[0].BackupRoot) { Write-Host ("Backup and staging folders on each web server: in {0}." -f $plan[0].BackupRoot) }

    # ---- 1. The checks: read only ------------------------------------------------------------
    Write-Host ''
    Write-Host '== Checks (nothing is changed) ==' -ForegroundColor Cyan
    $rows = New-Object System.Collections.Generic.List[object]
    $here = '(this server)'
    $sourceBytes = [long] -1
    if (-not $SourcePath) { $rows.Add((New-CheckRow $here 'Source folder' 'WARN' 'Not checked: give -SourcePath.')) }
    elseif (-not (Test-Path -LiteralPath $SourcePath -PathType Container)) { $rows.Add((New-CheckRow $here 'Source folder' 'FAIL' "Not there: $SourcePath")) }
    elseif (-not (Test-Path -LiteralPath (Join-Path $SourcePath 'CopilotInsights.dll'))) {
        $rows.Add((New-CheckRow $here 'Source folder' 'FAIL' "No CopilotInsights.dll in ${SourcePath}: not a published dashboard folder."))
    }
    else {
        $files = @(Get-ChildItem -LiteralPath $SourcePath -Recurse -File -Force)
        $sourceBytes = [long] (($files | Measure-Object -Property Length -Sum).Sum)
        $rows.Add((New-CheckRow $here 'Source folder' 'OK' "$SourcePath, $($files.Count) file(s), $(Format-Size $sourceBytes)"))
        $build = Get-BuildVersionCheck -DllPath (Join-Path $SourcePath 'CopilotInsights.dll') -ExpectedVersion $ExpectedVersion -RequireVersion $requireVersion
        $rows.Add((New-CheckRow $here 'Source build' $build.Result $build.Detail))
    }
    if (-not $ExpectedVersion) { $rows.Add((New-CheckRow $here 'Expected release' 'WARN' 'None: no tools\upgrade-check.psd1 beside the script and no -ExpectedVersion. Any release that answers ok is accepted.')) }
    $unreached = New-Object System.Collections.Generic.List[string]
    foreach ($node in $plan) {
        $checked = Test-DeployNode -Node $node -SourceBytes $sourceBytes -Preserve $preserve -NewSite $NewSite.IsPresent -AllowUnhealthyStart $AllowUnhealthyStart.IsPresent -Transport $transport
        foreach ($r in $checked.Rows) { $rows.Add($r) }
        if (-not $checked.WinRmReached) { $unreached.Add($node.ComputerName) }
    }
    Write-Table -Row $rows.ToArray() -Column 'Computer', 'Check', 'Result', 'Detail' -Color 'Result'
    $failed = @($rows | Where-Object { $_.Result -eq 'FAIL' }).Count
    if ($unreached.Count) {
        Write-Host ''
        Write-Host ("WinRM did not get through to: {0}." -f ($unreached -join ', ')) -ForegroundColor Red
        Get-WinRmGuidance -WinRmPort $winRmPort -UseSSL $UseSSL.IsPresent | ForEach-Object { Write-Host $_ }
    }
    Write-Host ''
    if ($failed) {
        Write-Host ("{0} check(s) failed. Nothing was changed on any web server." -f $failed) -ForegroundColor Red
        exit 1
    }
    if ($CheckOnly) {
        Write-Host 'Every required check passed. -CheckOnly: nothing was changed.' -ForegroundColor Green
        exit 0
    }

    # ---- 2. The deployment: one web server at a time, stopping at the first failure --------------
    $results = @(Invoke-DeployPlan -Plan $plan -SourcePath $SourcePath -Preserve $preserve -ExpectedVersion $ExpectedVersion -RequireVersion $requireVersion -NewSite $NewSite.IsPresent `
            -HealthTimeoutSeconds $HealthTimeoutSeconds -KeepBackups $KeepBackups -Transport $transport)

    Write-Host ''
    Write-Host '== Summary ==' -ForegroundColor Cyan
    $summary = Get-DeploySummary -Result $results -ExpectedVersion $ExpectedVersion -DryRun ([bool] $WhatIfPreference)
    Write-Table -Row $summary.Rows -Column 'Computer', 'Result', 'Version', 'Seconds' -Color 'Result'
    foreach ($r in @($results | Where-Object { $_.Result -like 'FAILED*' })) { Write-Host ("  {0}: {1}" -f $r.Computer, $r.Detail) -ForegroundColor Red }
    foreach ($r in @($results | Where-Object { $_.Result -eq 'OK' -and $_.Detail -match 'staging folder' })) { Write-Host ("  {0}: {1}" -f $r.Computer, $r.Detail) -ForegroundColor Yellow }
    Write-Host ''
    Write-Host $summary.Text -ForegroundColor $(if ($summary.Level -eq 'OK') { 'Green' } elseif ($summary.Level -eq 'WARN') { 'Yellow' } else { 'Red' })
    exit $summary.ExitCode
}
