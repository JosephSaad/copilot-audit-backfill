<#
.SYNOPSIS
    Reads the members of the Microsoft groups chosen for reporting from Entra, for Ad hoc reporting.

.DESCRIPTION
    The groups are those the Governance Workbench's Seat groups page lists with the purpose "Microsoft group for
    reporting": Microsoft 365 groups (the ones behind Teams), security groups and mail-enabled groups that live in
    Entra, which on-premises AD does not hold. Each night, on the job server, this reads each group's user members
    (nested groups included) from Microsoft Graph and keeps them in the Copilot database (audit.MicrosoftGroup and
    audit.MicrosoftGroupMember). Ad hoc reporting's Agent usage and User usage then list the groups under
    "Microsoft groups" and report on their members.

    It signs in with an app registration of its own, separate from the pipeline's: the client can grant it
    GroupMember.Read.All (application) without widening the app that reads the audit log. Its certificate is on the
    job server only. The settings file names it: GroupsClientId and GroupsCertificateThumbprint (GroupsTenantId, or the
    pipeline's TenantId), and GovernanceDatabase, the Workbench's database on the same SQL Server, where the list is.

    A group that cannot be read, or is not found, keeps its last membership, and its note says why. A group whose
    members fall by more than the delete guard's percentage (MicrosoftGroupMaxDropPercent, 15 unless set) keeps its
    last membership too, unless -AllowDrop. A group taken off the list is removed with its members.

.PARAMETER CheckOnly
    Signs in, reads the list and each group's member count, and writes nothing: a check that the app and its consent work.

.PARAMETER MaxDropPercent
    The delete guard: the largest fall in a group's members, in percent, taken without -AllowDrop. 0 turns it off.

.PARAMETER AllowDrop
    Takes a fall in members larger than the delete guard's percentage (after a reorganization, say).

.EXAMPLE
    .\tools\Import-MicrosoftGroups.ps1 -CheckOnly
.EXAMPLE
    .\tools\Import-MicrosoftGroups.ps1          # as the nightly run does, from the settings file
#>
#Requires -Version 7.2
[CmdletBinding()]
param(
    [string] $SqlServer,
    [string] $Database = 'CopilotAudit',
    [string] $GovernanceDatabase,
    [switch] $TrustServerCertificate,
    [string] $ConnectionString,
    [string] $SettingsPath = (Join-Path (Split-Path $PSScriptRoot -Parent) 'copilot-audit.settings.psd1'),
    # The app of its own and its certificate.
    [string] $TenantId,
    [string] $ClientId,
    [string] $CertificateThumbprint,
    # A Graph token already in hand, in place of signing in (the tests); and the endpoints, for a sovereign cloud or a mock.
    [securestring] $GraphAccessToken,
    [string] $GraphEndpoint = 'https://graph.microsoft.com',
    [string] $LoginEndpoint = 'https://login.microsoftonline.com',
    [ValidateRange(0, 100)][double] $MaxDropPercent = 15,
    [switch] $AllowDrop,
    [switch] $CheckOnly
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'ExternalUsage.Common.ps1')
$script:MaxDropGiven = $PSBoundParameters.ContainsKey('MaxDropPercent')
$script:Given = @{} + $PSBoundParameters
if (-not $script:DropGuardSetting.Contains('Microsoft groups')) { $script:DropGuardSetting['Microsoft groups'] = 'MicrosoftGroupMaxDropPercent' }
$script:Permission = 'GroupMember.Read.All'

function Write-Line([string] $Text) { Write-Information ("{0:u} {1}" -f [datetime]::UtcNow, $Text) -InformationAction Continue }

function ConvertTo-Base64Url([byte[]] $Bytes) { [Convert]::ToBase64String($Bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_') }

function New-ClientAssertion {
    <# The signed statement the app signs in with in place of a secret (PS256, x5t#S256), good for ten minutes; as tools\Import-SpendLimits.ps1 makes it. #>
    param([System.Security.Cryptography.X509Certificates.X509Certificate2] $Certificate, [string] $Tenant, [string] $Client, [string] $Login,
          [datetime] $Now = [datetime]::UtcNow)
    $rsa = [System.Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPrivateKey($Certificate)
    if ($null -eq $rsa) { throw "The certificate $($Certificate.Thumbprint) has no RSA private key this account can use." }
    $epoch = [datetime]::new(1970, 1, 1, 0, 0, 0, [System.DateTimeKind]::Utc)
    $nbf = [long] ($Now.ToUniversalTime() - $epoch).TotalSeconds
    $thumb = ConvertTo-Base64Url ([System.Security.Cryptography.SHA256]::HashData($Certificate.RawData))
    $header = [ordered]@{ alg = 'PS256'; typ = 'JWT'; 'x5t#S256' = $thumb } | ConvertTo-Json -Compress
    $claims = [ordered]@{ aud = "$($Login.TrimEnd('/'))/$Tenant/oauth2/v2.0/token"; iss = $Client; sub = $Client; jti = [guid]::NewGuid().ToString()
                          nbf = $nbf; iat = $nbf; exp = $nbf + 600 } | ConvertTo-Json -Compress
    $unsigned = (ConvertTo-Base64Url ([System.Text.Encoding]::UTF8.GetBytes($header))) + '.' + (ConvertTo-Base64Url ([System.Text.Encoding]::UTF8.GetBytes($claims)))
    $signature = $rsa.SignData([System.Text.Encoding]::ASCII.GetBytes($unsigned), [System.Security.Cryptography.HashAlgorithmName]::SHA256, [System.Security.Cryptography.RSASignaturePadding]::Pss)
    $unsigned + '.' + (ConvertTo-Base64Url $signature)
}

function Get-GraphToken {
    <# An app-only token for Microsoft Graph, by the certificate in LocalMachine\My or CurrentUser\My. #>
    param([string] $Tenant, [string] $Client, [string] $Thumbprint, [string] $Login, [string] $Graph)
    $clean = ("$Thumbprint" -replace '[^0-9A-Fa-f]', '').ToUpperInvariant()
    $cert = $null
    foreach ($store in 'Cert:\LocalMachine\My', 'Cert:\CurrentUser\My') { $cert = Get-Item -LiteralPath "$store\$clean" -ErrorAction SilentlyContinue; if ($cert) { break } }
    if (-not $cert) { throw "No certificate $clean in LocalMachine\My or CurrentUser\My." }
    $r = Invoke-RestMethod -Method Post -Uri "$($Login.TrimEnd('/'))/$Tenant/oauth2/v2.0/token" -ContentType 'application/x-www-form-urlencoded' -TimeoutSec 60 -Body @{
        client_id = $Client; scope = "$($Graph.TrimEnd('/'))/.default"; grant_type = 'client_credentials'
        client_assertion_type = 'urn:ietf:params:oauth:client-assertion-type:jwt-bearer'
        client_assertion = (New-ClientAssertion -Certificate $cert -Tenant $Tenant -Client $Client -Login $Login)
    }
    $r.access_token
}

function Invoke-GraphGet {
    <# One GET with the token; throttling (429, 503) waited out as Graph says, up to five times. Returns the parsed answer. #>
    param([string] $Uri, [string] $BearerToken, [hashtable] $Headers = @{})
    for ($try = 1; ; $try++) {
        try {
            return Invoke-RestMethod -Method Get -Uri $Uri -Headers (@{ Authorization = "Bearer $BearerToken" } + $Headers) -TimeoutSec 120
        }
        catch {
            $status = try { [int] $_.Exception.Response.StatusCode } catch { 0 }
            if ($status -in 429, 503 -and $try -lt 5) {
                $wait = try { [int] ($_.Exception.Response.Headers.RetryAfter.Delta.TotalSeconds) } catch { 0 }
                Start-Sleep -Seconds ([Math]::Max(5, [Math]::Min(120, $wait)))
                continue
            }
            if ($status -in 401, 403) { throw [System.UnauthorizedAccessException]::new("Graph refused ($status): the app needs $script:Permission (application), with consent. $($_.Exception.Message)") }
            throw
        }
    }
}

function Get-GroupKind {
    <# The group's kind, in words, from its groupTypes and mail and security flags. Pure, for the tests. #>
    param($Group)
    $types = @(if ($Group.PSObject.Properties['groupTypes']) { $Group.groupTypes })
    if ('Unified' -in $types) { return 'Microsoft 365' }
    $mail = $Group.PSObject.Properties['mailEnabled'] -and $Group.mailEnabled
    $sec = $Group.PSObject.Properties['securityEnabled'] -and $Group.securityEnabled
    if ($sec -and $mail) { 'Mail-enabled security' } elseif ($sec) { 'Security' } elseif ($mail) { 'Distribution' } else { $null }
}

function Find-Group {
    <# The group by its object id, or else by its exact name; $null when there is none. Notes a name shared by several. #>
    param([string] $Graph, [string] $BearerToken, $EntraGroupId, [string] $Name, [System.Collections.Generic.List[string]] $Notes)
    $select = 'id,displayName,groupTypes,mailEnabled,securityEnabled'
    if ($EntraGroupId) {
        try { return Invoke-GraphGet -Uri "$Graph/v1.0/groups/$EntraGroupId`?`$select=$select" -BearerToken $BearerToken }
        catch [System.UnauthorizedAccessException] { throw }
        catch { if ("$($_.Exception.Message)" -match '404|Not ?Found|Request_ResourceNotFound') { return $null } else { throw } }
    }
    $escaped = $Name.Replace("'", "''")
    $r = Invoke-GraphGet -Uri "$Graph/v1.0/groups?`$filter=displayName eq '$([uri]::EscapeDataString($escaped))'&`$select=$select" -BearerToken $BearerToken
    $found = @($r.value)
    if ($found.Count -gt 1) { $Notes.Add("more than one group is named $Name; the first was read (record its object ID on the Seat groups page)") }
    if ($found.Count -gt 0) { $found[0] } else { $null }
}

function Get-GroupMemberUpn {
    <# Every user member's sign-in, nested groups included (transitive members), each once, in lower case. #>
    param([string] $Graph, [string] $BearerToken, [string] $GroupId)
    $seen = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $uri = "$Graph/v1.0/groups/$GroupId/transitiveMembers/microsoft.graph.user?`$select=userPrincipalName&`$top=999&`$count=true"
    while ($uri) {
        $page = Invoke-GraphGet -Uri $uri -BearerToken $BearerToken -Headers @{ ConsistencyLevel = 'eventual' }
        foreach ($u in @($page.value)) { if ($u.PSObject.Properties['userPrincipalName'] -and $u.userPrincipalName) { [void] $seen.Add(([string] $u.userPrincipalName).ToLowerInvariant()) } }
        $uri = if ($page.PSObject.Properties['@odata.nextLink']) { $page.'@odata.nextLink' } else { $null }
    }
    , @($seen)
}

function Test-MemberDrop {
    <# Whether a group's members fall by more than the delete guard allows: before, after, the percentage (0 = no guard). Pure, for the tests. #>
    param([int] $Before, [int] $After, [double] $MaxDrop)
    $MaxDrop -gt 0 -and $Before -gt 0 -and $After -lt $Before -and (100.0 * ($Before - $After) / $Before) -gt $MaxDrop
}

function Read-GroupList {
    <# The groups chosen for reporting today, from the Workbench's database on the same server. #>
    param([System.Data.SqlClient.SqlConnection] $Connection, [string] $GovernanceDatabase)
    $db = $GovernanceDatabase.Replace(']', ']]')
    $cmd = $Connection.CreateCommand()
    $cmd.CommandTimeout = 120
    $cmd.CommandText = @"
IF OBJECT_ID(N'[$db].core.SeatGroup', N'U') IS NULL SELECT CAST(NULL AS UNIQUEIDENTIFIER) AS EntraGroupId, CAST(NULL AS NVARCHAR(256)) AS DisplayName WHERE 1 = 0;
ELSE EXEC (N'SELECT EntraGroupId, DisplayName FROM [$($db.Replace("'", "''"))].core.SeatGroup
WHERE Purpose = ''REPORTING'' AND EffectiveFrom <= CAST(SYSUTCDATETIME() AS date) AND (EffectiveTo IS NULL OR EffectiveTo >= CAST(SYSUTCDATETIME() AS date));');
"@
    $r = $cmd.ExecuteReader()
    $list = [System.Collections.Generic.List[object]]::new()
    try { while ($r.Read()) { $list.Add([pscustomobject]@{ EntraGroupId = $(if ($r.IsDBNull(0)) { $null } else { $r.GetGuid(0) }); DisplayName = $r.GetString(1) }) } }
    finally { $r.Dispose() }
    , $list.ToArray()
}

function Save-Group {
    <# One group and its members, replaced in one transaction; or only its note, keeping the last membership. #>
    param([System.Data.SqlClient.SqlConnection] $Connection, [guid] $GroupId, [string] $Name, [string] $Kind, [string[]] $Members, [string] $Note, [switch] $KeepMembers)
    $tx = $Connection.BeginTransaction()
    try {
        $p = @{ '@id' = $GroupId; '@n' = $Name; '@k' = $Kind; '@note' = $Note; '@m' = $(if ($KeepMembers) { $null } else { $Members.Count }) }
        [void] (Invoke-UsageSql $Connection @'
MERGE audit.MicrosoftGroup AS t USING (SELECT @id AS GroupId) AS s ON t.GroupId = s.GroupId
WHEN MATCHED THEN UPDATE SET GroupName = LEFT(@n, 256), Kind = COALESCE(@k, t.Kind), Note = LEFT(@note, 400), Members = COALESCE(@m, t.Members),
    ReadUtc = CASE WHEN @m IS NULL THEN t.ReadUtc ELSE SYSUTCDATETIME() END, LoadedUtc = SYSUTCDATETIME()
WHEN NOT MATCHED THEN INSERT (GroupId, GroupName, Members, Kind, Note, ReadUtc) VALUES (@id, LEFT(@n, 256), ISNULL(@m, 0), @k, LEFT(@note, 400), CASE WHEN @m IS NULL THEN NULL ELSE SYSUTCDATETIME() END);
'@ $p $tx)
        if (-not $KeepMembers) {
            [void] (Invoke-UsageSql $Connection 'DELETE FROM audit.MicrosoftGroupMember WHERE GroupId = @id;' @{ '@id' = $GroupId } $tx)
            $json = ConvertTo-Json -InputObject @($Members) -Compress
            [void] (Invoke-UsageSql $Connection @'
INSERT INTO audit.MicrosoftGroupMember (GroupId, UserPrincipalName)
SELECT DISTINCT @id, LEFT(j.[value], 256) FROM OPENJSON(@json) AS j WHERE j.[value] IS NOT NULL;
'@ @{ '@id' = $GroupId; '@json' = $json } $tx)
        }
        $tx.Commit()
    }
    catch { $tx.Rollback(); throw }
}

function Invoke-Main {
    $setting = @{}
    if (Test-Path -LiteralPath $SettingsPath) { $setting = Import-PowerShellDataFile -LiteralPath $SettingsPath }
    function Setting($k) { if ($setting.Contains($k) -and $setting[$k]) { $setting[$k] } }
    $maxDrop = Resolve-MaxDropPercent -What 'Microsoft groups' -Given $MaxDropPercent -WasGiven $script:MaxDropGiven -Settings $setting
    $tenant = if ($TenantId) { $TenantId } elseif (Setting 'GroupsTenantId') { Setting 'GroupsTenantId' } else { Setting 'TenantId' }
    $client = if ($ClientId) { $ClientId } else { Setting 'GroupsClientId' }
    $thumb = if ($CertificateThumbprint) { $CertificateThumbprint } else { Setting 'GroupsCertificateThumbprint' }
    $gov = if ($GovernanceDatabase) { $GovernanceDatabase } else { Setting 'GovernanceDatabase' }
    $server = if ($SqlServer) { $SqlServer } else { Setting 'SqlServer' }
    $db = if ($script:Given.ContainsKey('Database') -or -not (Setting 'Database')) { $Database } else { Setting 'Database' }
    $trust = $TrustServerCertificate -or [bool] (Setting 'TrustServerCertificate')
    $graph = $GraphEndpoint.TrimEnd('/')
    if (-not $GraphAccessToken -and -not ($tenant -and $client -and $thumb)) { throw 'Not configured: the settings file needs GroupsClientId and GroupsCertificateThumbprint (and TenantId), the app of its own that reads the groups.' }
    if (-not $gov) { throw 'Not configured: the settings file needs GovernanceDatabase, the Workbench database where Seat groups lists the Microsoft groups for reporting.' }
    if (-not $ConnectionString -and -not $server) { throw 'Give -SqlServer, or SqlServer in the settings file.' }

    $conn = New-UsageConnection -SqlServer $server -Database $db -TrustServerCertificate:$trust -ConnectionString $ConnectionString
    try {
        if ([int] (Invoke-UsageSql $conn "SELECT CASE WHEN OBJECT_ID(N'audit.MicrosoftGroupMember', N'U') IS NULL THEN 0 ELSE 1 END;") -ne 1) {
            throw "The tables are not in $($conn.Database) yet: run Install-CopilotAudit.ps1 from this release first."
        }
        $list = Read-GroupList $conn $gov
        $bearer = if ($GraphAccessToken) { [System.Net.NetworkCredential]::new('', $GraphAccessToken).Password }
                  else { Get-GraphToken -Tenant $tenant -Client $client -Thumbprint $thumb -Login $LoginEndpoint -Graph $graph }
        Write-Line "$($list.Count) Microsoft group(s) for reporting in $gov."
        $notes = [System.Collections.Generic.List[string]]::new()
        $kept = 0; $read = 0; $guarded = 0; $refused = $false
        $readIds = [System.Collections.Generic.HashSet[guid]]::new()
        foreach ($g in $list) {
            $groupNotes = [System.Collections.Generic.List[string]]::new()
            try {
                $found = Find-Group -Graph $graph -BearerToken $bearer -EntraGroupId $g.EntraGroupId -Name $g.DisplayName -Notes $groupNotes
                if (-not $found) { $notes.Add("$($g.DisplayName) was not found in Entra"); $kept++; continue }
                $id = [guid] $found.id
                [void] $readIds.Add($id)
                $members = Get-GroupMemberUpn -Graph $graph -BearerToken $bearer -GroupId $id
                $kind = Get-GroupKind $found
                if ($CheckOnly) { Write-Line ("OK      {0} ({1}): {2} member(s)." -f $found.displayName, $kind, $members.Count); $read++; continue }
                $before = [int] (Invoke-UsageSql $conn 'SELECT ISNULL((SELECT Members FROM audit.MicrosoftGroup WHERE GroupId = @id), 0);' @{ '@id' = $id })
                if (-not $AllowDrop -and (Test-MemberDrop -Before $before -After $members.Count -MaxDrop $maxDrop)) {
                    $why = "members fell from $before to $($members.Count), more than $maxDrop%: the last membership was kept (run with -AllowDrop to take it)"
                    Save-Group $conn -GroupId $id -Name $found.displayName -Kind $kind -Members @() -Note $why -KeepMembers
                    $notes.Add("$($found.displayName): $why"); $kept++; $guarded++; continue
                }
                Save-Group $conn -GroupId $id -Name $found.displayName -Kind $kind -Members $members -Note ($groupNotes -join '; ')
                $read++
                Write-Line "$($found.displayName): $($members.Count) member(s)."
            }
            catch [System.UnauthorizedAccessException] { $refused = $true; $notes.Add($_.Exception.Message); break }
            catch { $notes.Add("$($g.DisplayName) could not be read, its last membership kept: $($_.Exception.Message)"); $kept++ }
        }
        if ($CheckOnly) {
            Write-Line $(if ($refused) { "Not readable: $($notes -join '; ')" } else { "$read group(s) readable$(if ($notes.Count) { '; ' + ($notes -join '; ') })." })
            if ($refused) { exit 1 }
            return
        }
        # A group taken off the list goes, with its members; none is removed when Graph refused (nothing was read).
        if (-not $refused) {
            $json = ConvertTo-Json -InputObject @($readIds | ForEach-Object { "$_" }) -Compress
            $keepNames = ConvertTo-Json -InputObject @($list | ForEach-Object { $_.DisplayName }) -Compress
            [void] (Invoke-UsageSql $conn @'
DELETE m FROM audit.MicrosoftGroupMember AS m JOIN audit.MicrosoftGroup AS g ON g.GroupId = m.GroupId
WHERE g.GroupId NOT IN (SELECT TRY_CAST(j.[value] AS UNIQUEIDENTIFIER) FROM OPENJSON(@ids) AS j) AND g.GroupName NOT IN (SELECT j.[value] FROM OPENJSON(@names) AS j);
DELETE g FROM audit.MicrosoftGroup AS g
WHERE g.GroupId NOT IN (SELECT TRY_CAST(j.[value] AS UNIQUEIDENTIFIER) FROM OPENJSON(@ids) AS j) AND g.GroupName NOT IN (SELECT j.[value] FROM OPENJSON(@names) AS j);
'@ @{ '@ids' = $json; '@names' = $keepNames })
        }
        Write-Line "$read group(s) read, $kept kept as they were.$(if ($notes.Count) { ' Notes: ' + ($notes -join '; ') + '.' })"
        # Optional in the nightly plan: Graph's refusal, or a group the delete guard kept, ends with the guard's code (3),
        # a warning there that never fails the night.
        if ($refused -or $guarded) { exit $script:DropRefusedExitCode }
    }
    finally { $conn.Dispose() }
}

# Dot-sourcing (tests) loads the functions without running anything.
if ($MyInvocation.InvocationName -ne '.') { Invoke-Main }
