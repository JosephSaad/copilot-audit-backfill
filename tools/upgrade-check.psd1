# What tools\Test-CopilotUpgrade.ps1 looks for after an upgrade: the release, and something only this release (or the
# few before it that a server may have skipped) put in each place. Rewritten at each release; a test keeps Version in
# step with the changelog, and checks that every file and text named here is in the source.
@{
    Version = '3.9.18'

    # In the Copilot database. Tables and views by name; a column as schema.table.column; a procedure with a text its
    # definition must hold, which says the procedure is this release's and not an older one left in place.
    Tables     = @('dash.PersonHistory', 'dash.DirectoryDay', 'dash.AgentSharingMonth', 'dash.WebNode')
    Views      = @('dash.vGovernedGrant', 'dash.vGovernedProfile', 'dash.DirectoryChange')
    Columns    = @('dash.AgentInventory.IsSharedWithAnyone', 'dash.Agent.IsSharedWithAnyone')
    Procedures = @(
        @{ Name = 'dash.usp_RefreshDashboard'; Contains = 'dash.PersonHistory' }
    )

    # In the source folder: pages, scripts and guides, each with a text only this release has in it.
    Files = @(
        @{ Path = 'CHANGELOG.md'; Contains = '## [3.9.18]' }
        @{ Path = 'dashboard\CopilotInsights\Pages\RelatedReports.cs'; Contains = 'public static class RelatedReports' }
        @{ Path = 'dashboard\CopilotInsights\Pages\InsightsPage.cs'; Contains = 'AgentDetailPath' }
        @{ Path = 'dashboard\CopilotInsights\Pages\Shared\_Layout.cshtml'; Contains = 'seealso-h' }
        @{ Path = 'dashboard\CopilotInsights\wwwroot\site.js'; Contains = 'form.pager' }
        @{ Path = 'dashboard\CopilotInsights\Infrastructure\Paging.cs'; Contains = 'Search this list' }
        @{ Path = 'dashboard\CopilotInsights\Infrastructure\WebNodes.cs'; Contains = 'public static class WebNodes' }
        @{ Path = 'dashboard\CopilotInsights\Infrastructure\ReportContext.cs'; Contains = 'heavyMin = HeavyDays' }
        @{ Path = 'sql\Create-CopilotOperationsSchema.sql'; Contains = 'CREATE TABLE dash.WebNode' }
        @{ Path = 'tools\Deploy-CopilotWebFarm.ps1'; Contains = 'BackupRoot' }
        @{ Path = 'tools\Export-DirectoryHistory.ps1'; Contains = 'DirectoryAsOf' }
        @{ Path = 'dashboard\CopilotInsights\Pages\NavViews.cs'; Contains = 'public static class WhatsNew' }
        @{ Path = 'dashboard\CopilotInsights\Pages\Shared\_Layout.cshtml'; Contains = 'NavViews.Of(' }
        @{ Path = 'dashboard\CopilotInsights\wwwroot\site.js'; Contains = 'data-view' }
        @{ Path = 'dashboard\CopilotInsights\Data\GroupGrants.cs'; Contains = 'ForSave(' }
        @{ Path = 'sql\Create-CopilotDashboardSchema.sql'; Contains = 'CREATE TABLE dash.PersonHistory' }
        @{ Path = 'sql\Create-CopilotDashboardProcedure.sql'; Contains = 'INSERT INTO dash.PersonHistory' }
        @{ Path = 'tools\Test-CopilotUpgrade.ps1'; Contains = 'upgrade-check.psd1' }
        @{ Path = 'docs\OPERATIONS.md'; Contains = 'Check an upgrade' }
        @{ Path = 'docs\SCHEMA.md'; Contains = 'dash.PersonHistory' }
    )

    # The guides Help is built from: docs\*.md and RUNBOOK.md.
    Guides = 20

    # In the built dashboard (CopilotInsights.dll): a text only this release's pages have.
    DashboardText = 'Names in a list open their details'
}
