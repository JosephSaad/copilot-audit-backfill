using System.Text.RegularExpressions;
using CopilotInsights.Infrastructure;
using Xunit;

namespace CopilotInsights.Tests;

/// <summary>
/// The glossary keeps one meaning for each word: each term once, short enough for an information icon, with an
/// example, and no word claimed by two terms; every term a page names exists; and the icons, the panel and the top
/// bar's link carry it.
/// </summary>
public class GlossaryTests
{
    static string Repo(params string[] path)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "CHANGELOG.md"))) dir = dir.Parent;
        return File.ReadAllText(Path.Combine([dir!.FullName, .. path])).Replace("\r\n", "\n");
    }
    static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "CHANGELOG.md"))) dir = dir.Parent;
        return dir!.FullName;
    }

    static Glossary.Catalog File_() => Glossary.Parse(Repo("docs", "glossary.json"));

    [Fact]
    public void The_build_embeds_the_glossary_file_as_it_stands()
    {
        var built = Glossary.Current;
        var file = File_();
        Assert.NotEmpty(file.Terms);
        Assert.Equal(file.Terms.Select(t => t.Key), built.Terms.Select(t => t.Key));
        Assert.Equal(file.Terms.Select(t => t.Short), built.Terms.Select(t => t.Short));
    }

    [Fact]
    public void Each_term_has_one_key_one_name_a_known_section_and_a_status()
    {
        var g = File_();
        Assert.All(g.Terms, t => Assert.Matches("^[a-z0-9]+(-[a-z0-9]+)*$", t.Key));
        Assert.Empty(g.Terms.GroupBy(t => t.Key, StringComparer.OrdinalIgnoreCase).Where(x => x.Count() > 1).Select(x => x.Key));
        Assert.Empty(g.Terms.GroupBy(t => t.Name, StringComparer.OrdinalIgnoreCase).Where(x => x.Count() > 1).Select(x => x.Key));
        var sections = g.Sections.Select(s => s.Key).ToHashSet();
        Assert.All(g.Terms, t => Assert.True(sections.Contains(t.Section), $"{t.Key}: no section {t.Section}"));
        Assert.All(g.Sections, s => Assert.True(g.In(s.Key).Any(), $"section {s.Key} has no term"));
        var raw = Repo("docs", "glossary.json");
        Assert.DoesNotMatch("\"status\"\\s*:\\s*\"(?!agreed\"|proposed\")", raw);
    }

    [Fact]
    public void A_terms_meaning_fits_two_lines_says_it_plainly_and_has_an_example()
    {
        var g = File_();
        Assert.All(g.Terms, t =>
        {
            Assert.True(t.Short.Length is > 20 and <= Glossary.ShortMax, $"{t.Key}: {t.Short.Length} characters, the most is {Glossary.ShortMax}");
            Assert.EndsWith(".", t.Short);
            Assert.True(t.Examples.Count > 0, $"{t.Key}: no example");
            Assert.All(t.Examples, x => Assert.True(x.Length > 10, $"{t.Key}: an empty example"));
            /* Written for a business reader: no table, column or code names. */
            Assert.DoesNotMatch(@"\b(bi|dash|audit|intg)\.[A-Z]|\bSELECT\b|@k1|_[a-z]+_|\(\)", t.Short + " " + t.More);
        });
    }

    [Fact]
    public void No_word_belongs_to_two_terms_and_no_term_uses_a_word_it_says_reports_do_not_use()
    {
        var g = File_();
        var owner = new Dictionary<string, string>();
        foreach (var t in g.Terms)
            foreach (var w in t.Words)
            {
                var n = Glossary.Normal(w);
                Assert.False(owner.TryGetValue(n, out var other) && other != t.Key, $"\"{w}\" is a word of both {other} and {t.Key}");
                owner[n] = t.Key;
            }
        foreach (var t in g.Terms)
            foreach (var a in t.AlsoCalled)
                Assert.False(t.Words.Any(w => Glossary.Normal(w) == Glossary.Normal(a)), $"{t.Key}: \"{a}\" is both its word and a word reports do not use");
    }

    [Fact]
    public void Not_the_same_as_names_terms_that_exist_and_never_the_term_itself()
    {
        var g = File_();
        Assert.All(g.Terms, t => Assert.All(t.NotSameAs, k =>
        {
            Assert.NotNull(g.Get(k));
            Assert.NotEqual(t.Key, k);
        }));
    }

    [Fact]
    public void Every_term_a_page_names_exists()
    {
        var g = File_();
        var root = Path.Combine(RepoRoot(), "dashboard", "CopilotInsights");
        var named = new Regex(@"\bTerm:\s*""([a-z0-9-]+)""|Glossary\.(?:For|Get)\(""([a-z0-9-]+)""|\[""[^""]+""\]\s*=\s*Terms\.([A-Za-z]+)");
        var missing = new List<string>();
        foreach (var f in Directory.EnumerateFiles(root, "*.cs*", SearchOption.AllDirectories).Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)))
            foreach (Match m in named.Matches(File.ReadAllText(f)))
            {
                var key = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
                if (key.Length > 0 && key != Glossary.None && g.Get(key) is null) missing.Add($"{Path.GetFileName(f)}: {key}");
            }
        Assert.Empty(missing);
    }

    [Fact]
    public void A_label_carries_its_term_by_its_words_and_a_page_may_name_or_refuse_one()
    {
        var g = Glossary.Parse("""
            { "sections": [ { "key": "usage", "name": "Copilot use", "what": "x" } ],
              "terms": [ { "key": "session", "name": "Session", "section": "usage", "short": "One sitting with Copilot, with less than an hour between interactions.",
                           "more": "", "examples": ["Two sittings: 2 sessions."], "words": ["Sessions", "Multi-day sessions"], "status": "agreed" } ] }
            """);
        Assert.Equal("session", g.For(null, "Sessions")?.Key);
        Assert.Equal("session", g.For(null, "  sessions ")?.Key);
        Assert.Equal("session", g.For(null, "Session (UTC)")?.Key);
        Assert.Null(g.For(null, "Sessions per person"));   // more words than the term's: the page names its term
        Assert.Equal("session", g.For("session", "Sessions per person")?.Key);
        Assert.Null(g.For(Glossary.None, "Sessions"));
        Assert.Null(g.For("nothing-such", "Sessions"));
        Assert.Equal("session", g.Search("sitting").Single().Key);
    }

    [Fact]
    public void The_icon_shows_the_meaning_first_and_does_not_repeat_it()
    {
        var t = new Term("session", "Session", "usage", "One sitting with Copilot.", "", ["x"], ["Session"], [], [], false);
        Assert.Equal("One sitting with Copilot.", Glossary.Tip(t, null));
        Assert.Equal("One sitting with Copilot.", Glossary.Tip(t, "one sitting with copilot"));
        Assert.Equal("One sitting with Copilot.\nOf the people shown.", Glossary.Tip(t, "Of the people shown."));
        Assert.Equal("Own text.", Glossary.Tip(null, "Own text."));
    }

    [Fact]
    public void Figures_columns_and_panels_carry_their_term_and_the_page_lists_them()
    {
        var report = Repo("dashboard", "CopilotInsights", "Pages", "Shared", "_Report.cshtml");
        Assert.Contains("var kterm = Glossary.For(k.Term, k.Label);", report);
        Assert.Contains("Glossary.Tip(kterm,", report);
        Assert.Contains("var pterm = Glossary.For(p.Term, p.Title);", report);
        var page = Repo("dashboard", "CopilotInsights", "Pages", "InsightsPage.cs");
        Assert.Contains("var term = Glossary.For(Terms is { } terms && terms.TryGetValue(Headers[i], out var key) ? key : null, Headers[i]);", page);
        Assert.Contains("string? Term = null);", page);
        var tip = Repo("dashboard", "CopilotInsights", "Infrastructure", "InfoTip.cs");
        Assert.Contains("data-term=", tip);
        var layout = Repo("dashboard", "CopilotInsights", "Pages", "Shared", "_Layout.cshtml");
        Assert.Contains("<aside id=\"terms\"", layout);
        Assert.Contains("href=\"/glossary\"", layout);
        var js = Repo("dashboard", "CopilotInsights", "wwwroot", "site.js");
        Assert.Contains("document.querySelectorAll('main [data-term]')", js);
        Assert.Contains("open.textContent = 'Terms on this page';", js);
        var targets = Repo("dashboard", "CopilotInsights", "Directory.Build.targets");
        Assert.Contains("LogicalName=\"Glossary.json\"", targets);
    }

    static Glossary.Catalog All() => Glossary.Parse(Repo("docs", "glossary.json"), Repo("docs", "metrics.json"), Repo("docs", "sources.json"));

    [Fact]
    public void Each_metric_says_what_it_shows_how_it_is_calculated_who_which_days_and_from_what()
    {
        var g = All();
        Assert.NotEmpty(g.Metrics);
        Assert.Equal(g.Metrics.Select(m => m.Key), Glossary.Current.Metrics.Select(m => m.Key));   // the build embeds the file as it stands
        Assert.Empty(g.Metrics.GroupBy(m => m.Key, StringComparer.OrdinalIgnoreCase).Where(x => x.Count() > 1).Select(x => x.Key));
        var sections = g.Sections.Select(s => s.Key).ToHashSet();
        Assert.All(g.Metrics, m =>
        {
            Assert.Matches("^[a-z0-9]+(-[a-z0-9]+)*$", m.Key);
            Assert.True(sections.Contains(m.Section), $"{m.Key}: no section {m.Section}");
            Assert.True(m.Short.Length is > 20 and <= Glossary.ShortMax, $"{m.Key}: {m.Short.Length} characters");
            Assert.EndsWith(".", m.Short);
            Assert.False(string.IsNullOrWhiteSpace(m.Calculation), $"{m.Key}: no calculation");
            Assert.False(string.IsNullOrWhiteSpace(m.Counted), $"{m.Key}: who is counted");
            Assert.False(string.IsNullOrWhiteSpace(m.Days), $"{m.Key}: which days");
            Assert.True(m.Sources.Count > 0, $"{m.Key}: no data source");
            Assert.All(m.Sources, k => Assert.True(g.Source(k) is not null, $"{m.Key}: no source {k}"));
            Assert.All(m.Terms, k => Assert.True(g.Get(k) is not null, $"{m.Key}: no term {k}"));
            Assert.True(m.Examples.Count > 0, $"{m.Key}: no example");
            Assert.DoesNotMatch(@"\b(bi|dash|audit|intg)\.[A-Z]|\bSELECT\b|@k1", m.Short + " " + m.Calculation + " " + m.Counted);
        });
        var owner = new Dictionary<string, string>();
        foreach (var m in g.Metrics)
            foreach (var w in m.Words)
            {
                var n = Glossary.Normal(w);
                Assert.False(owner.TryGetValue(n, out var other) && other != m.Key, $"\"{w}\" is a word of both {other} and {m.Key}");
                owner[n] = m.Key;
            }
    }

    [Fact]
    public void Each_data_source_says_how_it_is_captured_where_from_how_fresh_and_how_far_back_and_feeds_a_metric()
    {
        var g = All();
        Assert.NotEmpty(g.Sources);
        Assert.Empty(g.Sources.GroupBy(d => d.Key, StringComparer.OrdinalIgnoreCase).Where(x => x.Count() > 1).Select(x => x.Key));
        Assert.All(g.Sources, d =>
        {
            Assert.True(d.Short.Length is > 20 and <= Glossary.ShortMax, $"{d.Key}: {d.Short.Length} characters");
            foreach (var (name, text) in new[] { ("captured", d.Captured), ("from", d.From), ("refresh", d.Refresh), ("history", d.History), ("detail", d.Detail) })
                Assert.False(string.IsNullOrWhiteSpace(text), $"{d.Key}: no {name}");
            Assert.True(g.From(d.Key).Any(), $"{d.Key}: no metric is built from it");
        });
    }

    [Fact]
    public void Every_metric_a_page_names_exists_and_a_figure_offers_its_calculation()
    {
        var g = All();
        var root = Path.Combine(RepoRoot(), "dashboard", "CopilotInsights");
        var named = new Regex(@"\bMetric:\s*""([a-z0-9-]+)""");
        var missing = new List<string>();
        foreach (var f in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)))
            foreach (Match m in named.Matches(File.ReadAllText(f)))
                if (m.Groups[1].Value != Glossary.None && g.Metric(m.Groups[1].Value) is null) missing.Add($"{Path.GetFileName(f)}: {m.Groups[1].Value}");
        Assert.Empty(missing);
        var report = Repo("dashboard", "CopilotInsights", "Pages", "Shared", "_Report.cshtml");
        Assert.Contains("var kmetric = Glossary.MetricFor(k.Metric, k.Label);", report);
        Assert.Contains("class=\"kcalc\" data-metric=\"@kmetric.Key\"", report);
        var js = Repo("dashboard", "CopilotInsights", "wwwroot", "site.js");
        Assert.Contains("keysOf('data-metric')", js);
        Assert.Contains("'Metrics on this page'", js);
        var page = Repo("dashboard", "CopilotInsights", "Pages", "GlossaryPage.cs");
        Assert.Contains("new(\"metrics\", \"Metrics\"), new(\"sources\", \"Data sources\")", page);
    }
}
