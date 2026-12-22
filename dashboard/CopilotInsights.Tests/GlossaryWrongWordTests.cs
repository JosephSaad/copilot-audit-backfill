using Xunit;

namespace CopilotInsights.Tests;

/// <summary>
/// A heading that only shares a glossary word with a term, but counts something else, shows no term rather than the
/// wrong one: a GitHub team, an AI gateway call, an Azure resource, a budget's period.
/// </summary>
public class GlossaryWrongWordTests
{
    static string Src(params string[] path)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "CHANGELOG.md"))) dir = dir.Parent;
        return File.ReadAllText(Path.Combine([dir!.FullName, "dashboard", "CopilotInsights", .. path])).Replace("\r\n", "\n");
    }

    [Theory]
    [InlineData("Platforms/GitHub.cs", "[\"Team\"] = Glossary.None")]
    [InlineData("Leadership/ModelTokens.cs", "[\"Calls\"] = Glossary.None")]
    [InlineData("Leadership/AiSpend.cs", "[\"Period\"] = Glossary.None, [\"Forecast\"] = Glossary.None")]
    [InlineData("Leadership/AiSpend.cs", "[\"Resource\"] = Glossary.None")]
    [InlineData("Forecasting/SpendLimits.cs", "[\"Period\"] = Glossary.None")]
    [InlineData("Admin/Operations.cs", "[\"Conversation\"] = Glossary.None")]
    [InlineData("Admin/Operations.cs", "JSON kept (0).\", Term: Glossary.None));")]
    [InlineData("Licensing/Operations.cs", "[\"Bought\"] = Glossary.None, [\"Assigned\"] = Glossary.None")]
    [InlineData("Licensing/Operations.cs", "Href: Open(\"/adoption/by-license\"), Term: \"licensed\",")]
    [InlineData("Agents/Agents.cs", "\"in the period\", Term: Glossary.None, Metric: \"people-using-agents\")")]
    public void A_heading_that_only_shares_a_word_shows_no_wrong_term(string page, string text) =>
        Assert.Contains(text, Src(["Pages", .. page.Split('/')]));

    [Fact]
    public void A_week_is_Saturday_to_Friday_so_a_rolling_week_says_last_7_days()
    {
        Assert.Contains("Kpis.Add(new(\"Adoption, last 7 days\"", Src("Pages", "Leadership", "Brief.cs"));
        Assert.DoesNotContain("\"Unused spend\"", Src("Pages", "Leadership", "Assumptions.cs"));
        Assert.Contains("OwnWindow => \"the licenses on the data's last day\"", Src("Pages", "Licensing", "Licensing.cs"));
    }
}
