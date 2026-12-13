using Xunit;

namespace CopilotInsights.Tests;

/// <summary>The shared usability rules: no report is a dead end, the search box says what it searches, every figure card has its icon.</summary>
public class UsabilitySharedTests
{
    static string Repo(params string[] path)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "CHANGELOG.md"))) dir = dir.Parent;
        return File.ReadAllText(Path.Combine([dir!.FullName, .. path]));
    }
    static string Source(params string[] path) => Repo(["dashboard", "CopilotInsights", .. path]);

    [Fact]
    public void Every_report_with_guidance_has_two_to_four_related_reports_that_exist_and_are_not_itself()
    {
        var pages = CopilotInsights.Pages.Nav.Groups.SelectMany(g => g.Pages).Select(p => p.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var key in CopilotInsights.Pages.Guidance.All.Keys)
        {
            var related = CopilotInsights.Pages.RelatedReports.For(key);
            Assert.True(related.Count is >= 2 and <= 4, $"{key}: {related.Count} related reports");
            Assert.Equal(related.Count, related.Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.DoesNotContain(key, related, StringComparer.OrdinalIgnoreCase);
            Assert.All(related, p => Assert.True(pages.Contains(p), $"{key}: {p} is not a page in the navigation"));
        }
    }

    [Fact]
    public void See_also_is_drawn_from_the_viewers_own_menu_so_it_never_links_a_page_they_cannot_open()
    {
        var layout = Source("Pages", "Shared", "_Layout.cshtml");
        Assert.Contains("RelatedReports.For(path).Select(p => groups.SelectMany(g => g.Pages).FirstOrDefault(", layout);
        Assert.Contains("<h2 id=\"seealso-h\">See also</h2>", layout);
        Assert.Contains(".seealso-list {", Source("wwwroot", "site.css"));
    }

    [Fact]
    public void The_search_box_says_what_it_searches_and_the_sort_choice_has_a_name()
    {
        var paging = Source("Infrastructure", "Paging.cs");
        Assert.Contains("var hint = searches ?? (people ? PeopleHint : \"Search this list\");", paging);
        /* A list of people whose sorts do not say so names what it searches itself. */
        foreach (var file in new[] { Source("Pages", "Licensing", "Ranking.cs"), Source("Pages", "Licensing", "NonPerson.cs"), Source("Pages", "Adhoc", "UserUsage.cs"), Source("Pages", "Adoption", "ByLicense.cs") })
            Assert.Contains(", Paging.PeopleHint)", file);
        Assert.Contains("aria-label=\\\"Sort the list by\\\"", paging);
    }

    [Fact]
    public void Every_figure_card_has_its_icon_and_an_empty_table_does_not_say_nobody()
    {
        Assert.Contains("k.Tip ?? (guide is not null && (!figure || k.Why is null) ? k.Note : null)", Source("Pages", "Shared", "_Report.cshtml"));
        Assert.Contains("EmptyText ?? \"Nothing to list here.\"", Source("Pages", "InsightsPage.cs"));
    }

    [Fact]
    public void A_filter_chip_above_a_list_keeps_the_search_and_the_sort()
    {
        var js = Source("wwwroot", "site.js");
        Assert.Contains("document.querySelectorAll('form.pager').forEach(function (form) {", js);
        Assert.Contains("if (search && !u.searchParams.has('q')) u.searchParams.set('q', search);", js);
        Assert.Contains("if (sorted && !u.searchParams.has('s')) u.searchParams.set('s', sorted);", js);
    }
}
