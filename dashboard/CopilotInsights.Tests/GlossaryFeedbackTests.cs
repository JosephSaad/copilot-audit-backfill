using CopilotInsights.Data;
using CopilotInsights.Infrastructure;
using CopilotInsights.Pages;
using Xunit;

namespace CopilotInsights.Tests;

/// <summary>
/// Readers tell the glossary's owner what they think of its entries: a vote on whether the meaning was clear, and a
/// question or suggestion, from anyone signed in; an administrator answers on Admin › Glossary feedback. The rules that
/// check what is sent are pure; the rest is read from the source, as the repository's other tests do.
/// </summary>
public class GlossaryFeedbackTests
{
    static string Repo(params string[] path)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "CHANGELOG.md"))) dir = dir.Parent;
        return File.ReadAllText(Path.Combine([dir!.FullName, .. path])).Replace("\r\n", "\n");
    }

    static readonly Glossary.Catalog G = Glossary.Parse("""
        { "sections": [ { "key": "licenses", "name": "Licenses", "what": "Who holds what." } ],
          "terms": [ { "key": "licensed", "name": "Licensed", "section": "licenses", "short": "Holds a Copilot license.", "examples": ["Ana is licensed."], "status": "agreed" } ] }
        """);

    [Fact]
    public void A_question_names_a_known_entry_a_kind_and_three_to_two_thousand_characters()
    {
        Assert.Null(GlossaryFeedback.Check(G, "Term", " licensed ", "question", "  What does it mean?  ", out var ok));
        Assert.Equal(("Term", "licensed", "Question", "What does it mean?"), (ok.Entry.Subject, ok.Entry.Key, ok.Kind, ok.Text));
        /* No subject is a term, as every form before metrics and sources sent. */
        Assert.Null(GlossaryFeedback.Check(G, null, "licensed", "Example", "Ana has one.", out _));
        Assert.NotNull(GlossaryFeedback.Check(G, "Term", "unknown", "Question", "What is it?", out _));
        Assert.NotNull(GlossaryFeedback.Check(G, "Planet", "licensed", "Question", "What is it?", out _));
        Assert.NotNull(GlossaryFeedback.Check(G, "Term", "licensed", "Complaint", "What is it?", out _));
        Assert.NotNull(GlossaryFeedback.Check(G, "Term", "licensed", "Question", "  ab  ", out _));
        Assert.Null(GlossaryFeedback.Check(G, "Term", "licensed", "Question", new string('x', GlossaryFeedback.TextMax), out _));
        Assert.Contains("2,001", GlossaryFeedback.Check(G, "Term", "licensed", "Question", new string('x', GlossaryFeedback.TextMax + 1), out _));
        Assert.Equal(20, GlossaryFeedback.PerDay);
    }

    [Fact]
    public void Kinds_statuses_votes_and_subjects_are_the_tables_values_with_plain_names()
    {
        var sql = Repo("sql", "Create-CopilotDashboardSchema.sql");
        Assert.Contains("CHECK (Kind IN (" + string.Join(", ", GlossaryFeedback.Kinds.Select(k => $"'{k.Value}'")) + "))", sql);
        Assert.Contains("CHECK (Status IN (" + string.Join(", ", GlossaryFeedback.Statuses.Select(s => $"'{s.Value}'")) + "))", sql);
        Assert.Contains("CHECK (Rating IN (" + string.Join(", ", GlossaryFeedback.Ratings.Select(r => $"'{r.Value}'")) + "))", sql);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(sql, "CHECK \\(Subject IN \\(" + string.Join(", ", GlossaryFeedback.Subjects.Select(s => $"'{s.Value}'")) + "\\)\\)").Count);
        Assert.Equal("Kept as it is", GlossaryFeedback.StatusLabel("Declined"));
        Assert.Equal("Not useful", GlossaryFeedback.RatingLabel("NotUseful"));
        Assert.Equal("Better definition", GlossaryFeedback.KindLabel("Definition"));
        Assert.Equal("Data source", GlossaryFeedback.SubjectLabel("Source"));
        Assert.Equal(["New", "Reviewing", "WillChange"], GlossaryFeedback.Open);
        Assert.Equal("Term", GlossaryFeedback.Subject(""));
        Assert.Equal("Metric", GlossaryFeedback.Subject("metric"));
        Assert.Null(GlossaryFeedback.Subject("Planet"));
    }

    [Fact]
    public void After_not_useful_or_vague_the_form_opens_at_the_kind_that_fits()
    {
        Assert.Equal("Explanation", GlossaryFeedback.KindAfter("Vague"));
        Assert.Equal("Definition", GlossaryFeedback.KindAfter("notuseful"));
        Assert.Null(GlossaryFeedback.KindAfter("Useful"));
        Assert.Null(GlossaryFeedback.KindAfter(null));
    }

    [Fact]
    public void The_page_kept_is_a_path_of_this_site_and_the_release_a_number()
    {
        Assert.Equal("/licensing/unused", GlossaryFeedback.CleanPath(" /licensing/unused?days=30#top "));
        Assert.Null(GlossaryFeedback.CleanPath("https://contoso.com/x"));
        Assert.Null(GlossaryFeedback.CleanPath("//contoso.com/x"));
        Assert.Null(GlossaryFeedback.CleanPath("/a\\b"));
        Assert.Null(GlossaryFeedback.CleanPath(""));
        Assert.Equal(GlossaryFeedback.PathMax, GlossaryFeedback.CleanPath("/" + new string('a', 600))!.Length);
        Assert.Null(GlossaryFeedback.CheckRelease("4.0.1", out var r));
        Assert.Equal("4.0.1", r);
        Assert.Null(GlossaryFeedback.CheckRelease(" v4.1 ", out r));
        Assert.Equal("4.1", r);
        Assert.Null(GlossaryFeedback.CheckRelease("", out r));
        Assert.Null(r);
        Assert.NotNull(GlossaryFeedback.CheckRelease("next week", out _));
        Assert.NotNull(GlossaryFeedback.CheckRelease("4", out _));
    }

    [Fact]
    public void Entries_are_listed_least_clear_first_and_unrated_ones_last()
    {
        GlossaryEntry E(string k) => new("Term", k, k.ToUpperInvariant(), "/glossary/x#term-" + k, "x");
        var list = GlossaryFeedback.WorstFirst([
            new(E("clear"), 9, 1, 0, 0, 0),       // 10% unclear
            new(E("unrated"), 0, 0, 0, 3, 3),     // no votes, open questions
            new(E("vague"), 1, 0, 3, 0, 0),       // 75% unclear
            new(E("silent"), 0, 0, 0, 0, 0),
            new(E("half"), 2, 1, 1, 1, 2),        // 50% unclear
        ]);
        Assert.Equal(["vague", "half", "clear", "unrated", "silent"], list.Select(x => x.Entry.Key));
        Assert.Null(GlossaryFeedback.Unclear(0, 0, 0));
        Assert.Equal(0.75, GlossaryFeedback.Unclear(1, 0, 3));
    }

    [Fact]
    public void Anyone_signed_in_may_send_with_a_form_token_and_each_is_audited_with_its_save()
    {
        var terms = Repo("dashboard", "CopilotInsights", "Pages", "GlossaryTerms.cs");
        /* A plain PageModel: no section, role or level is asked for, as for the glossary itself. */
        Assert.Contains("public sealed class GlossaryTermsModel(", terms);
        Assert.Contains(") : PageModel", terms);
        Assert.Contains("public async Task<IActionResult> OnPostAskAsync(string? subject, string? key, string? kind, string? text, string? page)", terms);
        Assert.Contains("public async Task<IActionResult> OnPostRateAsync(string? subject, string? key, string? rating, string? page)", terms);
        Assert.Contains("GlossaryFeedback.SentLastDayAsync(db, upn) >= GlossaryFeedback.PerDay", terms);
        Assert.Contains("await audit.WriteAsync(viewer, \"Change\", Address, null, $\"glossary feedback {id}", terms);
        Assert.Contains("scope.Complete();", terms);
        Assert.Contains("Incident.Note(log, ex, \"It was not sent\")", terms);
        /* The terms stay one answer kept by the browser; the person's own votes are asked for apart, never kept. */
        Assert.Contains("if (mine == \"1\") return await MineAsync();", terms);
        Assert.Contains("Response.Headers.CacheControl = \"no-store\";", terms);
        /* Forms posted with antiforgery: the site validates every Razor Pages post. */
        Assert.Contains("AutoValidateAntiforgeryTokenAttribute", Repo("dashboard", "CopilotInsights", "Program.cs"));
        var layout = Repo("dashboard", "CopilotInsights", "Pages", "Shared", "_Layout.cshtml");
        Assert.Contains("@Html.AntiForgeryToken()", layout);
        Assert.Contains("data-post=\"@(Url.Content(\"~/glossary-terms\"))", layout);
    }

    [Fact]
    public void The_panel_asks_was_this_clear_and_sends_with_the_token_in_script_kept_ascii()
    {
        var js = Repo("dashboard", "CopilotInsights", "wwwroot", "site.js");
        var at = js.IndexOf("// ---- What the reader tells the glossary's owner", StringComparison.Ordinal);
        Assert.True(at > 0);
        var block = js.Substring(at, js.IndexOf("function render(focus)", at, StringComparison.Ordinal) - at);
        Assert.All(block, c => Assert.True(c < 128, "site.js stays ASCII"));
        Assert.Contains("'RequestVerificationToken': token", block);
        Assert.Contains("row.appendChild(el('span', 'tfb-q', 'Was this clear?'));", block);
        Assert.Contains("'Ask a question or suggest a change'", block);
        Assert.Contains("send('rate', { subject: subject, key: t.key", block);
        Assert.Contains("send('ask', { subject: subject, key: t.key", block);
        Assert.Contains("if (d.ask) openForm(d.ask);", block);
        Assert.Contains("d.appendChild(feedback(t, 'Term'));", block);
        Assert.Contains("'?mine=1'", js);
        Assert.DoesNotContain("onclick=", block);
    }

    [Fact]
    public void The_glossary_page_shows_the_readers_own_questions_and_works_without_script()
    {
        var page = Repo("dashboard", "CopilotInsights", "Pages", "GlossaryPage.cs");
        Assert.Contains("Panels.Add(new(\"Your questions and suggestions\"", page);
        Assert.Contains("if (mine.Count == 0) return;", page);
        Assert.Contains("using (QueryCache.Off())", page);
        Assert.Contains("<form class=\\\"grate\\\" method=\\\"post\\\"", page);
        Assert.Contains("GlossaryTermsModel.Address + \"?handler=ask\"", page);
        /* Writes to these tables change no report, so they do not empty the report cache. */
        var stamp = Repo("dashboard", "CopilotInsights", "Infrastructure", "DataStamp.cs");
        Assert.Contains("\"dash.GlossaryFeedback\", \"dash.GlossaryRating\"", stamp);
        Assert.False(DataStamp.Matters("INSERT INTO dash.GlossaryFeedback (Subject) VALUES ('Term');"));
        Assert.False(DataStamp.Matters("DELETE FROM dash.GlossaryRating WHERE Upn = @upn;"));
    }

    [Fact]
    public void Admin_glossary_feedback_is_an_admin_page_in_settings_with_its_answers_audited()
    {
        Assert.Contains(AdminPages.Choices, p => p.Path == "/admin/glossary-feedback" && p.Title == "Glossary feedback");
        Assert.Contains(AdminMenu.Entries.Single(e => e.Title == "Settings").Items, i => i.Path == "/admin/glossary-feedback");
        Assert.NotNull(NavText.What(new NavPage("Glossary feedback", "/admin/glossary-feedback", Admin: true)));
        var admin = Repo("dashboard", "CopilotInsights", "Pages", "Admin", "GlossaryFeedback.cs");
        Assert.Contains("public sealed class GlossaryFeedbackModel(PageServices s) : AdminPage(s)", admin);
        Assert.Contains("public Task<IActionResult> OnPostReviewAsync(int id, string? status, string? reply, string? release) => AdminChangeAsync(", admin);
        Assert.Contains("PrivacyMode ? \"Hidden: privacy mode\" : r.Upn", admin);
        Assert.Contains("new(\"ratings\", \"Entries by rating\")", admin);
        Assert.Contains("CsvTable = csv;", admin);
        foreach (var field in new[] { "status", "subject", "key", "reply", "release" })
            Assert.True(FieldTips.Fixed.ContainsKey("/admin/glossary-feedback|" + field), field);
        Assert.Contains("| Admin \u203a Glossary feedback |", Repo("docs", "OPERATIONS.md"));
    }

    [Fact]
    public void The_tables_are_added_granted_documented_and_checked_after_an_upgrade()
    {
        var sql = Repo("sql", "Create-CopilotDashboardSchema.sql");
        Assert.Contains("IF OBJECT_ID(N'dash.GlossaryFeedback', N'U') IS NULL\n    CREATE TABLE dash.GlossaryFeedback", sql);
        Assert.Contains("IF OBJECT_ID(N'dash.GlossaryRating', N'U') IS NULL\n    CREATE TABLE dash.GlossaryRating", sql);
        Assert.Contains("CONSTRAINT PK_DashGlossaryRating PRIMARY KEY (Subject, EntryKey, Upn)", sql);
        var grants = Repo("sql", "Create-CopilotOperationsSchema.sql");
        Assert.Contains("GRANT INSERT, UPDATE ON dash.GlossaryFeedback TO CopilotInsightsApp;", grants);
        Assert.Contains("GRANT INSERT, UPDATE, DELETE ON dash.GlossaryRating TO CopilotInsightsApp;", grants);
        var schema = Repo("docs", "SCHEMA.md");
        Assert.Contains("### dash.GlossaryFeedback", schema);
        Assert.Contains("### dash.GlossaryRating", schema);
        var check = Repo("tools", "upgrade-check.psd1");
        Assert.Contains("'dash.GlossaryFeedback', 'dash.GlossaryRating'", check);
    }
}
