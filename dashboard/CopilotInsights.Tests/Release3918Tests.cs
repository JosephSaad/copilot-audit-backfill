using CopilotInsights.Infrastructure;
using CopilotInsights.Pages;
using Xunit;

namespace CopilotInsights.Tests;

/// <summary>The usability release: names open their details, See also, and the guides that say so.</summary>
public class Release3918Tests
{
    static string Repo(params string[] path)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "CHANGELOG.md"))) dir = dir.Parent;
        return File.ReadAllText(Path.Combine([dir!.FullName, .. path]));
    }
    static string Source(params string[] path) => Repo(["dashboard", "CopilotInsights", .. path]);

    [Fact]
    public void The_release_is_named_in_the_changelog_the_upgrade_check_and_whats_new()
    {
        Assert.Equal("3.9.18", InsightsRelease.Version);
        Assert.Contains("## [3.9.18]", Repo("CHANGELOG.md"));
        var check = Repo("tools", "upgrade-check.psd1");
        Assert.Contains("Version = '3.9.18'", check);
        Assert.Contains("DashboardText = 'Names in a list open their details'", check);
        Assert.Equal("Names in a list open their details", WhatsNew.Items[0].Title);
        Assert.InRange(WhatsNew.Items.Count, 1, 6);
    }

    [Fact]
    public void The_shared_cells_link_only_where_the_viewer_may_open_the_page()
    {
        var page = Source("Pages", "InsightsPage.cs");
        foreach (var helper in new[] { "PersonCell(string? name, string? upn)", "AgentCell(string? name, int? agentKey", "OwnerCell(string? name, string? upn)",
                     "AppCell(string? name, int? appKey)", "DepartmentCell(string? department)", "ResourceCell(string? name)" })
            Assert.Contains("protected object? " + helper, page);
        /* Each is built on Open, which gives no address for a page the viewer may not open. */
        Assert.Contains("Open(AgentDetailPath,", page);
        Assert.Contains("Open(\"/apps/detail\",", page);
        Assert.Contains("Open(\"/adoption/departments\",", page);
        Assert.Contains("Open(\"/governance/ai-apps/resource\",", page);
        Assert.Contains("Open(\"/agents/mine\",", page);
        Assert.Contains("if (PrivacyMode) return null;", page);
    }

    [Fact]
    public void The_guides_say_what_a_name_opens_and_what_See_also_is()
    {
        var guide = Repo("docs", "DASHBOARD.md");
        Assert.Contains("**Names open their details (3.9.18).**", guide);
        Assert.Contains("**See also (3.9.18).**", guide);
        var howTo = Repo("docs", "HOW-TO.md");
        Assert.Contains("## Open the details behind a name", howTo);
        Assert.Contains("keeps your search and your order", howTo);
    }

    [Fact]
    public void Help_text_names_a_setting_as_Admin_shows_it()
    {
        foreach (var file in new[] { Source("Pages", "Forecasting", "Actions.cs"), Source("Pages", "Forecasting", "Forecasting.cs"), Source("Pages", "Licensing", "Licensing.cs") })
        {
            Assert.DoesNotContain("the HeavyDays setting", file);
            Assert.DoesNotContain("the InactiveDays setting", file);
        }
        Assert.DoesNotContain("dash.SavingLedger)", Source("Pages", "Leadership", "Costs.cs"));
    }

    [Fact]
    public void What_the_review_found_stays_fixed()
    {
        /* A figure opens its list only while that list shows the same number: not while a search narrows it. */
        Assert.Contains("Href: people > 0 && pg.Search is null ? Ctx.Url(Request.Path) + \"#p-people\" : null", Source("Pages", "Licensing", "Overlap.cs"));
        /* The chips are found above an export row too. */
        Assert.Contains("(row.tagName === 'P' || row.tagName === 'DIV') && row.classList.contains('sub')", Source("wwwroot", "site.js"));
        /* A note kept under the figure prints once. */
        Assert.Contains(".kpi:has(.knote) .klabel .print-note { display: none; }", Source("wwwroot", "site.css"));
        /* A department Departments does not offer says so. */
        Assert.Contains("is not shown on its own here", Source("Pages", "Adoption", "Adoption.cs"));
        /* A name several apps share is not one app. */
        Assert.Contains("(inA && ka is null) || (inB && kb is null) || (inA && inB && ka != kb) ? null : ka ?? kb", Source("Pages", "Leadership", "Compare.cs"));
        Assert.Contains("NothingToCompare(lastCompared, firstKept)", Source("Pages", "Licensing", "DirectoryChanges.cs"));
        Assert.Contains("no day of the period is covered", Source("Pages", "Licensing", "DirectoryChanges.cs"));
    }
}