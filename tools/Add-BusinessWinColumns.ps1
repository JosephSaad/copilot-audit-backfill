<#
.SYNOPSIS
    Adds the columns AI Insights reads to the business wins list (a SharePoint list), where they are missing.

.DESCRIPTION
    The business keeps its wins as a SharePoint list, a win per row. The nightly read (tools\Import-BusinessWins.ps1)
    finds the list's columns by their display names. This script adds the columns the read needs and the list does
    not have yet, under the names the nightly read looks for first, so nothing has to be mapped on Admin > Business
    wins list for them. Title is on every list, and Created By (who submitted the win) is SharePoint's own: neither is added.

    It only adds. A column whose display name is already on the list is left as it is, whatever its type, and no
    column, view, form or item is changed or removed. Run it again at any time: it adds what is still missing.

    The columns: Use Case, Team, Agent ID and Copilot App (a line of text each), Outcome (several lines of text),
    Value Type (a choice: Time, Quality, Risk, Revenue, Cost), Amount (a number), Unit (a choice: Hours a year, Hours
    once, Count, Percent), Achieved (a date), Status (a choice: Claimed, Under review, Validated, Rejected; Claimed
    when a win is added), Validated By (a person), Validated On (a date), Evidence (a link) and Metrics (a line of
    text: the metric numbers the win bears on, such as M-210). The choices of Value Type are starting values: people
    can type another. Unit and Status take only their choices, since the read knows only those; the list's owner can
    change them in the column's settings.

    Who can run it: someone who may change the list's settings (a site owner), signing in themselves, or an app that
    was given that right on the site. The app the nightly read uses has read access only, so it is not used here
    unless you name it. Signing in yourself needs your organization's own app registration for PnP PowerShell
    (-ClientId, or the environment variable ENTRAID_APP_ID or ENTRAID_CLIENT_ID).

    With no -SiteUrl or -List, they come from the settings file beside the scripts (copilot-audit.settings.psd1):
    BusinessWinsList, and BusinessWinsSiteUrl else the agent onboarding tracker's AgentTrackerSiteUrl.

.EXAMPLE
    .\tools\Add-BusinessWinColumns.ps1 -SiteUrl https://contoso.sharepoint.com/sites/CoE -List 'Business Wins' -ClientId 00000000-0000-0000-0000-000000000000 -WhatIf
    # Signs you in and lists what would be added, without changing the list.

.EXAMPLE
    .\tools\Add-BusinessWinColumns.ps1 -SiteUrl https://contoso.sharepoint.com/sites/CoE -List 'Business Wins' -ClientId 00000000-0000-0000-0000-000000000000
    # Adds every column the list does not have yet.
#>
#Requires -Version 7.2
[CmdletBinding(SupportsShouldProcess)]
param(
    [string] $SiteUrl,                        # the SharePoint Online site the list is on
    [string] $List,                           # the list's name (or its ID)
    [string[]] $ValueTypeChoice = @('Time', 'Quality', 'Risk', 'Revenue', 'Cost'),
    [string] $TenantId, [string] $ClientId, [string] $CertificateThumbprint,
    [string] $SettingsPath = (Join-Path (Split-Path $PSScriptRoot -Parent) 'copilot-audit.settings.psd1')
)
$ErrorActionPreference = 'Stop'

function Get-BusinessWinColumnDefinition {
    <#
        The columns to add, in order: each one's display name (what the nightly read looks for), internal name, type
        and the field definition SharePoint takes. Pure, for the tests.
    #>
    param([string[]] $ValueTypeChoice = @('Time', 'Quality', 'Risk', 'Revenue', 'Cost'))
    function Esc([string] $s) { [System.Security.SecurityElement]::Escape($s) }
    function Field([string] $name, [string] $type, [string] $about, [string] $attributes = '', [string] $inner = '') {
        $internal = ($name -replace '[^A-Za-z0-9]', '')
        $open = '<Field Type="{0}" DisplayName="{1}" Name="{2}" StaticName="{2}" Description="{3}"{4}' -f $type, (Esc $name), $internal, (Esc $about), $(if ($attributes) { " $attributes" })
        [pscustomobject]@{ DisplayName = $name; InternalName = $internal; Type = $type
                           Xml = $(if ($inner) { "$open>$inner</Field>" } else { "$open />" }) }
    }
    function Choices([string[]] $c) { '<CHOICES>' + (@($c | Where-Object { "$_".Trim() } | ForEach-Object { "<CHOICE>$(Esc $_.Trim())</CHOICE>" }) -join '') + '</CHOICES>' }
    $day = 'Format="DateOnly"'
    $line = 'MaxLength="255"'
    @(
        Field 'Use Case' 'Text' 'What the team used Copilot or the agent for.' $line
        Field 'Team' 'Text' 'The team the win is for.' $line
        Field 'Agent ID' 'Text' 'The agent''s ID in Copilot Studio, where an agent made the win. Several IDs: separated by semicolons.' $line
        Field 'Copilot App' 'Text' 'The Copilot app the win came from, where it was not an agent (Word, Teams, Copilot Chat).' $line
        Field 'Outcome' 'Note' 'What changed for the team.' 'NumLines="6" RichText="FALSE" AppendOnly="FALSE"'
        Field 'Value Type' 'Choice' 'The kind of value: a kind, never an amount of money.' 'Format="Dropdown" FillInChoice="TRUE"' (Choices $ValueTypeChoice)
        Field 'Amount' 'Number' 'How much, in the unit: hours, a count or a percent. Not money.' ''
        Field 'Unit' 'Choice' 'The unit of the amount.' 'Format="Dropdown" FillInChoice="FALSE"' (Choices 'Hours a year', 'Hours once', 'Count', 'Percent')
        Field 'Achieved' 'DateTime' 'The day the win was achieved.' $day
        Field 'Status' 'Choice' 'Where the win stands: claimed by the team, under review, validated or rejected by the center of excellence.' 'Format="Dropdown" FillInChoice="FALSE"' ((Choices 'Claimed', 'Under review', 'Validated', 'Rejected') + '<Default>Claimed</Default>')
        Field 'Validated By' 'User' 'Who in the center of excellence validated the win.' 'UserSelectionMode="PeopleOnly" Mult="FALSE"'
        Field 'Validated On' 'DateTime' 'The day the win was validated. A win counts as validated only with this date.' $day
        Field 'Evidence' 'URL' 'A link to what shows the win: a report, a page, a document.' 'Format="Hyperlink"'
        Field 'Metrics' 'Text' 'The metric numbers the win bears on, such as M-210, separated by semicolons.' $line
    )
}

function Get-BusinessWinColumnPlan {
    <#
        Which of the columns are still to add: one whose display name the list already has is left alone, and an
        internal name the list already uses gets a number after it. Pure, for the tests.
    #>
    param([object[]] $Definition, [string[]] $ExistingTitle, [string[]] $ExistingInternalName)
    $titles = [System.Collections.Generic.HashSet[string]]::new([string[]] @($ExistingTitle | Where-Object { $_ }), [System.StringComparer]::OrdinalIgnoreCase)
    $names = [System.Collections.Generic.HashSet[string]]::new([string[]] @($ExistingInternalName | Where-Object { $_ }), [System.StringComparer]::OrdinalIgnoreCase)
    foreach ($d in @($Definition)) {
        if ($titles.Contains($d.DisplayName)) {
            [pscustomobject]@{ DisplayName = $d.DisplayName; Type = $d.Type; Action = 'Already there'; InternalName = $null; Xml = $null }
            continue
        }
        $internal = $d.InternalName; $n = 1
        while ($names.Contains($internal)) { $n++; $internal = "$($d.InternalName)$n" }
        [void] $names.Add($internal)
        $xml = if ($internal -ceq $d.InternalName) { $d.Xml } else { $d.Xml.Replace(" Name=`"$($d.InternalName)`" StaticName=`"$($d.InternalName)`"", " Name=`"$internal`" StaticName=`"$internal`"") }
        [pscustomobject]@{ DisplayName = $d.DisplayName; Type = $d.Type; Action = 'Add'; InternalName = $internal; Xml = $xml }
    }
}

function Invoke-Main {
    [CmdletBinding(SupportsShouldProcess)] param()
    $s = if (Test-Path -LiteralPath $SettingsPath) { Import-PowerShellDataFile -LiteralPath $SettingsPath } else { @{} }
    function Setting($k) { if ($s.Contains($k) -and $s[$k]) { $s[$k] } }
    if (-not $SiteUrl) { $script:SiteUrl = @((Setting 'BusinessWinsSiteUrl'), (Setting 'AgentTrackerSiteUrl')) | Where-Object { $_ } | Select-Object -First 1 }
    if (-not $List) { $script:List = Setting 'BusinessWinsList' }
    if (-not $SiteUrl -or -not $List) { throw "Give -SiteUrl and -List, or BusinessWinsList (and BusinessWinsSiteUrl, else AgentTrackerSiteUrl) in $SettingsPath." }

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
        $plan = @(Get-BusinessWinColumnPlan -Definition (Get-BusinessWinColumnDefinition -ValueTypeChoice $ValueTypeChoice) -ExistingTitle @($fields | ForEach-Object Title) -ExistingInternalName @($fields | ForEach-Object InternalName))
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
        $plan | Select-Object DisplayName, Type, Action | Format-Table -AutoSize | Out-Host
        $there = @($plan | Where-Object Action -eq 'Already there').Count
        Write-Host ("{0}: {1:N0} columns added, {2:N0} already there, {3:N0} not added." -f $List, $added, $there, ($plan.Count - $added - $there))
    }
    finally { Disconnect-PnPOnline -ErrorAction SilentlyContinue }
}

# Dot-sourcing (tests) loads the functions without running anything.
if ($MyInvocation.InvocationName -ne '.') { Invoke-Main }
