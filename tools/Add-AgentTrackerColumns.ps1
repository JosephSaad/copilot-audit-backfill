<#
.SYNOPSIS
    Adds the columns AI Insights reads to the agent onboarding tracker (a SharePoint list), where they are missing.

.DESCRIPTION
    The center of excellence keeps its agent onboarding tracker as a SharePoint list. The nightly read
    (tools\Import-AgentTracker.ps1) finds the list's columns by their display names. This script adds the columns the
    registry and the measures need and the list does not have yet, under the names the nightly read looks for first,
    so nothing has to be mapped on Admin > Agent tracker for them.

    It only adds. A column whose display name is already on the list is left as it is, whatever its type, and no
    column, view, form or item is changed or removed. Run it again at any time: it adds what is still missing.

    The columns, by priority (-Priority 1 adds the first group only, 2 the first two, 3 all of them):
      1  AgentId (several lines of text: one agent ID on each line, one for each copy of the agent), Business Owner
         (person), Qualified Intake Date, Production Date.
      2  Measurement Approach, Validated Value (hours a year), Validated Financial Value, Benefit Type, Validated By
         (person), Validated Date, Reused Asset, Estimated Build Hours, Actual Build Hours.
      3  Last Review Date, Next Review Date, Next Action, Action Owner (person), Due Date, Governance Status,
         Exception Approved, Exception Approver (person), Exception Reason, Exception Expires.

    Reused Asset is a line of text, or a lookup to the reuse catalog's Title where -AssetList names that list (on the
    same site). The choices of Benefit Type, Next Action and Governance Status are starting values: people can type
    another, and the list's owner can change them in the column's settings.

    Who can run it: someone who may change the list's settings (a site owner), signing in themselves, or an app that
    was given that right on the site. The app the nightly read uses has read access only, so it is not used here
    unless you name it. Signing in yourself needs your organization's own app registration for PnP PowerShell
    (-ClientId, or the environment variable ENTRAID_APP_ID or ENTRAID_CLIENT_ID).

    With no -SiteUrl or -List, they come from the settings file beside the scripts (copilot-audit.settings.psd1):
    AgentTrackerSiteUrl, AgentTrackerList and AgentTrackerAssetList.

.EXAMPLE
    .\tools\Add-AgentTrackerColumns.ps1 -SiteUrl https://contoso.sharepoint.com/sites/CoE -List 'Agent Onboarding Tracker' -ClientId 00000000-0000-0000-0000-000000000000 -WhatIf
    # Signs you in and lists what would be added, without changing the list.

.EXAMPLE
    .\tools\Add-AgentTrackerColumns.ps1 -SiteUrl https://contoso.sharepoint.com/sites/CoE -List 'Agent Onboarding Tracker' -ClientId 00000000-0000-0000-0000-000000000000 -Priority 1
    # Adds the four columns that link the tracker to the agents and date them.

.EXAMPLE
    .\tools\Add-AgentTrackerColumns.ps1 -SiteUrl https://contoso.sharepoint.com/sites/CoE -List 'Agent Onboarding Tracker' -AssetList 'Reuse Catalog' -TenantId contoso.onmicrosoft.com -ClientId 00000000-0000-0000-0000-000000000000 -CertificateThumbprint 0123456789ABCDEF0123456789ABCDEF01234567
    # As an app with a certificate, every column, Reused Asset as a lookup to the catalog.
#>
#Requires -Version 7.2
[CmdletBinding(SupportsShouldProcess)]
param(
    [string] $SiteUrl,                        # the SharePoint Online site the tracker is on
    [string] $List,                           # the tracker's name (or its ID)
    [ValidateRange(1, 3)][int] $Priority = 3, # add the columns up to this priority
    [string] $AssetList,                      # the reuse catalog on the same site: Reused Asset becomes a lookup to its Title
    [string[]] $BenefitTypeChoice = @('Cost reduction', 'Cost avoidance', 'Revenue enablement'),
    [string[]] $NextActionChoice = @('Complete onboarding', 'Lifecycle review', 'Assign an owner', 'Validate the value', 'Retire'),
    [string[]] $GovernanceStatusChoice = @('Compliant', 'Approved exception', 'Not compliant', 'Not assessed'),
    [string] $TenantId, [string] $ClientId, [string] $CertificateThumbprint,
    [string] $SettingsPath = (Join-Path (Split-Path $PSScriptRoot -Parent) 'copilot-audit.settings.psd1')
)
$ErrorActionPreference = 'Stop'
$script:Bound = $PSBoundParameters

function Get-AgentTrackerColumnDefinition {
    <#
        The columns to add, in order: each one's priority, display name (what the nightly read looks for), internal
        name, type and the field definition SharePoint takes. Pure, for the tests. -AssetListId, the reuse catalog's
        ID, makes Reused Asset a lookup to that list's Title.
    #>
    param(
        [ValidateRange(1, 3)][int] $Priority = 3,
        [string] $AssetListId,
        [string[]] $BenefitTypeChoice = @('Cost reduction', 'Cost avoidance', 'Revenue enablement'),
        [string[]] $NextActionChoice = @('Complete onboarding', 'Lifecycle review', 'Assign an owner', 'Validate the value', 'Retire'),
        [string[]] $GovernanceStatusChoice = @('Compliant', 'Approved exception', 'Not compliant', 'Not assessed')
    )
    function Esc([string] $s) { [System.Security.SecurityElement]::Escape($s) }
    function Field([int] $p, [string] $name, [string] $type, [string] $about, [string] $attributes = '', [string] $inner = '') {
        $internal = ($name -replace '[^A-Za-z0-9]', '')
        $open = '<Field Type="{0}" DisplayName="{1}" Name="{2}" StaticName="{2}" Description="{3}"{4}' -f $type, (Esc $name), $internal, (Esc $about), $(if ($attributes) { " $attributes" })
        [pscustomobject]@{ Priority = $p; DisplayName = $name; InternalName = $internal; Type = $type
                           Xml = $(if ($inner) { "$open>$inner</Field>" } else { "$open />" }) }
    }
    function Choices([string[]] $c) { '<CHOICES>' + (@($c | Where-Object { "$_".Trim() } | ForEach-Object { "<CHOICE>$(Esc $_.Trim())</CHOICE>" }) -join '') + '</CHOICES>' }
    $person = 'UserSelectionMode="PeopleOnly" Mult="FALSE"'
    $day = 'Format="DateOnly"'
    $choice = 'Format="Dropdown" FillInChoice="TRUE"'
    $all = @(
        Field 1 'AgentId' 'Note' 'The agent''s ID in Copilot Studio. One ID on each line: one for each copy of the agent (personal, development, production).' 'NumLines="6" RichText="FALSE" AppendOnly="FALSE"'
        Field 1 'Business Owner' 'User' 'The person in the business who answers for the agent.' $person
        Field 1 'Qualified Intake Date' 'DateTime' 'The day the request was accepted into the delivery process.' $day
        Field 1 'Production Date' 'DateTime' 'The day the agent was released to production.' $day
        Field 2 'Measurement Approach' 'Text' 'How the expected value will be measured.' 'MaxLength="255"'
        Field 2 'Validated Value' 'Number' 'Hours a year the business confirmed after the agent went live.' 'Min="0"'
        Field 2 'Validated Financial Value' 'Currency' 'The financial benefit the business confirmed.' 'Min="0"'
        Field 2 'Benefit Type' 'Choice' 'What kind of benefit the validated financial value is.' $choice (Choices $BenefitTypeChoice)
        Field 2 'Validated By' 'User' 'Who confirmed the validated value.' $person
        Field 2 'Validated Date' 'DateTime' 'The day the value was confirmed.' $day
        $(if ($AssetListId) { Field 2 'Reused Asset' 'Lookup' 'The approved asset the agent was built from, from the reuse catalog. Empty: built new.' ('List="{{{0}}}" ShowField="Title"' -f $AssetListId.Trim('{', '}')) }
          else { Field 2 'Reused Asset' 'Text' 'The approved asset the agent was built from. Empty: built new.' 'MaxLength="255"' })
        Field 2 'Estimated Build Hours' 'Number' 'What a new build would have taken, in hours.' 'Min="0"'
        Field 2 'Actual Build Hours' 'Number' 'What the build took, in hours.' 'Min="0"'
        Field 3 'Last Review Date' 'DateTime' 'The day of the most recent lifecycle review.' $day
        Field 3 'Next Review Date' 'DateTime' 'The day the next lifecycle review is due. Empty: worked out from the review cycle.' $day
        Field 3 'Next Action' 'Choice' 'The action the agent needs next.' $choice (Choices $NextActionChoice)
        Field 3 'Action Owner' 'User' 'The person who must complete the next action.' $person
        Field 3 'Due Date' 'DateTime' 'The day the next action is due.' $day
        Field 3 'Governance Status' 'Choice' 'Where the agent stands with governance.' $choice (Choices $GovernanceStatusChoice)
        Field 3 'Exception Approved' 'Boolean' 'An approved governance exception is open for the agent.' '' '<Default>0</Default>'
        Field 3 'Exception Approver' 'User' 'Who approved the exception.' $person
        Field 3 'Exception Reason' 'Text' 'Why the exception was approved.' 'MaxLength="255"'
        Field 3 'Exception Expires' 'DateTime' 'The day the exception lapses. Empty: it has no end.' $day
    )
    @($all | Where-Object { $_.Priority -le $Priority })
}

function Get-AgentTrackerColumnPlan {
    <#
        Which of the columns are still to add: one whose display name the list already has is left alone, and an
        internal name the list already uses gets a number after it. Pure, for the tests.
    #>
    param([object[]] $Definition, [string[]] $ExistingTitle, [string[]] $ExistingInternalName)
    $titles = [System.Collections.Generic.HashSet[string]]::new([string[]] @($ExistingTitle | Where-Object { $_ }), [System.StringComparer]::OrdinalIgnoreCase)
    $names = [System.Collections.Generic.HashSet[string]]::new([string[]] @($ExistingInternalName | Where-Object { $_ }), [System.StringComparer]::OrdinalIgnoreCase)
    foreach ($d in @($Definition)) {
        if ($titles.Contains($d.DisplayName)) {
            [pscustomobject]@{ DisplayName = $d.DisplayName; Type = $d.Type; Priority = $d.Priority; Action = 'Already there'; InternalName = $null; Xml = $null }
            continue
        }
        $internal = $d.InternalName; $n = 1
        while ($names.Contains($internal)) { $n++; $internal = "$($d.InternalName)$n" }
        [void] $names.Add($internal)
        $xml = if ($internal -ceq $d.InternalName) { $d.Xml } else { $d.Xml.Replace(" Name=`"$($d.InternalName)`" StaticName=`"$($d.InternalName)`"", " Name=`"$internal`" StaticName=`"$internal`"") }
        [pscustomobject]@{ DisplayName = $d.DisplayName; Type = $d.Type; Priority = $d.Priority; Action = 'Add'; InternalName = $internal; Xml = $xml }
    }
}

function Invoke-Main {
    [CmdletBinding(SupportsShouldProcess)] param()
    $s = if (Test-Path -LiteralPath $SettingsPath) { Import-PowerShellDataFile -LiteralPath $SettingsPath } else { @{} }
    function Setting($k) { if ($s.Contains($k) -and $s[$k]) { $s[$k] } }
    if (-not $SiteUrl) { $script:SiteUrl = Setting 'AgentTrackerSiteUrl' }
    if (-not $List) { $script:List = Setting 'AgentTrackerList' }
    if (-not $AssetList -and -not $script:Bound.ContainsKey('AssetList')) { $script:AssetList = Setting 'AgentTrackerAssetList' }
    if (-not $SiteUrl -or -not $List) { throw "Give -SiteUrl and -List, or AgentTrackerSiteUrl and AgentTrackerList in $SettingsPath." }

    $modules = Join-Path (Split-Path $PSScriptRoot -Parent) 'Modules'
    if (Test-Path $modules) { $env:PSModulePath = "$modules;$env:PSModulePath" }
    Import-Module PnP.PowerShell
    if ($CertificateThumbprint) {
        if (-not ($ClientId -and $TenantId)) { throw 'Signing in as an app needs -TenantId and -ClientId with -CertificateThumbprint.' }
        Connect-PnPOnline -Url $SiteUrl -ClientId $ClientId -Tenant $TenantId -Thumbprint $CertificateThumbprint
    }
    elseif ($ClientId) { Connect-PnPOnline -Url $SiteUrl -Interactive -ClientId $ClientId }
    elseif ($env:ENTRAID_APP_ID -or $env:ENTRAID_CLIENT_ID) { Connect-PnPOnline -Url $SiteUrl -Interactive }
    else { throw 'Signing in yourself needs your organization''s app registration for PnP PowerShell: give -ClientId, or set ENTRAID_APP_ID. To run as an app, give -TenantId, -ClientId and -CertificateThumbprint.' }

    try {
        $fields = @(Get-PnPField -List $List)
        $assetId = $null
        if ($AssetList) {
            $catalog = Get-PnPList -Identity $AssetList
            if (-not $catalog) { throw "The site has no list '$AssetList' for the reuse catalog. Leave -AssetList out to add Reused Asset as a line of text." }
            $assetId = "$($catalog.Id)"
        }
        $define = @{ Priority = $Priority; AssetListId = $assetId; BenefitTypeChoice = $BenefitTypeChoice
                     NextActionChoice = $NextActionChoice; GovernanceStatusChoice = $GovernanceStatusChoice }
        $plan = @(Get-AgentTrackerColumnPlan -Definition (Get-AgentTrackerColumnDefinition @define) -ExistingTitle @($fields | ForEach-Object Title) -ExistingInternalName @($fields | ForEach-Object InternalName))
        $added = 0
        foreach ($p in $plan) {
            if ($p.Action -eq 'Add') {
                if ($PSCmdlet.ShouldProcess("$List on $SiteUrl", "Add the column '$($p.DisplayName)' ($($p.Type))")) {
                    $null = Add-PnPFieldFromXml -List $List -FieldXml $p.Xml
                    $p.Action = 'Added'; $added++
                }
                else { $p.Action = 'Would add' }
            }
        }
        $plan | Select-Object Priority, DisplayName, Type, Action | Format-Table -AutoSize | Out-Host
        $there = @($plan | Where-Object Action -eq 'Already there').Count
        Write-Host ("{0}: {1:N0} columns added, {2:N0} already there, {3:N0} not added." -f $List, $added, $there, ($plan.Count - $added - $there))
    }
    finally { Disconnect-PnPOnline -ErrorAction SilentlyContinue }
}

# Dot-sourcing (tests) loads the functions without running anything.
if ($MyInvocation.InvocationName -ne '.') { Invoke-Main }
