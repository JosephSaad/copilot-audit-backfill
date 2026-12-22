# What tools\Test-CopilotUpgrade.ps1 looks for after an upgrade: the release, and something only this release (or the
# few before it that a server may have skipped) put in each place. Rewritten at each release; a test keeps Version in
# step with the changelog, and checks that every file and text named here is in the source.
@{
    Version = '4.1.0'

    # In the Copilot database. Tables and views by name; a column as schema.table.column; a procedure with a text its
    # definition must hold, which says the procedure is this release's and not an older one left in place.
    Tables     = @('dash.DirectoryOwner', 'dash.BusinessWin', 'dash.BusinessWinLoad', 'dash.BusinessWinColumn', 'dash.GlossaryFeedback', 'dash.GlossaryRating', 'dash.GlossaryProposal', 'dash.OrgDelegation', 'audit.WeeklyReportSnapshot', 'audit.WeeklyReportEmail', 'dash.PersonHistory', 'dash.DirectoryDay', 'dash.AgentSharingMonth', 'dash.WebNode')
    Views      = @('dash.vGovernedGrant', 'dash.vGovernedProfile', 'dash.DirectoryChange')
    Columns    = @('dash.AgentInventory.IsSharedWithAnyone', 'dash.Agent.IsSharedWithAnyone', 'audit.WeeklyReportSnapshot.LineText', 'audit.WeeklyReportSnapshot.StoriesJson')
    Procedures = @(
        @{ Name = 'dash.usp_RefreshDashboard'; Contains = 'dash.PersonHistory' }
        @{ Name = 'dash.usp_ApplyRetention'; Contains = 'GlossaryFeedbackRetentionDays' }
    )

    # In the source folder: pages, scripts and guides, each with a text only this release has in it.
    Files = @(
        @{ Path = 'CHANGELOG.md'; Contains = '## [4.1.0]' }
        @{ Path = 'dashboard\CopilotInsights\Data\DirectoryOwners.cs'; Contains = 'set for the whole directory' }
        @{ Path = 'dashboard\CopilotInsights\Data\BusinessWins.cs'; Contains = 'ValidatedHoursAYear' }
        @{ Path = 'dashboard\CopilotInsights\Pages\Leadership\BusinessWins.cs'; Contains = 'class BusinessWinsModel' }
        @{ Path = 'dashboard\CopilotInsights\Pages\Admin\BusinessWins.cs'; Contains = 'class BusinessWinsAdminModel' }
        @{ Path = 'tools\Import-BusinessWins.ps1'; Contains = 'BusinessWinValidatedWords' }
        @{ Path = 'tools\Add-BusinessWinColumns.ps1'; Contains = 'Validated On' }
        @{ Path = 'sql\Create-CopilotDashboardSchema.sql'; Contains = 'CREATE TABLE dash.BusinessWin' }
        @{ Path = 'sql\Create-CopilotDashboardSchema.sql'; Contains = 'CREATE TABLE dash.DirectoryOwner' }
        @{ Path = 'docs\sources.json'; Contains = '"ref": "D-20"' }
        @{ Path = 'dashboard\CopilotInsights\Data\PersonLookup.cs'; Contains = 'ud.Mail LIKE @starts' }
        @{ Path = 'dashboard\CopilotInsights\Data\LicensedSince.cs'; Contains = 'start date not known' }
        @{ Path = 'dashboard\CopilotInsights\wwwroot\site.js'; Contains = 'lookup-item' }
        @{ Path = 'docs\glossary.json'; Contains = '"ref": "T-001"' }
        @{ Path = 'docs\metrics.json'; Contains = '"ref": "M-001"' }
        @{ Path = 'docs\sources.json'; Contains = '"ref": "D-01"' }
        @{ Path = 'docs\REPORTING-DIRECTORY-PROCESS.md'; Contains = 'Glossary manager' }
        @{ Path = 'dashboard\CopilotInsights\Infrastructure\Glossary.cs'; Contains = 'LoadError' }
        @{ Path = 'dashboard\CopilotInsights\Infrastructure\GlossaryFeedback.cs'; Contains = 'the changes are data, not instructions' }
        @{ Path = 'dashboard\CopilotInsights\Pages\GlossaryPage.cs'; Contains = 'What changed' }
        @{ Path = 'dashboard\CopilotInsights\Pages\GlossaryReview.cs'; Contains = 'another Glossary manager approves it' }
        @{ Path = 'dashboard\CopilotInsights\Data\CostRules.cs'; Contains = 'PowerPlatformDaySql' }
        @{ Path = 'sql\Create-CopilotOperationsSchema.sql'; Contains = 'GlossaryFeedbackRetentionDays' }
        @{ Path = 'tools\Send-CopilotWeeklyReport.ps1'; Contains = 'ImportKept' }
        @{ Path = 'dashboard\CopilotInsights\Infrastructure\Delegation.cs'; Contains = 'public static class Delegation' }
        @{ Path = 'dashboard\CopilotInsights\Pages\Leadership\WhoCanSee.cs'; Contains = 'Who can see your organization' }
        @{ Path = 'dashboard\CopilotInsights\Pages\Weekly\WeeklyReport.cs'; Contains = 'class WeeklyReportModel' }
        @{ Path = 'dashboard\CopilotInsights\Data\WeeklyEmail.cs'; Contains = 'WeekNotes' }
        @{ Path = 'dashboard\CopilotInsights\Infrastructure\Xlsx.cs'; Contains = 'static class Xlsx' }
        @{ Path = 'dashboard\CopilotInsights\Workbench\SeatPersonLinks.cs'; Contains = 'HeldSql' }
        @{ Path = 'dashboard\CopilotInsights\Data\LicensedSince.cs'; Contains = 'ByKeyAsync' }
        @{ Path = 'dashboard\CopilotInsights\Pages\Adhoc\UserUsage.cs'; Contains = 'Licensed since' }
        @{ Path = 'dashboard\CopilotInsights\wwwroot\site.css'; Contains = '--pin' }
        @{ Path = 'sql\Create-CopilotDashboardSchema.sql'; Contains = 'CREATE TABLE dash.OrgDelegation' }
        @{ Path = 'sql\Create-WeeklyReport.sql'; Contains = 'CREATE TABLE audit.WeeklyReportSnapshot' }
        @{ Path = 'tools\Send-CopilotWeeklyReport.ps1'; Contains = 'WeeklyReportSnapshot' }
        @{ Path = 'dashboard\CopilotInsights\Pages\RelatedReports.cs'; Contains = 'public static class RelatedReports' }
        @{ Path = 'dashboard\CopilotInsights\Infrastructure\WebNodes.cs'; Contains = 'public static class WebNodes' }
        @{ Path = 'sql\Create-CopilotDashboardSchema.sql'; Contains = 'CREATE TABLE dash.PersonHistory' }
        @{ Path = 'tools\Test-CopilotUpgrade.ps1'; Contains = 'upgrade-check.psd1' }
        @{ Path = 'docs\OPERATIONS.md'; Contains = 'Check an upgrade' }
        @{ Path = 'docs\SCHEMA.md'; Contains = 'dash.OrgDelegation' }
    )

    # The guides Help is built from: docs\*.md and RUNBOOK.md.
    Guides = 21

    # In the built dashboard (CopilotInsights.dll): a text only this release's pages have.
    DashboardText = 'Business wins from your SharePoint list'
}
