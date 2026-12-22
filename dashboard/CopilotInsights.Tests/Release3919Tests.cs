using CopilotInsights.Infrastructure;
using CopilotInsights.Pages;
using Xunit;

namespace CopilotInsights.Tests;

/// <summary>The release names itself in the changelog, the upgrade check and What's new.</summary>
public class Release3919Tests
{
    static string Repo(params string[] path)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "CHANGELOG.md"))) dir = dir.Parent;
        return File.ReadAllText(Path.Combine([dir!.FullName, .. path]));
    }

    [Fact]
    public void The_release_is_named_in_the_changelog_the_upgrade_check_and_whats_new()
    {
        Assert.Equal("3.9.19", InsightsRelease.Version);
        Assert.Contains("## [3.9.19]", Repo("CHANGELOG.md"));
        var check = Repo("tools", "upgrade-check.psd1");
        Assert.Contains("Version = '3.9.19'", check);
        Assert.Contains("DashboardText = 'See how your people use Copilot'", check);
        Assert.Contains("'dash.OrgDelegation'", check);
        Assert.Contains("'audit.WeeklyReportSnapshot'", check);
        Assert.Equal("See how your people use Copilot", WhatsNew.Items[0].Title);
        Assert.InRange(WhatsNew.Items.Count, 1, 6);
    }
}
