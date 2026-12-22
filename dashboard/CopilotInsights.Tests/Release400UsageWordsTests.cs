using System.Text.RegularExpressions;
using CopilotInsights.Infrastructure;
using CopilotInsights.Pages.Adhoc;
using Xunit;

namespace CopilotInsights.Tests;

/// <summary>
/// The usage reports (Adoption, Enablement, Apps, Ad hoc, Workforce, Regions, and the pages kept in OperationsReports and
/// PeopleReports) say each word as the glossary does: Ad hoc's license holders are counted on the period's last day, as
/// every other report counts them; Engagement's segment of license holders with no use is not Adoption's Not started;
/// a session is never a conversation; and every term these pages name is one the glossary has.
/// </summary>
public class Release400UsageWordsTests
{
    static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "CHANGELOG.md"))) dir = dir.Parent;
        return dir!.FullName;
    }

    static string Page(params string[] path) => File.ReadAllText(Path.Combine([Root(), "dashboard", "CopilotInsights", "Pages", .. path])).Replace("\r\n", "\n");

    static readonly string[][] Files =
    [
        ["Adoption", "Adoption.cs"], ["Adoption", "ByLicense.cs"], ["Enablement", "Enablement.cs"], ["Apps", "Apps.cs"],
        ["Adhoc", "UserUsage.cs"], ["Adhoc", "AgentUsage.cs"], ["Workforce", "Workforce.cs"], ["Regions", "Regions.cs"],
        ["OperationsReports.cs"], ["PeopleReports.cs"],
    ];

    [Fact]
    public void Ad_hoc_licensed_is_the_dates_last_day_or_the_latest_day_where_they_run_past_it()
    {
        var end = new DateTime(2026, 12, 20);
        Assert.Equal(new DateTime(2026, 11, 30), UserUsageModel.LicenseDay(20261130, end));
        Assert.Equal(end, UserUsageModel.LicenseDay(20261220, end));
        Assert.Equal(end, UserUsageModel.LicenseDay(20270105, end));
        Assert.Equal(end, UserUsageModel.LicenseDay(99991231, end));   // blank dates: all the data
    }

    [Fact]
    public void Ad_hoc_counts_licensed_on_that_day_with_the_account_enabled()
    {
        var page = Page("Adhoc", "UserUsage.cs");
        Assert.Contains("var licenseDay = LicenseDay(a1, Ctx.End);", page);
        Assert.Contains("scope.Args.Add(\"lk\", ReportContext.Key(licenseDay));", page);
        Assert.Contains("LEFT JOIN bi.FactLicensedDay AS ld ON ld.UserKey = p.UserKey AND ld.DateKey = @lk", page);
        Assert.DoesNotContain("ld.DateKey = @endKey", page);
        Assert.Contains("CAST(CASE WHEN ld.UserKey IS NOT NULL AND du.AccountEnabled = 1 THEN 1 ELSE 0 END AS BIT) AS Licensed", page);
        /* The figure, the column and the box say so, with the day. */
        Assert.Contains("Kpis.Add(new(\"Licensed at period end\", Num(t0.Licensed), $\"on {licenseDay:d MMM yyyy}\"", page);
        Assert.Contains("Sel(\"license\", \"Licensed at period end\"", page);
        Assert.DoesNotContain("Licensed today", page);
        Assert.DoesNotContain("latest day loaded", page);
    }

    [Fact]
    public void Engagement_says_no_use_in_the_period_and_old_links_still_open_it()
    {
        Assert.Equal("No use in the period", CopilotInsights.Pages.Enablement.Segments.NoUse);
        Assert.Contains(CopilotInsights.Pages.Enablement.Segments.NoUse, CopilotInsights.Pages.Enablement.Segments.Order);
        Assert.DoesNotContain("Not started", CopilotInsights.Pages.Enablement.Segments.Order);
        Assert.NotNull(Glossary.For(null, CopilotInsights.Pages.Enablement.Segments.NoUse));
        var page = Page("Enablement", "Enablement.cs");
        Assert.Contains("if (segParam == Segments.OldNoUse) segParam = Segments.NoUse;", page);
        Assert.Contains("ELSE N'{NoUse}' END", page);
    }

    [Fact]
    public void A_session_is_not_called_a_conversation_and_no_old_word_is_left()
    {
        foreach (var f in Files)
        {
            var text = string.Join("\n", Page(f).Split('\n').Where(l => !l.TrimStart().StartsWith("//") && !l.TrimStart().StartsWith("/*") && !l.TrimStart().StartsWith("*")));
            foreach (var old in new[] { "Premium license", "Licensed today", "Security signals", "With a security signal", "Searched the web", "Hours saved", "Not started yet", "New joiners", "blocked resources", "Conversations, not one-off" })
                Assert.False(text.Contains(old, StringComparison.Ordinal), $"{string.Join('/', f)}: {old}");
        }
        Assert.DoesNotContain("conversation", Page("Adoption", "ByLicense.cs").Split('\n').Where(l => l.Contains("Panels.Add") || l.Contains("EmptyText") || l.Contains("minutesNote =")).Aggregate("", (a, b) => a + b), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Every_term_these_pages_name_is_in_the_glossary()
    {
        var keys = Glossary.Current.Terms.Select(t => t.Key).ToHashSet();
        Assert.NotEmpty(keys);
        var named = new List<string>();
        foreach (var f in Files)
        {
            var page = Page(f);
            named.AddRange(Regex.Matches(page, "Term: \"([a-z0-9-]+)\"").Select(m => m.Groups[1].Value));
            named.AddRange(Regex.Matches(page, "\\] = \"([a-z0-9-]+)\"").Select(m => m.Groups[1].Value).Where(k => k.Contains('-') || keys.Contains(k)));
        }
        Assert.NotEmpty(named);
        Assert.All(named, k => Assert.Contains(k, keys));
    }
}
