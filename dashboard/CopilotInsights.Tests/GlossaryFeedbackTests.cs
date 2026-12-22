using System.Text.Json;
using System.Text.RegularExpressions;
using CopilotInsights.Data;
using CopilotInsights.Infrastructure;
using CopilotInsights.Pages;
using Xunit;

namespace CopilotInsights.Tests;

/// <summary>
/// Readers tell the glossary's managers what they think of its entries: a vote on whether the meaning was clear, and a
/// question or suggestion, from anyone signed in. A Glossary manager (the Center of Excellence, or a full administrator)
/// answers on the Glossary review page, proposes and approves new wording, and downloads the approved changes for a
/// release; nobody changes a definition in the dashboard. The rules are pure; the rest is read from the source.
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
          "terms": [ { "key": "licensed", "name": "Licensed", "section": "licenses", "short": "Holds a Copilot license.", "more": "Assigned in Microsoft 365.", "examples": ["Ana is licensed."], "status": "agreed" } ] }
        """, """
        { "metrics": [ { "key": "active-users", "name": "Active users", "section": "adoption", "short": "People who used Copilot.", "calculation": "Count of people with an action.", "counted": "Licensed people.", "days": "The last 28 days.", "examples": ["40 of 50."], "status": "proposed" } ] }
        """, """
        { "sources": [ { "key": "audit-log", "name": "Audit log", "short": "What Microsoft 365 records.", "captured": "Purview audit.", "from": "Microsoft 365.", "refresh": "Daily.", "history": "180 days.", "detail": "One interaction.", "kept": "Two years.", "limits": "No prompt text." } ] }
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
        Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(sql, "CHECK \\(Subject IN \\(" + string.Join(", ", GlossaryFeedback.Subjects.Select(s => $"'{s.Value}'")) + "\\)\\)").Count);
        Assert.Contains("CHECK (Status IN (" + string.Join(", ", GlossaryFeedback.ProposalStatuses.Select(s => $"'{s.Value}'")) + "))", sql);
        Assert.Contains("CHECK (Field IN (" + string.Join(", ", GlossaryFeedback.Fields.Select(f => $"'{f.Value}'")) + "))", sql);
        Assert.Equal(["New", "Proposed", "Approved", "Rejected", "Answered", "Done"], GlossaryFeedback.Statuses.Select(s => s.Label));
        Assert.Equal("Not useful", GlossaryFeedback.RatingLabel("NotUseful"));
        Assert.Equal("Better definition", GlossaryFeedback.KindLabel("Definition"));
        Assert.Equal("Data source", GlossaryFeedback.SubjectLabel("Source"));
        Assert.Equal(["New", "Proposed", "Approved"], GlossaryFeedback.Open);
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
        Assert.Contains("await audit.WriteAsync(viewer, id is null ? \"Denied\" : \"Change\", Address, null, id is null", terms);
        Assert.Contains(": $\"glossary feedback {id} on {e.Subject} {e.Key}", terms);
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
        Assert.Contains("d.appendChild(feedback(t, kind === 'term' ? 'Term' : kind === 'metric' ? 'Metric' : 'Source'));", block);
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
        Assert.Contains("\"dash.GlossaryFeedback\", \"dash.GlossaryRating\", \"dash.GlossaryProposal\"", stamp);
        Assert.False(DataStamp.Matters("INSERT INTO dash.GlossaryFeedback (Subject) VALUES ('Term');"));
        Assert.False(DataStamp.Matters("DELETE FROM dash.GlossaryRating WHERE Upn = @upn;"));
    }

    [Fact]
    public void Metrics_and_data_sources_are_entries_as_terms_are()
    {
        Assert.Equal("Active users", GlossaryFeedback.Find(G, "Metric", "active-users")!.Name);
        Assert.Equal("/glossary?tab=sources#source-audit-log", GlossaryFeedback.Find(G, "source", "audit-log")!.Href);
        Assert.Null(GlossaryFeedback.Find(G, "Metric", "licensed"));
        Assert.Equal(["Term", "Metric", "Source"], GlossaryFeedback.All(G).Select(e => e.Subject));
        Assert.Null(GlossaryFeedback.Check(G, "Source", "audit-log", "Question", "How late is it?", out var ok));
        Assert.Equal("Source", ok.Entry.Subject);
        Assert.Equal(["Short", "Calculation", "Counted", "Days", "Examples", "Status"], GlossaryFeedback.FieldsOf("Metric"));
        Assert.Equal(["Short", "Captured", "From", "Refresh", "History", "Detail", "Kept", "Limits"], GlossaryFeedback.FieldsOf("Source"));
        /* What each says now, as the glossary's files hold it: examples a list, status agreed or proposed. */
        Assert.Equal(["Ana is licensed."], (IEnumerable<string>)GlossaryFeedback.Now(G, "Term", "licensed", "Examples")!);
        Assert.Equal("agreed", GlossaryFeedback.Now(G, "Term", "licensed", "Status"));
        Assert.Equal("proposed", GlossaryFeedback.Now(G, "Metric", "active-users", "Status"));
        Assert.Equal("The last 28 days.", GlossaryFeedback.Now(G, "Metric", "active-users", "Days"));
        Assert.Equal("No prompt text.", GlossaryFeedback.Now(G, "Source", "audit-log", "Limits"));
        Assert.Null(GlossaryFeedback.Now(G, "Source", "audit-log", "Examples"));
        Assert.Equal("Calculation", GlossaryFeedback.FieldFor("Metric", "Explanation"));
        Assert.Equal("Examples", GlossaryFeedback.FieldFor("Term", "Example"));
        Assert.Equal("Detail", GlossaryFeedback.FieldFor("Source", "Example"));
    }

    [Fact]
    public void A_proposal_names_a_field_the_entry_has_new_wording_and_why()
    {
        Assert.Null(GlossaryFeedback.CheckProposal(G, "Term:licensed", "short", " Has a paid Copilot license. ", "Readers asked which license.", out var c));
        Assert.Equal(("licensed", "Short", "Has a paid Copilot license."), (c.Entry.Key, c.Field, c.Text));
        Assert.NotNull(GlossaryFeedback.CheckProposal(G, "Term:unknown", "Short", "x y z", "why not", out _));
        Assert.NotNull(GlossaryFeedback.CheckProposal(G, "Term:licensed", "Calculation", "x y z", "why not", out _));
        Assert.NotNull(GlossaryFeedback.CheckProposal(G, "Term:licensed", "Short", new string('x', Glossary.ShortMax + 1), "too long", out _));
        Assert.NotNull(GlossaryFeedback.CheckProposal(G, "Term:licensed", "Short", "Holds a  Copilot license.", "the same", out _));
        Assert.NotNull(GlossaryFeedback.CheckProposal(G, "Term:licensed", "Short", "New words.", "", out _));
        Assert.NotNull(GlossaryFeedback.CheckProposal(G, "Term:licensed", "Status", "maybe", "unsure", out _));
        Assert.Null(GlossaryFeedback.CheckProposal(G, "Metric:active-users", "Status", "Agreed", "The business agreed.", out c));
        Assert.Equal("agreed", c.Text);
        Assert.Null(GlossaryFeedback.CheckProposal(G, "Term:licensed", "Examples", "Ana is licensed.\r\n\r\n  Ben is too. ", "One more.", out c));
        Assert.Equal("Ana is licensed.\nBen is too.", c.Text);
        Assert.Equal(["Ana is licensed.", "Ben is too."], (IEnumerable<string>)GlossaryFeedback.Approved("Examples", c.Text));
        Assert.Null(GlossaryFeedback.ParseIds(" 3, 7 12;7 #9", out var ids));
        Assert.Equal([3, 7, 12, 9], ids);
        Assert.NotNull(GlossaryFeedback.ParseIds("3, seven", out _));
        Assert.NotNull(GlossaryFeedback.ParseIds("", out _));
        Assert.NotNull(GlossaryFeedback.ParseIds("0", out _));
    }

    /// <summary>The json block of the file, found as tools/dev/glossary/apply_changes.py finds it.</summary>
    static JsonElement Block(string md) =>
        JsonDocument.Parse(Regex.Match(md, "```json\\s*\n(.*?)\n```", RegexOptions.Singleline).Groups[1].Value).RootElement;

    [Fact]
    public void Download_for_Claude_is_the_contract_apply_changes_reads()
    {
        var at = new DateTime(2026, 12, 22, 15, 4, 5, DateTimeKind.Utc);
        GlossaryFeedback.Change[] changes =
        [
            new(3, "Term", "licensed", "Examples", GlossaryFeedback.Now(G, "Term", "licensed", "Examples"), GlossaryFeedback.Approved("Examples", "Ana is licensed.\nBen is too."),
                "One more.", [12, 15], new(4, 1, 2), GlossaryFeedback.Who("lee@contoso.com", false), GlossaryFeedback.Who("kim@contoso.com", false), at.AddDays(-1)) { Ref = "T-031" },
            new(7, "Metric", "active-users", "Status", "proposed", GlossaryFeedback.Approved("Status", "Agreed"), "The business \"agreed\" it ```.", [], new(0, 0, 0),
                GlossaryFeedback.Who("lee@contoso.com", true), GlossaryFeedback.Who(null, true), null),
        ];
        var md = GlossaryFeedback.ChangesMarkdown(at, "4.0.0", changes);
        Assert.Equal("glossary-changes-2026-12-22.md", GlossaryFeedback.ChangesFile(at));
        Assert.Contains("python tools/dev/glossary/apply_changes.py <this file> --release <the release>", md);
        Assert.Contains("powerbi/generate_model.py", md);
        Assert.Contains("dotnet test dashboard/CopilotInsights.Tests --filter GlossaryTests", md);
        Assert.Contains("done or refused", md);
        var root = Block(md);
        Assert.Equal("2026-12-22T15:04:05Z", root.GetProperty("exported").GetString());
        Assert.Equal("4.0.0", root.GetProperty("dashboardVersion").GetString());
        var list = root.GetProperty("changes").EnumerateArray().ToList();
        Assert.Equal(2, list.Count);
        string[] fields = ["id", "subject", "key", "ref", "field", "now", "approved", "why", "feedbackIds", "ratings", "proposedBy", "approvedBy", "approvedUtc"];
        foreach (var c in list) Assert.Equal(fields, c.EnumerateObject().Select(p => p.Name));
        var first = list[0];
        Assert.Equal(3, first.GetProperty("id").GetInt32());
        Assert.Equal("Term", first.GetProperty("subject").GetString());
        Assert.Equal("T-031", first.GetProperty("ref").GetString());
        Assert.Equal(JsonValueKind.Array, first.GetProperty("now").ValueKind);
        Assert.Equal(["Ana is licensed.", "Ben is too."], first.GetProperty("approved").EnumerateArray().Select(x => x.GetString()));
        Assert.Equal([12, 15], first.GetProperty("feedbackIds").EnumerateArray().Select(x => x.GetInt32()));
        Assert.Equal((4, 1, 2), (first.GetProperty("ratings").GetProperty("useful").GetInt32(), first.GetProperty("ratings").GetProperty("notUseful").GetInt32(), first.GetProperty("ratings").GetProperty("vague").GetInt32()));
        Assert.Equal("lee@contoso.com", first.GetProperty("proposedBy").GetString());
        Assert.Equal("2026-12-21T15:04:05Z", first.GetProperty("approvedUtc").GetString());
        var second = list[1];
        Assert.Equal("agreed", second.GetProperty("approved").GetString());
        Assert.Equal("The business \"agreed\" it ```.", second.GetProperty("why").GetString());
        /* In privacy mode no sign-in leaves the dashboard. */
        Assert.Equal(("hidden", "hidden"), (second.GetProperty("proposedBy").GetString(), second.GetProperty("approvedBy").GetString()));
        Assert.Equal(JsonValueKind.Null, second.GetProperty("approvedUtc").ValueKind);
        /* The shape is the one the script reads: its subjects and fields. */
        var script = Repo("tools", "dev", "glossary", "apply_changes.py");
        foreach (var subject in GlossaryFeedback.Subjects)
            foreach (var f in GlossaryFeedback.FieldsOf(subject.Value))
                Assert.Matches($"'{subject.Value.ToLowerInvariant()}': \\{{[^}}]*'{f.ToLowerInvariant()}'", script);
    }

    [Fact]
    public void Glossary_managers_are_the_CoE_and_full_administrators_and_see_no_usage_data()
    {
        Assert.Contains(Roles.GlossaryManager, Roles.All);
        Assert.Equal("Glossary manager", Roles.Title(Roles.GlossaryManager));
        Assert.True(Roles.Describe.ContainsKey(Roles.GlossaryManager));
        Assert.False(Roles.Admits(Roles.GlossaryManager));
        Assert.False(AccessRules.IsPersona(Roles.GlossaryManager));
        Viewer V(params string[] roles) => new() { WindowsName = @"CONTOSO\me", Upn = "me@contoso.com", Roles = new HashSet<string>(roles, StringComparer.OrdinalIgnoreCase) };
        Assert.True(V(Roles.GlossaryManager).ManagesGlossary);
        Assert.True(V(Roles.Admin).ManagesGlossary);
        Assert.False(V(Roles.Organization, Roles.Licensing).ManagesGlossary);
        /* Granted in Admin › Access, as a person or a profile, and kept by the database. */
        Assert.Contains("offered.Add(Roles.GlossaryManager);", Repo("dashboard", "CopilotInsights", "Pages", "Admin", "Admin.cs"));
        Assert.Contains("editable.Add(Roles.GlossaryManager);", Repo("dashboard", "CopilotInsights", "Pages", "Admin", "Admin.cs"));
        /* A profile offers every role that is not a persona role: Glossary manager is not one. */
        Assert.Contains("(!AccessRules.IsPersona(r) ||", Repo("dashboard", "CopilotInsights", "Pages", "Admin", "Profiles.cs"));
        var sql = Repo("sql", "Create-CopilotDashboardSchema.sql");
        Assert.Contains("definition NOT LIKE N'%''GlossaryManager''%')\nBEGIN\n    ALTER TABLE dash.RoleGrant DROP CONSTRAINT CK_DashRoleGrant_Role;", sql);
        Assert.Contains("definition NOT LIKE N'%''GlossaryManager''%')\nBEGIN\n    ALTER TABLE dash.AccessProfileRole DROP CONSTRAINT CK_DashAccessProfileRole_Role;", sql);
        Assert.Contains("'WeeklyReport', 'GlossaryManager')][string] $Role", Repo("tools", "Invoke-CopilotMaintenance.ps1"));
        Assert.Contains("| Glossary manager (4.0.0) |", Repo("docs", "OPERATIONS.md"));
        Assert.Contains("| Glossary manager (4.0.0) |", Repo("docs", "DASHBOARD.md"));
    }

    [Fact]
    public void The_glossary_review_is_for_glossary_managers_and_every_action_is_audited()
    {
        Assert.DoesNotContain(AdminPages.Choices, p => p.Path.Contains("glossary", StringComparison.OrdinalIgnoreCase));
        var page = Repo("dashboard", "CopilotInsights", "Pages", "GlossaryReview.cs");
        Assert.Contains("public sealed class GlossaryReviewModel(PageServices s) : InsightsPage(s)", page);
        Assert.Contains("protected override Task<string?> RefusalAsync() => Task.FromResult(Viewer.ManagesGlossary ? null : ForManagers);", page);
        Assert.Contains("protected override bool AdmitsOwnWay => true;", page);
        Assert.Contains("Task<IActionResult> ManagerChangeAsync(Func<Task<string>> change) => RoleChangeAsync(null, change);", page);
        foreach (var handler in new[] { "OnPostAnswerAsync", "OnPostRejectAsync", "OnPostProposeAsync", "OnPostApproveAsync", "OnPostDeclineAsync", "OnPostDoneAsync" })
            Assert.Matches($"public Task<IActionResult> {handler}\\([^)]*\\) => ManagerChangeAsync\\(", page);
        Assert.Contains("await S.Audit.WriteAsync(Viewer, \"Export\", Request.Path, AuditScope, $\"{list.Count} approved glossary changes for Claude", page);
        /* Nothing on the page writes a definition: only the readers' items and the proposals. */
        Assert.DoesNotMatch("(UPDATE|INSERT INTO) dash\\.(Glossary(?!Feedback|Proposal)|Setting)", page);
        Assert.Contains("GlossaryFeedback.Who(a.P.ProposedBy, PrivacyMode)", page);
        /* Two people behind every change: the one who proposed it never approves it, and no form approves as it proposes. */
        Assert.Contains("you proposed change {id}: another Glossary manager approves it.", page);
        Assert.Contains("WHERE ProposalId = @id AND Status = 'Proposed' AND ProposedBy <> @by;", page);
        Assert.DoesNotContain("name=\\\"approve\\\"", page);
        Assert.DoesNotContain("bool approve", page);
        /* Two managers at once: an update changes a row only from the status the check read. */
        Assert.Contains("WHERE FeedbackId = @id AND Status IN ('New', 'Answered');", page);
        Assert.Contains("AND Status IN ('New', 'Answered', 'Rejected');", page);
        Assert.Contains("PrivacyMode ? \"Hidden: privacy mode\" : upn", page);
        foreach (var field in new[] { "status", "subject", "key", "reply", "reason", "note", "entry", "field", "text", "why", "items", "ids", "release" })
            Assert.True(FieldTips.Fixed.ContainsKey("/glossary-review|" + field), field);
        Assert.Contains("@page \"/glossary-review\"", Repo("dashboard", "CopilotInsights", "Pages", "GlossaryReview.cshtml"));
        /* Reached from the Glossary page by those who may open it. */
        var glossary = Repo("dashboard", "CopilotInsights", "Pages", "GlossaryPage.cs");
        Assert.Contains("if (!Viewer.ManagesGlossary || ForEmail) return;", glossary);
        Assert.Contains("GlossaryReviewModel.Address", glossary);
        Assert.Contains("**Glossary review (4.0.0).**", Repo("docs", "OPERATIONS.md"));
    }

    [Fact]
    public void The_tables_are_added_granted_documented_and_checked_after_an_upgrade()
    {
        var sql = Repo("sql", "Create-CopilotDashboardSchema.sql");
        Assert.Contains("IF OBJECT_ID(N'dash.GlossaryFeedback', N'U') IS NULL\n    CREATE TABLE dash.GlossaryFeedback", sql);
        Assert.Contains("IF OBJECT_ID(N'dash.GlossaryRating', N'U') IS NULL\n    CREATE TABLE dash.GlossaryRating", sql);
        Assert.Contains("CONSTRAINT PK_DashGlossaryRating PRIMARY KEY (Subject, EntryKey, Upn)", sql);
        Assert.Contains("IF OBJECT_ID(N'dash.GlossaryProposal', N'U') IS NULL\n    CREATE TABLE dash.GlossaryProposal", sql);
        Assert.Contains("        ProposalId       INT             NULL,", sql);
        var grants = Repo("sql", "Create-CopilotOperationsSchema.sql");
        Assert.Contains("GRANT INSERT, UPDATE ON dash.GlossaryFeedback TO CopilotInsightsApp;", grants);
        Assert.Contains("GRANT INSERT, UPDATE, DELETE ON dash.GlossaryRating TO CopilotInsightsApp;", grants);
        Assert.Contains("GRANT INSERT, UPDATE ON dash.GlossaryProposal TO CopilotInsightsApp;", grants);
        var schema = Repo("docs", "SCHEMA.md");
        Assert.Contains("### dash.GlossaryFeedback", schema);
        Assert.Contains("### dash.GlossaryRating", schema);
        Assert.Contains("### dash.GlossaryProposal", schema);
        var check = Repo("tools", "upgrade-check.psd1");
        Assert.Contains("'dash.GlossaryFeedback', 'dash.GlossaryRating', 'dash.GlossaryProposal'", check);
    }
}
