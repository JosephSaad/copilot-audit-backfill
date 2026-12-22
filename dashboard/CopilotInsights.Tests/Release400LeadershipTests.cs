using System.Text.RegularExpressions;
using CopilotInsights.Data;
using CopilotInsights.Infrastructure;
using CopilotInsights.Pages.Leadership;
using CopilotInsights.Pages.Weekly;
using Xunit;

namespace CopilotInsights.Tests;

/// <summary>
/// Leadership and the weekly report in the glossary's words: one Adoption on the Board pack with the license holders
/// who used only Copilot Chat as a count, each Adoption that is not the period's named for its window, the license
/// lists' own days said as they are, Copilot reservations in licenses, and every term a page names is in the glossary.
/// </summary>
public class Release400LeadershipTests
{
    static string Repo(params string[] path)
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine([d.FullName, .. path]))) return File.ReadAllText(Path.Combine([d.FullName, .. path])).Replace("\r\n", "\n");
        throw new FileNotFoundException(string.Join('/', path));
    }

    static string Page(string file) => Repo("dashboard", "CopilotInsights", "Pages", "Leadership", file);

    static readonly string[] Files =
    [
        "Leadership/ActOn.cs", "Leadership/AiSpend.cs", "Leadership/Assumptions.cs", "Leadership/BoardPack.cs", "Leadership/Brief.cs",
        "Leadership/Compare.cs", "Leadership/Costs.cs", "Leadership/CreditChargeback.cs", "Leadership/Group.cs", "Leadership/Leadership.cs",
        "Leadership/ModelTokens.cs", "Leadership/Reservations.cs", "Leadership/Reservations.Workbench.cs", "Weekly/WeeklyReport.cs",
    ];

    [Theory]
    [InlineData(40, 31, 9)]
    [InlineData(10, 10, 0)]
    [InlineData(5, 7, 0)]
    public void Chat_only_holders_are_the_active_holders_without_premium_use(int active, int premium, long expected)
    {
        Assert.Equal(expected, BoardPackModel.ChatOnly(new Totals { ActiveLicensed = active, PremiumLicensed = premium }));
    }

    [Fact]
    public void Board_pack_has_one_adoption_and_the_chat_only_count()
    {
        var src = Page("BoardPack.cs");
        foreach (var gone in new[] { "\"Premium adoption\"", "\"Free-only adoption\"", "\"Premium change\"", "\"Free only\"", "\"Free-only change\"", "Premium(t)", "FreeOnly(t)" })
            Assert.DoesNotContain(gone, src);
        Assert.Contains("Kpis.Add(new(\"People using only Copilot Chat\", Num(ChatOnly(t))", src);
        Assert.Contains("Term: \"chat-only-holders\", Metric: \"people-using-only-copilot-chat\"", src);
        /* The count stays behind the rebuild that separates Premium use: the notice says so. */
        Assert.Contains("People using only Copilot Chat is not counted here yet", src);
        Assert.Contains("[\"Unit\", \"People\", \"Adoption\", \"Adoption change\", \"People using only Copilot Chat\",", src);
    }

    [Fact]
    public void An_adoption_that_is_not_the_period_names_its_window()
    {
        var overview = Page("Leadership.cs");
        Assert.Contains("var rolling = $\"Adoption, rolling {Metrics.AdoptionDays} days\";", overview);
        Assert.Contains("Term: \"adoption-rolling\"", overview);
        Assert.DoesNotContain("Adoption rate", overview);
        Assert.Equal(28, Metrics.AdoptionDays);

        var brief = Page("Brief.cs");
        Assert.Contains("Kpis.Add(new(\"Adoption, last 7 days\"", brief);
        Assert.Contains("Metric: \"adoption-this-week\"", brief);
        Assert.DoesNotContain("Kpis.Add(new(\"Adoption\",", brief);
    }

    [Fact]
    public void Act_on_it_says_each_license_list_s_own_days()
    {
        var src = Page("ActOn.cs");
        Assert.Contains("the last 30 for train and upgrade, the last {Ctx.InactiveDays} for revoke", src);
        Assert.DoesNotContain("look at the last 30 days whatever the period", src);
        Assert.Contains("Kpis.Add(new(\"Licenses to revoke\"", src);
        Assert.DoesNotContain("free Copilot Chat", src);
    }

    [Fact]
    public void Copilot_reservations_say_licenses()
    {
        foreach (var file in new[] { "Reservations.cs", "Reservations.Workbench.cs" })
        {
            var src = Page(file);
            foreach (var old in new[] { "\"Reserved seats\"", "\"Seats assigned\"", "\"Unused reserved seats\"", "\"Seats over reservation\"", "\"Seats purchased\"",
                                        "\"Monthly chargeback\"", "\"Allocation over reservation\"", "\"Licenses held (allocated)\"", "\"Unused reserved capacity\"", "\"Unused reserved\"" })
                Assert.DoesNotContain(old, src);
            Assert.Contains("\"Licenses over reservation\"", src);
            Assert.Contains("\"Reserved, not held\"", src);
        }
    }

    [Fact]
    public void Leadership_says_copilot_license_not_premium_license()
    {
        foreach (var f in Files.Where(f => f.StartsWith("Leadership/")))
        {
            var src = Repo(["dashboard", "CopilotInsights", "Pages", .. f.Split('/')]);
            Assert.DoesNotMatch(new Regex("Premium licen[sc]e", RegexOptions.IgnoreCase), src);
            Assert.DoesNotContain("Return on the spend", src);
            Assert.DoesNotContain("Hours saved", src);
        }
    }

    [Fact]
    public void Every_term_and_metric_named_is_one_the_glossary_has_or_lists()
    {
        var glossary = Glossary.Parse(Repo("docs", "glossary.json"));
        /* A figure's or panel's Term, and a column's in a table's Terms: its heading starts with a capital or is built ($). */
        var keys = new Regex("Term: \"([a-z0-9-]+)\"|\\[\\$?\"[A-Z][^\"]*\"\\] = \"([a-z0-9-]+)\"");
        foreach (var f in Files)
            foreach (Match m in keys.Matches(Repo(["dashboard", "CopilotInsights", "Pages", .. f.Split('/')])))
            {
                var key = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
                Assert.True(glossary.Get(key) is not null, $"{f}: no glossary term {key}");
            }
        foreach (var key in WeeklyEmail.RowTerms.Append(WeeklyEmail.M365Term).Append(WeeklyEmail.ChatTerm))
            Assert.NotNull(glossary.Get(key));
    }
}
