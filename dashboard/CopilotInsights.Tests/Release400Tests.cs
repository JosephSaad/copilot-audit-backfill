using CopilotInsights.Infrastructure;
using CopilotInsights.Pages;
using Xunit;

namespace CopilotInsights.Tests;

/// <summary>The release names itself in the changelog, the upgrade check and What's new.</summary>
public class Release400Tests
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
        Assert.Equal("4.0.0", InsightsRelease.Version);
        Assert.Contains("## [4.0.0]", Repo("CHANGELOG.md"));
        var check = Repo("tools", "upgrade-check.psd1");
        Assert.Contains("Version = '4.0.0'", check);
        Assert.Contains("DashboardText = 'Every figure says how it is calculated'", check);
        Assert.Contains("'dash.GlossaryFeedback'", check);
        Assert.Contains("@{ Name = 'dash.usp_ApplyRetention'; Contains = 'GlossaryFeedbackRetentionDays' }", check);
        Assert.Equal("Every figure says how it is calculated", WhatsNew.Items[0].Title);
        Assert.InRange(WhatsNew.Items.Count, 1, 6);
    }
}
