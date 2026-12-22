using System.Text.Json;
using CopilotInsights.Infrastructure;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc;

namespace CopilotInsights.Pages.Admin;

/// <summary>
/// Admin › Glossary feedback: what readers told the glossary's owner (<see cref="GlossaryFeedback"/>) about its terms,
/// metrics and data sources. Questions and suggestions, newest first, each answered here: where it stands, a reply the
/// sender reads on the Glossary page, and the release a definition changed in. And each entry by its votes, the least
/// clear first, so the owner sees which definitions confuse people most. The definitions are fixed in the product: a
/// change to one is made in the glossary's files and comes with a release. Votes are shown as counts and never name
/// who voted.
/// </summary>
public sealed class GlossaryFeedbackModel(PageServices s) : AdminPage(s)
{
    public const string Address = "/admin/glossary-feedback";

    public override string Title => "Glossary feedback";
    public override string Intro => "What readers asked and suggested about the glossary's terms, metrics and data sources, and how clear they found each one. Answer each question here: the person who sent it reads your reply on the Glossary page. A definition itself changes only with a release.";

    public static readonly IReadOnlyList<PageTab> Parts = [new("items", "Questions and suggestions"), new("ratings", "Entries by rating")];
    public override IReadOnlyList<PageTab> Tabs => Parts;

    protected override async Task BuildAsync()
    {
        ShowDone();
        if (await Db.ScalarAsync<int>("SELECT CASE WHEN OBJECT_ID(N'dash.GlossaryFeedback', N'U') IS NULL OR OBJECT_ID(N'dash.GlossaryRating', N'U') IS NULL THEN 0 ELSE 1 END;") == 0)
        {
            Panels.Add(new("Not set up", new HtmlString($"<p>{E(await NotSetUpAsync("Glossary feedback cannot be kept here yet", "4.0.0", "dash.GlossaryFeedback", "dash.GlossaryRating"))}</p>")));
            return;
        }
        if (OnTab("items")) await ItemsAsync();
        if (OnTab("ratings")) await RatingsAsync();
    }

    /// <summary>The address of this page's own list as a CSV: the tab named, so the file is that tab's list.</summary>
    string CsvOf(string tab)
    {
        var q = Request.Query.Where(kv => kv.Key is not ("p" or "handler" or "tab")).Select(kv => $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value.ToString())}");
        return Request.Path + "?" + string.Join("&", q.Append("tab=" + tab).Append("handler=csv"));
    }

    string ItemsHref(string? status = null, string? subject = null, string? key = null) =>
        Request.Path + "?tab=items" + (status is null ? "" : "&status=" + Uri.EscapeDataString(status)) +
        (subject is null ? "" : "&subject=" + Uri.EscapeDataString(subject)) + (key is null ? "" : "&key=" + Uri.EscapeDataString(key)) + TenantQuery;

    /// <summary>An entry's name, the stored key where the glossary no longer has it.</summary>
    static string NameOf(string subject, string key) => GlossaryFeedback.Find(subject, key)?.Name ?? key;

    /// <summary>The subject asked for in the address (subject=), or null for all.</summary>
    string? SubjectAsked() => Request.Query["subject"].ToString() is { Length: > 0 } s ? GlossaryFeedback.Subject(s) : null;

    /* ---- Questions and suggestions ------------------------------------------------------------------------------ */

    async Task ItemsAsync()
    {
        var g = Glossary.Current;
        var status = Request.Query["status"].ToString() is "Open" ? "Open" : GlossaryFeedback.Status(Request.Query["status"]);
        var subject = SubjectAsked();
        var key = Request.Query["key"].ToString() is { Length: > 0 and <= GlossaryFeedback.KeyMax } k ? k : null;
        var counts = (await Db.QueryAsync<(string Status, int N)>("SELECT Status, COUNT(*) FROM dash.GlossaryFeedback GROUP BY Status;")).ToDictionary(x => x.Status, x => x.N);
        var open = GlossaryFeedback.Open.Sum(x => counts.GetValueOrDefault(x));
        Kpis.Add(new("Open", Num(open), "new, being reviewed or will change", open > 0 ? "warn" : null, ItemsHref("Open"),
            Tip: "Questions and suggestions still waiting for you: New, Being reviewed and Will change. Opens the list of them.", Term: Glossary.None));
        foreach (var (value, label, _) in GlossaryFeedback.Statuses)
            Kpis.Add(new(label, Num(counts.GetValueOrDefault(value)), null, value == "New" && counts.GetValueOrDefault(value) > 0 ? "warn" : null, ItemsHref(value),
                Tip: StatusTip(value), Term: Glossary.None));

        var pg = new Paging(Request, new Dictionary<string, string>
        {
            ["new"] = "f.CreatedUtc DESC, f.FeedbackId DESC", ["old"] = "f.CreatedUtc, f.FeedbackId",
            ["entry"] = "f.Subject, f.EntryKey, f.CreatedUtc DESC, f.FeedbackId DESC",
            ["kind"] = "f.Kind, f.CreatedUtc DESC, f.FeedbackId DESC", ["page"] = "f.PagePath, f.CreatedUtc DESC, f.FeedbackId DESC",
            ["status"] = "CASE f.Status WHEN 'New' THEN 0 WHEN 'Reviewing' THEN 1 WHEN 'WillChange' THEN 2 WHEN 'Answered' THEN 3 WHEN 'Declined' THEN 4 ELSE 5 END, f.CreatedUtc DESC, f.FeedbackId DESC",
            ["who"] = PrivacyMode ? "f.CreatedUtc DESC, f.FeedbackId DESC" : "f.Upn, f.CreatedUtc DESC, f.FeedbackId DESC",
        }, "new");
        /* A search finds the words sent, the reply, the page, an entry by its name, and the sender unless privacy mode is on. */
        var named = pg.Search is null ? "[]" : JsonSerializer.Serialize(GlossaryFeedback.All(g).Where(e => e.Name.Contains(pg.Search, StringComparison.OrdinalIgnoreCase)).Select(e => GlossaryFeedback.VoteKey(e.Subject, e.Key)));
        var rows = await Db.QueryAsync<GlossaryNote>($@"
SELECT f.FeedbackId, f.Subject, f.EntryKey, f.Kind, f.Text, f.PagePath, f.Upn, f.CreatedUtc, f.Status, f.Reply, f.ReviewedBy, f.ReviewedUtc, f.ChangedInRelease, COUNT(*) OVER () AS TotalRows
FROM dash.GlossaryFeedback AS f
WHERE (@status IS NULL OR f.Status = @status OR (@status = 'Open' AND f.Status IN ('New', 'Reviewing', 'WillChange')))
  AND (@subject IS NULL OR f.Subject = @subject) AND (@key IS NULL OR f.EntryKey = @key)
  AND (@q IS NULL OR f.Text LIKE @q OR f.Reply LIKE @q OR f.PagePath LIKE @q OR f.EntryKey LIKE @q
       OR CONCAT(f.Subject, ':', f.EntryKey) IN (SELECT value FROM OPENJSON(@named)) OR (@names = 1 AND f.Upn LIKE @q))
{pg.OrderAndPage()};", new { status, subject, key, q = pg.Like, named, names = PrivacyMode ? 0 : 1 });
        pg.Total = rows.FirstOrDefault()?.TotalRows ?? 0;

        var tips = new Dictionary<string, string>
        {
            ["Sent (UTC)"] = "When it was sent.",
            ["About"] = "The term, metric or data source it is about. Opens it on the Glossary page.",
            ["Kind"] = "What the person sent: a question, a better definition, more explanation or an example.",
            ["What they sent"] = "Their words, as they wrote them.",
            ["Page"] = "The page they were reading when they sent it, which shows where the word confused them.",
            ["Who"] = "The sign-in of the person who sent it, so you can follow up. Hidden while privacy mode is on.",
            ["Status"] = "Where it stands. The person sees it, in the same words, on the Glossary page.",
            ["Reply"] = "Your answer, which the person reads on the Glossary page, and who wrote it.",
            ["Review"] = "Set where it stands, write or change the reply, and name the release a definition changed in.",
        };
        var t = new Table
        {
            Zone = Zone, Headers = ["Sent (UTC)", "About", "Kind", "What they sent", "Page", "Who", "Status", "Reply", "Review"], Tips = tips,
            Terms = Headings(["About", "Kind", "What they sent", "Page", "Who", "Status", "Reply", "Review"]),
            EmptyText = status is null && subject is null && key is null && pg.Search is null ? "Nobody has sent a question or a suggestion yet." : "Nothing matches these filters.",
            Server = new(pg, Request, ["new", "entry", "kind", null, "page", "who", "status", null, null], new HashSet<int> { 0 }),
        };
        var csv = new Table { Zone = Zone, Headers = ["Number", "Sent (UTC)", "Subject", "Key", "About", "Kind", "What they sent", "Page", "Who", "Status", "Reply", "Reviewed by", "Reviewed (UTC)", "Changed in release"] };
        foreach (var r in rows)
        {
            var entry = GlossaryFeedback.Find(g, r.Subject, r.EntryKey);
            var about = new HtmlString($"<span class=\"muted\">{E(GlossaryFeedback.SubjectLabel(r.Subject))}</span><br/>" +
                (entry is null ? E(r.EntryKey) + " <span class=\"muted\">(no longer in the glossary)</span>" : $"<a href=\"{E(entry.Href)}\">{E(entry.Name)}</a>"));
            var who = PrivacyMode ? "Hidden: privacy mode" : r.Upn;
            var by = PrivacyMode ? null : r.ReviewedBy;
            var statusText = GlossaryFeedback.StatusLabel(r.Status) + (r.ChangedInRelease is { } rel ? $" (release {rel})" : "");
            object? reply = r.Reply is null ? null : new HtmlString(E(r.Reply) + (r.ReviewedUtc is { } at ? $"<br/><span class=\"muted\">{(by is null ? "" : E(by) + ", ")}{E(When(at))}</span>" : ""));
            t.Rows.Add([r.CreatedUtc, about, GlossaryFeedback.KindLabel(r.Kind), r.Text, r.PagePath is { } p ? new Link(p, p) : null, who, statusText, reply, new HtmlString(ReviewForm(r))]);
            csv.Rows.Add([r.FeedbackId, r.CreatedUtc, GlossaryFeedback.SubjectLabel(r.Subject), r.EntryKey, entry?.Name, GlossaryFeedback.KindLabel(r.Kind), r.Text, r.PagePath, who,
                GlossaryFeedback.StatusLabel(r.Status), r.Reply, by, r.ReviewedUtc, r.ChangedInRelease]);
        }
        CsvTable = csv;

        /* The filters: where it stands, what it is about, and the entry, with those asked about most still open listed first. */
        var asked = await Db.QueryAsync<(string Subject, string EntryKey, int Open, int All)>(
            "SELECT Subject, EntryKey, SUM(CASE WHEN Status IN ('New', 'Reviewing', 'WillChange') THEN 1 ELSE 0 END), COUNT(*) FROM dash.GlossaryFeedback GROUP BY Subject, EntryKey;");
        var statusOptions = new List<(string, string)> { ("", "Any"), ("Open", "Open (new, being reviewed or will change)") }
            .Concat(GlossaryFeedback.Statuses.Select(x => (x.Value, x.Label))).ToList();
        var subjectOptions = new List<(string, string)> { ("", "Anything") }.Concat(GlossaryFeedback.Subjects.Select(x => (x.Value, x.Many))).ToList();
        var keyOptions = new List<(string, string)> { ("", "Any entry") }
            .Concat(asked.Where(a => subject is null || a.Subject == subject).GroupBy(a => a.EntryKey, StringComparer.OrdinalIgnoreCase)
                .Select(x => (x.Key, $"{NameOf(x.First().Subject, x.Key)} ({x.Sum(a => a.All):#,0})")).OrderBy(x => x.Item2, StringComparer.OrdinalIgnoreCase)).ToList();
        var hidden = string.Concat(Request.Query.Where(kv => kv.Key is "s" or "q" or "tenant").Select(kv => Hidden(kv.Key, kv.Value.ToString())));
        var filters = $"<form class=\"admin\" method=\"get\" action=\"{E(Request.Path)}\">{Hidden("tab", "items")}{hidden}" +
                      Select("status", "Where it stands", statusOptions, status ?? "", tipBeside: true) +
                      Select("subject", "About", subjectOptions, subject ?? "", tipBeside: true) +
                      Select("key", "Entry", keyOptions, key ?? "", tipBeside: true) +
                      "<button type=\"submit\" class=\"btn\">Show</button></form>";
        var most = asked.Where(a => a.Open > 0).OrderByDescending(a => a.Open).ThenBy(a => NameOf(a.Subject, a.EntryKey), StringComparer.OrdinalIgnoreCase).Take(10).ToList();
        var mostLine = most.Count == 0 ? "<p class=\"sub\">Nothing in the glossary has an open question or suggestion.</p>"
            : "<p class=\"sub\">Open, by entry: " + string.Join(" · ", most.Select(a => $"<a href=\"{E(ItemsHref("Open", a.Subject, a.EntryKey))}\">{E(NameOf(a.Subject, a.EntryKey))}</a> {a.Open:#,0}")) + "</p>";
        Panels.Add(new("Questions and suggestions", new HtmlString(filters + mostLine +
            pg.Controls(Request, new Dictionary<string, string> { ["new"] = "Newest", ["old"] = "Oldest", ["status"] = "Where it stands", ["entry"] = "Entry" }).Value + t.Render().Value),
            "Newest first. Readers send these from an entry in Terms on this page, or on the Glossary page. Set where each stands and write a reply: the person sees both on the Glossary page, under Your questions and suggestions.",
            "full", CsvOf("items")) { Id = "items" });
    }

    /// <summary>Column headings that are this page's own words, not glossary terms, even where one reads like a term.</summary>
    static Dictionary<string, string> Headings(IEnumerable<string> headings) => headings.ToDictionary(h => h, _ => Glossary.None);

    static string StatusTip(string status) => status switch
    {
        "New" => "Sent, and not read yet. Opens the list of them.",
        "Reviewing" => "You are looking at them. The person sees Being reviewed.",
        "WillChange" => "The glossary will change: the new wording comes in a later release.",
        "Answered" => "Answered with a reply, and nothing to change.",
        "Declined" => "The definition stays as it is; the reply says why.",
        "Done" => "The definition was changed, in the release named.",
        _ => "",
    };

    /// <summary>The form that answers one item, folded under one line: where it stands, the reply and the release.</summary>
    string ReviewForm(GlossaryNote r)
    {
        var keep = string.Join("&", Request.Query.Where(kv => kv.Key is not ("handler" or "tab" or "tenant")).Select(kv => $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value.ToString())}"));
        var body = Hidden("id", r.FeedbackId) + Hidden(PanelLinks.Field, "items") +
                   Select("status", "Where it stands", GlossaryFeedback.Statuses.Select(x => (x.Value, x.Label)), r.Status, tipBeside: true) +
                   $"<label class=\"wide\">{LabelWithTip("reply", "Reply")}<textarea name=\"reply\" rows=\"4\" cols=\"40\" maxlength=\"{GlossaryFeedback.ReplyMax}\">{E(r.Reply)}</textarea></label>" +
                   $"<label>{LabelWithTip("release", "Changed in release")}<input type=\"text\" name=\"release\" value=\"{E(r.ChangedInRelease)}\" size=\"10\" maxlength=\"{GlossaryFeedback.ReleaseMax}\" placeholder=\"4.0.1\"/></label>" +
                   Button("Save");
        return $"<details class=\"kwhy\"><summary>{(r.Reply is null ? "Answer" : "Change")}</summary>{Form("review", body, keep.Length == 0 ? null : keep)}</details>";
    }

    /// <summary>
    /// An answer to one item: where it stands, the reply the person reads (needed for Answered and Kept as it is, which
    /// they would otherwise read without a reason) and the release a definition changed in. Audited with what was sent.
    /// </summary>
    public Task<IActionResult> OnPostReviewAsync(int id, string? status, string? reply, string? release) => AdminChangeAsync(async () =>
    {
        if (GlossaryFeedback.Status(status) is not { } st) throw new ArgumentException("choose where it stands.");
        var text = string.IsNullOrWhiteSpace(reply) ? null : reply.Replace("\r\n", "\n").Trim();
        if (text is { Length: > GlossaryFeedback.ReplyMax }) throw new ArgumentException($"keep the reply to {GlossaryFeedback.ReplyMax:#,0} characters; this is {text.Length:#,0}.");
        if (text is null && st is "Answered" or "Declined") throw new ArgumentException($"{GlossaryFeedback.StatusLabel(st)} needs a reply: the person reads it on the Glossary page.");
        if (GlossaryFeedback.CheckRelease(release, out var rel) is { } bad) throw new ArgumentException(bad);
        var n = await Db.ExecuteAsync(@"
UPDATE dash.GlossaryFeedback SET Status = @st, Reply = @text, ChangedInRelease = @rel, ReviewedBy = @by, ReviewedUtc = SYSUTCDATETIME()
WHERE FeedbackId = @id;", new { st, text, rel, by = Viewer.Upn ?? Viewer.WindowsName, id });
        if (n == 0) throw new ArgumentException($"there is no question or suggestion number {id}.");
        return $"Number {id}: {GlossaryFeedback.StatusLabel(st)}" + (rel is null ? "" : $", release {rel}") + (text is null ? ", no reply." : ", reply saved.");
    });

    /* ---- Entries by rating ------------------------------------------------------------------------------------------ */

    async Task RatingsAsync()
    {
        var g = Glossary.Current;
        var subject = SubjectAsked();
        var section = subject is null or "Term" ? g.Sections.FirstOrDefault(x => string.Equals(x.Key, Request.Query["section"].ToString(), StringComparison.OrdinalIgnoreCase)) : null;
        var votes = (await Db.QueryAsync<(string Subject, string EntryKey, int Useful, int NotUseful, int Vague)>(@"
SELECT Subject, EntryKey, SUM(CASE WHEN Rating = 'Useful' THEN 1 ELSE 0 END), SUM(CASE WHEN Rating = 'NotUseful' THEN 1 ELSE 0 END), SUM(CASE WHEN Rating = 'Vague' THEN 1 ELSE 0 END)
FROM dash.GlossaryRating GROUP BY Subject, EntryKey;")).ToDictionary(x => GlossaryFeedback.VoteKey(x.Subject, x.EntryKey), StringComparer.OrdinalIgnoreCase);
        var asked = (await Db.QueryAsync<(string Subject, string EntryKey, int Open, int All)>(
            "SELECT Subject, EntryKey, SUM(CASE WHEN Status IN ('New', 'Reviewing', 'WillChange') THEN 1 ELSE 0 END), COUNT(*) FROM dash.GlossaryFeedback GROUP BY Subject, EntryKey;"))
            .ToDictionary(x => GlossaryFeedback.VoteKey(x.Subject, x.EntryKey), StringComparer.OrdinalIgnoreCase);
        var voters = await Db.ScalarAsync<int>("SELECT COUNT(DISTINCT Upn) FROM dash.GlossaryRating;");
        var entries = GlossaryFeedback.All(g);
        var all = entries.Select(e =>
        {
            var id = GlossaryFeedback.VoteKey(e.Subject, e.Key);
            var v = votes.GetValueOrDefault(id);
            var a = asked.GetValueOrDefault(id);
            return new GlossaryFeedback.Score(e, v.Useful, v.NotUseful, v.Vague, a.Open, a.All);
        }).ToList();

        var rated = all.Where(x => x.Votes > 0).ToList();
        Kpis.Add(new("Entries rated", Num(rated.Count), $"of {entries.Count:#,0} in the glossary", null, null,
            Tip: "Terms, metrics and data sources at least one person has voted on: Useful, Not useful or Vague.", Term: Glossary.None));
        Kpis.Add(new("Votes", Num(rated.Sum(x => x.Votes)), voters == 0 ? "none yet" : $"from {Count(voters, "person", "people")}", null, null,
            Tip: "Every vote now held: one a person an entry. A person who changes their vote has one vote; one who takes it back has none.", Term: Glossary.None));
        var vague = rated.Where(x => x.Vague > 0).OrderByDescending(x => x.Vague).ThenByDescending(x => x.Unclear).ThenBy(x => x.Entry.Name, StringComparer.OrdinalIgnoreCase).Take(3).ToList();
        Kpis.Add(new("Most often called vague", vague.Count == 0 ? "None yet" : vague[0].Entry.Name,
            vague.Count == 0 ? "nothing has a Vague vote" : $"{vague[0].Vague:#,0} of {vague[0].Votes:#,0} votes" + (vague.Count > 1 ? "; then " + string.Join(" and ", vague.Skip(1).Select(x => $"{x.Entry.Name} ({x.Vague:#,0})")) : ""),
            vague.Count == 0 ? null : "warn", vague.Count == 0 ? null : vague[0].Entry.Href,
            Tip: "The entry with the most Vague votes: people found its meaning unclear. Opens it on the Glossary page.", Term: Glossary.None));

        var shown = GlossaryFeedback.WorstFirst(all.Where(x => (subject is null || x.Entry.Subject == subject)
            && (section is null || string.Equals(x.Entry.Group, section.Key, StringComparison.OrdinalIgnoreCase))));
        var tips = new Dictionary<string, string>
        {
            ["Entry"] = "The term, metric or data source. Opens it on the Glossary page.",
            ["About"] = "Whether it is a term, a metric or a data source.",
            ["Section"] = "The glossary section a term is in.",
            ["Useful"] = "Votes saying the meaning was clear.",
            ["Not useful"] = "Votes saying the meaning did not help.",
            ["Vague"] = "Votes saying the meaning was unclear.",
            ["Votes"] = "Every vote on it: Useful, Not useful and Vague.",
            ["Not useful or vague (%)"] = "The share of its votes that are Not useful or Vague. The list is sorted by it, the least clear first.",
            ["Open questions and suggestions"] = "Questions and suggestions about it still waiting: New, Being reviewed or Will change. Opens them.",
            ["All questions and suggestions"] = "Every question and suggestion about it, answered or not. Opens them.",
        };
        string[] headers = ["Entry", "About", "Section", "Useful", "Not useful", "Vague", "Votes", "Not useful or vague (%)", "Open questions and suggestions", "All questions and suggestions"];
        var t = new Table
        {
            Headers = headers, Numeric = new HashSet<int> { 3, 4, 5, 6, 7, 8, 9 }, Tips = tips, Terms = Headings(headers),
            EmptyText = "The glossary has nothing to list here.",
        };
        string SectionName(string? key) => key is null ? "" : g.Sections.FirstOrDefault(x => x.Key == key)?.Name ?? key;
        static int? Share(double? u) => u is { } x ? (int)Math.Round(x * 100) : null;
        foreach (var x in shown)
            t.Rows.Add([new Link(x.Entry.Name, x.Entry.Href), GlossaryFeedback.SubjectLabel(x.Entry.Subject), x.Entry.Subject == "Term" ? SectionName(x.Entry.Group) : null,
                x.Useful, x.NotUseful, x.Vague, x.Votes, Share(x.Unclear),
                x.Open == 0 ? 0 : new Link($"{x.Open:#,0}", ItemsHref("Open", x.Entry.Subject, x.Entry.Key)), x.All == 0 ? 0 : new Link($"{x.All:#,0}", ItemsHref(null, x.Entry.Subject, x.Entry.Key))]);
        var csv = new Table { Headers = ["Subject", "Key", "Entry", "Section", "Useful", "Not useful", "Vague", "Votes", "Not useful or vague (%)", "Open questions and suggestions", "All questions and suggestions"] };
        foreach (var x in shown)
            csv.Rows.Add([GlossaryFeedback.SubjectLabel(x.Entry.Subject), x.Entry.Key, x.Entry.Name, x.Entry.Subject == "Term" ? SectionName(x.Entry.Group) : null,
                x.Useful, x.NotUseful, x.Vague, x.Votes, Share(x.Unclear), x.Open, x.All]);
        CsvTable = csv;

        string Pick(string label, string? subj, string? sect, bool on) =>
            $"<a href=\"{E(Request.Path + "?tab=ratings" + (subj is null ? "" : "&subject=" + subj) + (sect is null ? "" : "&section=" + Uri.EscapeDataString(sect)) + TenantQuery)}\"{(on ? " class=\"on\"" : "")}>{E(label)}</a>";
        var filters = "<p class=\"sub\">Show: " + Pick("Everything", null, null, subject is null && section is null) +
                      string.Concat(GlossaryFeedback.Subjects.Select(x => " · " + Pick(x.Many, x.Value, null, subject == x.Value && section is null))) + "</p>";
        if (subject is null or "Term")
            filters += "<p class=\"sub\">Terms of one section: " + string.Join(" · ", g.Sections.Select(x => Pick(x.Name, "Term", x.Key, section?.Key == x.Key))) + "</p>";
        Panels.Add(new("Entries by rating", new HtmlString(filters + t.Render().Value),
            "Each term, metric and data source with its votes, the least clear first: the largest share of Not useful and Vague votes, then the most such votes. Votes are counts: who voted is never shown. A definition people find unclear is rewritten in the glossary's files and comes with a release.",
            "full", CsvOf("ratings")) { Id = "ratings" });
    }
}
