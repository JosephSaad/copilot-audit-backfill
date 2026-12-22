using CopilotInsights.Tests.Review2412A;
using Xunit;

namespace CopilotInsights.Tests;

/// <summary>2.6.7: a headline figure opens a page that shows the same number, or has no link.</summary>
public class FigureLinkTests
{
    static string Page(params string[] path) => Source.Read(["Pages", .. path]);

    [Fact]
    public void Need_a_nudge_opens_the_people_it_counts()
    {
        var page = Page("Enablement", "Enablement.cs");
        /* The figure opens its own choice on People by engagement, not the page's default (power users). */
        Assert.Contains("Open(\"/enablement/people\", extra: \"seg=\" + Uri.EscapeDataString(Segments.Nudge))", page);
        Assert.DoesNotContain("Href: Open(\"/enablement/people\")));", page);
        Assert.Contains("segParam == Segments.Nudge", page);
        /* The list takes one-off and no use in the period together, with the protected levels kept out, as the figure counts them. */
        Assert.Contains("@seg = @nudge AND p.Segment IN (N'One-off', N'{Segments.NoUse}')", page);
        /* Counted in the one pass over the population, the protected levels still left out. */
        Assert.Contains("{CopilotInsights.Data.ProtectedLevels.Join(\"pl\", \"du.UserPrincipalName\")}", page);
        Assert.Contains("var nudge = units.Where(x => x.Segment is \"One-off\" or Segments.NoUse).Sum(x => x.Open);", page);
        Assert.Contains("@nudged = 0 OR", page);
    }

    [Fact]
    public void Unused_licenses_are_counted_one_way()
    {
        /* Licensing, License optimization and Unused licenses: a license newer than the inactive days is not idle yet. */
        var rule = "du.LicensedSinceUtc IS NULL OR du.LicensedSinceUtc <= DATEADD(DAY, -@idle, @d1)";
        var licensing = Page("Licensing", "Licensing.cs");
        var optimize = Page("Forecasting", "Forecasting.cs");
        Assert.Contains(rule, licensing);
        Assert.Contains(rule, optimize);
        Assert.Contains("idle > 0 ? \"crit\" : null, Href: Open(\"/licensing/unused\"),", optimize);   // Then how it is worked out
        Assert.Contains("A(\"Unused licenses\", \"/licensing/unused\", Roles.Licensing)", optimize);
        /* The share in use counts every idle license, new or protected, and links nowhere: it is a percentage. */
        /* 3.1.3: over every seat held, disabled accounts' included, as the idle count includes them. */
        Assert.Contains("Pct(Ratio(seats - idle, seats)), $\"of all {seats:#,0} held; used in the last {Ctx.InactiveDays} days\", Metric: \"licenses-in-use\"));", licensing);
    }

    [Fact]
    public void Licenses_and_adoption_open_the_page_that_shows_them()
    {
        /* Licenses held today are on Licensing (License pool counts the add-on's seats, which is fewer). */
        Assert.Contains("used Copilot with it in the period\", Href: Open(\"/licensing\"), Term: \"licensed\", Metric: \"copilot-licenses-held\"));", Page("Leadership", "BoardPack.cs"));
        Assert.Contains("more on disabled accounts\" : \"\"), Href: Open(\"/licensing\"), Metric: \"licenses-held-today\"));", Page("Forecasting", "Forecasting.cs"));
        /* Adoption is on Adoption; Usage by license counts enabled accounts only (80.6% against 80.4% in the demo). */
        Assert.DoesNotContain("Open(\"/adoption/by-license\")", Page("Leadership", "Leadership.cs"));
        Assert.Contains("Points(Adopt(t), Adopt(p)), Href: Open(\"/adoption\")));", Page("Leadership", "BoardPack.cs"));   // the Scorecard folded in
        /* People using Copilot is on Use ranking only: no fallback to a page without the number. */
        foreach (var page in new[] { Page("Leadership", "Leadership.cs"), Page("Leadership", "BoardPack.cs") })
        {
            Assert.Contains("Href: Open(\"/licensing/ranking\")));", page);
            Assert.DoesNotContain("Open(\"/licensing/ranking\") ?? Open(\"/adoption\")", page);
        }
    }

    [Fact]
    public void Figures_counted_another_way_have_no_link()
    {
        /* Chargeback's unused spend is the period's, by another rule than Unused licenses; its licenses held are Usage by license's. */
        var chargeback = Page("Licensing", "Operations.cs");
        Assert.Contains("Kpis.Add(new(\"Spend on licenses not used in the period\", $\"{(licensed - used) * price:#,0} {cur}\", \"a month\", licensed - used > 0 ? \"warn\" : null,", chargeback);
        Assert.DoesNotContain("\"a month\", licensed - used > 0 ? \"warn\" : null, Href", chargeback);   // No link, only how it is worked out
        Assert.Contains("Href: Open(\"/adoption/by-license\"),", chargeback);
        /* The agent lists count within the page's own list and filters, so Shared and In production do not open the full lists. */
        var workbook = Page("Agents", "Workbook.cs");
        Assert.DoesNotContain("Open(\"/agents/shared\")", workbook);
        Assert.DoesNotContain("Open(\"/agents/production\")", workbook);
        Assert.Contains("Open(Request.Path, extra: \"only=unused\")", workbook);
    }
}
