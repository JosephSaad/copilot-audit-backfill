<#
    Tests the provisioning scripts' own logic, dot-sourced so nothing touches a
    tenant, the certificate store, Task Scheduler or SQL Server:

      1  tools\New-CopilotAuditApp.ps1 against a simulated tenant: the app, its
         three permissions and nothing else, consent, the certificate; a second
         run changes nothing; a renewed certificate keeps the old one; an app
         of the same name is taken only when no one else can sign in as it, and
         one named by its client id keeps its other permissions
      2  Invoke-CopilotPipeline.ps1: the nightly and history plans, a step in
         its own process - arguments across, exit codes back - and a tenant
         that cannot run failing alone
      3  tools\Install-CopilotJobServer.ps1: settings merged and written so they
         read back the same, the batch-logon right line, and the certificate
         renewed only with -RegisterApp, for every tenant's app
      4  dashboard\Install-CopilotInsights.ps1: what a re-run keeps, and the
         site back online after a failed run
      5  its Governance Workbench part: the parameters checked, the site's
         address, the worker's settings, the scripts it calls, -WhatIf
#>

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent

$script:Failures = [System.Collections.Generic.List[string]]::new()
function Assert-That {
    param([bool] $Condition, [string] $Message)
    if ($Condition) { Write-Host "  PASS  $Message" -ForegroundColor Green }
    else            { Write-Host "  FAIL  $Message" -ForegroundColor Red; $script:Failures.Add($Message) }
}

$tmp = Join-Path ([System.IO.Path]::GetTempPath()) "copilot-provisioning-$PID"
New-Item -ItemType Directory -Path $tmp -Force | Out-Null

function New-TestCer([string] $Path, [string] $Cn) {
    $rsa = [System.Security.Cryptography.RSA]::Create(2048)
    $req = [System.Security.Cryptography.X509Certificates.CertificateRequest]::new("CN=$Cn", $rsa,
        [System.Security.Cryptography.HashAlgorithmName]::SHA256, [System.Security.Cryptography.RSASignaturePadding]::Pkcs1)
    $c = $req.CreateSelfSigned([datetimeoffset]::UtcNow.AddDays(-1), [datetimeoffset]::UtcNow.AddYears(1))
    [System.IO.File]::WriteAllBytes($Path, $c.RawData)
    $c
}

try {
# ---------------------------------------------------------------------------
Write-Host "`n1. App registration against a simulated tenant" -ForegroundColor Cyan

$graphAppId = '00000003-0000-0000-c000-000000000000'
$roles = [ordered]@{
    'AuditLogsQuery.Read.All'    = '5e1e9171-754d-478c-812c-f1755a9a4c2d'
    'User.Read.All'              = 'df021288-bdef-4463-88db-98f22de89214'
    'LicenseAssignment.Read.All' = 'e2f98668-2877-4f38-a2f4-8202e0717aa1'
}
function New-Tenant {
    $appRoles = @($roles.Keys | ForEach-Object { @{ id = $roles[$_]; value = $_; allowedMemberTypes = @('Application') } }) +
                @(@{ id = '11111111-1111-1111-1111-111111111111'; value = 'Directory.ReadWrite.All'; allowedMemberTypes = @('Application') },
                  @{ id = '22222222-2222-2222-2222-222222222222'; value = 'User.Read.All'; allowedMemberTypes = @('User') })
    $script:Tenant = @{
        Apps = [System.Collections.Generic.List[hashtable]]::new(); Sps = [System.Collections.Generic.List[hashtable]]::new()
        Assignments = [System.Collections.Generic.List[hashtable]]::new(); Writes = [System.Collections.Generic.List[string]]::new()
        GraphSp = @{ id = 'graph-sp'; appId = $graphAppId; appRoles = $appRoles }
    }
}
function ConvertTo-Obj($h) { $h | ConvertTo-Json -Depth 10 | ConvertFrom-Json }

function global:Connect-MgGraph { param($TenantId, $Scopes, [switch] $NoWelcome, [switch] $UseDeviceCode) $script:SignedInScopes = $Scopes }
function global:Get-MgContext { [pscustomobject]@{ TenantId = 'tenant-guid' } }
function global:Invoke-MgGraphRequest {
    param($Method, $Uri, $OutputType, $Body, $ContentType)
    $t = $script:Tenant
    $b = if ($Body) { $Body | ConvertFrom-Json -AsHashtable } else { $null }
    if ($Method -ne 'GET') { $t.Writes.Add("$Method $Uri") }
    switch -Regex ($Uri) {
        "^/v1.0/servicePrincipals\?\`$filter=appId eq '$graphAppId'" { return ConvertTo-Obj @{ value = @($t.GraphSp) } }
        "^/v1.0/servicePrincipals\?\`$filter=appId eq '([^']+)'" {
            $id = $Matches[1]; return ConvertTo-Obj @{ value = @($t.Sps | Where-Object { $_.appId -eq $id }) } }
        "^/v1.0/applications\?\`$filter=displayName eq '(.+)'&" {
            $n = $Matches[1].Replace("''", "'"); return ConvertTo-Obj @{ value = @($t.Apps | Where-Object { $_.displayName -eq $n }) } }
        "^/v1.0/applications\?\`$filter=appId eq '([^']+)'&" {
            $id = $Matches[1]; return ConvertTo-Obj @{ value = @($t.Apps | Where-Object { $_.appId -eq $id }) } }
        '^/v1.0/applications/([^/?]+)/owners' {
            $a = $t.Apps | Where-Object { $_.id -eq $Matches[1] }
            return ConvertTo-Obj @{ value = @(@($(if ($a.ContainsKey('owners')) { $a.owners })) | Where-Object { $_ } | ForEach-Object { @{ id = $_ } }) } }
        '^/v1.0/me\?' { return ConvertTo-Obj @{ id = 'admin-1' } }
        '^/v1.0/applications$' {
            # Graph makes the signed-in administrator the owner of an app they create.
            $a = @{ id = "obj-$($t.Apps.Count)"; appId = "client-$($t.Apps.Count)"; displayName = $b.displayName
                    requiredResourceAccess = $b.requiredResourceAccess; keyCredentials = @(); passwordCredentials = @(); owners = @('admin-1') }
            $t.Apps.Add($a); return ConvertTo-Obj $a }
        '^/v1.0/applications/([^/?]+)$' {
            $a = $t.Apps | Where-Object { $_.id -eq $Matches[1] }
            if ($b.Contains('keyCredentials')) {
                # Graph keeps a credential sent back by keyId with no key; a new one needs its key.
                $a.keyCredentials = @($b.keyCredentials | ForEach-Object {
                    if ($_.ContainsKey('keyId') -and $_.keyId) { $k = $_.keyId; $old = @($a.keyCredentials | Where-Object { $_.keyId -eq $k }); if (-not $old) { throw 'unknown keyId' }; $old[0] }
                    else { if (-not ($_.ContainsKey('key') -and $_.key)) { throw 'a new credential needs its key' }
                           @{ keyId = [guid]::NewGuid().ToString(); type = $_.type; usage = $_.usage; displayName = $_.displayName
                              customKeyIdentifier = [Convert]::ToBase64String([System.Security.Cryptography.SHA1]::HashData([Convert]::FromBase64String($_.key))) } } })
            }
            if ($b.Contains('requiredResourceAccess')) { $a.requiredResourceAccess = $b.requiredResourceAccess }
            return $null }
        '^/v1.0/servicePrincipals$' {
            $sp = @{ id = "sp-$($b.appId)"; appId = $b.appId }; $t.Sps.Add($sp); return ConvertTo-Obj $sp }
        '^/v1.0/servicePrincipals/([^/]+)/appRoleAssignments$' {
            $sid = $Matches[1]
            if ($Method -eq 'POST') { $t.Assignments.Add(@{ principalId = $b.principalId; resourceId = $b.resourceId; appRoleId = $b.appRoleId }); return $null }
            return ConvertTo-Obj @{ value = @($t.Assignments | Where-Object { $_.principalId -eq $sid }) } }
        default { throw "unexpected Graph call: $Method $Uri" }
    }
}

. (Join-Path $root 'tools' 'New-CopilotAuditApp.ps1') -TenantId 'contoso.onmicrosoft.com'   # functions only
$InformationPreference = 'SilentlyContinue'

New-Tenant
$cer1 = Join-Path $tmp 'one.cer'; $c1 = New-TestCer $cer1 'one'
$settings = Join-Path $tmp 'app.settings.psd1'
Set-Content -LiteralPath $settings -Value "@{`r`n    SqlServer = 'sql01'`r`n    TenantId = ''`r`n}"
$CertificatePath = $cer1; $SettingsPath = $settings
$out = Invoke-Main 6>$null
$app = $script:Tenant.Apps[0]
$graphEntry = @($app.requiredResourceAccess | Where-Object { $_.resourceAppId -eq $graphAppId })
Assert-That ($script:Tenant.Apps.Count -eq 1 -and $app.displayName -eq 'Copilot audit pipeline') 'creates one app, named as documented'
Assert-That (@($app.requiredResourceAccess).Count -eq 1 -and @($graphEntry[0].resourceAccess).Count -eq 3 -and
             -not (@($graphEntry[0].resourceAccess | Where-Object { $_.type -ne 'Role' -or $roles.Values -notcontains $_.id }))) `
    'asks for exactly the three Graph application permissions, and nothing else'
Assert-That ($script:Tenant.Sps.Count -eq 1 -and $script:Tenant.Assignments.Count -eq 3 -and
             -not (@($script:Tenant.Assignments | Where-Object { $_.resourceId -ne 'graph-sp' }))) 'creates the service principal and consents to all three'
Assert-That (@($app.keyCredentials).Count -eq 1 -and $app.keyCredentials[0].customKeyIdentifier -eq [Convert]::ToBase64String($c1.GetCertHash())) 'uploads the certificate'
Assert-That ($out.ClientId -eq 'client-0' -and $out.TenantId -eq 'tenant-guid' -and $out.CertificateThumbprint -eq $c1.Thumbprint) 'returns the tenant, client id and thumbprint'
$saved = Import-PowerShellDataFile $settings
Assert-That ($saved.TenantId -eq 'tenant-guid' -and $saved.ClientId -eq 'client-0' -and $saved.SqlServer -eq 'sql01') 'writes the ids into the settings file, keeping the rest'
Assert-That ((@($script:SignedInScopes) -join ',') -eq 'Application.ReadWrite.All,AppRoleAssignment.ReadWrite.All,User.Read') 'signs in with the two admin scopes, and User.Read to know who you are'

$script:Tenant.Writes.Clear()
$null = Invoke-Main 6>$null
Assert-That ($script:Tenant.Writes.Count -eq 0) 'a second run with the same certificate writes nothing'

$cer2 = Join-Path $tmp 'two.cer'; $c2 = New-TestCer $cer2 'two'
$CertificatePath = $cer2
$null = Invoke-Main 6>$null
$ids = @($app.keyCredentials | ForEach-Object { $_.customKeyIdentifier })
Assert-That ($ids.Count -eq 2 -and $ids -contains [Convert]::ToBase64String($c1.GetCertHash()) -and $ids -contains [Convert]::ToBase64String($c2.GetCertHash())) `
    'a renewed certificate is added and the old one kept'

# An app of the same name is not taken on its name alone. Any member can register an app, and one someone else
# had named 'Copilot audit pipeline', with a secret of their own, was given admin consent to the whole audit log and
# became the pipeline's app. By name, only the one app of that name with no secret and no owner but you is taken.
New-Tenant
$script:Tenant.Apps.Add(@{ id = 'obj-x'; appId = 'client-x'; displayName = "Copilot audit pipeline"; keyCredentials = @(); passwordCredentials = @()
    owners = @('someone-else')
    requiredResourceAccess = @(@{ resourceAppId = 'other-api'; resourceAccess = @(@{ id = 'r1'; type = 'Role' }) },
                               @{ resourceAppId = $graphAppId; resourceAccess = @(@{ id = 'scope-1'; type = 'Scope' }, @{ id = $roles['User.Read.All']; type = 'Role' }) }) })
$CertificatePath = $cer1; $SettingsPath = $null; $ClientId = $null
$refused = try { $null = Invoke-Main 6>$null; '' } catch { $_.Exception.Message }
Assert-That ($refused -like '*owners other than you*-ClientId*' -and $script:Tenant.Writes.Count -eq 0 -and $script:Tenant.Assignments.Count -eq 0) `
    "2.4.12: an app of that name someone else owns is not taken by name: no permission, consent or certificate ($($script:Tenant.Writes.Count) writes)"
$script:Tenant.Apps[0].owners = @('admin-1'); $script:Tenant.Apps[0].passwordCredentials = @(@{ keyId = 'pw-1'; displayName = 'mine' })
$refused = try { $null = Invoke-Main 6>$null; '' } catch { $_.Exception.Message }
Assert-That ($refused -like '*has a client secret*' -and $script:Tenant.Writes.Count -eq 0) 'nor one with a client secret, which the pipeline never uses'
$script:Tenant.Apps[0].passwordCredentials = @()
$script:Tenant.Apps.Add(@{ id = 'obj-y'; appId = 'client-y'; displayName = "Copilot audit pipeline"; keyCredentials = @(); passwordCredentials = @(); owners = @('admin-1'); requiredResourceAccess = @() })
$refused = try { $null = Invoke-Main 6>$null; '' } catch { $_.Exception.Message }
Assert-That ($refused -like '*2 app registrations are named*client-x, client-y*' -and $script:Tenant.Writes.Count -eq 0) 'nor either of two apps of that name'
$ClientId = 'client-nope'
$refused = try { $null = Invoke-Main 6>$null; '' } catch { $_.Exception.Message }
Assert-That ($refused -like '*no app registration with client id client-nope*' -and $script:Tenant.Writes.Count -eq 0) 'and a client id that names no app is refused'

# By its client id, as the job server setup passes the one in its settings, the app is taken whoever owns it.
$script:Tenant.Apps[0].owners = @('someone-else')
$ClientId = 'client-x'
$out = Invoke-Main 6>$null
$a = $script:Tenant.Apps[0]
$g = @(@($a.requiredResourceAccess | Where-Object { $_.resourceAppId -eq $graphAppId })[0].resourceAccess)
Assert-That (@($a.requiredResourceAccess | Where-Object { $_.resourceAppId -eq 'other-api' }).Count -eq 1 -and
             @($g | Where-Object { $_.id -eq 'scope-1' -and $_.type -eq 'Scope' }).Count -eq 1 -and @($g).Count -eq 4) `
    'an app named by -ClientId keeps its other permissions and gains the missing two'
Assert-That ($out.ClientId -eq 'client-x' -and $script:Tenant.Assignments.Count -eq 3 -and @($script:Tenant.Apps[1].keyCredentials).Count -eq 0) 'and gets consent for all three, and the certificate; the other app of that name gets nothing'
$ClientId = $null

# ---------------------------------------------------------------------------
Write-Host "`n2. The pipeline's plan, and a step in its own process" -ForegroundColor Cyan

. (Join-Path $root 'Invoke-CopilotPipeline.ps1')
$s = @{ SqlServer = 'sql01'; Database = 'CopilotAudit'; LicenseDatabase = 'CopilotLicenseEvents'; TrustServerCertificate = $true
        TenantId = 't'; ClientId = 'c'; CertificateThumbprint = 'AB'; TargetDomain = 'users.contoso.com'; EmployeeTypes = @('EMP')
        Dashboard = $true; HistoryDays = 90 }
$today = [datetime]::new(2026, 9, 26, 0, 0, 0, [System.DateTimeKind]::Utc)

# The certificates the run signs in with, for Admin > Health: the audit app's, and the agent workbook app's where it comes from SharePoint Online.
$one = Get-PipelineCertificateUse $s
Assert-That ($one.Count -eq 1 -and $one[0].Purpose -eq 'Purview' -and $one[0].Thumbprint -eq 'AB' -and $one[0].ClientId -eq 'c' -and $one[0].TenantId -eq 't') 'with no agent workbook, one certificate is tracked: the audit app''s'
$two = Get-PipelineCertificateUse ($s + @{ AgentWorkbookSiteUrl = 'https://contoso.sharepoint.com/sites/AI'; AgentWorkbookClientId = 'w'; AgentWorkbookCertificateThumbprint = " a1 b2`u{200E}c3 " })
Assert-That ($two.Count -eq 2 -and ($two.Purpose -join '|') -eq 'Purview|AgentWorkbook') 'with the workbook from SharePoint Online, two are tracked'
Assert-That ($two[1].Thumbprint -eq 'A1B2C3' -and $two[1].ClientId -eq 'w' -and $two[1].TenantId -eq 't') 'the workbook''s thumbprint is cleaned of the spaces and the invisible mark the certificate dialog copies, and its tenant is the pipeline''s unless it names its own'
$other = Get-PipelineCertificateUse ($s + @{ AgentWorkbookSiteUrl = 'https://x'; AgentWorkbookCertificateThumbprint = 'CD'; AgentWorkbookTenantId = 'fabrikam.onmicrosoft.com' })
Assert-That ($other[1].TenantId -eq 'fabrikam.onmicrosoft.com') 'a workbook in another tenant is recorded under that tenant'
$share = Get-PipelineCertificateUse ($s + @{ AgentWorkbookUrl = '\\fileserver\agents.xlsx'; AgentWorkbookCertificateThumbprint = 'CD' })
Assert-That ($share.Count -eq 1) 'a workbook from a share signs in as the task''s account: no certificate of its own to track'

$dir = Get-DirectoryStep -Setting $s
Assert-That ($dir.Count -eq 1 -and $dir[0].Name -is [string] -and $dir[0].Name -eq 'User directory from AD' -and $dir[0].Script -is [string] -and $dir[0].Script -like '*Export-UsersWithHierarchy-ToSql.ps1') `
    'a directory load asked for on the dashboard runs the nightly user directory step alone: one step, one script (3.5.1 ran the whole plan as one step)'
$noDomain = [ordered] @{}; foreach ($k in $s.Keys) { if ($k -ne 'TargetDomain') { $noDomain[$k] = $s[$k] } }
Assert-That ((Get-DirectoryStep -Setting $noDomain).Count -eq 0) 'and nothing when no users'' domain is set'
$n = Get-PipelineStep -Setting $s -Today $today -Root 'R:'
Assert-That (($n.Name -join '|') -eq 'User directory from AD|Copilot licenses from Graph|License events|Copilot interactions') 'nightly: the four steps, in the documented order'
$i = $n[3].Arguments
Assert-That ($i.Incremental -and $i.SessionLicenseDatabase -eq 'CopilotLicenseEvents' -and $i.Database -eq 'CopilotAudit' -and
             $i.ClientId -eq 'c' -and $i.CertificateThumbprint -eq 'AB' -and $i.TrustServerCertificate -and $n[3].Script -eq [System.IO.Path]::Combine('R:', 'Invoke-CopilotAuditBackfill.ps1')) `
    'nightly interactions: incremental, license-aware, signed in as the app'
$licOps = @($n[2].Arguments.Operations)
Assert-That ((($licOps | Select-Object -First 4) -join ',') -eq 'Change user license,Update user,Add user,Delete user' -and
             'BotCreate' -in $licOps -and 'BotUpdateOperation-BotPublish' -in $licOps -and $n[2].Arguments.Database -eq 'CopilotLicenseEvents') `
    'nightly license events: the four license operations, and Copilot Studio''s authoring ones (2.3.0)'
# DEPLOYMENT.md step 7, the license history by hand, passes the same list. It gave the four license operations
# alone, and a backfill refuses a different list, so a hand run and -History stopped each other.
$guide = [System.IO.File]::ReadAllText((Join-Path $root 'docs' 'DEPLOYMENT.md'))
$listed = [regex]::Match($guide, '(?s)\$licenseOps = (.+?)\r?\n\.\\Invoke-CopilotAuditBackfill\.ps1')
$docOps = @([regex]::Matches($listed.Groups[1].Value, "'([^']+)'") | ForEach-Object { $_.Groups[1].Value })
$hOps = @((Get-PipelineStep -Setting $s -History -Today $today)[1].Arguments.Operations)
Assert-That ($listed.Success -and (($docOps | Sort-Object) -join ',') -eq (($licOps | Sort-Object) -join ',') -and (($hOps | Sort-Object) -join ',') -eq (($licOps | Sort-Object) -join ',')) `
    "DEPLOYMENT.md step 7 loads the license history with the pipeline's own $($licOps.Count) operations, as -History does ($($docOps.Count) listed)"
Assert-That ((@($n[0].Arguments.EmployeeTypes) -join ',') -eq 'EMP' -and $n[0].Arguments.TargetDomain -eq 'users.contoso.com' -and -not $n[0].Arguments.ContainsKey('ClientId')) `
    'the directory step reads AD with no Graph sign-in'
# DepartmentAttribute, in the settings, is where the nightly directory load finds the department.
Assert-That (-not $n[0].Arguments.ContainsKey('DepartmentAttribute')) 'the directory step passes no -DepartmentAttribute unless the settings name one (it reads department)'
# OtherDomains (3.7.4): more users' domains, passed on with their own employee types.
$od = @{}; foreach ($k in $s.Keys) { $od[$k] = $s[$k] }; $od.OtherDomains = @('prod.contoso.net'); $od.OtherDomainEmployeeTypes = @()
$odStep = (Get-PipelineStep -Setting $od -Today $today -Root 'R:')[0]   # the directory step comes first, as $n[0] is
Assert-That ((@($odStep.Arguments.OtherDomains) -join ',') -eq 'prod.contoso.net' -and $odStep.Arguments.ContainsKey('OtherDomainEmployeeTypes') -and @($odStep.Arguments.OtherDomainEmployeeTypes).Count -eq 0 -and -not $n[0].Arguments.ContainsKey('OtherDomains')) `
    'OtherDomains and OtherDomainEmployeeTypes in the settings reach the directory step, and nothing when they are not set'
# -ReloadFromUtc reaches the Copilot interactions step only, and only when given.
$rl = Get-PipelineStep -Setting $s -Today $today -Root 'R:' -ReloadFromUtc ([datetime]::new(2026, 9, 1, 0, 0, 0, [DateTimeKind]::Utc))
$rlInter = @($rl | Where-Object Name -eq 'Copilot interactions')[0]
$rlLic = @($rl | Where-Object Name -eq 'License events')[0]
Assert-That ($rlInter.Arguments.ReloadFromUtc -eq [datetime]::new(2026, 9, 1, 0, 0, 0, [DateTimeKind]::Utc) -and -not $rlLic.Arguments.ContainsKey('ReloadFromUtc') -and
             -not @($n | Where-Object Name -eq 'Copilot interactions')[0].Arguments.ContainsKey('ReloadFromUtc')) `
    '-ReloadFromUtc reaches the Copilot interactions step only, and nothing when it is not given'
# -ReloadToUtc ends that reload: the interactions step's -EndDate, and nothing without -ReloadFromUtc.
$rt = Get-PipelineStep -Setting $s -Today $today -Root 'R:' -ReloadFromUtc ([datetime]::new(2026, 11, 1, 20, 0, 0, [DateTimeKind]::Utc)) -ReloadToUtc ([datetime]::new(2026, 11, 3, 15, 0, 0, [DateTimeKind]::Utc))
$rtInter = @($rt | Where-Object Name -eq 'Copilot interactions')[0]
$rtOnly = Get-PipelineStep -Setting $s -Today $today -Root 'R:' -ReloadToUtc ([datetime]::new(2026, 11, 3, 15, 0, 0, [DateTimeKind]::Utc))
Assert-That ($rtInter.Arguments.EndDate -eq [datetime]::new(2026, 11, 3, 15, 0, 0, [DateTimeKind]::Utc) -and
             -not @($rt | Where-Object Name -eq 'License events')[0].Arguments.ContainsKey('EndDate') -and
             -not @($rtOnly | Where-Object Name -eq 'Copilot interactions')[0].Arguments.ContainsKey('EndDate') -and
             -not $rlInter.Arguments.ContainsKey('EndDate')) `
    '-ReloadToUtc becomes the Copilot interactions step''s -EndDate, only together with -ReloadFromUtc'
# The Copilot Studio personal environments list: an optional step where both settings name it, as the workbook's app.
$se = Get-PipelineStep -Setting ($s + @{ StudioEnvironmentSiteUrl = 'https://contoso.sharepoint.com/sites/Onboarding'; StudioEnvironmentList = 'DevEnvironments'
                                         AgentWorkbookClientId = 'w'; AgentWorkbookCertificateThumbprint = 'AB' }) -Today $today -Root 'R:'
$seStep = @($se | Where-Object Name -eq 'Copilot Studio personal environments')[0]
$seNone = @((Get-PipelineStep -Setting ($s + @{ StudioEnvironmentSiteUrl = 'https://x' }) -Today $today -Root 'R:') | Where-Object Name -eq 'Copilot Studio personal environments')
Assert-That ($seStep -and $seStep.Optional -and $seStep.Arguments.List -eq 'DevEnvironments' -and $seStep.Arguments.ClientId -eq 'w' -and
             $seStep.Arguments.CertificateThumbprint -eq 'AB' -and $seNone.Count -eq 0) `
    'the personal environments list is an optional step where the site and the list are set, as the workbook''s app; none without the list'

# Its rows: one per person, an environment ID first, sign-ins lowercased, rows with no sign-in skipped.
. (Join-Path $root 'tools' 'Import-StudioEnvironments.ps1')
$conv = ConvertTo-StudioEnvironmentRow -Item @(
    @{ 'Title' = 'Ana@Contoso.com'; 'Environment ID' = ''; 'Request Status' = 'Requested'; 'Created' = [datetime]'2026-11-20' },
    @{ 'Title' = 'ana@contoso.com'; 'Environment ID' = 'env-1'; 'Request Status' = 'Environment Created'; 'Attestation' = $true; 'Created' = [datetime]'2026-11-01' },
    @{ 'Title' = 'ben@contoso.com'; 'Environment ID' = ''; 'Attestation' = 'No' },
    @{ 'Title' = ''; 'Environment ID' = 'env-9' },
    @{ 'Title' = 'not a sign-in'; 'Environment ID' = 'env-8' })
$ana = @($conv.Rows | Where-Object Upn -eq 'ana@contoso.com')
Assert-That ($conv.Rows.Count -eq 2 -and $conv.Skipped -eq 2 -and $ana.Count -eq 1 -and $ana[0].EnvironmentId -eq 'env-1' -and $ana[0].Attested -eq $true -and
             @($conv.Rows | Where-Object Upn -eq 'ben@contoso.com')[0].Attested -eq $false) `
    "personal environments: one row per person, the one with an environment wins, rows with no sign-in skipped ($($conv.Rows.Count) rows, $($conv.Skipped) skipped)"
# The agent onboarding tracker (a SharePoint list): an optional step where both settings name it, after the agent
# workbook (its rows are linked to the inventory the workbook loads), as the workbook's app unless it has its own.
$trS = $s + @{ AgentWorkbookSiteUrl = 'https://contoso.sharepoint.com/sites/AI'; AgentWorkbookClientId = 'w'; AgentWorkbookCertificateThumbprint = 'AB'
               AgentTrackerSiteUrl = 'https://contoso.sharepoint.com/sites/CoE'; AgentTrackerList = 'Agent Onboarding Tracker'; AgentTrackerAssetList = 'Reuse Catalog'
               AgentTrackerMaxDropPercent = 20 }
$trSteps = Get-PipelineStep -Setting $trS -Today $today -Root 'R:'
$trNames = @($trSteps | ForEach-Object Name)
$trStep = @($trSteps | Where-Object Name -eq 'Agent onboarding tracker')[0]
Assert-That ($trStep -and $trStep.Optional -and $trStep.Script -eq [System.IO.Path]::Combine('R:', 'tools/Import-AgentTracker.ps1') -and $trStep.Arguments.List -eq 'Agent Onboarding Tracker' -and
             $trStep.Arguments.SiteUrl -eq 'https://contoso.sharepoint.com/sites/CoE' -and $trStep.Arguments.AssetList -eq 'Reuse Catalog' -and $trStep.Arguments.ClientId -eq 'w' -and
             $trStep.Arguments.CertificateThumbprint -eq 'AB' -and $trStep.Arguments.TenantId -eq 't' -and $trStep.Arguments.MaxDropPercent -eq 20) `
    'the agent onboarding tracker is an optional step where the site and the list are set, as the workbook''s app, with its reuse catalog and its delete guard setting'
Assert-That ([array]::IndexOf($trNames, 'Agent workbook from Excel') -ge 0 -and [array]::IndexOf($trNames, 'Agent workbook from Excel') -lt [array]::IndexOf($trNames, 'Agent onboarding tracker')) `
    "and it comes after the agent workbook step, whose inventory it links to ($($trNames -join ' | '))"
$trOwn = @((Get-PipelineStep -Setting ($trS + @{ AgentTrackerClientId = 'own'; AgentTrackerCertificateThumbprint = 'CD'; AgentTrackerTenantId = 'fabrikam.onmicrosoft.com' }) -Today $today -Root 'R:') | Where-Object Name -eq 'Agent onboarding tracker')[0]
Assert-That ($trOwn.Arguments.ClientId -eq 'own' -and $trOwn.Arguments.CertificateThumbprint -eq 'CD' -and $trOwn.Arguments.TenantId -eq 'fabrikam.onmicrosoft.com') 'an app of its own, where the settings name one'
$trNone = @((Get-PipelineStep -Setting ($s + @{ AgentTrackerSiteUrl = 'https://contoso.sharepoint.com/sites/CoE' }) -Today $today -Root 'R:') | Where-Object Name -eq 'Agent onboarding tracker')
$trNoAsset = @((Get-PipelineStep -Setting ($s + @{ AgentTrackerSiteUrl = 'https://x'; AgentTrackerList = 'L' }) -Today $today -Root 'R:') | Where-Object Name -eq 'Agent onboarding tracker')[0]
Assert-That ($trNone.Count -eq 0 -and -not $trNoAsset.Arguments.ContainsKey('AssetList') -and -not $trNoAsset.Arguments.ContainsKey('MaxDropPercent')) 'none without the list; no reuse catalog or percentage unless the settings name them'
# The business wins (a SharePoint list): an optional step right after the tracker where the settings name the list, on
# the tracker's site and as the tracker's app (else the workbook's) unless the settings name its own.
$bwS = $trS + @{ BusinessWinsList = 'Business Wins'; BusinessWinsMaxDropPercent = 10 }
$bwSteps = Get-PipelineStep -Setting $bwS -Today $today -Root 'R:'
$bwNames = @($bwSteps | ForEach-Object Name)
$bwStep = @($bwSteps | Where-Object Name -eq 'Business wins')[0]
Assert-That ($bwStep -and $bwStep.Optional -and $bwStep.Script -eq [System.IO.Path]::Combine('R:', 'tools/Import-BusinessWins.ps1') -and $bwStep.Arguments.List -eq 'Business Wins' -and
             $bwStep.Arguments.SiteUrl -eq 'https://contoso.sharepoint.com/sites/CoE' -and $bwStep.Arguments.ClientId -eq 'w' -and $bwStep.Arguments.CertificateThumbprint -eq 'AB' -and
             $bwStep.Arguments.TenantId -eq 't' -and $bwStep.Arguments.MaxDropPercent -eq 10 -and -not $bwStep.Arguments.ContainsKey('AssetList')) `
    'the business wins are an optional step where the list is set, on the tracker''s site, as the workbook''s app, with their own delete guard setting'
Assert-That ([array]::IndexOf($bwNames, 'Agent onboarding tracker') -ge 0 -and [array]::IndexOf($bwNames, 'Business wins') -eq [array]::IndexOf($bwNames, 'Agent onboarding tracker') + 1) `
    "and the step comes right after the agent onboarding tracker ($($bwNames -join ' | '))"
$bwTr = @((Get-PipelineStep -Setting ($bwS + @{ AgentTrackerClientId = 'tr'; AgentTrackerCertificateThumbprint = 'EF'; AgentTrackerTenantId = 'fabrikam.onmicrosoft.com' }) -Today $today -Root 'R:') | Where-Object Name -eq 'Business wins')[0]
Assert-That ($bwTr.Arguments.ClientId -eq 'tr' -and $bwTr.Arguments.CertificateThumbprint -eq 'EF' -and $bwTr.Arguments.TenantId -eq 'fabrikam.onmicrosoft.com') 'the tracker''s own app, where the settings name one'
$bwOwn = @((Get-PipelineStep -Setting ($bwS + @{ AgentTrackerClientId = 'tr'; AgentTrackerCertificateThumbprint = 'EF'; BusinessWinsSiteUrl = 'https://contoso.sharepoint.com/sites/Wins'
                                                 BusinessWinsClientId = 'own'; BusinessWinsCertificateThumbprint = 'CD'; BusinessWinsTenantId = 'contoso.onmicrosoft.com' }) -Today $today -Root 'R:') | Where-Object Name -eq 'Business wins')[0]
Assert-That ($bwOwn.Arguments.SiteUrl -eq 'https://contoso.sharepoint.com/sites/Wins' -and $bwOwn.Arguments.ClientId -eq 'own' -and $bwOwn.Arguments.CertificateThumbprint -eq 'CD' -and
             $bwOwn.Arguments.TenantId -eq 'contoso.onmicrosoft.com') 'a site and an app of their own, where the settings name them'
$bwNone = @((Get-PipelineStep -Setting $trS -Today $today -Root 'R:') | Where-Object Name -eq 'Business wins')
$bwNoSite = @((Get-PipelineStep -Setting ($s + @{ BusinessWinsList = 'Business Wins' }) -Today $today -Root 'R:') | Where-Object Name -eq 'Business wins')
$bwAlone = @((Get-PipelineStep -Setting ($s + @{ BusinessWinsList = 'Business Wins'; BusinessWinsSiteUrl = 'https://contoso.sharepoint.com/sites/Wins' }) -Today $today -Root 'R:') | Where-Object Name -eq 'Business wins')
Assert-That ($bwNone.Count -eq 0 -and $bwNoSite.Count -eq 0 -and $bwAlone.Count -eq 1 -and $bwAlone[0].Arguments.SiteUrl -eq 'https://contoso.sharepoint.com/sites/Wins' -and
             -not $bwAlone[0].Arguments.ContainsKey('MaxDropPercent')) 'none without the list, or with no site known; a site of their own needs no tracker; no percentage unless the settings set one'

# Its rows: values as the list gives them, the review columns, a row with no name and no ID skipped.
. (Join-Path $root 'tools' 'Import-AgentTracker.ps1')
$trSql = [System.IO.File]::ReadAllText((Join-Path $root 'sql' 'Create-CopilotDashboardSchema.sql'))
$trDef = [regex]::Match($trSql, '(?s)CREATE TABLE dash\.AgentTracker\s*\((.+?)\n    \);').Groups[1].Value
$trLen = @{}; foreach ($m in [regex]::Matches($trDef, '(?m)^\s+(\w+)\s+NVARCHAR\((\d+)\)')) { if ($m.Groups[1].Value -ne 'InventoryAgentId') { $trLen[$m.Groups[1].Value] = [int] $m.Groups[2].Value } }
$trDiff = @($trLen.Keys | Where-Object { $script:TrackerTextLength[$_] -ne $trLen[$_] }) + @($script:TrackerTextLength.Keys | Where-Object { -not $trLen.ContainsKey($_) })
Assert-That ($trLen.Count -eq 20 -and $trDiff.Count -eq 0) "the loader cuts each text read from the list to its column's length in dash.AgentTracker ($($trLen.Count) text columns; differ: $($trDiff -join ', '))"
$trMap = [ordered]@{ AgentName = 'Title'; AgentId = 'AgentId'; Environment = 'Environment'; TechnicalOwner = 'Technical Owner'; BusinessOwner = 'Business Owner'
                     BusinessArea = 'Business Area'; UseCase = 'Use Case'; Category = 'Category'; Wave = 'Onboarding Wave'; AssignedTo = 'Assigned to'
                     SharedUsers = 'Number of Users Shared'; QualifiedIntakeDate = 'Qualified Intake Date'; ProductionDate = 'Production Date'
                     ExpectedHours = 'Expected Value'; ValidatedHours = 'Validated Value'; ValidatedAmount = 'Validated Financial Value'; ExceptionApproved = 'Exception Approved' }
$trControls = 'Security Review', 'Privacy Review', 'DLP Review'
$avery = [pscustomobject]@{ Email = 'Avery.Morgan@Contoso.com'; LookupValue = 'Avery Morgan' }
$casey = [pscustomobject]@{ Email = ''; LookupValue = 'Casey Kim' }
$trItems = @(
    @{ ID = 1; Title = ' Invoice Helper '; AgentId = 'agent-dev-1'; 'Technical Owner' = $avery; 'Business Owner' = @($avery, $casey); 'Business Area' = [pscustomobject]@{ LookupValue = 'Finance' }
       Category = @('Sales', 'Service'); 'Use Case' = ('x' * 2500); 'Assigned to' = $casey; 'Number of Users Shared' = '35'; 'Qualified Intake Date' = '2026-10-05'
       'Production Date' = [datetime] '2026-11-02'; 'Expected Value' = '1,200'; 'Validated Value' = 1200.5; 'Validated Financial Value' = 'n/a'; 'Exception Approved' = 'Yes'
       'Security Review' = $true; 'Privacy Review' = ' Approved '; Created = [datetime]::new(2026, 10, 1, 8, 0, 0, [DateTimeKind]::Utc) },
    @{ ID = 2; Title = 'Travel Planner'; 'Technical Owner' = 'Jordan.Lee@Contoso.com'; 'Expected Value' = '1200.5'; 'Qualified Intake Date' = 'not a date'; 'Exception Approved' = 'No'
       'Security Review' = $false; 'Privacy Review' = '' },
    @{ ID = 3; Title = 'HR Assistant'; 'Technical Owner' = 'someone@contoso.com' },
    @{ ID = 4; Title = ''; AgentId = '  ' },
    @{ ID = 5; Title = ''; AgentId = "agent-id-only; agent-unknown`nAGENT-ID-ONLY,agent-other" },
    @{ ID = 6; Title = 'Nobody Knows' },
    @{ ID = 7; Title = 'Invoice Helper'; AgentId = 'agent-dev-1, agent-test-1;agent-prod-1' },
    @{ ID = 8; Title = 'invoice helper'; 'Technical Owner' = 'avery.morgan@contoso.com' },
    @{ Title = 'No item ID' })
$trConv = ConvertTo-AgentTrackerRow -Item $trItems -ColumnMap $trMap -ControlName $trControls
$r1 = @($trConv.Rows | Where-Object ItemId -eq 1)[0]; $r2 = @($trConv.Rows | Where-Object ItemId -eq 2)[0]; $r5 = @($trConv.Rows | Where-Object ItemId -eq 5)[0]
Assert-That ($trConv.Rows.Count -eq 7 -and $trConv.Skipped -eq 2 -and -not @($trConv.Rows | Where-Object ItemId -eq 4)) "a row with no agent name and no agent ID, and one with no item ID, are skipped and counted ($($trConv.Rows.Count) rows, $($trConv.Skipped) skipped)"
Assert-That ($r1.AgentName -eq 'Invoice Helper' -and $r1.TechnicalOwner -eq 'avery.morgan@contoso.com' -and $r1.BusinessOwner -eq 'avery.morgan@contoso.com' -and
             $r1.AssignedTo -eq 'Casey Kim' -and $r2.TechnicalOwner -eq 'jordan.lee@contoso.com') `
    'a person is their e-mail, lowercased (the first of several people), else their name; e-mail text is lowercased too'
Assert-That ($r1.BusinessArea -eq 'Finance' -and $r1.Category -eq 'Sales; Service' -and $r1.UseCase.Length -eq 2000) 'a lookup is its value, several choices are joined, a long text is cut to its column'
Assert-That ($r1.ExpectedHours -eq 1200 -and $r2.ExpectedHours -eq 1200.5 -and $r1.ValidatedHours -eq 1200.5 -and $null -eq $r1.ValidatedAmount -and $r1.SharedUsers -eq 35 -and $r1.SharedUsers -is [int]) `
    'numbers from numbers and from text such as 1,200 and 1200.5; text that is not a number is empty; the users shared as a whole number'
Assert-That ($r1.QualifiedIntakeDate -eq [datetime] '2026-10-05' -and $r1.ProductionDate -eq [datetime] '2026-11-02' -and $null -eq $r2.QualifiedIntakeDate -and
             $r1.ItemCreatedUtc -eq [datetime]::new(2026, 10, 1, 8, 0, 0, [DateTimeKind]::Utc)) 'dates from dates and from text; text that is not a date is empty'
Assert-That ($r1.ExceptionApproved -eq $true -and $r2.ExceptionApproved -eq $false -and $null -eq $r1.Wave) 'an exception approved is yes or no; a mapped column the list does not have stays empty'
Assert-That ((@($r5.AgentIds) -join '|') -eq 'agent-id-only|agent-unknown|agent-other' -and $r5.TrackerAgentId -like "agent-id-only; agent-unknown*") `
    "several agent IDs, split on semicolons, commas, spaces and new lines, once each; the column's text is kept ($(@($r5.AgentIds) -join '|'))"
$c1 = @($trConv.Controls | Where-Object ItemId -eq 1); $c2 = @($trConv.Controls | Where-Object ItemId -eq 2)
Assert-That ((@($c1 | ForEach-Object { "$($_.ControlName)=$($_.Value)" }) -join ',') -eq 'Security Review=Yes,Privacy Review=Approved' -and
             (@($c2 | ForEach-Object { "$($_.ControlName)=$($_.Value)" }) -join ',') -eq 'Security Review=No,Privacy Review=' -and $null -eq $c2[1].Value -and
             @($trConv.Controls | Where-Object ControlName -eq 'DLP Review').Count -eq 0) `
    'the review columns: Yes or No, else the text, empty when empty; a review column the list does not have gives no answers'
$trSetup = [pscustomobject]@{ ColumnMap = $trMap; Controls = $trControls }
$trMissing = @(Get-MissingColumn -Setup $trSetup -Columns @('ID', 'Title', 'AgentId', 'Technical Owner', 'Security Review') -ListName 'L')
$trNoName = try { [void] (Get-MissingColumn -Setup $trSetup -Columns @('ID', 'Name') -ListName 'The list L'); '' } catch { "$_" }
Assert-That ($trMissing -contains 'Onboarding Wave' -and $trMissing -contains 'DLP Review' -and $trMissing -notcontains 'Title' -and $trNoName -like "*no column 'Title'*Its columns: ID, Name.") `
    "a mapped column the list does not have is recorded, not an error; only the agent's name is required ($trNoName)"

# The links: every copy of the agent, by ID and by name in each environment; the copy that counts.
$inv = @(
    [pscustomobject]@{ InventoryAgentId = 'agent-dev-1'; AgentName = 'Invoice Helper'; OwnerUpn = 'avery.morgan@contoso.com'; Environment = 'Avery Morgan (default)'; InProduction = $false; LastPublishedAt = [datetime] '2026-09-01' },
    [pscustomobject]@{ InventoryAgentId = 'agent-test-1'; AgentName = 'Invoice Helper'; OwnerUpn = 'Avery.Morgan@contoso.com'; Environment = 'CoE Development'; InProduction = $false; LastPublishedAt = [datetime] '2026-10-01' },
    [pscustomobject]@{ InventoryAgentId = 'agent-prod-1'; AgentName = 'Invoice Helper'; OwnerUpn = 'coe.service@contoso.com'; Environment = 'CoE'; InProduction = $true; LastPublishedAt = [datetime] '2026-11-01' },
    [pscustomobject]@{ InventoryAgentId = 'agent-hr-1'; AgentName = 'HR Assistant'; OwnerUpn = 'jordan.lee@contoso.com'; Environment = 'CoE Development'; InProduction = $false; LastPublishedAt = $null },
    [pscustomobject]@{ InventoryAgentId = 'agent-hr-2'; AgentName = 'HR Assistant'; OwnerUpn = 'casey.kim@contoso.com'; Environment = 'coe development'; InProduction = $false; LastPublishedAt = $null },
    [pscustomobject]@{ InventoryAgentId = 'agent-travel-1'; AgentName = 'Travel Planner'; OwnerUpn = 'jordan.lee@contoso.com'; Environment = 'CoE'; InProduction = $true; LastPublishedAt = $null },
    [pscustomobject]@{ InventoryAgentId = 'agent-travel-2'; AgentName = 'Travel Planner'; OwnerUpn = 'riley.chen@contoso.com'; Environment = 'CoE'; InProduction = $true; LastPublishedAt = $null },
    [pscustomobject]@{ InventoryAgentId = 'agent-id-only'; AgentName = 'Something Else'; OwnerUpn = $null; Environment = $null; InProduction = $false; LastPublishedAt = $null })
$lk = @{}; foreach ($l in @(Get-AgentTrackerLink -Row $trConv.Rows -Inventory $inv -ProductionEnvironment @())) { $lk[$l.ItemId] = $l }
$linkText = { param($l) (@($l.Links | Sort-Object InventoryAgentId | ForEach-Object { "$($_.InventoryAgentId):$($_.MatchKind):$([int] $_.IsProduction)" }) -join ',') }
Assert-That ((& $linkText $lk[1]) -eq 'agent-dev-1:Id:0,agent-prod-1:Name:1,agent-test-1:NameOwner:0' -and $lk[1].MatchKind -eq 'Id' -and $lk[1].InventoryAgentId -eq 'agent-prod-1') `
    "a row with one ID links that copy by its ID, and the copies in the other environments by name (with the owner where it is the row's); the copy in production counts ($(& $linkText $lk[1]))"
Assert-That ((& $linkText $lk[8]) -eq 'agent-dev-1:NameOwner:0,agent-prod-1:Name:1,agent-test-1:NameOwner:0' -and $lk[8].MatchKind -eq 'NameOwner' -and $lk[8].InventoryAgentId -eq 'agent-prod-1') `
    "a row with no ID links the agent's copies in three environments by its name ($(& $linkText $lk[8]))"
Assert-That ((& $linkText $lk[7]) -eq 'agent-dev-1:Id:0,agent-prod-1:Id:1,agent-test-1:Id:0' -and $lk[7].MatchKind -eq 'Id' -and $lk[1].Links.Count -eq 3) `
    'a row that gives the three IDs links the three copies by ID; the same agent may link to two rows'
Assert-That ((& $linkText $lk[2]) -eq 'agent-travel-1:NameOwner:1' -and $lk[2].MatchKind -eq 'NameOwner' -and $lk[2].InventoryAgentId -eq 'agent-travel-1') `
    'two agents with the name in one environment: the one with the row''s owner links (NameOwner)'
Assert-That ($lk[3].Links.Count -eq 0 -and $lk[3].MatchKind -eq 'Ambiguous' -and $null -eq $lk[3].InventoryAgentId) 'two agents with the name in one environment and neither the row''s owner: none links, Ambiguous'
Assert-That ((& $linkText $lk[5]) -eq 'agent-id-only:Id:0' -and $lk[5].MatchKind -eq 'Id' -and $lk[6].MatchKind -eq 'None' -and $lk[6].Links.Count -eq 0) 'an ID not in the inventory links nothing; a row with no match is None'
$lkDev = @{}; foreach ($l in @(Get-AgentTrackerLink -Row $trConv.Rows -Inventory $inv -ProductionEnvironment @(' coe development '))) { $lkDev[$l.ItemId] = $l }
$lkNone = @{}; foreach ($l in @(Get-AgentTrackerLink -Row $trConv.Rows -Inventory $inv -ProductionEnvironment @('Elsewhere'))) { $lkNone[$l.ItemId] = $l }
Assert-That ($lkDev[1].InventoryAgentId -eq 'agent-test-1' -and (& $linkText $lkDev[1]) -eq 'agent-dev-1:Id:0,agent-prod-1:Name:0,agent-test-1:NameOwner:1' -and
             $lkNone[1].InventoryAgentId -eq 'agent-dev-1' -and $lkNone[8].InventoryAgentId -eq 'agent-test-1') `
    'with production environments set, the copy in one of them counts, whatever the workbook says; with none of the copies there, an ID link first, then the owner''s, then the latest published'

# The business wins: values as the list gives them, a status by the words, an amount only in hours, a count or a
# percent, the metrics as the directory writes them, the agent by the first of its IDs the inventory has.
. (Join-Path $root 'tools' 'Import-BusinessWins.ps1')
$bwSql = [System.IO.File]::ReadAllText((Join-Path $root 'sql' 'Create-CopilotDashboardSchema.sql'))
$bwDef = [regex]::Match($bwSql, '(?s)CREATE TABLE dash\.BusinessWin\s*\((.+?)\n    \);').Groups[1].Value
$bwLen = @{}; foreach ($m in [regex]::Matches($bwDef, '(?m)^\s+(\w+)\s+NVARCHAR\((\d+)\)')) { if ($m.Groups[1].Value -ne 'InventoryAgentId') { $bwLen[$m.Groups[1].Value] = [int] $m.Groups[2].Value } }
$bwDiff = @($bwLen.Keys | Where-Object { $script:WinTextLength[$_] -ne $bwLen[$_] }) + @($script:WinTextLength.Keys | Where-Object { -not $bwLen.ContainsKey($_) })
$bwCols = @([regex]::Matches($bwDef, '(?m)^\s+(\w+)\s+(?:INT|NVARCHAR|VARCHAR|DECIMAL|DATE|DATETIME2)\b') | ForEach-Object { $_.Groups[1].Value })
Assert-That ($bwLen.Count -eq 13 -and $bwDiff.Count -eq 0 -and ($bwCols -join ',') -eq ((@('ItemId') + $script:WinColumn) -join ',')) `
    "the loader cuts each text to its column's length in dash.BusinessWin and writes its columns in order ($($bwLen.Count) text columns; differ: $($bwDiff -join ', '))"
$bwSeed = [regex]::Match($bwSql, '(?s)INSERT INTO dash\.BusinessWinColumn.+?WHERE NOT EXISTS').Value
$bwMap = [ordered]@{}; foreach ($m in [regex]::Matches($bwSeed, "\(\d+, '(\w+)', N'([^']+)'\)")) { $bwMap[$m.Groups[1].Value] = $m.Groups[2].Value }
Assert-That ($bwMap.Count -eq 16 -and @($bwMap.Keys | Where-Object { -not $script:WinFieldColumn.Contains($_) }).Count -eq 0 -and @($script:WinFieldColumn.Keys | Where-Object { -not $bwMap.Contains($_) }).Count -eq 0) `
    "every field dash.BusinessWinColumn seeds is one the loader reads, and the other way round ($($bwMap.Count))"
$bwWord = @{ Validated = Split-BusinessWinWord 'Validated; Approved ;' 'x'; Review = Split-BusinessWinWord '' 'Under review;In review'; Rejected = Split-BusinessWinWord ' ; ' 'Rejected' }
Assert-That ((@($bwWord.Validated) -join '|') -eq 'Validated|Approved' -and (@($bwWord.Review) -join '|') -eq 'Under review|In review' -and (@($bwWord.Rejected) -join '|') -eq 'Rejected') `
    'the status words: a setting''s words, trimmed, else the installed default where the setting is empty'
Assert-That ((ConvertTo-BusinessWinUnit ' Hours a Year ') -eq 'HoursYear' -and (ConvertTo-BusinessWinUnit 'hours/year') -eq 'HoursYear' -and (ConvertTo-BusinessWinUnit 'Annual  hours') -eq 'HoursYear' -and
             (ConvertTo-BusinessWinUnit 'HOURS') -eq 'HoursOnce' -and (ConvertTo-BusinessWinUnit 'one-time hours') -eq 'HoursOnce' -and (ConvertTo-BusinessWinUnit 'Items') -eq 'Count' -and
             (ConvertTo-BusinessWinUnit '%') -eq 'Percent' -and (ConvertTo-BusinessWinUnit 'Percentage') -eq 'Percent') 'a unit in any of its words, any case, spaces trimmed'
Assert-That ($null -eq (ConvertTo-BusinessWinUnit 'USD') -and $null -eq (ConvertTo-BusinessWinUnit 'Dollars') -and $null -eq (ConvertTo-BusinessWinUnit '$') -and $null -eq (ConvertTo-BusinessWinUnit 'days') -and
             $null -eq (ConvertTo-BusinessWinUnit '') -and $null -eq (Get-WinNumber '$5,000') -and $null -eq (Get-WinNumber '5000 EUR') -and (Get-WinNumber '1,200.5') -eq 1200.5 -and (Get-WinNumber '15%') -eq 15) `
    'money is never a unit, and an amount with a currency sign is not a number'
Assert-That ((Get-WinNumber '1,200') -eq 1200 -and (Get-WinNumber '12,500.5') -eq 12500.5 -and (Get-WinNumber ' 1 200 ') -eq 1200 -and
             $null -eq (Get-WinNumber '12,5') -and $null -eq (Get-WinNumber '1,20') -and $null -eq (Get-WinNumber '1,2000') -and $null -eq (Get-WinNumber '0,75')) `
    'a comma is a thousands separator only: a decimal comma is not read, rather than read ten or a hundred times too large'
Assert-That ((Get-BusinessWinStatus 'approved' $true $bwWord) -eq 'Validated' -and (Get-BusinessWinStatus 'Approved' $false $bwWord) -eq 'Claimed' -and (Get-BusinessWinStatus ' in review ' $false $bwWord) -eq 'UnderReview' -and
             (Get-BusinessWinStatus 'Rejected' $true $bwWord) -eq 'Rejected' -and (Get-BusinessWinStatus 'Submitted' $true $bwWord) -eq 'Claimed' -and (Get-BusinessWinStatus '' $true $bwWord) -eq 'Claimed') `
    'a status by the words: validated only with a validation date, else claimed; under review, rejected; any other word or none is claimed'
$bwRefs = (ConvertTo-BusinessWinMetricRef 'M-210, M210; m 1 and M-0045, team 5, MM-7, M-3x') -join '|'
Assert-That ($bwRefs -eq 'M-210|M-001|M-045' -and (ConvertTo-BusinessWinMetricRef '').Count -eq 0) `
    "metric numbers written M-210, M210 or m 1 are read as the directory writes them, once each; other text is not a metric ($bwRefs)"
$bwColMap = [ordered]@{}; foreach ($k in $bwMap.Keys) { $bwColMap[$k] = $bwMap[$k] }; $bwColMap['CopilotApp'] = 'App Not On The List'
$dana = [pscustomobject]@{ Email = 'Dana.Smith@Contoso.com'; LookupValue = 'Dana Smith' }
$bwItems = @(
    @{ ID = 1; Title = ' Faster invoice approvals '; 'Use Case' = ('u' * 500); Team = 'Finance'; 'Agent ID' = 'agent-gone; AGENT-INV-1, agent-inv-2'; Amount = '1,200'; Unit = 'Hours a year'
       Status = 'Approved'; 'Validated By' = $dana; 'Validated On' = [datetime] '2026-11-02'; Metrics = 'M-001; m210, M-999'; 'Created By' = 'Riley.Chen@Contoso.com'
       Evidence = [pscustomobject]@{ Url = 'https://contoso.sharepoint.com/sites/CoE/report.aspx'; Description = 'Report' }; Created = [datetime]::new(2026, 10, 1, 8, 0, 0, [DateTimeKind]::Utc) },
    @{ ID = 2; Title = 'Contract reviews'; Amount = '$25,000'; Unit = 'Count'; Status = 'Validated' },
    @{ ID = 3; Title = 'Fewer escalations'; Amount = '12'; Unit = 'USD'; Status = 'Under review'; 'Agent ID' = 'agent-unknown' },
    @{ ID = 4; Title = 'Faster close'; Amount = '40'; Status = ' rejected ' },
    @{ ID = 5; Title = 'Quality checks'; Amount = '15%'; Unit = 'Percent'; Status = 'Validated'; 'Validated On' = 'not a date'; Metrics = 'see M-500' },
    @{ ID = 6; Title = 'Onboarding'; Unit = 'Hours once'; Status = '' },
    @{ ID = 7; Title = '  ' },
    @{ ID = 1; Title = 'The same item again' },
    @{ Title = 'No item ID' })
$bwConv = ConvertTo-BusinessWinRow -Item $bwItems -ColumnMap $bwColMap -Word $bwWord -InventoryAgentId @('agent-inv-1', 'agent-inv-2') -KnownMetric @('M-001', 'M-210', 'M-500')
$bwR = @{}; foreach ($r in $bwConv.Rows) { $bwR[$r.ItemId] = $r }
Assert-That ($bwConv.Rows.Count -eq 6 -and $bwConv.Skipped -eq 3 -and -not $bwR.ContainsKey(7)) "a row with no title, one with no item ID and an item ID seen before are skipped and counted ($($bwConv.Rows.Count) rows, $($bwConv.Skipped) skipped)"
Assert-That ($bwR[1].Title -eq 'Faster invoice approvals' -and $bwR[1].UseCase.Length -eq 400 -and $bwR[1].ValidatedBy -eq 'dana.smith@contoso.com' -and $bwR[1].SubmittedBy -eq 'riley.chen@contoso.com' -and
             $bwR[1].Evidence -eq 'https://contoso.sharepoint.com/sites/CoE/report.aspx' -and $null -eq $bwR[1].CopilotApp -and $bwR[1].ItemCreatedUtc -eq [datetime]::new(2026, 10, 1, 8, 0, 0, [DateTimeKind]::Utc)) `
    'a person is their e-mail, lowercased; a link its address; a long text is cut to its column; a mapped column the list does not have stays empty'
Assert-That ($bwR[1].Unit -eq 'HoursYear' -and $bwR[1].Amount -eq 1200 -and $bwR[1].UnitText -eq 'Hours a year' -and $null -eq $bwR[2].Amount -and $bwR[2].Unit -eq 'Count' -and
             $null -eq $bwR[3].Amount -and $null -eq $bwR[3].Unit -and $bwR[3].UnitText -eq 'USD' -and $null -eq $bwR[4].Amount -and $null -eq $bwR[4].Unit -and
             $bwR[5].Amount -eq 15 -and $bwR[5].Unit -eq 'Percent' -and $bwR[6].Unit -eq 'HoursOnce' -and $null -eq $bwR[6].Amount -and $bwConv.UnitsNotRead -eq 3) `
    "an amount is kept only as a number in hours, a count or a percent: money, a currency unit or no unit is not read, and counted ($($bwConv.UnitsNotRead))"
Assert-That ($bwR[1].Status -eq 'Validated' -and $bwR[2].Status -eq 'Claimed' -and $bwR[3].Status -eq 'UnderReview' -and $bwR[4].Status -eq 'Rejected' -and $bwR[5].Status -eq 'Claimed' -and $null -eq $bwR[5].ValidatedDate -and
             $bwR[6].Status -eq 'Claimed' -and $bwR[1].ListStatus -eq 'Approved' -and $bwConv.ValidatedNoDate -eq 2) `
    "validated with a validation date; called validated with none (or one that is not a date) is claimed, and counted ($($bwConv.ValidatedNoDate))"
Assert-That ($bwR[1].MetricRefs -eq 'M-001; M-210; M-999' -and $bwR[5].MetricRefs -eq 'M-500' -and $bwConv.UnknownMetrics -eq 'M-999' -and
             $null -eq (ConvertTo-BusinessWinRow -Item @($bwItems[0]) -ColumnMap $bwColMap -Word $bwWord -InventoryAgentId @() -KnownMetric $null).UnknownMetrics) `
    "the metrics as the directory writes them, those it does not have kept and named on the load; with no directory, none is called unknown ($($bwConv.UnknownMetrics))"
Assert-That ($bwR[1].InventoryAgentId -eq 'agent-inv-1' -and $bwR[1].AgentIdText -eq 'agent-gone; AGENT-INV-1, agent-inv-2' -and $null -eq $bwR[3].InventoryAgentId -and
             $bwConv.AgentsMatched -eq 1 -and $bwConv.AgentsUnmatched -eq 1) `
    "the agent is the first of the row's IDs the inventory has, as the inventory writes it; a row with IDs the inventory does not have is unmatched ($($bwConv.AgentsMatched) matched, $($bwConv.AgentsUnmatched) unmatched)"
$bwSetup = [pscustomobject]@{ ColumnMap = $bwColMap }
$bwMissing = @(Get-BusinessWinMissingColumn -Setup $bwSetup -Columns @('ID', 'Title', 'Team', 'Amount') -ListName 'L')
$bwNoTitle = try { [void] (Get-BusinessWinMissingColumn -Setup $bwSetup -Columns @('ID', 'Name') -ListName 'The list L'); '' } catch { "$_" }
Assert-That ($bwMissing -contains 'App Not On The List' -and $bwMissing -contains 'Status' -and $bwMissing -notcontains 'Title' -and $bwNoTitle -like "*no column 'Title'*Its columns: ID, Name.") `
    "a mapped column the list does not have is recorded, not an error; only the title is required ($bwNoTitle)"
$bwMetrics = Read-BusinessWinMetric -Path (Join-Path $root 'docs' 'metrics.json')
Assert-That (@($bwMetrics).Count -gt 100 -and $bwMetrics -contains 'M-001' -and $null -eq (Read-BusinessWinMetric -Path (Join-Path $tmp 'no-metrics.json'))) `
    "the known metrics are the directory's refs ($(@($bwMetrics).Count)); with no directory beside the scripts, nothing is checked"
$dn = Get-PipelineStep -Setting ($s + @{ DepartmentAttribute = @('extensionAttribute8', 'department') }) -Today $today -Root 'R:'
Assert-That ((@($dn[0].Arguments.DepartmentAttribute) -join ',') -eq 'extensionAttribute8,department') 'DepartmentAttribute in the settings reaches the directory step, in order'
$dn1 = Get-PipelineStep -Setting ($s + @{ DepartmentAttribute = 'extensionAttribute8' }) -Today $today -Root 'R:'
Assert-That ((@($dn1[0].Arguments.DepartmentAttribute) -join ',') -eq 'extensionAttribute8') 'one attribute written as a string works too'
$dn0 = Get-PipelineStep -Setting ($s + @{ DepartmentAttribute = @() }) -Today $today -Root 'R:'
Assert-That (-not $dn0[0].Arguments.ContainsKey('DepartmentAttribute')) 'an empty DepartmentAttribute passes nothing'

$h = Get-PipelineStep -Setting $s -History -Today $today -Root 'R:'
# The audit search settings: how long a Purview search may run before it is submitted again, and how many run at once.
Assert-That (-not $n[2].Arguments.ContainsKey('QueryTimeoutMinutes') -and -not $n[3].Arguments.ContainsKey('MaxQueriesInFlight')) `
    'with no search settings in the file, the searches keep the loader''s own defaults (240 minutes, 8 at once)'
$sn = Get-PipelineStep -Setting ($s + @{ AuditSearchTimeoutMinutes = 600; AuditSearchesInFlight = '4' }) -Today $today -Root 'R:'
$sh = Get-PipelineStep -Setting ($s + @{ AuditSearchTimeoutMinutes = 600; AuditSearchesInFlight = '4' }) -History -Today $today -Root 'R:'
$searches = @($sn + $sh | Where-Object { $_.Script -like '*Invoke-CopilotAuditBackfill.ps1' })
Assert-That ($searches.Count -eq 4 -and @($searches | Where-Object { $_.Arguments.QueryTimeoutMinutes -ne 600 -or $_.Arguments.MaxQueriesInFlight -ne 4 }).Count -eq 0) `
    'AuditSearchTimeoutMinutes and AuditSearchesInFlight reach every audit search load, nightly and history'
Assert-That (@($sn + $sh | Where-Object { $_.Script -notlike '*Invoke-CopilotAuditBackfill.ps1' -and ($_.Arguments.ContainsKey('QueryTimeoutMinutes') -or $_.Arguments.ContainsKey('MaxQueriesInFlight')) }).Count -eq 0) `
    'and no other step'
$bp = (Get-Command (Join-Path $root 'Invoke-CopilotAuditBackfill.ps1')).Parameters
Assert-That ($bp.ContainsKey('QueryTimeoutMinutes') -and $bp.ContainsKey('MaxQueriesInFlight')) 'the loader takes both'
foreach ($bad in @(@{ AuditSearchTimeoutMinutes = 10 }, @{ AuditSearchTimeoutMinutes = 5000 }, @{ AuditSearchesInFlight = 50 })) {
    $k = @($bad.Keys)[0]
    $msg = try { [void](Get-PipelineStep -Setting ($s + $bad) -Today $today -Root 'R:'); '' } catch { $_.Exception.Message }
    Assert-That ($msg -match $k) "an out-of-range $k ($($bad[$k])) stops the plan, naming the setting ($msg)"
}
Assert-That (($h.Name -join '|') -eq 'Copilot interactions (history)|License events (history)|User directory from AD|Copilot licenses from Graph|Build everything') 'history: load, directory, licenses, then build'
Assert-That ($h[0].Arguments.StartDate -eq $today.AddDays(-90) -and $h[0].Arguments.Finalize -and $h[1].Arguments.StartDate -eq $today.AddDays(-90)) 'history: HistoryDays back, finalized'
Assert-That ((Get-PipelineStep -Setting $s -History -Days 30 -Today $today)[0].Arguments.StartDate -eq $today.AddDays(-30)) '-Days overrides the settings'
$b = $h[4].Arguments
Assert-That ($b.Dashboard -and (@($b.LicenseEventDatabases) -join ',') -eq 'CopilotLicenseEvents' -and $h[4].Script -eq [System.IO.Path]::Combine('R:', 'Install-CopilotAudit.ps1')) 'history ends with the one-command build'

# Sessions and bi may read several license databases. The nightly could pass only LicenseDatabase, so a
# database built with two failed every night on 'different settings'; SessionLicenseDatabases is the list it reads.
$two = @{} + $s; $two.SessionLicenseDatabases = @('CopilotLicenseEvents', ' CopilotLicenseArchive ')
$tn = Get-PipelineStep -Setting $two -Today $today
$th = Get-PipelineStep -Setting $two -History -Today $today
Assert-That ($tn[3].Arguments.SessionLicenseDatabase -eq 'CopilotLicenseEvents,CopilotLicenseArchive' -and $tn[2].Arguments.Database -eq 'CopilotLicenseEvents') `
    "2.4.12: the nightly reads every database in SessionLicenseDatabases, and still loads the license events into LicenseDatabase ($($tn[3].Arguments.SessionLicenseDatabase))"
Assert-That ((@($th[4].Arguments.LicenseEventDatabases) -join ',') -eq 'CopilotLicenseEvents,CopilotLicenseArchive' -and $th[4].Arguments.LicenseDatabase -eq 'CopilotLicenseEvents') `
    'and the history build reads the same list, so the two match'

$lean = @{ SqlServer = 'sql01'; Database = 'CopilotAudit'; TenantId = 't'; ClientId = 'c'; CertificateThumbprint = 'AB' }
$l = Get-PipelineStep -Setting $lean -Today $today
Assert-That (($l.Name -join '|') -eq 'Copilot licenses from Graph|Copilot interactions' -and -not $l[1].Arguments.ContainsKey('SessionLicenseDatabase')) 'no users domain or license database: those steps are left out'
$lh = Get-PipelineStep -Setting $lean -History -Today $today
Assert-That ($lh[-1].Arguments.SkipLicenseDatabase -and $lh[0].Arguments.StartDate -eq $today.AddDays(-180)) 'and history defaults to 180 days'

$bad = Join-Path $tmp 'bad.psd1'; Set-Content $bad "@{ SqlServer = 'x'; Database = 'y' }"
$err = $null; try { Get-PipelineSetting $bad } catch { $err = $_.Exception.Message }
Assert-That ($err -like '*TenantId is not set*Install-CopilotJobServer.ps1*') 'settings with no app say how to fix them'

$probe = Join-Path $tmp 'probe.ps1'
Set-Content $probe @'
param([string] $Database, [datetime] $StartDate, [string[]] $Operations, [switch] $Finalize, [int] $ExitWith = 0, [switch] $Throw)
$ErrorActionPreference = 'Stop'
"$Database|$($StartDate.ToString('yyyy-MM-dd'))|$($Operations -join ';')|$([bool] $Finalize)" | Set-Content (Join-Path $PSScriptRoot 'probe.out')
if ($Throw) { throw '2 window(s) failed after retries.' }
exit $ExitWith
'@
$log = Join-Path $tmp 'step.log'
$code = Invoke-PipelineStep -Step ([pscustomobject]@{ Name = 'probe'; Script = $probe
    Arguments = @{ Database = 'Db'; StartDate = $today; Operations = @('A b', 'C'); Finalize = $true } }) -Log $log 6>$null
Assert-That ($code -eq 0 -and (Get-Content (Join-Path $tmp 'probe.out')) -eq 'Db|2026-09-26|A b;C|True') 'a step gets its arguments in its own process, switches and dates included'
$code = Invoke-PipelineStep -Step ([pscustomobject]@{ Name = 'fails'; Script = $probe; Arguments = @{ StartDate = $today; ExitWith = 3 } }) -Log $log 6>$null
Assert-That ($code -eq 3 -and (Get-Content $log -Raw) -like '*== probe*== fails*') 'its exit code comes back, and both steps are in the log'
# A backfill that gave up on a window throws now; the step must come back failed, or -History carries on.
$code = Invoke-PipelineStep -Step ([pscustomobject]@{ Name = 'throws'; Script = $probe; Arguments = @{ StartDate = $today; Throw = $true } }) -Log $log 6>$null
Assert-That ($code -ne 0) "a step that throws comes back failed (exit code $code), so the pipeline stops there"

& {
    # Export-CopilotSessionCsv -Build rebuilds the production sessions; it builds them as the last build did.
    . (Join-Path $root 'tools' 'Export-CopilotSessionCsv.ps1')
    $last = [pscustomobject]@{ ContextFallback = 'User'; LicenseEventDatabase = 'CopilotLicenseEvents,CopilotLicenseArchive' }
    $same = Resolve-BuildSetting -Last $last -Given @{}
    Assert-That ($same.ContextFallback -eq 'User' -and $same.LicenseEventDatabase -eq 'CopilotLicenseArchive,CopilotLicenseEvents' -and $same.Changed.Count -eq 0) `
        "2.4.12: the session export's -Build takes the last build's settings when none are given ($($same.LicenseEventDatabase))"
    $reordered = Resolve-BuildSetting -Last $last -Given @{ LicenseEventDatabase = ' CopilotLicenseArchive , CopilotLicenseEvents' }
    Assert-That ($reordered.Changed.Count -eq 0) 'the same databases in another order or spacing are the same settings'
    $loc = try { [void] (Resolve-BuildSetting -Last $last -Given @{ ContextFallback = 'Location' }); '' } catch { $_.Exception.Message }
    $none = try { [void] (Resolve-BuildSetting -Last $last -Given @{ LicenseEventDatabase = '' }); '' } catch { $_.Exception.Message }
    Assert-That ($loc -like "*different settings*" -and $none -like '*different settings*') 'another context rule, or no license history, is refused'
    $forced = Resolve-BuildSetting -Last $last -Given @{ ContextFallback = 'Location' } -Force
    Assert-That ($forced.ContextFallback -eq 'Location' -and $forced.Changed.Count -eq 1) 'unless -Force, which builds with it and says what changed'
    $first = Resolve-BuildSetting -Last $null -Given @{}
    Assert-That ($first.ContextFallback -eq 'User' -and $null -eq $first.LicenseEventDatabase) 'a first build takes User and no license history, as before'
}

# A tenant that cannot run is that tenant's failure, and the next tenant still runs. One whose database was
# offline or restoring threw out of the loop: the tenants after it did not run and no failure line was written. Here
# every tenant's database is a port nothing listens on, as an unreachable one is.
$downDir = Join-Path $tmp 'down'; New-Item -ItemType Directory -Path $downDir -Force | Out-Null
$downSettings = Join-Path $downDir 'down.psd1'
Set-Content -LiteralPath $downSettings -Value @"
@{
    SqlServer = 'sql01'; Database = 'CopilotAudit'; TenantId = 't'; ClientId = 'c'; CertificateThumbprint = 'AB'; TenantName = 'Contoso'
    ConnectionString = 'Server=tcp:127.0.0.1,1;Database=CopilotAudit;Integrated Security=true;Connect Timeout=2'
    LogPath = '$($downDir.Replace("'", "''"))'
    Tenants = @(@{ Name = 'Fabrikam'; TenantId = 'f'; ClientId = 'fc'; Database = 'CopilotAudit_Fabrikam' })
}
"@
& pwsh -NoProfile -NonInteractive -File (Join-Path $root 'Invoke-CopilotPipeline.ps1') -SettingsPath $downSettings *> $null
$downExit = $LASTEXITCODE
$downLog = @(Get-ChildItem -LiteralPath $downDir -Filter 'nightly-*.log' | ForEach-Object { Get-Content -LiteralPath $_.FullName -Raw }) -join ''
Assert-That ($downExit -eq 1 -and $downLog -match '\[Contoso\] Could not run' -and $downLog -match '\[Fabrikam\] Could not run' -and
             $downLog -match 'Finished with failures: Contoso, Fabrikam') `
    "2.4.12: one tenant's unreachable database fails that tenant, the next still runs, and the run ends with the failures named (exit $downExit)"

# ---------------------------------------------------------------------------
Write-Host "`n3. Job server settings and the batch-logon right" -ForegroundColor Cyan

. (Join-Path $root 'tools' 'Install-CopilotJobServer.ps1')
$m = Merge-Setting -Saved @{ SqlServer = 'old'; TenantId = 't'; Dashboard = $true } -Given @{ SqlServer = 'new'; TargetDomain = 'users.contoso.com' }
Assert-That ($m.SqlServer -eq 'new' -and $m.TenantId -eq 't' -and $m.Dashboard -and $m.Database -eq 'CopilotAudit' -and $m.HistoryDays -eq 180) `
    'given values win over saved ones, which win over defaults'
$m.TenantId = "o'brien"
$file = Join-Path $tmp 'round.psd1'
Set-Content -LiteralPath $file -Value (ConvertTo-SettingText $m)
$back = Import-PowerShellDataFile $file
Assert-That ($back.TenantId -eq "o'brien" -and $back.Dashboard -is [bool] -and $back.Dashboard -and $back.HistoryDays -eq 180 -and
             (@($back.EmployeeTypes) -join ',') -eq 'EMP,NONW' -and $back.TrustServerCertificate -eq $false) 'the settings file reads back as the same values'
$fromPipeline = Get-PipelineStep -Setting $back -Today $today
Assert-That ($fromPipeline[0].Name -eq 'User directory from AD') 'and the pipeline plans from it'

# A re-run keeps what was saved, the keys this script does not set and the empty values too.
$saved = @{ SqlServer = 'SQL1'; EmployeeTypes = @(); IncludeLeaveDates = $true; At = '03:30'; LicenseDatabase = '' }
$again = Merge-Setting -Saved $saved -Given @{ TenantId = 'contoso.onmicrosoft.com' }
Assert-That (@($again.EmployeeTypes).Count -eq 0 -and $again.IncludeLeaveDates -eq $true -and $again.At -eq '03:30' -and $again.LicenseDatabase -eq '' -and
             $again.TenantId -eq 'contoso.onmicrosoft.com') 'a re-run keeps EmployeeTypes = @(), IncludeLeaveDates, the task time and an empty license database'
Assert-That ((@((Merge-Setting -Saved @{ SqlServer = 'SQL1' } -Given @{}).EmployeeTypes) -join ',') -eq 'EMP,NONW') 'a default fills only a key that is missing'
Assert-That (@((Merge-Setting -Saved @{ SqlServer = 'SQL1'; EmployeeTypes = @('EMP') } -Given @{ EmployeeTypes = [string[]] @() }).EmployeeTypes).Count -eq 0) '-EmployeeTypes @() given is every type'
$f2 = Join-Path $tmp 'again.psd1'
Set-Content -LiteralPath $f2 -Value (ConvertTo-SettingText ($again + @{ Custom = 'kept' }))
$read2 = Import-PowerShellDataFile -LiteralPath $f2
Assert-That (@($read2.EmployeeTypes).Count -eq 0 -and $read2.IncludeLeaveDates -eq $true -and $read2.At -eq '03:30' -and $read2.Custom -eq 'kept') 'and writes them all back, a key it does not know included'

# DepartmentAttribute is a setting of its own: given, saved, read back and kept by a re-run; there is no default.
$dm = Merge-Setting -Saved @{ SqlServer = 'SQL1' } -Given @{ DepartmentAttribute = [string[]] @('extensionAttribute8', 'department') }
Assert-That ((@($dm.DepartmentAttribute) -join ',') -eq 'extensionAttribute8,department') '-DepartmentAttribute given is a setting'
$f3 = Join-Path $tmp 'dept.psd1'
Set-Content -LiteralPath $f3 -Value (ConvertTo-SettingText $dm)
$read3 = Import-PowerShellDataFile -LiteralPath $f3
Assert-That ((@($read3.DepartmentAttribute) -join ',') -eq 'extensionAttribute8,department') 'it reads back from the settings file in order'
Assert-That ((@((Merge-Setting -Saved $read3 -Given @{ TenantId = 'contoso.onmicrosoft.com' }).DepartmentAttribute) -join ',') -eq 'extensionAttribute8,department') 'a re-run keeps it'
Assert-That (-not (Merge-Setting -Saved @{ SqlServer = 'SQL1' } -Given @{}).Contains('DepartmentAttribute')) 'with none given there is no default: the directory load reads department'
$ip = (Get-Command (Join-Path (Join-Path $root 'tools') 'Install-CopilotJobServer.ps1')).Parameters['DepartmentAttribute']
Assert-That ($null -ne $ip -and @($ip.Attributes | Where-Object { $_ -is [System.Management.Automation.ValidatePatternAttribute] }).Count -eq 1) 'the installer takes -DepartmentAttribute, an attribute name and nothing else'

# Step 4 passes the license databases as the pipeline's history build does. A blank LicenseDatabase went to the
# installer as it was (CREATE DATABASE [] failed), and SessionLicenseDatabases not at all (the nightly then refused the
# build's different list every night).
$noLic = Get-InstallArgument -Setting $again -ServiceAccount 'CORP\gmsa$'
Assert-That ($noLic.SkipLicenseDatabase -and -not $noLic.Contains('LicenseDatabase') -and -not $noLic.Contains('LicenseEventDatabases') -and $noLic.ServiceAccount -eq 'CORP\gmsa$') `
    '2.4.12: the job server installs with -SkipLicenseDatabase when the saved license database is blank'
$twoLic = Merge-Setting -Saved @{ SqlServer = 'SQL1'; LicenseDatabase = 'CopilotLicenseLive'; SessionLicenseDatabases = @('CopilotLicenseEvents', 'CopilotLicenseLive'); Dashboard = $true } -Given @{}
$jsArgs = Get-InstallArgument -Setting $twoLic -ServiceAccount 'CORP\gmsa$'
$plBuild = ((Get-PipelineStep -Setting $twoLic -History -Today $today) | Where-Object { $_.Name -eq 'Build everything' }).Arguments
Assert-That ($jsArgs.LicenseDatabase -eq 'CopilotLicenseLive' -and (@($jsArgs.LicenseEventDatabases) -join ',') -eq 'CopilotLicenseEvents,CopilotLicenseLive' -and
             (@($jsArgs.LicenseEventDatabases) -join ',') -eq (@($plBuild.LicenseEventDatabases) -join ',') -and $jsArgs.Dashboard) `
    'and passes SessionLicenseDatabases as -LicenseEventDatabases, the list the pipeline builds and reads with'
$oneLic = Get-InstallArgument -Setting (Merge-Setting -Saved @{ SqlServer = 'SQL1' } -Given @{}) -ServiceAccount 'x'
Assert-That ($oneLic.LicenseDatabase -eq 'CopilotLicenseEvents' -and (@($oneLic.LicenseEventDatabases) -join ',') -eq 'CopilotLicenseEvents' -and -not $oneLic.Contains('SkipLicenseDatabase')) `
    'and, without a list, the one license database it loads'

Assert-That ((Add-SidToRightLine -Line 'SeBatchLogonRight = *S-1-5-32-544,*S-1-5-32-551' -Right 'SeBatchLogonRight' -Sid 'S-1-5-21-9') -eq
             'SeBatchLogonRight = *S-1-5-32-544,*S-1-5-32-551,*S-1-5-21-9') 'the batch-logon right gains the account, keeping who had it'
Assert-That ($null -eq (Add-SidToRightLine -Line 'SeBatchLogonRight = *S-1-5-21-9' -Right 'SeBatchLogonRight' -Sid 'S-1-5-21-9')) 'and is left alone when the account has it'
Assert-That ((Add-SidToRightLine -Line '' -Right 'SeBatchLogonRight' -Sid 'S-1-5-21-9') -eq 'SeBatchLogonRight = *S-1-5-21-9') 'or starts the line when nobody had it'

# The certificate is renewed only with -RegisterApp, which uploads the new one. Any run within 30 days of expiry
# (moving the task with -At, say) made a new certificate and put it in the settings, uploaded nowhere, so the nightly
# sign-in failed while the old certificate still worked. The store is stood in for here, in a scope of its own.
& {
    $near = [pscustomobject]@{ Subject = 'CN=Copilot audit pipeline'; NotAfter = (Get-Date).AddDays(20); Thumbprint = 'NEAR'; HasPrivateKey = $true }
    $gone = [pscustomobject]@{ Subject = 'CN=Copilot audit pipeline'; NotAfter = (Get-Date).AddDays(-1); Thumbprint = 'GONE'; HasPrivateKey = $true }
    $script:StoreHolds = $near
    function Get-Item { param([string] $LiteralPath, $ErrorAction) $script:StoreHolds }
    function Get-ChildItem { param($Path) }
    $kept = Get-PipelineCertificate -Thumbprint 'NEAR'
    $renewed = Get-PipelineCertificate -Thumbprint 'NEAR' -Renew
    $script:StoreHolds = $gone
    $expired = Get-PipelineCertificate -Thumbprint 'GONE'
    Assert-That ($kept.Thumbprint -eq 'NEAR' -and $null -eq $renewed -and $null -eq $expired) `
        '2.4.12: a certificate within 30 days of expiry is kept without -RegisterApp, and renewed with it (or once expired)'
}
# And -RegisterApp puts it on every tenant's app that signs in with it, by its client id: only the first tenant's had it.
$apps = Get-AppToRegister @{ TenantId = 't1'; ClientId = 'c1'; Tenants = @(@{ Name = 'Fabrikam'; TenantId = 't2'; ClientId = 'c2' },
                                                                       @{ Name = 'Own'; TenantId = 't3'; ClientId = 'c3'; CertificateThumbprint = 'OWN' }) }
Assert-That ((@($apps | ForEach-Object { "$($_.TenantId)/$($_.ClientId)" }) -join ',') -eq 't1/c1,t2/c2' -and $apps[0].First -and -not $apps[1].First) `
    '2.4.12: -RegisterApp uploads the certificate to the app of every tenant that uses it, each by its client id'
Assert-That (@(Get-AppToRegister @{ TenantId = 't1'; ClientId = '' }).Count -eq 1) 'and to the first tenant''s alone when there are no others, found by name the first time'

Write-Host "`nSeveral tenants (Get-PipelineTenant, tools/Add-CopilotTenant.ps1)" -ForegroundColor Cyan
$multi = @{
    SqlServer = 'SQL1'; Database = 'CopilotAudit'; LicenseDatabase = 'CopilotLicenseEvents'; TenantId = 'contoso.onmicrosoft.com'; ClientId = 'c1'
    CertificateThumbprint = 'AB12'; TargetDomain = 'contoso.local'; TenantName = 'Contoso'
    Tenants = @(@{ Name = 'Fabrikam'; TenantId = 'fabrikam.onmicrosoft.com'; ClientId = 'f1'; Database = 'CopilotAudit_Fabrikam'; LicenseDatabase = 'CopilotLicenseEvents_Fabrikam'; TargetDomain = '' })
}
$ts = Get-PipelineTenant -Setting $multi
Assert-That ($ts.Count -eq 2 -and $ts[0].Name -eq 'Contoso' -and $ts[1].Name -eq 'Fabrikam') 'each tenant is run: the top-level one first, then each listed'
Assert-That ($ts[1].SqlServer -eq 'SQL1' -and $ts[1].CertificateThumbprint -eq 'AB12' -and $ts[1].Database -eq 'CopilotAudit_Fabrikam') 'a listed tenant inherits the shared values and overrides its own'
$fab = Get-PipelineStep -Setting $ts[1] -Today $today -Root 'R:'
Assert-That (@($fab | Where-Object { $_.Name -eq 'User directory from AD' }).Count -eq 0) 'an empty TargetDomain turns the directory step off for that tenant'
Assert-That (@($fab | Where-Object { $_.Arguments.Database -eq 'CopilotAudit' }).Count -eq 0 -and $fab[0].Arguments.TenantId -eq 'fabrikam.onmicrosoft.com') 'and its steps load its own databases with its own app'
Assert-That ((Get-PipelineTenant -Setting $multi -Only 'Fabrikam').Count -eq 1) '-Tenant runs one'
# A tenant reads the shared DepartmentAttribute, or its own.
$deptMulti = @{} + $multi
$deptMulti.DepartmentAttribute = @('extensionAttribute8', 'department')
$deptMulti.Tenants = @(@{ Name = 'Fabrikam'; TenantId = 'fabrikam.onmicrosoft.com'; ClientId = 'f1'; Database = 'CopilotAudit_Fabrikam'; TargetDomain = 'fabrikam.local'; DepartmentAttribute = @('extensionAttribute3') })
$dts = Get-PipelineTenant -Setting $deptMulti
$plan0 = Get-PipelineStep -Setting $dts[0] -Today $today -Root 'R:'     # the plan is one array: filter it from a variable, as above
$plan1 = Get-PipelineStep -Setting $dts[1] -Today $today -Root 'R:'
$dirStep0 = @($plan0 | Where-Object { $_.Name -eq 'User directory from AD' })[0]
$dirStep1 = @($plan1 | Where-Object { $_.Name -eq 'User directory from AD' })[0]
Assert-That ((@($dirStep0.Arguments.DepartmentAttribute) -join ',') -eq 'extensionAttribute8,department' -and (@($dirStep1.Arguments.DepartmentAttribute) -join ',') -eq 'extensionAttribute3') `
    'each tenant''s directory step reads the shared DepartmentAttribute, or the tenant''s own'
$bad = try { Get-PipelineTenant -Setting $multi -Only 'Nobody'; '' } catch { $_.Exception.Message }
Assert-That ($bad -like '*No tenant*Contoso, Fabrikam*') 'an unknown -Tenant lists the tenants there are'
$shared = @{} + $multi; $shared.Tenants = @(@{ Name = 'Clash'; TenantId = 'x'; ClientId = 'y'; Database = 'CopilotAudit' })
$bad = try { Get-PipelineTenant -Setting $shared; '' } catch { $_.Exception.Message }
Assert-That ($bad -like '*its own*') 'two tenants cannot share a database'
& {
    . (Join-Path $root 'tools' 'Add-CopilotTenant.ps1') -Name Dummy -TenantId dummy
    $more = Add-TenantSetting -Setting $multi -Tenant ([ordered]@{ Name = 'Northwind'; TenantId = 'nw'; ClientId = 'n1'; Database = 'CopilotAudit_Northwind' })
    Assert-That (@($more.Tenants).Count -eq 2 -and $more.Tenants[1].Name -eq 'Northwind') 'adding a tenant keeps the ones there'
    $dup = try { Add-TenantSetting -Setting $multi -Tenant @{ Name = 'Fabrikam'; Database = 'Other' }; '' } catch { $_.Exception.Message }
    Assert-That ($dup -like '*already a tenant*') 'and refuses a name in use'
    $text = & { param($n) . (Join-Path $root 'tools' 'Install-CopilotJobServer.ps1'); ConvertTo-SettingText $n } $more
    $f = Join-Path $tmp 'multi.psd1'; Set-Content -LiteralPath $f -Value $text
    $read = Import-PowerShellDataFile -LiteralPath $f
    Assert-That (@($read.Tenants).Count -eq 2 -and $read.Tenants[1].Database -eq 'CopilotAudit_Northwind' -and $read.TenantName -eq 'Contoso') 'the settings file keeps every tenant through a rewrite'
}

# ---------------------------------------------------------------------------
Write-Host "`n4. The dashboard installer: a re-run keeps the site's settings, and a failed one its site (2.4.12)" -ForegroundColor Cyan

# It needs IIS and an elevated Windows PowerShell 5.1, so its own functions are taken out of it and tested, and the
# shape of the run is checked from its syntax tree.
$dashInstaller = Join-Path $root 'dashboard' 'Install-CopilotInsights.ps1'
$dashAst = [System.Management.Automation.Language.Parser]::ParseFile($dashInstaller, [ref] $null, [ref] $null)
foreach ($f in $dashAst.FindAll({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] }, $false)) {
    if ($f.Name -in 'ConvertTo-Thumbprint', 'ConvertTo-TenantList', 'Resolve-SiteSetting', 'Assert-WorkbenchInput', 'Resolve-WorkbenchBaseUrl', 'Merge-WorkerSetting', 'Get-LedgerDigestArgument', 'Get-WorkerInsightsGrant') {
        . ([scriptblock]::Create($f.Extent.Text))
    }
}

# A re-run with the package and the server alone: the site's database, TrustServerCertificate and gMSA are kept, and
# no binding is added. They went back to CopilotAudit, false and the pool's own identity, and HTTP on port 80 appeared.
$gmsaSite = 'Server=SQLPROD01;Database=CopilotAudit_Main;Integrated Security=true;Encrypt=true;TrustServerCertificate=true'
$re = Resolve-SiteSetting -Given @('PackagePath', 'SqlServer') -ConnectionString $gmsaSite -PoolIdentityType 'SpecificUser' -PoolUserName 'CORP\gmsa-insights$' `
        -SiteExists $true -Database 'CopilotAudit' -TrustServerCertificate $false -AppPoolIdentity ''
Assert-That ($re.Database -eq 'CopilotAudit_Main' -and $re.TrustServerCertificate -and $re.AppPoolIdentity -eq 'CORP\gmsa-insights$' -and $re.KeepPoolIdentity -and -not $re.NewBinding) `
    '2.4.12: a re-run keeps the database, TrustServerCertificate, the app pool''s account and the bindings it is not given'
$given = Resolve-SiteSetting -Given @('PackagePath', 'SqlServer', 'Database', 'TrustServerCertificate', 'AppPoolIdentity', 'CertificateThumbprint') -ConnectionString $gmsaSite `
        -PoolIdentityType 'SpecificUser' -PoolUserName 'CORP\gmsa-insights$' -SiteExists $true -Database 'CopilotAudit_Other' -TrustServerCertificate $false -AppPoolIdentity 'CORP\gmsa-other$'
Assert-That ($given.Database -eq 'CopilotAudit_Other' -and -not $given.TrustServerCertificate -and $given.AppPoolIdentity -eq 'CORP\gmsa-other$' -and -not $given.KeepPoolIdentity -and $given.NewBinding) `
    'what is given wins, -TrustServerCertificate:$false included'
$own = Resolve-SiteSetting -Given @('PackagePath', 'SqlServer', 'AppPoolIdentity') -ConnectionString $gmsaSite -PoolIdentityType 'SpecificUser' -PoolUserName 'CORP\gmsa-insights$' `
        -SiteExists $true -Database 'CopilotAudit' -TrustServerCertificate $false -AppPoolIdentity ''
Assert-That (-not $own.AppPoolIdentity -and -not $own.KeepPoolIdentity) "-AppPoolIdentity '' goes back to the pool's own identity"
$fresh = Resolve-SiteSetting -Given @('PackagePath', 'SqlServer') -ConnectionString '' -PoolIdentityType '' -PoolUserName '' -SiteExists $false `
        -Database 'CopilotAudit' -TrustServerCertificate $false -AppPoolIdentity ''
Assert-That ($fresh.Database -eq 'CopilotAudit' -and -not $fresh.TrustServerCertificate -and -not $fresh.AppPoolIdentity -and $fresh.NewBinding) 'and a first install takes the defaults, with its binding'
Assert-That ((ConvertTo-Thumbprint "$([char] 0x200E)3f 2a 9B 0c") -eq '3F2A9B0C') 'a thumbprint copied from the certificate dialog loses its spaces and invisible mark'
$badTenant = try { [void] (ConvertTo-TenantList -Tenant 'Contoso=CopilotAudit', 'Fabrikam=Copilot.Audit' -SqlServer 's' -Trust 'false'); '' } catch { $_.Exception.Message }
$twice = try { [void] (ConvertTo-TenantList -Tenant 'A=X', 'a=Y' -SqlServer 's' -Trust 'false'); '' } catch { $_.Exception.Message }
$okTenants = ConvertTo-TenantList -Tenant 'Contoso=CopilotAudit', 'Fabrikam=CopilotAudit_Fabrikam' -SqlServer 's' -Trust 'true'
Assert-That ($badTenant -like "*'Fabrikam=Copilot.Audit' is not Name=Database*" -and $twice -like '*must be different*' -and
             ($okTenants.Databases -join ',') -eq 'CopilotAudit,CopilotAudit_Fabrikam' -and $okTenants.Entries[1].ConnectionString -like '*Database=CopilotAudit_Fabrikam*TrustServerCertificate=true') `
    '-Tenant is read, and refused when it is not Name=Database or names a tenant twice'

# A failed run brings the site back: the offline page is put up inside a try whose finally takes it down, and the
# inputs that used to fail after it went up (the certificate, -Tenant, the settings file) are checked before it.
$offlineAt = @($dashAst.FindAll({ param($n) $n -is [System.Management.Automation.Language.CommandAst] -and $n.GetCommandName() -eq 'Set-Content' -and $n.Extent.Text -like '*$offline*' }, $true))
$tryOf = if ($offlineAt) { $p = $offlineAt[0].Parent; while ($p -and $p -isnot [System.Management.Automation.Language.TryStatementAst]) { $p = $p.Parent }; $p }
Assert-That ($offlineAt.Count -eq 1 -and $tryOf -and $tryOf.Finally -and $tryOf.Finally.Extent.Text -like '*Remove-Item $offline*') `
    '2.4.12: the site goes offline inside a try whose finally always brings it back'
$checks = @($dashAst.FindAll({ param($n) ($n -is [System.Management.Automation.Language.CommandAst] -and $n.GetCommandName() -in 'ConvertTo-TenantList', 'ConvertFrom-Json') -or
                                         ($n -is [System.Management.Automation.Language.ThrowStatementAst] -and $n.Extent.Text -like '*No certificate*') }, $true))
Assert-That ($checks.Count -ge 3 -and @($checks | Where-Object { $_.Extent.StartOffset -gt $offlineAt[0].Extent.StartOffset }).Count -eq 0) `
    'and the certificate, -Tenant and the settings file are checked before it goes offline'

# ---------------------------------------------------------------------------
Write-Host "`n5. The dashboard installer's Governance Workbench part (-GovernanceDatabase, -WorkerServer)" -ForegroundColor Cyan

function Get-Refusal([scriptblock] $Run) { try { & $Run; '' } catch { $_.Exception.Message } }
$base = @{ GovernanceDatabase = 'CopilotGovernance'; CopilotDatabases = @('CopilotAudit'); WorkerServer = $false; WorkerAccount = ''; LedgerDigestAt = '02:00'; ProxyUrl = '' }
Assert-That ((Get-Refusal { Assert-WorkbenchInput -Given @('PackagePath', 'SqlServer') -GovernanceDatabase '' -CopilotDatabases @('CopilotAudit') -LedgerDigestAt '02:00' }) -eq '') `
    'without -GovernanceDatabase and its parameters, nothing of the Workbench is asked for'
Assert-That ((Get-Refusal { Assert-WorkbenchInput -Given @('WorkerServer') -GovernanceDatabase '' -CopilotDatabases @('CopilotAudit') -WorkerServer $true -LedgerDigestAt '02:00' }) -like '*-WorkerServer is for the Governance Workbench: give -GovernanceDatabase*') `
    'and a Workbench parameter alone is refused, naming -GovernanceDatabase'
Assert-That ((Get-Refusal { Assert-WorkbenchInput -Given @('GovernanceDatabase') @base }) -eq '') 'with -GovernanceDatabase alone, the site gets the Workbench and no worker'
$b2 = $base.Clone(); $b2.GovernanceDatabase = 'copilotaudit'
Assert-That ((Get-Refusal { Assert-WorkbenchInput -Given @('GovernanceDatabase') @b2 }) -like '*is a Copilot database*') 'the Copilot database is refused as the governance database, whatever its case'
$b2 = $base.Clone(); $b2.GovernanceDatabase = 'Copilot-Gov'
Assert-That ((Get-Refusal { Assert-WorkbenchInput -Given @('GovernanceDatabase') @b2 }) -like '*letters, digits and underscores*') 'and a name Deploy-Database.ps1 would refuse is refused first'
$b2 = $base.Clone(); $b2.WorkerServer = $true
Assert-That ((Get-Refusal { Assert-WorkbenchInput -Given @('GovernanceDatabase', 'WorkerServer') @b2 }) -like '*-WorkerServer needs -WorkerAccount*') '-WorkerServer needs the worker''s gMSA'
$b2.WorkerAccount = 'CONTOSO\svc-worker'
Assert-That ((Get-Refusal { Assert-WorkbenchInput -Given @('GovernanceDatabase', 'WorkerServer', 'WorkerAccount') @b2 }) -like '*not a group managed service account*') 'and a plain account is refused (the service logs on with no password)'
$b2.WorkerAccount = 'CONTOSO\gmsa-cgw-worker$'
Assert-That ((Get-Refusal { Assert-WorkbenchInput -Given @('GovernanceDatabase', 'WorkerServer', 'WorkerAccount', 'LedgerDigestPath') @b2 }) -eq '') 'a gMSA is taken, with the digest share'
$b3 = $base.Clone(); $b3.WorkerAccount = 'CONTOSO\gmsa-cgw-worker$'
Assert-That ((Get-Refusal { Assert-WorkbenchInput -Given @('GovernanceDatabase', 'WorkerAccount') @b3 }) -eq '') 'another web server may name the worker''s account, for app_worker, without installing the worker'
Assert-That ((Get-Refusal { Assert-WorkbenchInput -Given @('GovernanceDatabase', 'WorkerAccount', 'LedgerDigestPath') @b3 }) -like '*-LedgerDigestPath is for the server that runs the worker*') `
    'but the worker''s own parameters there are refused: the worker and the digest run on one server'
$b2.LedgerDigestAt = '25:00'
Assert-That ((Get-Refusal { Assert-WorkbenchInput -Given @('GovernanceDatabase', 'WorkerServer', 'WorkerAccount', 'LedgerDigestAt') @b2 }) -like "*-LedgerDigestAt '25:00' is not a time of day*") 'a digest time that is no time is refused'
$b3.ProxyUrl = 'proxy:8080'
Assert-That ((Get-Refusal { Assert-WorkbenchInput -Given @('GovernanceDatabase', 'ProxyUrl') @b3 }) -like '*-ProxyUrl*is not an address*') 'and a proxy that is not an address'

Assert-That ((Resolve-WorkbenchBaseUrl -SiteUrl 'https://insights.contoso.com/' -Existing 'https://old' -Protocol 'http' -HostName 'WEB01' -Port 80) -eq 'https://insights.contoso.com') `
    '-SiteUrl wins, without its trailing slash'
Assert-That ((Get-Refusal { Resolve-WorkbenchBaseUrl -SiteUrl 'https://insights.contoso.com/workbench' -Protocol 'https' -HostName 'x' -Port 443 }) -like '*ends with /workbench*https://insights.contoso.com.*') `
    'and the Workbench''s own address is refused, naming the site''s: the notices add /workbench themselves'
Assert-That ((Get-Refusal { Resolve-WorkbenchBaseUrl -SiteUrl 'insights.contoso.com' -Protocol 'https' -HostName 'x' -Port 443 }) -like '*is not an address*') 'as is an address without https://'
Assert-That ((Resolve-WorkbenchBaseUrl -SiteUrl '' -Existing 'https://lb.contoso.com/Dash/' -Protocol 'http' -HostName 'WEB01' -Port 80) -eq 'https://lb.contoso.com/Dash') 'a re-run keeps the address the site has'
Assert-That ((Resolve-WorkbenchBaseUrl -SiteUrl '' -Existing 'https://<the site''s address>' -Protocol 'https' -HostName 'insights.contoso.com' -Port 443 -AppName 'CopilotDashboard') -eq 'https://insights.contoso.com/CopilotDashboard') `
    'and without one (or with a placeholder) it is the binding''s, with the virtual directory'
Assert-That ((Resolve-WorkbenchBaseUrl -SiteUrl '' -Existing '' -Protocol 'http' -HostName 'WEB01' -Port 8080) -eq 'http://WEB01:8080') 'with a port only when it is not the protocol''s own'

$sample = Get-Content -LiteralPath (Join-Path $root 'governance' 'deploy' 'appsettings.Worker.Production.sample.json') -Raw | ConvertFrom-Json
$cs = 'Server=SQLPROD01;Database=CopilotGovernance;Integrated Security=true;Encrypt=true;TrustServerCertificate=false;Application Name=CopilotGovernance-Worker'
$ics = 'Server=SQLPROD01;Database=CopilotAudit;Integrated Security=true;Encrypt=true;TrustServerCertificate=false;Application Name=CopilotGovernance-Worker'
$merged = Merge-WorkerSetting -Settings $sample -ConnectionString $cs -InsightsConnectionString $ics -BaseUrl 'https://insights.contoso.com' -BaseUrlGiven $false
Assert-That ($merged.ConnectionStrings.GovernanceWorker -eq $cs -and $merged.ConnectionStrings.Insights -eq $ics -and $merged.Notifications.WorkbenchBaseUrl -eq 'https://insights.contoso.com' -and $merged.Tenant.WorkerCertificateSubject -eq 'CN=CopilotGovernanceWorker') `
    'the worker''s sample settings get both connection strings and the site''s address, and keep the rest'
# A rerun with another -SqlServer or -GovernanceDatabase moved the site but left the worker on the old database, and
# without ConnectionStrings:Insights the nightly seat read used Microsoft's usage report while the site used Insights.
$ownSettings = [pscustomobject] @{ ConnectionStrings = [pscustomobject] @{ GovernanceWorker = 'Server=OLDSQL;Database=CopilotGovernanceOld;Integrated Security=true'; Insights = 'Server=OLDSQL;Database=Old' }; Notifications = [pscustomobject] @{ WorkbenchBaseUrl = 'https://old' } }
$kept = Merge-WorkerSetting -Settings $ownSettings -ConnectionString $cs -InsightsConnectionString $ics -BaseUrl 'https://insights.contoso.com' -BaseUrlGiven $false
Assert-That ($kept.ConnectionStrings.GovernanceWorker -eq $cs -and $kept.ConnectionStrings.Insights -eq $ics) 'a rerun writes both connection strings from its own -SqlServer, -GovernanceDatabase and Copilot database, never keeping old ones'
Assert-That ($kept.Notifications.WorkbenchBaseUrl -eq 'https://old') 'the address the file gives is kept'
$given = Merge-WorkerSetting -Settings $ownSettings -ConnectionString $cs -InsightsConnectionString $ics -BaseUrl 'https://insights.contoso.com' -BaseUrlGiven $true
Assert-That ($given.Notifications.WorkbenchBaseUrl -eq 'https://insights.contoso.com') 'except when -SiteUrl is given, so the site and the worker link alike'
$bare = Merge-WorkerSetting -Settings ([pscustomobject] @{}) -ConnectionString $cs -InsightsConnectionString $ics -BaseUrl 'https://x' -BaseUrlGiven $false
Assert-That ($bare.ConnectionStrings.GovernanceWorker -eq $cs -and $bare.ConnectionStrings.Insights -eq $ics -and $bare.Notifications.WorkbenchBaseUrl -eq 'https://x') 'and sections the file lacks are added'
$mergeCall = @($dashAst.FindAll({ param($n) $n -is [System.Management.Automation.Language.CommandAst] -and $n.GetCommandName() -eq 'Merge-WorkerSetting' }, $true))
Assert-That ($mergeCall.Count -eq 1 -and $mergeCall[0].Extent.Text -match '-InsightsConnectionString "Server=\$SqlServer;Database=\$Database;Integrated Security=true;Encrypt=true;TrustServerCertificate=\$trust') `
    'the installer gives the worker the Copilot database it installs the site against, with Windows sign-in and the same TrustServerCertificate'
$wg = Get-WorkerInsightsGrant -Database 'CopilotAudit' -Account 'CONTOSO\gmsa-cgw-worker$'
Assert-That ($wg -match "CREATE LOGIN \[CONTOSO\\gmsa-cgw-worker\$\] FROM WINDOWS" -and $wg -match 'USE \[CopilotAudit\]' -and $wg -match 'GRANT SELECT ON dash\.UserDay' -and $wg -match 'GRANT SELECT ON bi\.DimUser' -and
             $wg -notmatch 'GRANT (INSERT|UPDATE|DELETE|EXECUTE)|ALTER ROLE') 'the worker''s account gets read on dash.UserDay and bi.DimUser in the Copilot database, and nothing more'
Assert-That ($wg -match 'GRANT SELECT ON dash\.WorkbenchDirectory' -and $wg -match 'GRANT SELECT ON dash\.Person \(Upn, Sid, ObjectId\)' -and $wg -notmatch 'ON dash\.Setting') `
    'for seat groups read from AD: the users'' domain through its view, never dash.Setting, and three columns of dash.Person'

$digestArgs = Get-LedgerDigestArgument -Script 'C:\CopilotGovernance\Worker\Save-LedgerDigest.ps1' -SqlServer 'SQLPROD01' -Database 'CopilotGovernance' -DigestPath '\\worm01\Ledger$\' -TrustServerCertificate $true
Assert-That ($digestArgs -eq '-NoProfile -NonInteractive -ExecutionPolicy Bypass -File "C:\CopilotGovernance\Worker\Save-LedgerDigest.ps1" -SqlServer "SQLPROD01" -Database CopilotGovernance -DigestPath "\\worm01\Ledger$" -TrustServerCertificate') `
    'the digest task runs the script beside the worker, with no trailing \ to escape its quote'
$digestCmd = [System.Management.Automation.Language.Parser]::ParseInput("& x $digestArgs", [ref] $null, [ref] $null).FindAll({ param($n) $n -is [System.Management.Automation.Language.CommandParameterAst] }, $true) | ForEach-Object ParameterName
$saveParams = ([System.Management.Automation.Language.Parser]::ParseFile((Join-Path $root 'governance' 'deploy' 'Save-LedgerDigest.ps1'), [ref] $null, [ref] $null)).ParamBlock.Parameters | ForEach-Object { $_.Name.VariablePath.UserPath }
Assert-That (@('SqlServer', 'Database', 'DigestPath', 'TrustServerCertificate' | Where-Object { $_ -notin $saveParams -or $_ -notin $digestCmd }).Count -eq 0) 'and passes only parameters Save-LedgerDigest.ps1 has'

# The scripts it calls, and the parameters it passes them, exist: a wrong path or flag broke an upgrade once.
$dashText = [System.IO.File]::ReadAllText($dashInstaller)
foreach ($rel in 'deploy\Test-WorkbenchPrerequisites.ps1', 'src\Governance.Database\Deploy-Database.ps1', 'deploy\Install-WorkbenchWorker.ps1', 'deploy\Save-LedgerDigest.ps1', 'src\Governance.Worker') {
    Assert-That ($dashText.Contains("'$rel'") -and (Test-Path -LiteralPath (Join-Path $root 'governance' $rel.Replace('\', [System.IO.Path]::DirectorySeparatorChar)))) "it calls governance\$rel, which is there"
}
function Get-ParamName([string] $Path) { ([System.Management.Automation.Language.Parser]::ParseFile($Path, [ref] $null, [ref] $null)).ParamBlock.Parameters | ForEach-Object { $_.Name.VariablePath.UserPath } }
$calls = [ordered] @{
    'Deploy-Database.ps1'             = @{ Path = Join-Path $root 'governance' 'src' 'Governance.Database' 'Deploy-Database.ps1'; Var = 'dbArgs' }
    'Install-WorkbenchWorker.ps1'     = @{ Path = Join-Path $root 'governance' 'deploy' 'Install-WorkbenchWorker.ps1'; Var = 'wArgs' }
    'Test-WorkbenchPrerequisites.ps1' = @{ Path = Join-Path $root 'governance' 'deploy' 'Test-WorkbenchPrerequisites.ps1'; Var = 'a' }
}
foreach ($name in $calls.Keys) {
    $have = @(Get-ParamName $calls[$name].Path)
    $v = $calls[$name].Var
    # Every '-Name' string put in the argument list ($v = @(...) and $v += ...).
    $built = @($dashAst.FindAll({ param($n) $n -is [System.Management.Automation.Language.AssignmentStatementAst] -and $n.Left.Extent.Text -eq "`$$v" }, $true) |
               ForEach-Object { [regex]::Matches($_.Right.Extent.Text, "'-([A-Za-z]+)'") | ForEach-Object { $_.Groups[1].Value } } |
               Where-Object { $_ -notin 'NoProfile', 'ExecutionPolicy', 'File' } | Sort-Object -Unique)
    $unknown = @($built | Where-Object { $_ -notin $have })
    Assert-That ($built.Count -ge 3 -and $unknown.Count -eq 0) "the installer passes $name only parameters it has ($($built -join ', '); unknown: $($unknown -join ', '))"
}
Assert-That ($dashText -match "'-WebPrincipal', \`$sqlLogin" -and $dashText -match "'-WorkerPrincipal', \`$WorkerAccount") 'the site''s SQL login goes to app_web and the worker''s gMSA to app_worker'

# The shape of the run: -WhatIf changes nothing, the check comes before the site goes offline, the worker only on -WorkerServer.
Assert-That ($dashAst.ParamBlock.Attributes.Extent.Text -contains '[CmdletBinding(SupportsShouldProcess)]') 'the installer takes -WhatIf'
$whatIf = @($dashAst.EndBlock.Statements | Where-Object { $_ -is [System.Management.Automation.Language.IfStatementAst] -and $_.Clauses[0].Item1.Extent.Text -eq '$WhatIfPreference' })
$offlineStart = $offlineAt[0].Extent.StartOffset
$firstChange = @($dashAst.FindAll({ param($n) $n -is [System.Management.Automation.Language.CommandAst] -and $n.GetCommandName() -in 'Start-Process', 'robocopy', 'New-Item', 'Set-Content' }, $true) | Sort-Object { $_.Extent.StartOffset })[0]
Assert-That ($whatIf.Count -eq 1 -and $whatIf[0].Clauses[0].Item2.Extent.Text -match '(?m)^\s+return\s*$' -and $whatIf[0].Extent.EndOffset -lt $firstChange.Extent.StartOffset) `
    'and with -WhatIf it lists what would change and returns before the first change'
$preCall = @($dashAst.FindAll({ param($n) $n -is [System.Management.Automation.Language.CommandAst] -and $n.GetCommandName() -eq 'Invoke-WorkbenchPrerequisite' }, $true))
$preThrow = @($preCall | Where-Object { $p = $_.Parent; while ($p -and $p -isnot [System.Management.Automation.Language.IfStatementAst]) { $p = $p.Parent }; $p -and $p.Extent.Text -match 'throw ''This server is not ready for the Governance Workbench' })
Assert-That ($preThrow.Count -eq 1 -and $preThrow[0].Extent.StartOffset -lt $offlineStart) 'Test-WorkbenchPrerequisites.ps1 runs before the site goes offline, and a failed check stops the run'
function Test-Guarded($Node, [string] $Variable) {
    for ($p = $Node.Parent; $p; $p = $p.Parent) {
        if ($p -is [System.Management.Automation.Language.IfStatementAst] -and $p.Clauses[0].Item1.Extent.Text -eq $Variable) { return $true }
    }
    $false
}
$pwshCalls = @($dashAst.FindAll({ param($n) $n -is [System.Management.Automation.Language.CommandAst] -and $n.GetCommandName() -eq 'pwsh' }, $true))
Assert-That ($pwshCalls.Count -eq 3 -and @($pwshCalls | Where-Object { -not (Test-Guarded $_ '$GovernanceDatabase') -and $_.Extent.Text -ne '& pwsh @a' }).Count -eq 0) `
    'every Workbench script runs only with -GovernanceDatabase, so an install without it is what it was'
$workerCalls = @($pwshCalls | Where-Object { $_.Extent.Text -like '*Install-WorkbenchWorker.ps1*' }) +
               @($dashAst.FindAll({ param($n) $n -is [System.Management.Automation.Language.CommandAst] -and $n.GetCommandName() -eq 'Register-ScheduledTask' }, $true))
Assert-That ($workerCalls.Count -eq 2 -and @($workerCalls | Where-Object { -not (Test-Guarded $_ '$WorkerServer') }).Count -eq 0) 'the worker and the digest task are installed only with -WorkerServer'
$grantUse = @($dashAst.FindAll({ param($n) $n -is [System.Management.Automation.Language.CommandAst] -and $n.GetCommandName() -eq 'Get-WorkerInsightsGrant' }, $true))
Assert-That ($grantUse.Count -eq 1 -and (Test-Guarded $grantUse[0] '$WorkerAccount') -and (Test-Guarded $grantUse[0] '$GovernanceDatabase')) 'the worker''s read on the Copilot database is granted only when the Workbench is installed with -WorkerAccount'

# The worker's service environment: a rerun changes only what the kit owns, so the secrets an operator put there and
# a proxy set earlier stay. It was rewritten whole, wiping Itsm__Password and Notifications__ChannelFlowUrl.
. (Join-Path $root 'governance' 'deploy' 'WorkbenchDeploy.Common.ps1')
$envBefore = @('DOTNET_ENVIRONMENT=Production', 'HTTPS_PROXY=http://proxy:8080', 'HTTP_PROXY=http://proxy:8080', 'NO_PROXY=localhost', 'Itsm__Password=s3cret', 'Notifications__ChannelFlowUrl=https://flow/x?sig=y')
$noProxy = Merge-ServiceEnvironment -Existing $envBefore -Set ([ordered] @{ DOTNET_ENVIRONMENT = 'Production' })
Assert-That ((($noProxy | Sort-Object) -join '|') -eq (($envBefore | Sort-Object) -join '|')) 'a worker rerun without -ProxyUrl keeps the proxy and the operator''s secrets in the service environment'
$newProxy = Merge-ServiceEnvironment -Existing $envBefore -Set ([ordered] @{ dotnet_environment = 'Staging'; HTTPS_PROXY = 'http://new:3128'; HTTP_PROXY = 'http://new:3128'; NO_PROXY = 'localhost,127.0.0.1' })
Assert-That ($newProxy.Count -eq 6 -and 'Itsm__Password=s3cret' -in $newProxy -and 'Notifications__ChannelFlowUrl=https://flow/x?sig=y' -in $newProxy -and 'HTTPS_PROXY=http://new:3128' -in $newProxy -and
             'dotnet_environment=Staging' -in $newProxy -and -not ($newProxy -match '^DOTNET_ENVIRONMENT=Production$')) 'and a new -ProxyUrl or environment replaces only those entries, whatever their case'
$fresh = Merge-ServiceEnvironment -Existing @() -Set ([ordered] @{ DOTNET_ENVIRONMENT = 'Production' })
Assert-That ($fresh.Count -eq 1 -and $fresh[0] -eq 'DOTNET_ENVIRONMENT=Production') 'a new service gets only what the kit sets'
$workerText = [System.IO.File]::ReadAllText((Join-Path $root 'governance' 'deploy' 'Install-WorkbenchWorker.ps1'))
Assert-That ($workerText -match 'Merge-ServiceEnvironment -Existing \$current' -and $workerText -match "Get-ItemProperty -Path \`$regPath -Name 'Environment'") 'Install-WorkbenchWorker.ps1 merges into the service''s environment as it is, rather than rewriting it'
$digestText = [System.IO.File]::ReadAllText((Join-Path $root 'governance' 'deploy' 'Save-LedgerDigest.ps1'))
Assert-That ($digestText -match "INSERT intg\.JobRun \(JobName" -and $digestText -match "'LedgerDigest'" -and $digestText -match 'throw \$failure') 'the ledger digest records each run for Admin > Integrations and fails with a nonzero exit code'
$guide = [System.IO.File]::ReadAllText((Join-Path $root 'governance' 'deploy' 'Deploy-Production.md'))
Assert-That ($guide -match '(?s)Secrets\..{0,400}service''s own environment' -and $guide -notmatch 'machine environment variables') 'Deploy-Production.md names one place for the worker''s secrets: the service''s own environment, which reruns keep'
$settingsWrite = @($dashAst.FindAll({ param($n) $n -is [System.Management.Automation.Language.CommandAst] -and $n.Extent.Text -like "Set-Prop `$settings.ConnectionStrings 'Governance'*" }, $true))
Assert-That ($settingsWrite.Count -eq 1 -and (Test-Guarded $settingsWrite[0] '$GovernanceDatabase') -and $settingsWrite[0].Extent.Text -match 'Integrated Security=true') `
    'the site''s settings get ConnectionStrings:Governance with Windows sign-in, only with -GovernanceDatabase'

# The worker installer reads the settings the sample has, and the version check refuses SQL Server before 2022.
$sampleKeys = Get-Content -LiteralPath (Join-Path $root 'governance' 'deploy' 'Install-WorkbenchWorker.ps1') -Raw
$required = [regex]::Match($sampleKeys, '(?s)-RequiredKeys @\((.+?)\)').Groups[1].Value -split ',' | ForEach-Object { $_.Trim().Trim("'", "`r", "`n", ' ') } | Where-Object { $_ }
$missingKeys = @($required | Where-Object { $node = $sample; foreach ($part in $_.Split(':')) { $node = if ($node -and $node.PSObject.Properties[$part]) { $node.$part } else { $null } }; $null -eq $node })
Assert-That ($required.Count -ge 5 -and $missingKeys.Count -eq 0) "every key Install-WorkbenchWorker.ps1 requires is in the worker's sample settings ($($missingKeys -join ', '))"
. (Join-Path $root 'governance' 'deploy' 'WorkbenchDeploy.Common.ps1')
$v15 = Get-SqlVersionVerdict -Major 15; $v16 = Get-SqlVersionVerdict -Major 16
Assert-That ($v15.Status -eq 'FAIL' -and $v15.Detail -like 'SQL Server 2019 (version 15) is too old*2022*' -and $v16.Status -eq 'PASS' -and (Get-SqlVersionVerdict -Major 17).Status -eq 'PASS') `
    'the prerequisite check refuses SQL Server 2019 and older by name, and takes 2022 and 2025'

# The guides' upgrade ran the installer once, which upgrades only the databases it is given (the first
# tenant's), and nothing else upgrades the others. The command they now give, run against a settings file with two
# further tenants, installs into each of their pairs. A tenant without its own LicenseDatabase or
# SessionLicenseDatabases takes the top-level one, as Get-PipelineTenant gives the nightly run, and a blank
# license database is skipped (-SkipLicenseDatabase), not created with an empty name.
$two = Join-Path $tmp 'two.psd1'
Set-Content -LiteralPath $two -Value ("@{ Database = 'CopilotAudit'; LicenseDatabase = 'CopilotLicenseEvents'; SessionLicenseDatabases = @('CopilotLicenseEvents', 'CopilotLicenseArchive'); Tenants = @(" +
    "@{ Name = 'Fabrikam'; Database = 'CopilotAudit_Fabrikam'; LicenseDatabase = 'CopilotLicenseEvents_Fabrikam'; SessionLicenseDatabases = @('CopilotLicenseEvents_Fabrikam') }, " +
    "@{ Name = 'Northwind'; Database = 'CopilotAudit_Northwind' }, " +
    "@{ Name = 'Tailspin'; Database = 'CopilotAudit_Tailspin'; LicenseDatabase = ''; SessionLicenseDatabases = @() }) }")
$want = 'CopilotAudit_Fabrikam/CopilotLicenseEvents_Fabrikam/False/CopilotLicenseEvents_Fabrikam,' +
        'CopilotAudit_Northwind/CopilotLicenseEvents/False/CopilotLicenseEvents+CopilotLicenseArchive,' +
        'CopilotAudit_Tailspin//True/'
foreach ($guide in (Join-Path $root 'docs' 'OPERATIONS.md'), (Join-Path $root 'docs' 'DEPLOYMENT.md')) {
    $loop = [regex]::Match([System.IO.File]::ReadAllText($guide),
        '(\$s = Import-PowerShellDataFile \.\\copilot-audit\.settings\.psd1[;\s]+foreach \(\$t in \$s\.Tenants\) \{.+?\.\\Install-CopilotAudit\.ps1 @a\s*\})',
        [System.Text.RegularExpressions.RegexOptions]::Singleline).Groups[1].Value
    $script:installed = [System.Collections.Generic.List[string]]::new()
    function Install-Stub { param($SqlServer, $Database, $LicenseDatabase, [switch] $SkipLicenseDatabase, [string[]] $LicenseEventDatabases, [switch] $Dashboard)
        $script:installed.Add("$Database/$LicenseDatabase/$([bool] $SkipLicenseDatabase)/$($LicenseEventDatabases -join '+')") }
    if ($loop) { & ([scriptblock]::Create($loop.Replace('.\copilot-audit.settings.psd1', "'$two'").Replace('.\Install-CopilotAudit.ps1', 'Install-Stub'))) }
    Assert-That (($script:installed -join ',') -eq $want) `
        "$(Split-Path $guide -Leaf)'s upgrade installs into every further tenant's databases, with the license databases the nightly run reads ($($script:installed -join ', '))"
}
}
finally { Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue }

# The script that adds the tracker's columns to the SharePoint list: what it would add, without a list to add them to.
. (Join-Path $root 'tools' 'Add-AgentTrackerColumns.ps1')
$tcAll = @(Get-AgentTrackerColumnDefinition)
$tcSql = Get-Content -LiteralPath (Join-Path $root 'sql' 'Create-CopilotDashboardSchema.sql') -Raw
$tcSeed = [regex]::Match($tcSql, '(?s)INSERT INTO dash\.AgentTrackerColumn.+?WHERE NOT EXISTS').Value
$tcDefault = @([regex]::Matches($tcSeed, "\(\d+, '\w+', N'([^']+)'\)") | ForEach-Object { $_.Groups[1].Value })
Assert-That ($tcAll.Count -eq 23 -and @(Get-AgentTrackerColumnDefinition -Priority 1).Count -eq 4 -and @(Get-AgentTrackerColumnDefinition -Priority 2).Count -eq 13) `
    "Add-AgentTrackerColumns defines 23 columns: 4 at priority 1, 13 up to priority 2 ($($tcAll.Count))"
Assert-That ($tcDefault.Count -eq 34 -and @($tcAll.DisplayName | Where-Object { $_ -notin $tcDefault }).Count -eq 0) `
    'every column the script adds has the display name the nightly read looks for first (dash.AgentTrackerColumn as installed)'
$tcBad = @($tcAll | Where-Object { try { $null = [xml] $_.Xml; $false } catch { $true } })
Assert-That ($tcBad.Count -eq 0 -and @($tcAll.InternalName | Sort-Object -Unique).Count -eq $tcAll.Count -and @($tcAll | Where-Object { $_.InternalName -notmatch '^[A-Za-z][A-Za-z0-9]*$' }).Count -eq 0) `
    'each column''s definition is well-formed XML, with an internal name of letters and digits used once'
$tcId = [xml] ($tcAll | Where-Object DisplayName -eq 'AgentId').Xml
Assert-That ($tcId.Field.Type -eq 'Note' -and $tcId.Field.RichText -eq 'FALSE' -and $tcId.Field.Description -match 'each copy') `
    'AgentId is several lines of plain text: an agent has an ID for each copy'
Assert-That (@($tcAll | Where-Object { $_.DisplayName -like '* Date' -or $_.DisplayName -eq 'Exception Expires' } | Where-Object { ([xml] $_.Xml).Field.Format -ne 'DateOnly' }).Count -eq 0 -and
             @($tcAll | Where-Object Type -eq 'User' | Where-Object { ([xml] $_.Xml).Field.UserSelectionMode -ne 'PeopleOnly' }).Count -eq 0 -and @($tcAll | Where-Object Type -eq 'User').Count -eq 4) `
    'the dates are dates without a time, and the four people columns take people only'
$tcChoice = [xml] (Get-AgentTrackerColumnDefinition -BenefitTypeChoice 'Savings & more', ' ', 'Revenue' | Where-Object DisplayName -eq 'Benefit Type').Xml
Assert-That (@($tcChoice.Field.CHOICES.CHOICE).Count -eq 2 -and @($tcChoice.Field.CHOICES.CHOICE)[0] -eq 'Savings & more' -and $tcChoice.Field.FillInChoice -eq 'TRUE') `
    'a choice column takes the choices given, escaped, blanks left out, and lets people type another'
$tcText = [xml] ($tcAll | Where-Object DisplayName -eq 'Reused Asset').Xml
$tcLookup = [xml] (Get-AgentTrackerColumnDefinition -AssetListId '{11111111-2222-3333-4444-555555555555}' | Where-Object DisplayName -eq 'Reused Asset').Xml
Assert-That ($tcText.Field.Type -eq 'Text' -and $tcLookup.Field.Type -eq 'Lookup' -and $tcLookup.Field.List -eq '{11111111-2222-3333-4444-555555555555}' -and $tcLookup.Field.ShowField -eq 'Title') `
    'Reused Asset is a line of text, or a lookup to the reuse catalog''s Title where the catalog is named'
$tcPlan = @(Get-AgentTrackerColumnPlan -Definition $tcAll -ExistingTitle 'Title', 'business owner', 'Category' -ExistingInternalName 'Title', 'AgentId', 'DueDate')
$tcPlanId = $tcPlan | Where-Object DisplayName -eq 'AgentId'
Assert-That (@($tcPlan | Where-Object Action -eq 'Add').Count -eq 22 -and ($tcPlan | Where-Object DisplayName -eq 'Business Owner').Action -eq 'Already there' -and
             $tcPlanId.InternalName -eq 'AgentId2' -and $tcPlanId.Xml -match 'Name="AgentId2" StaticName="AgentId2"' -and ($tcPlan | Where-Object DisplayName -eq 'Due Date').InternalName -eq 'DueDate2') `
    'a column the list already has by display name is left alone, whatever its case, and an internal name in use gets a number'
$tcSource = Get-Content -LiteralPath (Join-Path $root 'tools' 'Add-AgentTrackerColumns.ps1') -Raw
Assert-That ($tcSource -match 'SupportsShouldProcess' -and $tcSource -match 'Add-PnPFieldFromXml -List \$List -FieldXml' -and $tcSource -notmatch 'Remove-PnP|Set-PnPField|Set-PnPList|Set-PnPView') `
    'the script only adds columns, each behind -WhatIf: it removes and changes nothing on the list'

# The script that adds the business wins' columns to their SharePoint list: what it would add, without a list.
. (Join-Path $root 'tools' 'Add-BusinessWinColumns.ps1')
$wcAll = @(Get-BusinessWinColumnDefinition)
$wcSeed = [regex]::Match($tcSql, '(?s)INSERT INTO dash\.BusinessWinColumn.+?WHERE NOT EXISTS').Value
$wcDefault = @([regex]::Matches($wcSeed, "\(\d+, '\w+', N'([^']+)'\)") | ForEach-Object { $_.Groups[1].Value })
$wcWant = @($wcDefault | Where-Object { $_ -notin 'Title', 'Created By' })
Assert-That ($wcDefault.Count -eq 16 -and $wcAll.Count -eq 14 -and @($wcAll.DisplayName | Where-Object { $_ -notin $wcWant }).Count -eq 0 -and @($wcWant | Where-Object { $_ -notin $wcAll.DisplayName }).Count -eq 0) `
    "Add-BusinessWinColumns defines a column for every display name dash.BusinessWinColumn seeds but Title and Created By, which every list has ($($wcAll.Count) of $($wcDefault.Count))"
$wcBad = @($wcAll | Where-Object { try { $null = [xml] $_.Xml; $false } catch { $true } })
Assert-That ($wcBad.Count -eq 0 -and @($wcAll.InternalName | Sort-Object -Unique).Count -eq $wcAll.Count -and @($wcAll | Where-Object { $_.InternalName -notmatch '^[A-Za-z][A-Za-z0-9]*$' }).Count -eq 0) `
    'each column''s definition is well-formed XML, with an internal name of letters and digits used once'
$wcX = @{}; foreach ($c in $wcAll) { $wcX[$c.DisplayName] = ([xml] $c.Xml).Field }
Assert-That ($wcX['Amount'].Type -eq 'Number' -and $wcX['Evidence'].Type -eq 'URL' -and $wcX['Validated By'].Type -eq 'User' -and $wcX['Validated By'].UserSelectionMode -eq 'PeopleOnly' -and
             $wcX['Outcome'].Type -eq 'Note' -and $wcX['Outcome'].RichText -eq 'FALSE' -and $wcX['Achieved'].Format -eq 'DateOnly' -and $wcX['Validated On'].Format -eq 'DateOnly' -and
             @($wcAll | Where-Object Type -eq 'Currency').Count -eq 0) `
    'an amount is a number (no currency column), evidence a link, the validator a person, the outcome plain text, the dates days'
. (Join-Path $root 'tools' 'Import-BusinessWins.ps1')
$wcUnits = @($wcX['Unit'].CHOICES.CHOICE)
$wcStatus = @($wcX['Status'].CHOICES.CHOICE)
$wcStatusWord = @{ Validated = Split-BusinessWinWord '' $script:WinStatusDefault.Validated; Review = Split-BusinessWinWord '' $script:WinStatusDefault.Review; Rejected = Split-BusinessWinWord '' $script:WinStatusDefault.Rejected }
Assert-That ((@($wcUnits | ForEach-Object { ConvertTo-BusinessWinUnit $_ }) -join ',') -eq 'HoursYear,HoursOnce,Count,Percent' -and $wcX['Unit'].FillInChoice -eq 'FALSE' -and
             (@($wcStatus | ForEach-Object { Get-BusinessWinStatus $_ $true $wcStatusWord }) -join ',') -eq 'Claimed,UnderReview,Validated,Rejected' -and $wcX['Status'].Default -eq 'Claimed') `
    'each Unit choice is a unit the nightly read knows, and each Status choice reads as its status with the installed words; a new win is Claimed'
Assert-That ((@($wcX['Value Type'].CHOICES.CHOICE) -join ',') -eq 'Time,Quality,Risk,Revenue,Cost' -and $wcX['Value Type'].FillInChoice -eq 'TRUE' -and
             @((Get-BusinessWinColumnDefinition -ValueTypeChoice 'Time & effort', ' ' | Where-Object DisplayName -eq 'Value Type').Xml | ForEach-Object { ([xml] $_).Field.CHOICES.CHOICE }).Count -eq 1) `
    'Value Type takes the choices given, escaped, blanks left out, and lets people type another'
$wcPlan = @(Get-BusinessWinColumnPlan -Definition $wcAll -ExistingTitle 'Title', 'team', 'Created By' -ExistingInternalName 'Title', 'Status', 'Author')
Assert-That (@($wcPlan | Where-Object Action -eq 'Add').Count -eq 13 -and ($wcPlan | Where-Object DisplayName -eq 'Team').Action -eq 'Already there' -and
             ($wcPlan | Where-Object DisplayName -eq 'Status').InternalName -eq 'Status2' -and ($wcPlan | Where-Object DisplayName -eq 'Status').Xml -match 'Name="Status2" StaticName="Status2"') `
    'a column the list already has by display name is left alone, whatever its case, and an internal name in use gets a number'
$wcSource = Get-Content -LiteralPath (Join-Path $root 'tools' 'Add-BusinessWinColumns.ps1') -Raw
Assert-That ($wcSource -match 'SupportsShouldProcess' -and $wcSource -match 'Add-PnPFieldFromXml -List \$List -FieldXml' -and $wcSource -notmatch 'Remove-PnP|Set-PnPField|Set-PnPList|Set-PnPView') `
    'the script only adds columns, each behind -WhatIf: it removes and changes nothing on the list'

Write-Host ''
if ($script:Failures.Count) { Write-Host "$($script:Failures.Count) assertion(s) failed." -ForegroundColor Red; exit 1 }
Write-Host 'All provisioning tests passed.' -ForegroundColor Green
