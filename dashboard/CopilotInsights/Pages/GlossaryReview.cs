using System.Text;
using System.Text.Json;
using CopilotInsights.Infrastructure;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc;

namespace CopilotInsights.Pages;

/// <summary>
/// The glossary's review, for Glossary managers (the Center of Excellence; full administrators too). Nobody changes a
/// definition in the dashboard: the definitions are the product's, and change only in a release, with the reports that
/// use them, so the two cannot disagree. Here a Glossary manager reads what readers asked, suggested and voted
/// (<see cref="GlossaryFeedback"/>), answers or rejects each question and suggestion, proposes a new wording for a field of
/// a term, metric or data source, and approves or rejects proposals. The approved changes are listed for the next
/// release: as a CSV, a printed page, and a file for Claude Code (tools/dev/glossary/apply_changes.py applies it to the
/// glossary's files); those a release carried are marked done in it. Every action is audited with what was sent. Votes
/// are counts: who voted is never shown.
/// </summary>
public sealed class GlossaryReviewModel(PageServices s) : InsightsPage(s)
{
    public const string Address = "/glossary-review";

    public override string Title => "Glossary review";
    public override string Persona => "Help";
    public override bool UsesFilters => false;
    public override bool OpenToAdmins => true;
    /* A Glossary manager need not be one the dashboard admits to its reports: this page shows no usage data. */
    protected override bool AdmitsOwnWay => true;
    public override string Intro => "What readers asked, suggested and voted about the glossary's terms, metrics and data sources. Answer or reject each question and suggestion, propose a new wording, approve or reject proposals, and download the approved changes for the next release. Nobody changes a definition here: an approved change is made in the product, in a release.";

    public static readonly IReadOnlyList<PageTab> Parts =
        [new("items", "Questions and suggestions"), new("proposals", "Proposed changes"), new("approved", "Approved changes"), new("ratings", "Entries by rating")];
    public override IReadOnlyList<PageTab> Tabs => Parts;

    /// <summary>What someone without the role is told.</summary>
    public const string ForManagers = "This page is for Glossary managers. An administrator can grant the Glossary manager role in Admin › Access.";

    protected override Task<string?> RefusalAsync() => Task.FromResult(Viewer.ManagesGlossary ? null : ForManagers);

    static readonly string[] Needed = ["dash.GlossaryFeedback", "dash.GlossaryRating", "dash.GlossaryProposal"];

    async Task<bool> TablesAsync() =>
        await Db.ScalarAsync<int>("SELECT CASE WHEN OBJECT_ID(N'dash.GlossaryFeedback', N'U') IS NULL OR OBJECT_ID(N'dash.GlossaryRating', N'U') IS NULL OR OBJECT_ID(N'dash.GlossaryProposal', N'U') IS NULL OR COL_LENGTH(N'dash.GlossaryFeedback', N'ProposalId') IS NULL THEN 0 ELSE 1 END;") == 1;

    protected override async Task BuildAsync()
    {
        Stale = null;   // no figures from the pipeline here
        ShowDone();
        /* Read as they are now: readers and managers write these tables all day, and a write to them does not clear the
           cached reports (DataStamp), so a kept copy would hide a new question or proposal until the cache expired. */
        using var fresh = QueryCache.Off();
        if (!await TablesAsync())
        {
            Panels.Add(new("Not set up", new HtmlString($"<p>{E(await NotSetUpAsync("The glossary's review cannot be kept here yet", "4.0.0", Needed))}</p>")));
            return;
        }
        if (OnTab("items")) await ItemsAsync();
        if (OnTab("proposals")) await ProposalsAsync();
        if (OnTab("approved")) await ApprovedAsync();
        if (OnTab("ratings")) await RatingsAsync();
    }

    /* ---- shared ----------------------------------------------------------------------------------------------------- */

    /// <summary>The address of this page's own list as a CSV: the tab named, so the file is that tab's list.</summary>
    string CsvOf(string tab)
    {
        var q = Request.Query.Where(kv => kv.Key is not ("p" or "handler" or "tab")).Select(kv => $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value.ToString())}");
        return Request.Path + "?" + string.Join("&", q.Append("tab=" + tab).Append("handler=csv"));
    }

    string ItemsHref(string? status = null, string? subject = null, string? key = null) =>
        Request.Path + "?tab=items" + (status is null ? "" : "&status=" + Uri.EscapeDataString(status)) +
        (subject is null ? "" : "&subject=" + Uri.EscapeDataString(subject)) + (key is null ? "" : "&key=" + Uri.EscapeDataString(key)) + TenantQuery;

    string ProposalHref(int id) => Request.Path + "?tab=proposals&status=all" + TenantQuery + "#change-" + id;

    /// <summary>An entry's name, the stored key where the glossary no longer has it.</summary>
    static string NameOf(string subject, string key) => GlossaryFeedback.Find(subject, key)?.Name ?? key;

    /// <summary>The subject asked for in the address (subject=), or null for all.</summary>
    string? SubjectAsked() => Request.Query["subject"].ToString() is { Length: > 0 } s ? GlossaryFeedback.Subject(s) : null;

    /// <summary>A sign-in as the page shows it: hidden in privacy mode.</summary>
    string? Who(string? upn) => upn is null ? null : PrivacyMode ? "Hidden: privacy mode" : upn;

    /// <summary>Who did it, as kept: the sign-in.</summary>
    string Me => Viewer.Upn ?? Viewer.WindowsName;

    /// <summary>An entry with what it is above its name, linked to it on the Glossary page.</summary>
    static HtmlString EntryCell(string subject, string key)
    {
        var entry = GlossaryFeedback.Find(subject, key);
        return new HtmlString($"<span class=\"muted\">{E(GlossaryFeedback.SubjectLabel(subject))}</span><br/>" +
            (entry is null ? E(key) + " <span class=\"muted\">(no longer in the glossary)</span>" : $"<a href=\"{E(entry.Href)}\">{E(entry.Name)}</a>"));
    }

    /// <summary>A text kept as typed, lines and all.</summary>
    static HtmlString Lines(string? text) => new(E(text).Replace("\n", "<br/>"));

    /// <summary>Column headings that are this page's own words, not glossary terms, even where one reads like a term.</summary>
    static Dictionary<string, string> Headings(IEnumerable<string> headings) => headings.ToDictionary(h => h, _ => Glossary.None);

    /// <summary>A text a Glossary manager wrote, trimmed; null when empty; refused when longer than 2,000 characters.</summary>
    static string? Clean(string? text, string what)
    {
        var t = string.IsNullOrWhiteSpace(text) ? null : text.Replace("\r\n", "\n").Trim();
        if (t is { Length: > GlossaryFeedback.ReplyMax }) throw new ArgumentException($"keep the {what} to {GlossaryFeedback.ReplyMax:#,0} characters; this is {t.Length:#,0}.");
        return t;
    }

    /// <summary>A change only a Glossary manager makes: refused for anyone else (see <see cref="RefusalAsync"/>), audited, in one transaction with its audit row.</summary>
    Task<IActionResult> ManagerChangeAsync(Func<Task<string>> change) => RoleChangeAsync(null, change);

    /// <summary>A folded form under one line of a list.</summary>
    string Fold(string summary, string handler, string body) =>
        $"<details class=\"kwhy\"><summary>{E(summary)}</summary>{Form(handler, body, Keep())}</details>";

    /// <summary>The list's query (its filters, sort and page), so a form comes back to the same list.</summary>
    string? Keep()
    {
        var keep = string.Join("&", Request.Query.Where(kv => kv.Key is not ("handler" or "tab" or "tenant")).Select(kv => $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value.ToString())}"));
        return keep.Length == 0 ? null : keep;
    }

    string TextBox(string name, string label, string? value, int max, int rows = 3, string? placeholder = null) =>
        $"<label class=\"wide\">{LabelWithTip(name, label)}<textarea name=\"{name}\" rows=\"{rows}\" cols=\"40\" maxlength=\"{max}\"{(placeholder is null ? "" : $" placeholder=\"{E(placeholder)}\"")}>{E(value)}</textarea></label>";

    /// <summary>The form that proposes a new wording: what to change, the wording and why. Another Glossary manager approves it.</summary>
    string ProposeBody(GlossaryEntry? entry, string? field, string? text, string? items)
    {
        var g = Glossary.Current;
        var entryBox = entry is null
            ? Select("entry", "Entry", GlossaryFeedback.All(g).Select(e => (GlossaryFeedback.VoteKey(e.Subject, e.Key), $"{GlossaryFeedback.SubjectLabel(e.Subject)}: {e.Name}")), null, tipBeside: true)
            : Hidden("entry", GlossaryFeedback.VoteKey(entry.Subject, entry.Key));
        var fields = entry is null ? GlossaryFeedback.Fields.Select(f => (f.Value, f.Label)) : GlossaryFeedback.FieldsOf(entry.Subject).Select(f => (f, GlossaryFeedback.FieldLabel(f)));
        return entryBox + Select("field", "What to change", fields, field, tipBeside: true) +
               TextBox("text", "New wording", text, GlossaryFeedback.ProposedMax, 4, "Examples: one a line. Status: agreed or proposed.") +
               TextBox("why", "Why", null, GlossaryFeedback.ReplyMax, 2) +
               (items is null ? $"<label>{LabelWithTip("items", "Answers questions and suggestions")}<input type=\"text\" name=\"items\" size=\"14\" placeholder=\"12, 15\"/></label>" : Hidden("items", items)) +
               Button("Propose");
    }

    /* ---- Questions and suggestions ------------------------------------------------------------------------------ */

    async Task ItemsAsync()
    {
        var g = Glossary.Current;
        var status = Request.Query["status"].ToString() is "Open" ? "Open" : GlossaryFeedback.Status(Request.Query["status"]);
        var subject = SubjectAsked();
        var key = Request.Query["key"].ToString() is { Length: > 0 and <= GlossaryFeedback.KeyMax } k ? k : null;
        var counts = (await Db.QueryAsync<(string Status, int N)>("SELECT Status, COUNT(*) FROM dash.GlossaryFeedback GROUP BY Status;")).ToDictionary(x => x.Status, x => x.N);
        var open = GlossaryFeedback.Open.Sum(x => counts.GetValueOrDefault(x));
        Kpis.Add(new("Open", Num(open), "new, proposed or approved", null, ItemsHref("Open"),
            Tip: "Questions and suggestions not settled yet: New (waiting for you), Proposed (a change answers it, not approved yet) and Approved (its change waits for a release). Opens the list of them.", Term: Glossary.None));
        foreach (var (value, label, _) in GlossaryFeedback.Statuses)
            Kpis.Add(new(label, Num(counts.GetValueOrDefault(value)), null, value == "New" && counts.GetValueOrDefault(value) > 0 ? "warn" : null, ItemsHref(value),
                Tip: StatusTip(value), Term: Glossary.None));

        var pg = new Paging(Request, new Dictionary<string, string>
        {
            ["new"] = "f.CreatedUtc DESC, f.FeedbackId DESC", ["old"] = "f.CreatedUtc, f.FeedbackId",
            ["entry"] = "f.Subject, f.EntryKey, f.CreatedUtc DESC, f.FeedbackId DESC",
            ["kind"] = "f.Kind, f.CreatedUtc DESC, f.FeedbackId DESC", ["page"] = "f.PagePath, f.CreatedUtc DESC, f.FeedbackId DESC",
            ["status"] = "CASE f.Status WHEN 'New' THEN 0 WHEN 'Proposed' THEN 1 WHEN 'Approved' THEN 2 WHEN 'Answered' THEN 3 WHEN 'Rejected' THEN 4 ELSE 5 END, f.CreatedUtc DESC, f.FeedbackId DESC",
            ["who"] = PrivacyMode ? "f.CreatedUtc DESC, f.FeedbackId DESC" : "f.Upn, f.CreatedUtc DESC, f.FeedbackId DESC",
        }, "new");
        /* A search finds the words sent, the reply, the page, an entry by its name, and the sender unless privacy mode is on. */
        var named = pg.Search is null ? "[]" : JsonSerializer.Serialize(GlossaryFeedback.All(g).Where(e => e.Name.Contains(pg.Search, StringComparison.OrdinalIgnoreCase)).Select(e => GlossaryFeedback.VoteKey(e.Subject, e.Key)));
        var rows = await Db.QueryAsync<GlossaryNote>($@"
SELECT f.FeedbackId, f.Subject, f.EntryKey, f.Kind, f.Text, f.PagePath, f.Upn, f.CreatedUtc, f.Status, f.Reply, f.ReviewedBy, f.ReviewedUtc, f.ChangedInRelease, f.ProposalId, COUNT(*) OVER () AS TotalRows
FROM dash.GlossaryFeedback AS f
WHERE (@status IS NULL OR f.Status = @status OR (@status = 'Open' AND f.Status IN ('New', 'Proposed', 'Approved')))
  AND (@subject IS NULL OR f.Subject = @subject) AND (@key IS NULL OR f.EntryKey = @key)
  AND (@q IS NULL OR CAST(f.FeedbackId AS VARCHAR(12)) = @raw OR f.Text LIKE @q OR f.Reply LIKE @q OR f.PagePath LIKE @q OR f.EntryKey LIKE @q
       OR CONCAT(f.Subject, ':', f.EntryKey) IN (SELECT value FROM OPENJSON(@named)) OR (@names = 1 AND f.Upn LIKE @q))
{pg.OrderAndPage()};", new { status, subject, key, q = pg.Like, raw = pg.Search, named, names = PrivacyMode ? 0 : 1 });
        pg.Total = rows.FirstOrDefault()?.TotalRows ?? 0;

        var tips = new Dictionary<string, string>
        {
            ["Number"] = "The question or suggestion's number, as the audit log and a proposed change name it.",
            ["Sent (UTC)"] = "When it was sent.",
            ["About"] = "The term, metric or data source it is about. Opens it on the Glossary page.",
            ["Kind"] = "What the person sent: a question, a better definition, more explanation or an example.",
            ["What they sent"] = "Their words, as they wrote them.",
            ["Page"] = "The page they were reading when they sent it, which shows where the word confused them.",
            ["Who"] = "The sign-in of the person who sent it, so you can follow up. Hidden while privacy mode is on.",
            ["Status"] = "Where it stands. The person sees it, in the same words, on the Glossary page, with the reply.",
            ["Reply"] = "The answer the person reads on the Glossary page, and who wrote it.",
            ["Review"] = "Answer it, reject it with a reason, or propose a new wording for the entry that answers it.",
        };
        string[] headers = ["Number", "Sent (UTC)", "About", "Kind", "What they sent", "Page", "Who", "Status", "Reply", "Review"];
        var t = new Table
        {
            Zone = Zone, Headers = headers, Tips = tips, Terms = Headings(headers.Where(h => h != "Sent (UTC)")), Numeric = new HashSet<int> { 0 },
            EmptyText = status is null && subject is null && key is null && pg.Search is null ? "Nobody has sent a question or a suggestion yet." : "Nothing matches these filters.",
            Server = new(pg, Request, [null, "new", "entry", "kind", null, "page", "who", "status", null, null], new HashSet<int> { 1 }),
        };
        var csv = new Table { Zone = Zone, Headers = ["Number", "Sent (UTC)", "Subject", "Key", "About", "Kind", "What they sent", "Page", "Who", "Status", "Reply", "Reviewed by", "Reviewed (UTC)", "Change", "Changed in release"] };
        foreach (var r in rows)
        {
            var entry = GlossaryFeedback.Find(g, r.Subject, r.EntryKey);
            var by = Who(r.ReviewedBy);
            var statusText = new HtmlString(E(GlossaryFeedback.StatusLabel(r.Status)) + (r.ChangedInRelease is { } rel ? $" (release {E(rel)})" : "") +
                (r.ProposalId is { } pid ? $"<br/><a href=\"{E(ProposalHref(pid))}\">Change {pid:#,0}</a>" : ""));
            object? reply = r.Reply is null ? null : new HtmlString(Lines(r.Reply).Value + (r.ReviewedUtc is { } at ? $"<br/><span class=\"muted\">{(by is null ? "" : E(by) + ", ")}{E(When(at))}</span>" : ""));
            t.Rows.Add([r.FeedbackId, r.CreatedUtc, EntryCell(r.Subject, r.EntryKey), GlossaryFeedback.KindLabel(r.Kind), Lines(r.Text), r.PagePath is { } p ? new Link(p, p) : null,
                Who(r.Upn), statusText, reply, new HtmlString(ItemActions(r, entry))]);
            csv.Rows.Add([r.FeedbackId, r.CreatedUtc, GlossaryFeedback.SubjectLabel(r.Subject), r.EntryKey, entry?.Name, GlossaryFeedback.KindLabel(r.Kind), r.Text, r.PagePath, Who(r.Upn),
                GlossaryFeedback.StatusLabel(r.Status), r.Reply, by, r.ReviewedUtc, r.ProposalId, r.ChangedInRelease]);
        }
        CsvTable = csv;

        /* The filters: where it stands, what it is about, and the entry, with those asked about most still open listed first. */
        var asked = await Db.QueryAsync<(string Subject, string EntryKey, int Open, int All)>(
            "SELECT Subject, EntryKey, SUM(CASE WHEN Status IN ('New', 'Proposed', 'Approved') THEN 1 ELSE 0 END), COUNT(*) FROM dash.GlossaryFeedback GROUP BY Subject, EntryKey;");
        var statusOptions = new List<(string, string)> { ("", "Any"), ("Open", "Open (new, proposed or approved)") }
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
            "Newest first. Readers send these from an entry in Terms on this page, or on the Glossary page. Answer a question, reject what will not be taken up (the reason is the reply), or propose a new wording that answers it. The person sees where it stands, and the reply, on the Glossary page; they never see a proposal's wording before a release carries it.",
            "full", CsvOf("items")) { Id = "items" });
    }

    static string StatusTip(string status) => status switch
    {
        "New" => "Sent, and not reviewed yet: waiting for you. Opens the list of them.",
        "Proposed" => "A proposed change answers them, not approved yet.",
        "Approved" => "Their change is approved, and waits for a release.",
        "Rejected" => "Not taken up; the reply says why.",
        "Answered" => "Answered with a reply, and nothing to change.",
        "Done" => "Changed in the product, in the release named.",
        _ => "",
    };

    /// <summary>What a Glossary manager may do with one question or suggestion: answer it, reject it, or propose a change that answers it.</summary>
    string ItemActions(GlossaryNote r, GlossaryEntry? entry)
    {
        var sb = new StringBuilder();
        sb.Append(Fold(r.Reply is null ? "Answer" : "Change the reply", "answer",
            Hidden("id", r.FeedbackId) + Hidden(PanelLinks.Field, "items") + TextBox("reply", "Reply", r.Reply, GlossaryFeedback.ReplyMax, 4) + Button("Save the reply")));
        if (r.Status is "New" or "Answered")
            sb.Append(Fold("Reject", "reject", Hidden("id", r.FeedbackId) + Hidden(PanelLinks.Field, "items") + TextBox("reason", "Why it is not taken up", null, GlossaryFeedback.ReplyMax) + Button("Reject")));
        if (entry is not null && r.Status is "New" or "Answered" or "Rejected")
        {
            var field = GlossaryFeedback.FieldFor(entry.Subject, r.Kind);
            var now = GlossaryFeedback.AsText(GlossaryFeedback.Now(Glossary.Current, entry.Subject, entry.Key, field));
            /* Started at what the reader suggested: their definition in place of the text, their example after the others; else the text now, to add to. */
            var text = r.Kind switch { "Definition" => r.Text, "Example" when field == "Examples" => (now + "\n" + r.Text).Trim(), _ => now };
            sb.Append(Fold("Propose a change", "propose", Hidden(PanelLinks.Field, "items") + ProposeBody(entry, field, text, r.FeedbackId.ToString(System.Globalization.CultureInfo.InvariantCulture))));
        }
        return sb.ToString();
    }

    /// <summary>A reply the person reads on the Glossary page. Leaves where it stands as it is, unless it was New or Rejected: then Answered.</summary>
    public Task<IActionResult> OnPostAnswerAsync(int id, string? reply) => ManagerChangeAsync(async () =>
    {
        var text = Clean(reply, "reply") ?? throw new ArgumentException("write the reply: the person reads it on the Glossary page.");
        var n = await Db.ExecuteAsync(@"
UPDATE dash.GlossaryFeedback SET Status = CASE WHEN Status IN ('New', 'Rejected') THEN 'Answered' ELSE Status END,
    Reply = @text, ReviewedBy = @by, ReviewedUtc = SYSUTCDATETIME()
WHERE FeedbackId = @id;", new { text, by = Me, id });
        if (n == 0) throw new ArgumentException($"there is no question or suggestion number {id}.");
        return $"Question or suggestion {id}: reply saved.";
    });

    /// <summary>A question or suggestion not taken up, with the reason the person reads. Not one a change answers: that change is approved or rejected instead.</summary>
    public Task<IActionResult> OnPostRejectAsync(int id, string? reason) => ManagerChangeAsync(async () =>
    {
        var text = Clean(reason, "reason") ?? throw new ArgumentException("say why it is not taken up: the person reads it on the Glossary page.");
        var was = await Db.ScalarAsync<string?>("SELECT Status FROM dash.GlossaryFeedback WITH (UPDLOCK) WHERE FeedbackId = @id;", new { id })
                  ?? throw new ArgumentException($"there is no question or suggestion number {id}.");
        if (was is not ("New" or "Answered")) throw new ArgumentException($"number {id} is {GlossaryFeedback.StatusLabel(was)}: a change answers it, so approve or reject that change instead.");
        await Db.ExecuteAsync("UPDATE dash.GlossaryFeedback SET Status = 'Rejected', Reply = @text, ReviewedBy = @by, ReviewedUtc = SYSUTCDATETIME() WHERE FeedbackId = @id AND Status IN ('New', 'Answered');", new { text, by = Me, id });
        return $"Question or suggestion {id}: rejected.";
    });

    /* ---- Proposed changes --------------------------------------------------------------------------------------------- */

    async Task ProposalsAsync()
    {
        var status = Request.Query["status"].ToString() is "all" ? null : GlossaryFeedback.ProposalStatus(Request.Query["status"]) ?? "Proposed";
        var counts = (await Db.QueryAsync<(string Status, int N)>("SELECT Status, COUNT(*) FROM dash.GlossaryProposal GROUP BY Status;")).ToDictionary(x => x.Status, x => x.N);
        string Href(string? st) => Request.Path + "?tab=" + (st == "Approved" ? "approved" : "proposals&status=" + (st ?? "all")) + TenantQuery;
        foreach (var (value, label, means) in GlossaryFeedback.ProposalStatuses)
            Kpis.Add(new(label, Num(counts.GetValueOrDefault(value)), null, value == "Proposed" && counts.GetValueOrDefault(value) > 0 ? "warn" : null, Href(value), Tip: means, Term: Glossary.None));

        var rows = await Db.QueryAsync<GlossaryProposal>(@"
SELECT TOP (500) ProposalId, Subject, EntryKey, Field, Proposed, NowText, Why, Status, ProposedBy, ProposedUtc, DecidedBy, DecidedUtc, Reason, DoneInRelease, DoneBy, DoneUtc
FROM dash.GlossaryProposal WHERE @status IS NULL OR Status = @status ORDER BY ProposedUtc DESC, ProposalId DESC;", new { status });
        var answers = (await Db.QueryAsync<(int ProposalId, int FeedbackId)>("SELECT ProposalId, FeedbackId FROM dash.GlossaryFeedback WHERE ProposalId IS NOT NULL;"))
            .ToLookup(x => x.ProposalId, x => x.FeedbackId);
        var tips = new Dictionary<string, string>
        {
            ["Number"] = "The change's number: the approved changes and the file for Claude name it, and a release is marked done by it.",
            ["Entry"] = "The term, metric or data source it changes. Opens it on the Glossary page.",
            ["What to change"] = "The field of the entry the new wording is for.",
            ["Now"] = "What the product says now. Where it changed since the proposal, the proposal's own copy is under it.",
            ["New wording"] = "The wording proposed.",
            ["Why"] = "Why it should change.",
            ["Answers"] = "The readers' questions and suggestions it answers. Opens each.",
            ["Proposed by"] = "Who proposed it, and when. Hidden while privacy mode is on.",
            ["Status"] = "Proposed (waiting), Approved (listed under Approved changes), Rejected (with the reason) or Done (in the release named), with who decided.",
            ["Decide"] = "Approve it, or reject it with a reason. An approved change can still be rejected until a release carries it.",
        };
        string[] headers = ["Number", "Entry", "What to change", "Now", "New wording", "Why", "Answers", "Proposed by", "Status", "Decide"];
        var t = new Table
        {
            Headers = headers, Tips = tips, Terms = Headings(headers), Numeric = new HashSet<int> { 0 },
            EmptyText = status == "Proposed" ? "No proposed change waits for a decision." : "No change matches.",
        };
        var csv = new Table { Zone = Zone, Headers = ["Number", "Subject", "Key", "Entry", "Field", "Now", "Proposed", "Why", "Answers", "Proposed by", "Proposed (UTC)", "Status", "Decided by", "Decided (UTC)", "Reason", "Done in release"] };
        var g = Glossary.Current;
        foreach (var r in rows)
        {
            var now = GlossaryFeedback.AsText(GlossaryFeedback.Now(g, r.Subject, r.EntryKey, r.Field));
            var nowCell = new HtmlString(Lines(now).Value + (r.NowText is { } was && !GlossaryFeedback.Same(was, now) && r.Status is "Proposed" or "Approved"
                ? $"<br/><span class=\"muted\">When proposed it said: {Lines(was).Value}</span>" : ""));
            var ids = answers[r.ProposalId].Order().ToList();
            var stand = new HtmlString($"<span id=\"change-{r.ProposalId}\">{E(GlossaryFeedback.ProposalStatusLabel(r.Status))}</span>" +
                (r.DoneInRelease is { } rel ? $" in release {E(rel)}" : "") +
                (r.DecidedBy is { } d ? $"<br/><span class=\"muted\">{E(r.Status is "Rejected" ? "Rejected" : "Approved")} by {E(Who(d))}{(r.DecidedUtc is { } at ? ", " + E(When(at)) : "")}</span>" : "") +
                (r.Reason is { } why ? $"<br/>{Lines(why).Value}" : ""));
            t.Rows.Add([r.ProposalId, EntryCell(r.Subject, r.EntryKey), GlossaryFeedback.FieldLabel(r.Field), nowCell, Lines(r.Proposed), Lines(r.Why),
                ids.Count == 0 ? null : new HtmlString(string.Join(", ", ids.Select(i => $"<a href=\"{E(Request.Path + "?tab=items&q=" + i + TenantQuery)}\">{i:#,0}</a>"))),
                new HtmlString(E(Who(r.ProposedBy)) + $"<br/><span class=\"muted\">{E(When(r.ProposedUtc))}</span>"), stand, new HtmlString(Decide(r))]);
            csv.Rows.Add([r.ProposalId, GlossaryFeedback.SubjectLabel(r.Subject), r.EntryKey, NameOf(r.Subject, r.EntryKey), GlossaryFeedback.FieldLabel(r.Field), now, r.Proposed, r.Why,
                string.Join(" ", ids), Who(r.ProposedBy), r.ProposedUtc, GlossaryFeedback.ProposalStatusLabel(r.Status), Who(r.DecidedBy), r.DecidedUtc, r.Reason, r.DoneInRelease]);
        }
        CsvTable = csv;

        string Pick(string label, string? st) => $"<a href=\"{E(Request.Path + "?tab=proposals&status=" + (st ?? "all") + TenantQuery)}\"{(status == st ? " class=\"on\"" : "")}>{E(label)}</a>";
        var filters = "<p class=\"sub\">Show: " + string.Join(" · ", GlossaryFeedback.ProposalStatuses.Select(x => Pick(x.Label, x.Value)).Append(Pick("Every change", null))) + "</p>";
        Panels.Add(new("Proposed changes", new HtmlString(filters + t.Render().Value),
            "Newest first. A new wording for one field of an entry, proposed by a Glossary manager, or taken from a reader's suggestion. Approve it to list it under Approved changes for the next release, or reject it with a reason; the questions and suggestions it answers follow it (rejected, they are New again).",
            "full", CsvOf("proposals")) { Id = "proposals" });
        Panels.Add(new("Propose a change", new HtmlString(Form("propose", Hidden(PanelLinks.Field, "propose") + ProposeBody(null, null, null, null))),
            "A new wording for any term, metric or data source, whether or not a reader asked. It waits here until another Glossary manager approves it.") { Id = "propose" });
    }

    /// <summary>Approve or reject one proposed change; an approved one can still be rejected until a release carries it.</summary>
    string Decide(GlossaryProposal r)
    {
        var sb = new StringBuilder();
        if (r.Status == "Proposed")
            sb.Append(Fold("Approve", "approve", Hidden("id", r.ProposalId) + Hidden(PanelLinks.Field, "proposals") + TextBox("note", "Note (if any)", null, GlossaryFeedback.ReplyMax, 2) + Button("Approve")));
        if (r.Status is "Proposed" or "Approved")
            sb.Append(Fold("Reject", "decline", Hidden("id", r.ProposalId) + Hidden(PanelLinks.Field, "proposals") + TextBox("reason", "Why it is rejected", null, GlossaryFeedback.ReplyMax, 2) + Button("Reject")));
        return sb.ToString();
    }

    /// <summary>
    /// A new wording for one field of an entry: checked (<see cref="GlossaryFeedback.CheckProposal"/>), saved as Proposed
    /// for another Glossary manager to approve, and named by the questions and suggestions it answers, which are then
    /// Proposed.
    /// </summary>
    public Task<IActionResult> OnPostProposeAsync(string? entry, string? field, string? text, string? why, string? items) => ManagerChangeAsync(async () =>
    {
        var g = Glossary.Current;
        if (GlossaryFeedback.CheckProposal(g, entry, field, text, why, out var c) is { } bad) throw new ArgumentException(bad);
        IReadOnlyList<int> ids = [];
        if (!string.IsNullOrWhiteSpace(items) && GlossaryFeedback.ParseIds(items, out ids) is { } badIds) throw new ArgumentException(badIds.Replace("change's number", "question or suggestion's number"));
        var found = ids.Count == 0 ? [] : await Db.QueryAsync<GlossaryNote>("SELECT FeedbackId, Subject, EntryKey, Status FROM dash.GlossaryFeedback WITH (UPDLOCK) WHERE FeedbackId IN (SELECT CAST(value AS INT) FROM OPENJSON(@ids));",
            new { ids = JsonSerializer.Serialize(ids) });
        foreach (var id in ids)
        {
            var n = found.FirstOrDefault(x => x.FeedbackId == id) ?? throw new ArgumentException($"there is no question or suggestion number {id}.");
            if (n.Subject != c.Entry.Subject || !string.Equals(n.EntryKey, c.Entry.Key, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"question or suggestion {id} is about {NameOf(n.Subject, n.EntryKey)}, not {c.Entry.Name}.");
            if (n.Status is not ("New" or "Answered" or "Rejected")) throw new ArgumentException($"question or suggestion {id} is {GlossaryFeedback.StatusLabel(n.Status)}: another change answers it.");
        }
        var now = GlossaryFeedback.AsText(GlossaryFeedback.Now(g, c.Entry.Subject, c.Entry.Key, c.Field));
        var pid = await Db.ScalarAsync<int>(@"
INSERT INTO dash.GlossaryProposal (Subject, EntryKey, Field, Proposed, NowText, Why, Status, ProposedBy)
OUTPUT inserted.ProposalId
VALUES (@subject, @key, @field, @text, @now, @why, 'Proposed', @by);",
            new { subject = c.Entry.Subject, key = c.Entry.Key, field = c.Field, text = c.Text, now, why = c.Why, by = Me });
        if (ids.Count > 0)
            await Db.ExecuteAsync(@"
UPDATE dash.GlossaryFeedback SET ProposalId = @pid, Status = 'Proposed', ReviewedBy = @by, ReviewedUtc = SYSUTCDATETIME()
WHERE FeedbackId IN (SELECT CAST(value AS INT) FROM OPENJSON(@ids)) AND Status IN ('New', 'Answered', 'Rejected');", new { pid, by = Me, ids = JsonSerializer.Serialize(ids) });
        return $"Change {pid} proposed, for another Glossary manager to approve: {GlossaryFeedback.FieldLabel(c.Field).ToLowerInvariant()} of {GlossaryFeedback.SubjectLabel(c.Entry.Subject).ToLowerInvariant()} {c.Entry.Name}" +
               (ids.Count == 0 ? "." : $", answering {string.Join(", ", ids)}.");
    });

    /// <summary>
    /// A proposed change approved by a Glossary manager other than the one who proposed it: listed under Approved changes,
    /// with the questions and suggestions it answers.
    /// </summary>
    public Task<IActionResult> OnPostApproveAsync(int id, string? note) => ManagerChangeAsync(async () =>
    {
        var text = Clean(note, "note");
        var p = (await Db.QueryAsync<GlossaryProposal>("SELECT ProposalId, Subject, EntryKey, Field, Proposed, Status, ProposedBy FROM dash.GlossaryProposal WITH (UPDLOCK) WHERE ProposalId = @id;", new { id })).FirstOrDefault()
                ?? throw new ArgumentException($"there is no change number {id}.");
        if (p.Status != "Proposed") throw new ArgumentException($"change {id} is {GlossaryFeedback.ProposalStatusLabel(p.Status)}, not waiting for a decision.");
        if (string.Equals(p.ProposedBy, Me, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"you proposed change {id}: another Glossary manager approves it.");
        if (GlossaryFeedback.Same(GlossaryFeedback.Now(Glossary.Current, p.Subject, p.EntryKey, p.Field), GlossaryFeedback.Approved(p.Field, p.Proposed)))
            throw new ArgumentException($"the product already says what change {id} proposes: reject it, saying so.");
        await Db.ExecuteAsync("UPDATE dash.GlossaryProposal SET Status = 'Approved', DecidedBy = @by, DecidedUtc = SYSUTCDATETIME(), Reason = @text WHERE ProposalId = @id AND Status = 'Proposed' AND ProposedBy <> @by;", new { by = Me, text, id });
        var n = await Db.ExecuteAsync("UPDATE dash.GlossaryFeedback SET Status = 'Approved', ReviewedBy = @by, ReviewedUtc = SYSUTCDATETIME() WHERE ProposalId = @id AND Status = 'Proposed';", new { by = Me, id });
        return $"Change {id} approved" + (n == 0 ? "." : $", with the {Count(n, "question or suggestion", "questions and suggestions")} it answers.");
    });

    /// <summary>
    /// A proposed (or approved, not yet released) change rejected, with the reason. The questions and suggestions it
    /// answered are New again, to be answered or proposed for anew.
    /// </summary>
    public Task<IActionResult> OnPostDeclineAsync(int id, string? reason) => ManagerChangeAsync(async () =>
    {
        var text = Clean(reason, "reason") ?? throw new ArgumentException("say why the change is rejected.");
        var was = await Db.ScalarAsync<string?>("SELECT Status FROM dash.GlossaryProposal WITH (UPDLOCK) WHERE ProposalId = @id;", new { id })
                  ?? throw new ArgumentException($"there is no change number {id}.");
        if (was is not ("Proposed" or "Approved")) throw new ArgumentException($"change {id} is {GlossaryFeedback.ProposalStatusLabel(was)} already.");
        await Db.ExecuteAsync("UPDATE dash.GlossaryProposal SET Status = 'Rejected', DecidedBy = @by, DecidedUtc = SYSUTCDATETIME(), Reason = @text WHERE ProposalId = @id;", new { by = Me, text, id });
        var n = await Db.ExecuteAsync("UPDATE dash.GlossaryFeedback SET Status = 'New', ProposalId = NULL, ReviewedBy = @by, ReviewedUtc = SYSUTCDATETIME() WHERE ProposalId = @id AND Status IN ('Proposed', 'Approved');", new { by = Me, id });
        return $"Change {id} rejected" + (n == 0 ? "." : $"; the {Count(n, "question or suggestion", "questions and suggestions")} it answered {(n == 1 ? "is" : "are")} New again.");
    });

    /* ---- Approved changes ------------------------------------------------------------------------------------------- */

    /// <summary>One approved change with what the product says now, what it answers and the entry's votes.</summary>
    sealed record ApprovedChange(GlossaryProposal P, GlossaryEntry? Entry, object? Now, IReadOnlyList<int> Answers, GlossaryFeedback.Votes Votes);

    async Task<IReadOnlyList<ApprovedChange>> ApprovedChangesAsync()
    {
        var g = Glossary.Current;
        var rows = await Db.QueryAsync<GlossaryProposal>(@"
SELECT ProposalId, Subject, EntryKey, Field, Proposed, NowText, Why, Status, ProposedBy, ProposedUtc, DecidedBy, DecidedUtc, Reason
FROM dash.GlossaryProposal WHERE Status = 'Approved' ORDER BY Subject, EntryKey, Field, ProposalId;");
        var answers = (await Db.QueryAsync<(int ProposalId, int FeedbackId)>(
            "SELECT f.ProposalId, f.FeedbackId FROM dash.GlossaryFeedback AS f JOIN dash.GlossaryProposal AS p ON p.ProposalId = f.ProposalId WHERE p.Status = 'Approved';"))
            .ToLookup(x => x.ProposalId, x => x.FeedbackId);
        var votes = (await Db.QueryAsync<(string Subject, string EntryKey, int Useful, int NotUseful, int Vague)>(@"
SELECT r.Subject, r.EntryKey, SUM(CASE WHEN r.Rating = 'Useful' THEN 1 ELSE 0 END), SUM(CASE WHEN r.Rating = 'NotUseful' THEN 1 ELSE 0 END), SUM(CASE WHEN r.Rating = 'Vague' THEN 1 ELSE 0 END)
FROM dash.GlossaryRating AS r WHERE EXISTS (SELECT 1 FROM dash.GlossaryProposal AS p WHERE p.Status = 'Approved' AND p.Subject = r.Subject AND p.EntryKey = r.EntryKey)
GROUP BY r.Subject, r.EntryKey;")).ToDictionary(x => GlossaryFeedback.VoteKey(x.Subject, x.EntryKey), x => new GlossaryFeedback.Votes(x.Useful, x.NotUseful, x.Vague), StringComparer.OrdinalIgnoreCase);
        return [.. rows.Select(p => new ApprovedChange(p, GlossaryFeedback.Find(g, p.Subject, p.EntryKey), GlossaryFeedback.Now(g, p.Subject, p.EntryKey, p.Field),
            [.. answers[p.ProposalId].Order()], votes.GetValueOrDefault(GlossaryFeedback.VoteKey(p.Subject, p.EntryKey)) ?? new(0, 0, 0)))];
    }

    /// <summary>One approved change as the file for Claude carries it.</summary>
    GlossaryFeedback.Change ToChange(ApprovedChange a) => new(a.P.ProposalId, a.P.Subject, a.P.EntryKey, a.P.Field, a.Now, GlossaryFeedback.Approved(a.P.Field, a.P.Proposed),
        a.P.Why, a.Answers, a.Votes, GlossaryFeedback.Who(a.P.ProposedBy, PrivacyMode), GlossaryFeedback.Who(a.P.DecidedBy, PrivacyMode), a.P.DecidedUtc)
        { Ref = GlossaryFeedback.RefOf(Glossary.Current, a.P.Subject, a.P.EntryKey) };

    async Task ApprovedAsync()
    {
        var list = await ApprovedChangesAsync();
        Kpis.Add(new("Approved changes", Num(list.Count), list.Count == 0 ? "none waiting" : "waiting for a release", null, null,
            Tip: "Approved changes no release has carried yet: what the next release takes into the product.", Term: Glossary.None));
        Kpis.Add(new("Entries", Num(list.Select(a => GlossaryFeedback.VoteKey(a.P.Subject, a.P.EntryKey)).Distinct(StringComparer.OrdinalIgnoreCase).Count()), "terms, metrics and data sources", null, null,
            Tip: "How many entries of the glossary the approved changes touch.", Term: Glossary.None));
        Kpis.Add(new("Questions answered", Num(list.Sum(a => a.Answers.Count)), "readers' questions and suggestions", null, null,
            Tip: "The readers' questions and suggestions the approved changes answer. Each is marked Done, with the release, when its change is.", Term: Glossary.None));

        var tips = new Dictionary<string, string>
        {
            ["Number"] = "The change's number: the file for Claude names it, and Mark done takes it.",
            ["Entry"] = "The term, metric or data source it changes. Opens it on the Glossary page.",
            ["What to change"] = "The field of the entry.",
            ["Text now"] = "What the product says now.",
            ["Approved text"] = "The wording approved, which the next release puts in its place.",
            ["Why"] = "Why it should change.",
            ["Answers"] = "The readers' questions and suggestions it answers.",
            ["Votes (useful, not useful, vague)"] = "How readers voted on the entry: Useful, Not useful, Vague.",
            ["Proposed by"] = "Who proposed it. Hidden while privacy mode is on.",
            ["Approved by"] = "Who approved it, and when. Hidden while privacy mode is on.",
        };
        string[] headers = ["Number", "Entry", "What to change", "Text now", "Approved text", "Why", "Answers", "Votes (useful, not useful, vague)", "Proposed by", "Approved by"];
        var t = new Table { Headers = headers, Tips = tips, Terms = Headings(headers), Numeric = new HashSet<int> { 0 }, EmptyText = "No approved change waits for a release." };
        var csv = new Table { Zone = Zone, Headers = ["Number", "Subject", "Key", "Entry", "Field", "Text now", "Approved text", "Why", "Answers", "Useful", "Not useful", "Vague", "Proposed by", "Approved by", "Approved (UTC)"] };
        foreach (var a in list)
        {
            var now = GlossaryFeedback.AsText(a.Now);
            var approved = GlossaryFeedback.AsText(GlossaryFeedback.Approved(a.P.Field, a.P.Proposed));
            t.Rows.Add([a.P.ProposalId, EntryCell(a.P.Subject, a.P.EntryKey), GlossaryFeedback.FieldLabel(a.P.Field), Lines(now), Lines(approved), Lines(a.P.Why),
                a.Answers.Count == 0 ? null : $"{Count(a.Answers.Count, "question or suggestion", "questions and suggestions")}: {string.Join(", ", a.Answers)}",
                $"{a.Votes.Useful:#,0}, {a.Votes.NotUseful:#,0}, {a.Votes.Vague:#,0}", Who(a.P.ProposedBy),
                new HtmlString(E(Who(a.P.DecidedBy)) + (a.P.DecidedUtc is { } at ? $"<br/><span class=\"muted\">{E(When(at))}</span>" : ""))]);
            csv.Rows.Add([a.P.ProposalId, GlossaryFeedback.SubjectLabel(a.P.Subject), a.P.EntryKey, a.Entry?.Name, GlossaryFeedback.FieldLabel(a.P.Field), now, approved, a.P.Why,
                string.Join(" ", a.Answers), a.Votes.Useful, a.Votes.NotUseful, a.Votes.Vague, Who(a.P.ProposedBy), Who(a.P.DecidedBy), a.P.DecidedUtc]);
        }
        CsvTable = csv;
        var claude = Request.Path + "?handler=claude" + TenantQuery;
        var tools = $"<p class=\"gtools\"><a href=\"{E(CsvOf("approved"))}\" download>Download as CSV</a> · <button type=\"button\" class=\"linkish\" data-print>Print</button> · " +
                    $"<a href=\"{E(claude)}\" download>Download for Claude</a></p>";
        Panels.Add(new("Approved changes", new HtmlString(tools + t.Render().Value),
            "Every approved change no release has carried yet, by entry. Take them into the next release: Download for Claude is a file that tells Claude Code, working in the product's repository, to apply them to the glossary's files and to check that every page, the weekly email, Power BI and the guides agree. Then mark done the changes the release carried.",
            "full") { Id = "approved" });
        var ids = string.Join(", ", list.Select(a => a.P.ProposalId));
        Panels.Add(new("Mark done in a release", new HtmlString(Form("done", Hidden(PanelLinks.Field, "done") +
            $"<label class=\"wide\">{LabelWithTip("ids", "Changes the release carried")}<input type=\"text\" name=\"ids\" value=\"{E(ids)}\" size=\"40\"/></label>" +
            $"<label>{LabelWithTip("release", "Release")}<input type=\"text\" name=\"release\" size=\"10\" maxlength=\"{GlossaryFeedback.ReleaseMax}\" placeholder=\"4.0.1\"/></label>" +
            Button("Mark done"))),
            "The numbers of the changes the release carried (those Claude reports as done), and the release. Each becomes Done, and so do the questions and suggestions it answers: their senders see the release on the Glossary page.") { Id = "done" });
    }

    /// <summary>
    /// "Download for Claude": the approved changes as a Markdown file whose fenced json block is the contract
    /// tools/dev/glossary/apply_changes.py reads (<see cref="GlossaryFeedback.ChangesMarkdown"/>). Audited as an export.
    /// </summary>
    public async Task<IActionResult> OnGetClaudeAsync()
    {
        if (!await PrepareAsync()) return Page();
        if (!await TablesAsync()) return NotFound();
        var list = await ApprovedChangesAsync();
        var at = DateTime.UtcNow;
        var md = GlossaryFeedback.ChangesMarkdown(at, InsightsRelease.Version, [.. list.Select(ToChange)]);
        await S.Audit.WriteAsync(Viewer, "Export", Request.Path, AuditScope, $"{list.Count} approved glossary changes for Claude: {string.Join(", ", list.Select(a => a.P.ProposalId))}");
        return File(Encoding.UTF8.GetBytes(md), "text/markdown; charset=utf-8", GlossaryFeedback.ChangesFile(at));
    }

    /// <summary>The approved changes a release carried, by their numbers, marked done in it, with the questions and suggestions they answer.</summary>
    public Task<IActionResult> OnPostDoneAsync(string? ids, string? release) => ManagerChangeAsync(async () =>
    {
        if (GlossaryFeedback.ParseIds(ids, out var list) is { } bad) throw new ArgumentException(bad);
        if (GlossaryFeedback.CheckRelease(release, out var rel) is { } badRelease) throw new ArgumentException(badRelease);
        if (rel is null) throw new ArgumentException("name the release that carried them, such as 4.0.1.");
        var json = JsonSerializer.Serialize(list);
        var found = (await Db.QueryAsync<(int ProposalId, string Status)>("SELECT ProposalId, Status FROM dash.GlossaryProposal WITH (UPDLOCK) WHERE ProposalId IN (SELECT CAST(value AS INT) FROM OPENJSON(@json));", new { json }))
            .ToDictionary(x => x.ProposalId, x => x.Status);
        var wrong = list.Where(i => found.GetValueOrDefault(i) != "Approved").Select(i => found.TryGetValue(i, out var st) ? $"{i} is {GlossaryFeedback.ProposalStatusLabel(st)}" : $"there is no change {i}").ToList();
        if (wrong.Count > 0) throw new ArgumentException("only approved changes are marked done: " + string.Join("; ", wrong) + ".");
        await Db.ExecuteAsync("UPDATE dash.GlossaryProposal SET Status = 'Done', DoneInRelease = @rel, DoneBy = @by, DoneUtc = SYSUTCDATETIME() WHERE ProposalId IN (SELECT CAST(value AS INT) FROM OPENJSON(@json));", new { rel, by = Me, json });
        var n = await Db.ExecuteAsync("UPDATE dash.GlossaryFeedback SET Status = 'Done', ChangedInRelease = @rel, ReviewedBy = @by, ReviewedUtc = SYSUTCDATETIME() WHERE ProposalId IN (SELECT CAST(value AS INT) FROM OPENJSON(@json));", new { rel, by = Me, json });
        return $"{Count(list.Count, "change", "changes")} marked done in release {rel}: {string.Join(", ", list)}" + (n == 0 ? "." : $", with the {Count(n, "question or suggestion", "questions and suggestions")} they answer.");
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
            "SELECT Subject, EntryKey, SUM(CASE WHEN Status IN ('New', 'Proposed', 'Approved') THEN 1 ELSE 0 END), COUNT(*) FROM dash.GlossaryFeedback GROUP BY Subject, EntryKey;"))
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
            ["Open questions and suggestions"] = "Questions and suggestions about it not settled yet: New, Proposed or Approved. Opens them.",
            ["All questions and suggestions"] = "Every question and suggestion about it, settled or not. Opens them.",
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
            "Each term, metric and data source with its votes, the least clear first: the largest share of Not useful and Vague votes, then the most such votes. Votes are counts: who voted is never shown. Propose a new wording for an entry people find unclear on Proposed changes.",
            "full", CsvOf("ratings")) { Id = "ratings" });
    }
}
