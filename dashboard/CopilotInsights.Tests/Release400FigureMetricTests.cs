using CopilotInsights.Infrastructure;
using Xunit;

namespace CopilotInsights.Tests;

/// <summary>
/// Every headline figure names its metric. A status that is no measure (how email is sent, whether privacy mode is on)
/// names none with Glossary.None, and the card says so, so the UI audit does not report it; a highlight that names a
/// department, country or app is its metric's figure for that row. Ranked by a division, country or office, the
/// Departments page names its two ends of adoption for that group, not for a department.
/// </summary>
public class Release400FigureMetricTests
{
    static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "CHANGELOG.md"))) dir = dir.Parent;
        return dir!.FullName;
    }

    static string File_(params string[] path) => File.ReadAllText(Path.Combine([Root(), .. path])).Replace("\r\n", "\n");
    static string Page(params string[] path) => File_(["dashboard", "CopilotInsights", "Pages", .. path]);

    static Glossary.Catalog All() => Glossary.Parse(File_("docs", "glossary.json"), File_("docs", "metrics.json"), File_("docs", "sources.json"));

    [Fact]
    public void None_names_no_metric_and_the_card_and_the_audit_honor_it()
    {
        var g = All();
        Assert.NotNull(g.MetricFor(null, "Adoption"));
        Assert.Null(g.MetricFor(Glossary.None, "Adoption"));
        Assert.Null(g.MetricFor("-", "Busiest hour"));
        Assert.Equal("busiest-hour", g.MetricFor(null, "Busiest hour")!.Key);
        Assert.Contains("data-nometric=\"@(k.Metric == Glossary.None ? \"\" : null)\"", Page("Shared", "_Report.cshtml"));
        var audit = File_("tools", "dev", "ui", "ui_audit.py");
        Assert.Contains("!k.querySelector('[data-metric]') && !k.hasAttribute('data-nometric')", audit);
    }

    [Fact]
    public void A_column_that_only_reads_like_a_glossary_word_says_so_and_the_audit_honors_it()
    {
        var t = new CopilotInsights.Pages.Table
        {
            Headers = ["Team", "Department"],
            Terms = new Dictionary<string, string> { ["Team"] = Glossary.None },
        };
        t.Rows.Add(["Platform", "Sales"]);
        var html = t.Render().ToString()!;
        Assert.Contains("<th scope=\"col\" data-noterm>Team", html);
        Assert.DoesNotContain("data-noterm>Department", html);
        Assert.Contains("!el.querySelector('[data-term]') && !el.hasAttribute('data-noterm')", File_("tools", "dev", "ui", "ui_audit.py"));
    }

    [Theory]
    [InlineData("Admin/AgentTracker.cs", "\"Last load\"", "Metric: CopilotInsights.Infrastructure.Glossary.None")]
    [InlineData("Admin/Operations.cs", "\"Email sent through\"", "Metric: Glossary.None")]
    [InlineData("Admin/Operations.cs", "\"Ready to send\"", "Metric: Glossary.None")]
    [InlineData("Admin/Operations.cs", "\"Privacy mode\", on", "Metric: Glossary.None")]
    [InlineData("Licensing/Departures.cs", "\"Leave dates from\"", "Metric: Glossary.None")]
    [InlineData("Adoption/Adoption.cs", "\"Department with the highest adoption\"", "Metric: \"adoption\"")]
    [InlineData("Adoption/Adoption.cs", "\"Department with the lowest adoption\"", "Metric: \"adoption\"")]
    [InlineData("Adoption/Adoption.cs", "$\"{by} with the highest adoption\"", "Metric: \"adoption\"")]
    [InlineData("Adoption/Adoption.cs", "$\"{by} with the lowest adoption\"", "Metric: \"adoption\"")]
    [InlineData("Adoption/Adoption.cs", "$\"Most improved {by.ToLowerInvariant()}\"", "Metric: \"adoption-change\"")]
    [InlineData("Apps/Apps.cs", "\"Widest reach\"", "Metric: \"app-people\"")]
    [InlineData("Apps/Apps.cs", "\"Most return visits\"", "Metric: \"came-back\"")]
    [InlineData("Forecasting/Planning.cs", "\"Next renewal\"", "Metric: \"next-renewal\"")]
    [InlineData("Leadership/Leadership.cs", "\"Unit with the highest adoption\"", "Metric: \"adoption\"")]
    [InlineData("Leadership/Leadership.cs", "\"Unit with the lowest adoption\"", "Metric: \"adoption\"")]
    [InlineData("Leadership/BoardPack.cs", "\"Most common\"", "Metric: \"most-common-use-case\"")]
    [InlineData("Licensing/Changes.cs", "\"Accounts with a license change\"", "Metric: \"accounts-with-license-change\"")]
    [InlineData("Regions/Regions.cs", "\"Country with the highest adoption\"", "Metric: \"adoption\"")]
    [InlineData("Regions/Regions.cs", "\"Country with the lowest adoption\"", "Metric: \"adoption\"")]
    [InlineData("Regions/Regions.cs", "\"Busiest hour\"", "Metric: \"busiest-hour\"")]
    public void A_figure_names_its_metric_or_none(string file, string label, string metric)
    {
        var text = Page(file.Split('/'));
        var at = text.IndexOf("Kpis.Add(new(" + label, StringComparison.Ordinal);
        Assert.True(at >= 0, $"{file}: no figure {label}");
        var end = text.IndexOf(";\n", at, StringComparison.Ordinal);
        Assert.Contains(metric, text[at..end]);
    }

    [Fact]
    public void The_average_hours_cards_offer_their_metric()
    {
        Assert.NotNull(All().Metric("average-hours-in-app"));
        var page = Page("Adoption", "ByLicense.cs");
        Assert.Contains("Glossary.Current.Metric(\"average-hours-in-app\")", page);
        Assert.Contains("class=\\\"kcalc\\\" data-metric=", page);
    }

    [Fact]
    public void Ranked_by_another_group_the_two_ends_of_adoption_are_that_groups()
    {
        var page = Page("Adoption", "Adoption.cs");
        /* The department cards stand aside when the ranking is by division, country or office ... */
        Assert.Contains("if (ranked.Count > 1 && !(dept is null && rankingShown && RankedBy() != \"Department\"))", page);
        /* ... and the ranking names its own group, by its own name. */
        Assert.Contains("if (by != \"Department\" && ranked.Count > 1)", page);
        Assert.DoesNotContain("Kpis.Add(new(\"Country with the highest adoption\"", page);
    }

    [Fact]
    public void Labels_that_are_glossary_words_carry_their_term()
    {
        Assert.Contains("[\"People in the directory\"] = \"directory\"", Page("Licensing", "DirectoryChanges.cs"));
        var home = Page("Index.cshtml");
        Assert.Contains("var gterm = CopilotInsights.Infrastructure.Glossary.For(null, g.Persona);", home);
        Assert.Contains("InfoTip.After(g.Persona, CopilotInsights.Infrastructure.Glossary.Tip(gterm, null), null, gterm?.Key)", home);
        var g = All();
        Assert.Equal("adoption", g.For(null, "Adoption")!.Key);
        Assert.Equal("agent", g.For(null, "Agents")!.Key);
    }
}
