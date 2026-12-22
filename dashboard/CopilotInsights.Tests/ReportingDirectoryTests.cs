using System.Text.Json;
using System.Text.RegularExpressions;
using CopilotInsights.Infrastructure;
using Xunit;

namespace CopilotInsights.Tests;

/// <summary>
/// The CoE Reporting Directory: every term, metric and data source has a permanent number, a history of what releases
/// changed in it, and the targets some metrics are held to; the Glossary page has Processes and What changed; a number
/// typed anywhere finds its entry.
/// <para>
/// The numbering rule: a number is given once, in the form T-001 (terms), M-001 (metrics), D-01 (data sources), and is
/// never changed nor given to another entry. A new entry gets the next number above the highest ever used for its
/// kind, retired numbers included. An entry taken out moves to its file's "retired" list with its number.
/// </para>
/// </summary>
public class ReportingDirectoryTests
{
    static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "CHANGELOG.md"))) dir = dir.Parent;
        return dir!.FullName;
    }

    static string Repo(params string[] path) => File.ReadAllText(Path.Combine([Root(), .. path])).Replace("\r\n", "\n");

    static Glossary.Catalog Files() => Glossary.Parse(Repo("docs", "glossary.json"), Repo("docs", "metrics.json"), Repo("docs", "sources.json"));

    /// <summary>Each kind's numbers: (file, list, prefix, digits).</summary>
    static readonly (string File, string Part, string Prefix, int Digits)[] Kinds =
        [("glossary.json", "terms", "T", 3), ("metrics.json", "metrics", "M", 3), ("sources.json", "sources", "D", 2)];

    [Fact]
    public void Every_entry_has_a_number_of_its_kind_unique_and_never_reused()
    {
        foreach (var (file, part, prefix, digits) in Kinds)
        {
            using var doc = JsonDocument.Parse(Repo("docs", file));
            var live = doc.RootElement.GetProperty(part).EnumerateArray().Select(e => e.TryGetProperty("ref", out var r) ? r.GetString() ?? "" : "").ToList();
            Assert.All(live, r => Assert.Matches($"^{prefix}-\\d{{{digits},}}$", r));
            Assert.Equal(live.Count, live.Distinct(StringComparer.Ordinal).Count());
            /* A retired entry keeps its number: no live entry has it. */
            Assert.True(doc.RootElement.TryGetProperty("retired", out var retired), $"{file} has a retired list");
            var gone = retired.EnumerateArray().Select(e => e.GetProperty("ref").GetString()).ToList();
            Assert.All(gone, r => Assert.Matches($"^{prefix}-\\d{{{digits},}}$", r!));
            Assert.Empty(live.Intersect(gone!));
            Assert.All(retired.EnumerateArray(), e =>
            {
                foreach (var f in new[] { "name", "release", "why" }) Assert.False(string.IsNullOrWhiteSpace(e.GetProperty(f).GetString()), $"{file}: a retired entry has no {f}");
            });
            /*
             * The rule for a new entry: the next number above the highest ever used. The numbers given so far run
             * from 1 without a gap (none was skipped), so the highest is the count of live and retired entries; an
             * entry that took a lower or a reused number would leave a gap or a duplicate here.
             */
            var numbers = live.Concat(gone!).Select(Glossary.RefNumber).Order().ToList();
            Assert.Equal(Enumerable.Range(1, numbers.Count), numbers);
        }
    }

    [Fact]
    public void Numbers_were_given_in_section_order_then_file_order_and_the_dashboard_reads_them()
    {
        var g = Files();
        var order = g.Sections.Select(s => s.Key).ToList();
        /*
         * As first given: a section's entries in a run, the sections in the glossary's order, T-001 to T-215 and M-001 to
         * M-354. An entry added after that takes the next number above the highest, whatever its section, even within
         * the same release (M-355 Change in adoption is in Licenses, after M-354 in Data).
         */
        const int firstTerms = 215, firstMetrics = 354;
        var terms = g.Terms.Where(t => Glossary.RefNumber(t.Ref) <= firstTerms).OrderBy(t => Glossary.RefNumber(t.Ref)).Select(t => order.IndexOf(t.Section)).ToList();
        Assert.Equal(terms.Order(), terms);
        var metrics = g.Metrics.Where(m => Glossary.RefNumber(m.Ref) <= firstMetrics).OrderBy(m => Glossary.RefNumber(m.Ref)).Select(m => order.IndexOf(m.Section)).ToList();
        Assert.Equal(metrics.Order(), metrics);
        Assert.Equal("T-001", g.Get("interaction")!.Ref);
        Assert.Equal("D-01", g.Source("audit")!.Ref);
        Assert.All(g.Metrics, m => Assert.StartsWith("M-", m.Ref));
        Assert.Equal(Files().Metrics.Select(m => m.Ref), Glossary.Current.Metrics.Select(m => m.Ref));
    }

    [Theory]
    [InlineData("M-210", "metric", 210)]
    [InlineData("M210", "metric", 210)]
    [InlineData("m 210", "metric", 210)]
    [InlineData("metric 210", "metric", 210)]
    [InlineData("Metrics #210", "metric", 210)]
    [InlineData("T-012", "term", 12)]
    [InlineData("term 12", "term", 12)]
    [InlineData("D-03", "source", 3)]
    [InlineData("data source 3", "source", 3)]
    [InlineData("210", null, 210)]
    public void A_number_is_read_the_ways_people_type_it(string q, string? kind, int number)
    {
        Assert.Equal((kind, number), Glossary.RefAsked(q));
    }

    [Theory]
    [InlineData("session")]
    [InlineData("metrics")]
    [InlineData("M-")]
    [InlineData("0")]
    [InlineData("x 12")]
    public void A_word_is_not_a_number(string q) => Assert.Null(Glossary.RefAsked(q));

    [Fact]
    public void A_number_finds_its_entry_of_any_kind()
    {
        var g = Files();
        var m = g.Metrics.First(x => x.Ref == "M-210");
        Assert.Equal([("metric", m.Key)], g.ByRef("metric 210"));
        Assert.Equal([("metric", m.Key)], g.ByRef("m210"));
        Assert.Equal([("term", g.Get("interaction")!.Key)], g.ByRef("T-1"));
        Assert.Equal(3, g.ByRef("3").Count);
        Assert.Empty(g.ByRef("M-9999"));
        /* A retired number says so. */
        var retired = Glossary.Parse(Repo("docs", "glossary.json"), "{\"metrics\": [], \"retired\": [{\"ref\": \"M-400\", \"name\": \"Old figure\", \"release\": \"4.1.0\", \"why\": \"The report was removed.\"}]}");
        Assert.Equal("Old figure", Assert.Single(retired.RetiredByRef("M-400")).Name);
        Assert.Empty(retired.RetiredByRef("T-400"));
    }

    [Fact]
    public void An_entry_carries_its_history_and_says_when_it_was_first_published()
    {
        var g = Glossary.Parse("""
            { "sections": [{ "key": "usage", "name": "Use", "what": "x" }],
              "terms": [{ "key": "session", "ref": "T-007", "name": "Session", "section": "usage", "short": "One sitting with Copilot.", "examples": ["x"],
                          "changes": [{ "release": "4.0.1", "field": "short", "was": "A sitting.", "why": "Clearer.", "approvedBy": "kim@contoso.com", "approvedUtc": "2027-01-05T10:00:00Z", "feedbackIds": [4] },
                                      { "release": "4.0.2", "field": "examples", "was": ["One.", "Two."], "why": "", "approvedBy": "hidden", "approvedUtc": null }] },
                        { "key": "prompt", "ref": "T-008", "since": "4.0.2", "name": "Prompt", "section": "usage", "short": "What a person types to Copilot.", "examples": ["x"] }] }
            """);
        var s = g.Get("session")!;
        Assert.Equal(Glossary.FirstRelease, s.Since);
        Assert.Equal(2, s.Changes.Count);
        Assert.Equal("One.\nTwo.", s.Changes[1].Was);
        Assert.Equal([4], s.Changes[0].FeedbackIds);
        Assert.Equal("4.0.2", g.Get("prompt")!.Since);
        Assert.Empty(g.Get("prompt")!.Changes);
        Assert.Equal("the meaning", Glossary.FieldMeaning("short"));
        Assert.True(Glossary.ReleaseOrder("4.0.10") > Glossary.ReleaseOrder("4.0.9"));
        /* No boilerplate: today every entry was first published in the first release, and none carries a history row. */
        var files = Files();
        Assert.All(files.Terms, t => Assert.Empty(t.Changes));
        Assert.DoesNotContain("\"since\": \"4.0.0\"", Repo("docs", "glossary.json"));
        var html = CopilotInsights.Pages.GlossaryModel.History(s.Since, s.Changes);
        Assert.Contains("First published in 4.0.0.", html);
        Assert.Contains("Changed in 4.0.1: the meaning was &quot;A sitting.&quot; Why: Clearer. Approved by kim@contoso.com on 5 January 2027.", html);
        Assert.Contains("<details><summary>2 changes since</summary>", html);
        Assert.DoesNotContain("kim@contoso.com", CopilotInsights.Pages.GlossaryModel.History(s.Since, s.Changes, privacy: true));
    }

    [Fact]
    public void Metrics_with_a_target_name_where_it_is_set_and_read_it_with_the_settings_code()
    {
        var g = Files();
        var with = g.Metrics.Where(m => m.Target is not null).ToList();
        Assert.Equal(["adoption", "bought-not-assigned", "capacity-under-used", "licenses-assigned", "people-using-copilot", "share-of-people-using-copilot"],
            with.Select(m => m.Key).Order(StringComparer.Ordinal));
        Assert.All(with, m =>
        {
            Assert.True(m.Target!.Goal is not null ^ m.Target.Setting is not null, m.Key);
            Assert.False(string.IsNullOrWhiteSpace(m.Target.Text), m.Key);
            Assert.StartsWith("set ", m.Target.Where);
        });
        /* The goals are the adoption targets administrators set (dash.Target), the settings the ones the pages read. */
        var sql = Repo("sql", "Create-CopilotOperationsSchema.sql");
        Assert.All(with.Where(m => m.Target!.Goal is not null), m => Assert.Contains($"'{m.Target!.Goal}'", sql));
        var code = string.Concat(Directory.GetFiles(Path.Combine(Root(), "dashboard", "CopilotInsights"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")).Select(File.ReadAllText));
        Assert.All(with.Where(m => m.Target!.Setting is not null), m => Assert.Contains($"\"{m.Target!.Setting}\"", code));
        Assert.Equal("95% (set by administrators in x). y", CopilotInsights.Pages.GlossaryModel.TargetText(new MetricTarget(null, "PoolWarnPercent", 95, "%", "y", "set by administrators in x"), null));
        Assert.StartsWith("none set yet (", CopilotInsights.Pages.GlossaryModel.TargetText(new MetricTarget("Adoption", null, null, "%", "y", "x"), null));
    }

    [Fact]
    public void The_Glossary_page_has_Processes_and_What_changed_and_finds_a_number_from_any_tab()
    {
        var page = Repo("dashboard", "CopilotInsights", "Pages", "GlossaryPage.cs");
        Assert.Contains("new(\"processes\", \"Processes\"), new(\"owners\", \"Owners\"), new(\"changes\", \"What changed\")", page);
        Assert.Contains("Glossary.RefAsked(q) is not null", page);
        Assert.Contains("\"Metrics with a target\"", page);
        /* One text for the tab and section 4 of the Word document. */
        Assert.Contains("REPORTING-DIRECTORY-PROCESS.md", page);
        Assert.Contains("PROCESS = 'REPORTING-DIRECTORY-PROCESS.md'", Repo("tools", "dev", "glossary", "build_glossary.py"));
        Assert.NotNull(Glossary.Embedded("Help.REPORTING-DIRECTORY-PROCESS.md"));
        var process = Repo("docs", "REPORTING-DIRECTORY-PROCESS.md");
        foreach (var words in new[] { "Download for Claude", "Mark done in a release", "Propose a change", "Nobody approves their own proposal", "Ask a question or suggest a change",
                                      "apply_changes.py", "--release", "What changed", "M-210", "retired", "Glossary manager", "never" })
            Assert.Contains(words, process);
        Assert.DoesNotContain("Approve it now as well", process);
        /* The buttons it names are the review page's own. */
        var review = Repo("dashboard", "CopilotInsights", "Pages", "GlossaryReview.cs");
        foreach (var button in new[] { "Download for Claude", "Mark done", "Save the reply", "\"Approve\"", "\"Reject\"", "Approved changes", "Entries by rating" })
            Assert.Contains(button, review);
    }

    [Fact]
    public void The_panel_shows_numbers_finds_them_lists_a_figure_once_and_stays_off_the_Glossary_page()
    {
        var js = Repo("dashboard", "CopilotInsights", "wwwroot", "site.js");
        Assert.Contains("name.appendChild(el('span', 'gref', t.ref))", js);
        Assert.Contains("'Found by its number'", js);
        Assert.Contains("history(d, t);", js);
        Assert.Contains("terms[k] && !folded(k)", js);
        Assert.Contains("&& !onGlossary)", js);
        Assert.DoesNotMatch("[^\\x00-\\x7F]", Regex.Match(js, "// ---- Terms on this page.*", RegexOptions.Singleline).Value);
        /* Refs in every CSV and the panel's data. */
        var terms = Repo("dashboard", "CopilotInsights", "Pages", "GlossaryTerms.cs");
        Assert.Contains("\"Ref,Term,Meaning", terms);
        Assert.Contains("\"Ref,Metric,What it shows", terms);
        Assert.Contains("\"Ref,Data source,", terms);
        Assert.Contains("@ref = t.Ref", terms);
    }

    [Fact]
    public void The_release_attaches_the_Word_Reporting_Directory_and_Power_BI_names_the_terms_by_number()
    {
        var release = Repo(".github", "workflows", "release.yml");
        Assert.Contains("reporting/REPORTING-DIRECTORY.docx", release);
        Assert.DoesNotContain("GLOSSARY.docx", release);
        var model = string.Concat(Directory.GetFiles(Path.Combine(Root(), "powerbi", "CopilotInsights"), "*.tmdl", SearchOption.AllDirectories).Select(File.ReadAllText));
        Assert.Contains($"/// {Files().Get("interaction")!.Ref}: {Files().Get("interaction")!.Short}", model);
    }
}
