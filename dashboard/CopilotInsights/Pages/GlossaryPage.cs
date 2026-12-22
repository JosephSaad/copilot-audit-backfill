using System.Text;
using CopilotInsights.Data;
using CopilotInsights.Infrastructure;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc;

namespace CopilotInsights.Pages;

/// <summary>
/// The glossary: what each word on the reports means, one section at a time, so nobody is handed every term at once.
/// Most readers never open it: a report's information icons show a term's meaning, and its "Terms on this page"
/// lists that report's terms alone. This page is for finding a word, and for printing or downloading a section's
/// terms for someone the figures are given to. It reads no usage data, so anyone who may open a page of the dashboard
/// may read it.
/// </summary>
public sealed class GlossaryModel(PageServices s) : InsightsPage(s)
{
    /// <summary>Where the glossary is.</summary>
    public const string Address = "/glossary";

    /// <summary>The longest search the page reads.</summary>
    public const int MaxQuestion = 60;

    string? _title;
    public override string Title => _title ?? "Glossary";
    public override string Persona => "Help";
    public override bool UsesFilters => false;
    public override bool OpenToAdmins => true;
    protected override bool AdmitsOwnWay => true;
    public override string Intro => "What each word on the reports means, how each figure is calculated, and where the data comes from, in a line or two with an example. Every entry has a number that never changes (T-012, M-210, D-03), and an owner: the team or role that answers for it. A report's information icons show its own; this page finds any, prints or downloads a section, and says how definitions are kept and what changed.";

    public override IReadOnlyList<PageTab> Tabs => [new("terms", "Terms"), new("metrics", "Metrics"), new("sources", "Data sources"), new("processes", "Processes"), new("owners", "Owners"), new("changes", "What changed")];

    /// <summary>The guide the Processes tab shows: docs/REPORTING-DIRECTORY-PROCESS.md, also section 4 of the Word Reporting Directory.</summary>
    public const string ProcessFile = "REPORTING-DIRECTORY-PROCESS.md";

    protected override async Task BuildAsync()
    {
        Stale = null;   // no figures here, so how old the data is says nothing
        var g = Glossary.Current;
        var section = RouteData.Values["section"] as string;
        var q = Request.Query["q"].ToString().Trim();
        if (q.Length > MaxQuestion) q = q[..MaxQuestion];
        var tab = Tab ?? "terms";

        if (g.Terms.Count == 0)
        {
            Panels.Add(new("No glossary", new HtmlString("<p>This dashboard was built without its glossary (docs\\glossary.json). The information icons show each page's own text.</p>")));
            return;
        }
        if (tab == "processes")
        {
            Processes();
            return;
        }
        if (tab == "changes")
        {
            WhatChanged(g);
            return;
        }
        if (tab == "owners")
        {
            await OwnersAsync(g);
            return;
        }
        await ReadFeedbackAsync();
        var metricsTab = tab == "metrics";
        if (metricsTab) await ReadTargetsAsync(g);
        /* A number (T-012, M-210, "metric 210") finds its entry from any tab. */
        var numbered = q.Length > 0 && Glossary.RefAsked(q) is not null;
        if (tab == "sources")
        {
            Panels.Add(new("Find a data source", new HtmlString(Find(q, tab)),
                "Type the name of a data source, or an entry's number such as D-03 or M-210."));
            if (numbered) ByNumber(g, q, tab);
            var shown = q.Length == 0 || numbered ? g.Sources : g.Sources.Where(d => d.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || d.Short.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
            Panels.Add(new("Data sources", new HtmlString(shown.Count == 0 ? "<p>No data source has that word.</p>" : Sources(g, shown, k => Under("Source", k), OwnerOf) + Tools("part=sources")),
                "Where the figures come from: how each source is captured, from which system, how fresh it is and how far back it goes."));
            return;
        }
        if (!string.IsNullOrEmpty(section))
        {
            if (numbered) ByNumber(g, q, tab);
            if (g.Sections.FirstOrDefault(x => string.Equals(x.Key, section, StringComparison.OrdinalIgnoreCase)) is not { } sec)
            {
                Response.StatusCode = StatusCodes.Status404NotFound;
                Panels.Add(new("No such section", new HtmlString($"<p>The glossary has no section at this address. <a href=\"{Address}\">See its sections</a>.</p>")));
                return;
            }
            _title = "Glossary: " + sec.Name;
            var body = metricsTab
                ? Metrics(g, g.MetricsIn(sec.Key).ToList(), k => Under("Metric", k), TargetOf, OwnerOf) + Tools("part=metrics&amp;section=" + Uri.EscapeDataString(sec.Key))
                : Terms(g, g.In(sec.Key).ToList(), Under, OwnerOf) + Tools("section=" + Uri.EscapeDataString(sec.Key));
            Panels.Add(new(sec.Name, new HtmlString(Crumb(sec.Name, tab) + body), sec.What));
            YourFeedback(g, sec.Key);
            return;
        }
        Panels.Add(new(metricsTab ? "Find a metric" : "Find a term", new HtmlString(Find(q, tab)), metricsTab
            ? "Type the name of a figure you saw on a report, or its number such as M-210. The metric directory says how it is calculated, who is counted, over which days and from which data."
            : "Type a word you saw on a report, or a term's number such as T-012. The glossary finds the term, and the word it replaced if a report used to say it differently."));
        if (numbered) ByNumber(g, q, tab);
        if (q.Length > 0 && !numbered)
        {
            if (metricsTab)
            {
                var found = g.Metrics.Where(m => m.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || m.Short.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || m.Words.Any(w => w.Contains(q, StringComparison.OrdinalIgnoreCase))).Take(12).ToList();
                Panels.Add(new("Metrics found", new HtmlString(found.Count == 0 ? "<p>No metric has that word. Try a shorter one, or open a section below.</p>" : Metrics(g, found, k => Under("Metric", k), TargetOf, OwnerOf))));
            }
            else
            {
                var found = g.Search(q);
                Panels.Add(new("Terms found", new HtmlString(found.Count == 0 ? "<p>No term has that word. Try a shorter one, or open a section below.</p>" : Terms(g, found, Under, OwnerOf))));
            }
        }
        YourFeedback(g, null);
        ReviewPanel();
        if (metricsTab) TargetsPanel(g);
        var noun = metricsTab ? "metrics" : "terms";
        Panels.Add(new("Sections", new HtmlString("<ul class=\"gsections\">" + string.Concat(g.Sections
            .Select(x => (x, n: metricsTab ? g.MetricsIn(x.Key).Count() : g.In(x.Key).Count())).Where(x => x.n > 0).Select(x =>
            $"<li><a href=\"{Address}/{E(x.x.Key)}{(metricsTab ? "?tab=metrics" : "")}\"><b>{E(x.x.Name)}</b><span class=\"what\">{E(x.x.What)}</span><span class=\"n\">{x.n:#,0} {noun}</span></a></li>")) + "</ul>"),
            $"Each section's {noun} on one page, to read, print or download for someone you give the figures to."));
    }

    /* ---- What the reader tells the owner (GlossaryFeedback) ---------------------------------------------------- */

    IReadOnlyDictionary<string, string> _votes = new Dictionary<string, string>();
    List<GlossaryNote> _mine = [];
    (string Entry, string Text)? _said;
    (string Entry, string Kind, string Text)? _ask;
    (int New, int Proposed, int Approved)? _review;

    /// <summary>
    /// The reader's own votes and questions, read from the database each time (never kept: an answer shows at once),
    /// and what a form they just sent left for this page: what they are told, and the form to open again.
    /// </summary>
    async Task ReadFeedbackAsync()
    {
        if (Warming || ForEmail) return;
        if (TempData[GlossaryTermsModel.SaidKey] is string said && said.Split('\n', 2) is [var st, var sm]) _said = (st, sm);
        if (TempData[GlossaryTermsModel.AskKey] is string ask && ask.Split('\n', 3) is { Length: >= 2 } a) _ask = (a[0], a[1], a.Length > 2 ? a[2] : "");
        var upn = Viewer.Upn ?? Viewer.WindowsName;
        try
        {
            using (QueryCache.Off())
            {
                _owners = await DirectoryOwners.ReadAsync(Db);
                _votes = await GlossaryFeedback.VotesOfAsync(Db, upn);
                _mine = await GlossaryFeedback.MineAsync(Db, upn);
                /* A Glossary manager is told what waits on the Glossary review. */
                if (Viewer.ManagesGlossary && await Db.ScalarAsync<int?>("SELECT OBJECT_ID(N'dash.GlossaryProposal', N'U');") is not null)
                    _review = (await Db.QueryAsync<(int, int, int)>(@"
SELECT (SELECT COUNT(*) FROM dash.GlossaryFeedback WHERE Status = 'New'), (SELECT COUNT(*) FROM dash.GlossaryProposal WHERE Status = 'Proposed'),
       (SELECT COUNT(*) FROM dash.GlossaryProposal WHERE Status = 'Approved');")).Single();
            }
        }
        catch (Microsoft.Data.SqlClient.SqlException ex)
        {
            /* Before the tables are installed: the entries are shown, and the forms still say where they would go. */
            HttpContext.RequestServices.GetRequiredService<ILogger<GlossaryModel>>().LogWarning(ex, "The glossary feedback could not be read.");
        }
    }

    /// <summary>
    /// For a Glossary manager (and a full administrator): the way to the Glossary review, with what waits there. Nobody
    /// changes a definition in the dashboard; there they answer readers, propose and approve changes for a release.
    /// </summary>
    void ReviewPanel()
    {
        if (!Viewer.ManagesGlossary || ForEmail) return;
        var (n, p, a) = _review ?? (0, 0, 0);
        var waiting = _review is null ? "" : $" Waiting: {Count(n, "new question or suggestion", "new questions and suggestions")}, {Count(p, "proposed change", "proposed changes")} to decide, {Count(a, "approved change", "approved changes")} for the next release.";
        Panels.Add(new("Glossary review", new HtmlString($"<p><a href=\"{GlossaryReviewModel.Address}\">Open the Glossary review</a>.{E(waiting)}</p>"),
            "For Glossary managers: answer readers' questions and suggestions, propose and approve new wording, and download the approved changes for the next release.") { Id = "glossary-review" });
    }

    /// <summary>Under a term: see <see cref="Under(string, string)"/>.</summary>
    string Under(Term t) => Under("Term", t.Key);

    /// <summary>
    /// Under an entry of the glossary (a term, a metric or a data source): "Was this clear?" with the reader's vote
    /// marked, and the form to ask a question or suggest a change. Plain forms that post and come back to this page at
    /// the entry, so they work without script.
    /// </summary>
    string Under(string subject, string key)
    {
        var id = GlossaryFeedback.VoteKey(subject, key);
        var fields = Hidden("subject", subject) + Hidden("key", key) + Hidden("page", Request.Path.Value);
        var mine = _votes.GetValueOrDefault(id);
        var sb = new StringBuilder($"<div class=\"gfb\">");
        sb.Append($"<form class=\"grate\" method=\"post\" action=\"{E(GlossaryTermsModel.Address + "?handler=rate" + TenantQuery)}\">{Token()}{fields}");
        sb.Append($"<span class=\"gfb-q\">{E(GlossaryFeedback.RateQuestion)}</span>");
        foreach (var (value, label) in GlossaryFeedback.Ratings)
            sb.Append($"<button type=\"submit\" class=\"gfb-r\" name=\"rating\" value=\"{value}\" aria-pressed=\"{(value == mine ? "true" : "false")}\"" +
                      $" title=\"{(value == mine ? "Your vote. Select it again to take it back." : "Vote " + E(label))}\">{E(label)}</button>");
        sb.Append("</form>");
        if (_said is { } said && said.Entry == id) sb.Append($"<p class=\"gsaid\" role=\"status\">{E(said.Text)}</p>");
        var open = _ask is { } a && a.Entry == id;
        var kind = open ? GlossaryFeedback.Kind(_ask!.Value.Kind) ?? "Question" : "Question";
        sb.Append($"<details class=\"gask\"{(open ? " open" : "")}><summary>{E(GlossaryFeedback.AskLink)}</summary>");
        sb.Append($"<form class=\"admin\" method=\"post\" action=\"{E(GlossaryTermsModel.Address + "?handler=ask" + TenantQuery)}\">{Token()}{fields}");
        sb.Append($"<label>{((HtmlString)InfoTip.After("What is it", GlossaryFeedback.KindTip)).Value}<select name=\"kind\">" +
                  string.Concat(GlossaryFeedback.Kinds.Select(k => $"<option value=\"{k.Value}\"{(k.Value == kind ? " selected" : "")}>{E(k.Offer)}</option>")) + "</select></label>");
        sb.Append($"<label class=\"wide\">{((HtmlString)InfoTip.After("Your words", GlossaryFeedback.TextTip)).Value}<textarea name=\"text\" rows=\"4\" maxlength=\"{GlossaryFeedback.TextMax}\" minlength=\"{GlossaryFeedback.TextMin}\" required>{E(open ? _ask!.Value.Text : "")}</textarea></label>");
        sb.Append("<button type=\"submit\" class=\"btn\">Send</button></form></details></div>");
        return sb.ToString();
    }

    /// <summary>
    /// "Your questions and suggestions": what the reader sent, where each stands and the reply, only when they sent any.
    /// On a section's page, those about its terms. Their own, so it names no one else.
    /// </summary>
    void YourFeedback(Glossary.Catalog g, string? section)
    {
        var mine = _mine.Select(n => (Note: n, Entry: GlossaryFeedback.Find(g, n.Subject, n.EntryKey)))
            .Where(x => section is null || (x.Entry is { Subject: "Term" } e && string.Equals(e.Group, section, StringComparison.OrdinalIgnoreCase))).ToList();
        if (mine.Count == 0) return;
        var t = new Table
        {
            Zone = Zone, Headers = ["About", "What you sent", "Sent (UTC)", "Where it stands", "Reply"], Sortable = false,
            Tips = new Dictionary<string, string>
            {
                ["About"] = "The term, metric or data source you asked about. Opens it.",
                ["What you sent"] = "What kind it was, and your words.",
                ["Where it stands"] = "New: not read yet. Being reviewed: the owner is looking at it. Will change: the new wording comes in a later release. Answered, Kept as it is (the reply says why) or Changed.",
                ["Reply"] = "The glossary owner's answer, once there is one.",
            },
            Terms = new Dictionary<string, string> { ["About"] = Glossary.None, ["Reply"] = Glossary.None },
        };
        foreach (var (n, e) in mine)
        {
            object? name = e is null ? n.EntryKey : new Link(e.Name, e.Href);
            var status = GlossaryFeedback.StatusLabel(n.Status) + (n.Status == "Done" && n.ChangedInRelease is { } r ? $" in release {r}" : "");
            t.Rows.Add([name, new HtmlString($"<b>{E(GlossaryFeedback.KindLabel(n.Kind))}:</b> {E(n.Text)}"), n.CreatedUtc,
                new HtmlString($"<b>{E(status)}</b><br/><span class=\"muted\">{E(GlossaryFeedback.StatusMeans(n.Status))}</span>"), n.Reply]);
        }
        Panels.Add(new("Your questions and suggestions", t.Render(),
            section is null ? "What you sent about the glossary, where each stands, and the answer. Only you see this list." : "What you sent about this section's terms, where each stands, and the answer. Only you see this list.")
            { Id = "your-feedback" });
    }

    /* ---- The CoE Reporting Directory: numbers, history, targets, processes ---------------------------------------- */

    /// <summary>An entry's permanent number, small, before its name.</summary>
    internal static string RefTag(string reference) => reference.Length == 0 ? "" : $"<span class=\"gref\">{E(reference)}</span> ";

    /// <summary>
    /// What changed in an entry: the release that first published it, then each change a release made, with what it
    /// said before, why and who approved it. More than one change folds into a list to open.
    /// </summary>
    internal static string History(string since, IReadOnlyList<EntryChange> changes, bool privacy = false)
    {
        var sb = new StringBuilder("<div class=\"ghist\">");
        sb.Append($"<p>First published in {E(since)}.</p>");
        if (changes.Count == 1) sb.Append(ChangeLine(changes[0], privacy));
        else if (changes.Count > 1)
            sb.Append($"<details><summary>{changes.Count:#,0} changes since</summary>" + string.Concat(changes.OrderByDescending(c => Glossary.ReleaseOrder(c.Release)).Select(c => ChangeLine(c, privacy))) + "</details>");
        return sb.Append("</div>").ToString();
    }

    static string ChangeLine(EntryChange c, bool privacy)
    {
        var by = privacy ? "" : c.ApprovedBy;
        return $"<p>Changed in {E(c.Release)}: {E(Glossary.FieldMeaning(c.Field))} was {E(Quoted(c.Was.Replace("\n", " / ")))}" +
               (c.Why.Length > 0 ? $" Why: {E(c.Why.TrimEnd('.'))}." : "") +
               (by.Length > 0 ? $" Approved by {E(by)}{(Day(c.ApprovedUtc) is { } d ? " on " + E(d) : "")}." : "") + "</p>";
    }

    /// <summary>What a field said, in quotes, ending in a stop inside them.</summary>
    internal static string Quoted(string text)
    {
        text = text.Trim();
        return text.EndsWith('.') || text.EndsWith('?') || text.EndsWith('!') ? $"\"{text}\"" : $"\"{text}.\"";
    }

    static string? Day(string? utc) => DateTime.TryParse(utc, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal, out var d)
        ? d.ToString("d MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture) : null;

    Dictionary<string, string> _targets = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A metric's target line as this page read it, the value included.</summary>
    string? TargetOf(Metric m) => _targets.GetValueOrDefault(m.Key);

    /// <summary>
    /// A target in words: its value where it was read (null: not read, then the setting's default, or none for a
    /// goal), then where administrators set it and what it means.
    /// </summary>
    internal static string TargetText(MetricTarget t, string? value)
    {
        value ??= t.Setting is not null && t.Default is { } d ? d.ToString("#,0.##", System.Globalization.CultureInfo.InvariantCulture) + t.Unit : null;
        return (value ?? "none set yet") + $" ({t.Where}). {t.Text}";
    }

    /// <summary>
    /// The targets' values now: a setting's (dash.Setting, its default where none is saved), and a goal's for the whole
    /// organization (dash.Target, the next due, else the last). Read here, never changed here. Not read: the text alone.
    /// </summary>
    async Task ReadTargetsAsync(Glossary.Catalog g)
    {
        var with = g.Metrics.Where(m => m.Target is not null).ToList();
        if (with.Count == 0 || Warming || ForEmail) return;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        try
        {
            var goals = with.Any(m => m.Target!.Goal is not null) && await Db.ScalarAsync<int?>("SELECT OBJECT_ID(N'dash.Target', N'U');") is not null
                ? (await Db.QueryAsync<(string Metric, decimal TargetValue, DateTime DueDate)>("SELECT Metric, TargetValue, DueDate FROM dash.Target WHERE RootUpn IS NULL;")).ToList()
                : [];
            var today = DateTime.UtcNow.Date;
            foreach (var m in with)
            {
                var t = m.Target!;
                string? value = null;
                if (t.Setting is not null)
                {
                    var saved = await S.Settings.StringAsync(t.Setting);
                    var v = decimal.TryParse(saved, System.Globalization.NumberStyles.Number, inv, out var x) && x > 0 ? x : t.Default;
                    if (v is { } y) value = y.ToString("#,0.##", inv) + t.Unit;
                }
                else if (goals.Where(x => string.Equals(x.Metric, t.Goal, StringComparison.OrdinalIgnoreCase)).OrderBy(x => x.DueDate < today ? 1 : 0).ThenBy(x => x.DueDate < today ? -x.DueDate.Ticks : x.DueDate.Ticks).FirstOrDefault() is { Metric: not null } goal)
                    value = goal.TargetValue.ToString("#,0.##", inv) + t.Unit + " by " + goal.DueDate.ToString("d MMMM yyyy", inv);
                _targets[m.Key] = TargetText(t, value);
            }
        }
        catch (Microsoft.Data.SqlClient.SqlException ex)
        {
            /* The targets could not be read: each says where it is set, without its value. */
            HttpContext.RequestServices.GetRequiredService<ILogger<GlossaryModel>>().LogWarning(ex, "The metrics' targets could not be read.");
        }
    }

    /// <summary>"Metrics with a target": the figures the dashboard already holds to a target, and where it is set. No target is set here.</summary>
    void TargetsPanel(Glossary.Catalog g)
    {
        var with = g.Metrics.Where(m => m.Target is not null).ToList();
        if (with.Count == 0) return;
        Panels.Add(new("Metrics with a target", new HtmlString("<ul class=\"gsections\">" + string.Concat(with.Select(m =>
            $"<li><a href=\"{E(GlossaryFeedback.MetricHref(m))}\"><b>{RefTag(m.Ref)}{E(m.Name)}</b><span class=\"what\">Target: {E(TargetOf(m) ?? TargetText(m.Target!, null))}</span></a></li>")) + "</ul>"),
            "The figures the dashboard already holds to a target: an adoption goal administrators set by a date, or a level a figure is judged against. Administrators change them on the Admin page named; this page only shows them.")
            { Id = "targets" });
    }

    /// <summary>The entries a number names, from any tab (T-012, M-210, "metric 210", D-03), and any retired one with it.</summary>
    void ByNumber(Glossary.Catalog g, string q, string tab)
    {
        var hits = g.ByRef(q);
        var sb = new StringBuilder();
        var terms = hits.Where(h => h.Kind == "term").Select(h => g.Get(h.Key)!).ToList();
        var metrics = hits.Where(h => h.Kind == "metric").Select(h => g.Metric(h.Key)!).ToList();
        var sources = hits.Where(h => h.Kind == "source").Select(h => g.Source(h.Key)!).ToList();
        if (terms.Count > 0) sb.Append(Terms(g, terms, Under, OwnerOf));
        if (metrics.Count > 0) sb.Append(Metrics(g, metrics, k => Under("Metric", k), TargetOf, OwnerOf));
        if (sources.Count > 0) sb.Append(Sources(g, sources, k => Under("Source", k), OwnerOf));
        foreach (var r in g.RetiredByRef(q))
            sb.Append($"<p><b>{E(r.Ref)} {E(r.Name)}</b> was retired in {E(r.Release)}: {E(r.Why.TrimEnd('.'))}. Its number is never given to another entry.</p>");
        if (sb.Length == 0) sb.Append($"<p>No entry has the number {E(q)}. Terms are numbered T-001 to {E(g.Terms.Select(t => t.Ref).Max() ?? "T-001")}, metrics M-001 to {E(g.Metrics.Select(m => m.Ref).Max() ?? "M-001")}, data sources D-01 to {E(g.Sources.Select(d => d.Ref).Max() ?? "D-01")}.</p>");
        Panels.Add(new("Found by its number", new HtmlString(sb.ToString()),
            "Every term, metric and data source keeps its number for good: T for terms, M for metrics, D for data sources. A number is never given to another entry, even after its entry is retired.")
            { Id = "by-number" });
    }

    /// <summary>
    /// Processes: how a definition is asked about, reviewed, approved, changed in a release and shown as changed, in
    /// the words of docs/REPORTING-DIRECTORY-PROCESS.md, which is also section 4 of the Word Reporting Directory.
    /// </summary>
    void Processes()
    {
        var text = Glossary.Embedded("Help." + ProcessFile);
        if (text is null)
        {
            Panels.Add(new("Processes", new HtmlString("<p>This dashboard was built without its process guide (docs\\REPORTING-DIRECTORY-PROCESS.md).</p>")));
            return;
        }
        /* Without the guide's own title: the panel has it. */
        var lines = text.Replace("\r\n", "\n").Split('\n').SkipWhile(l => !l.StartsWith("# ", StringComparison.Ordinal)).Skip(1);
        Panels.Add(new("How definitions, metrics and data sources are kept", new HtmlString("<div class=\"article gprocess\">" + Markdown.Html(lines, shift: 1) + "</div>"),
            "Who does what, step by step: asking, reviewing, approving, changing a definition in a release, and showing that it changed. For the data and analytics team, and for whoever picks this up later.")
            { Id = "processes" });
    }

    /// <summary>What changed: every change a release made to an entry, newest release first, with entries added and retired.</summary>
    void WhatChanged(Glossary.Catalog g)
    {
        var rows = new List<(string Release, string Ref, string Name, string Href, string What, string Was, string Why, string By)>();
        var privacy = PrivacyMode;
        void Add(string reference, string name, string href, string since, IReadOnlyList<EntryChange> changes)
        {
            if (!string.Equals(since, Glossary.FirstRelease, StringComparison.Ordinal)) rows.Add((since, reference, name, href, "Added", "", "", ""));
            foreach (var c in changes)
                rows.Add((c.Release, reference, name, href, Glossary.FieldMeaning(c.Field), c.Was, c.Why, privacy ? "" : c.ApprovedBy + (Day(c.ApprovedUtc) is { } d ? ", " + d : "")));
        }
        foreach (var t in g.Terms) Add(t.Ref, t.Name, GlossaryFeedback.TermHref(t), t.Since, t.Changes);
        foreach (var m in g.Metrics) Add(m.Ref, m.Name, GlossaryFeedback.MetricHref(m), m.Since, m.Changes);
        foreach (var d in g.Sources) Add(d.Ref, d.Name, GlossaryFeedback.SourceHref(d), d.Since, d.Changes);
        foreach (var r in g.Retired) rows.Add((r.Release, r.Ref, r.Name, "", "Retired", "", r.Why, ""));
        if (rows.Count == 0)
        {
            Panels.Add(new("What changed", new HtmlString($"<p>Nothing has changed yet: {E(Glossary.FirstRelease)} is the first published version of the glossary. Every term, metric and data source is as it was first published, and each says so under it.</p>" +
                "<p>When a release changes a definition, the change is listed here under the release, newest first, with what it said before, why it changed and who approved it. The entry shows the same under it.</p>"),
                "Every change a release made to a term, a metric or a data source, by release.") { Id = "what-changed" });
            return;
        }
        string[] headers = ["Number", "Entry", "What changed", "Before", "Why", "Approved by"];
        var tips = new Dictionary<string, string>
        {
            ["Number"] = "The entry's permanent number: T for a term, M for a metric, D for a data source.",
            ["Entry"] = "The term, metric or data source. Opens it, with what it says now.",
            ["What changed"] = "The part of the entry the release changed; Added for a new entry, Retired for one taken out.",
            ["Before"] = "What it said before the release.",
            ["Why"] = "Why it changed, as the Glossary manager who proposed it wrote.",
            ["Approved by"] = "Who approved the change on the Glossary review, and when. Hidden while privacy mode is on.",
        };
        foreach (var release in rows.GroupBy(r => r.Release).OrderByDescending(x => Glossary.ReleaseOrder(x.Key)))
        {
            var t = new Table { Headers = headers, Tips = tips, Terms = headers.ToDictionary(h => h, _ => Glossary.None), Sortable = false };
            foreach (var r in release.OrderBy(r => r.Ref, StringComparer.Ordinal))
                t.Rows.Add([r.Ref, r.Href.Length == 0 ? r.Name : new Link(r.Name, r.Href), r.What, r.Was, r.Why, r.By]);
            Panels.Add(new($"Release {release.Key}", t.Render(), $"{release.Count():#,0} change{(release.Count() == 1 ? "" : "s")} in release {release.Key}.") { Id = "release-" + release.Key });
        }
        Panels.Add(new($"Release {Glossary.FirstRelease}", new HtmlString($"<p>The first published version: every entry not changed since is as it was then.</p>"), null) { Id = "release-first" });
    }

    /* ---- Owners: who answers for each entry (dash.DirectoryOwner) ------------------------------------------------ */

    DirectoryOwners _owners = DirectoryOwners.Empty;

    /// <summary>An entry's owner line, as the entries show it: empty when nobody owns it.</summary>
    string OwnerOf(string reference, string? section) => _owners.Line(Glossary.Current, reference, section);

    /// <summary>Every entry of the directory: its number, name, kind, section and where it opens.</summary>
    static IEnumerable<(string Ref, string Name, string Kind, string? Section, string Href)> Entries(Glossary.Catalog g) =>
        g.Terms.Select(t => (t.Ref, t.Name, "Term", (string?)t.Section, GlossaryFeedback.TermHref(t)))
            .Concat(g.Metrics.Select(m => (m.Ref, m.Name, "Metric", (string?)m.Section, GlossaryFeedback.MetricHref(m))))
            .Concat(g.Sources.Select(d => (d.Ref, d.Name, "Data source", (string?)null, GlossaryFeedback.SourceHref(d))));

    /// <summary>
    /// Owners: who answers for each entry, set for the whole directory, a section, or one entry. Everyone sees who owns
    /// what; a Glossary manager sets and removes owners here. Setting an owner changes no definition.
    /// </summary>
    async Task OwnersAsync(Glossary.Catalog g)
    {
        _title = "Glossary: owners";
        ShowDone();
        var installed = false;
        if (!Warming && !ForEmail)
        {
            try
            {
                using (QueryCache.Off())
                {
                    installed = await Db.ScalarAsync<int?>("SELECT OBJECT_ID(N'dash.DirectoryOwner', N'U');") is not null;
                    if (installed) _owners = await DirectoryOwners.ReadAsync(Db);
                }
            }
            catch (Microsoft.Data.SqlClient.SqlException ex)
            {
                HttpContext.RequestServices.GetRequiredService<ILogger<GlossaryModel>>().LogWarning(ex, "The directory's owners could not be read.");
            }
        }
        if (!installed)
        {
            Panels.Add(new("Owners", new HtmlString($"<p>{E(await NotSetUpAsync("Owners cannot be shown or set yet", "4.1.0", "dash.DirectoryOwner"))}</p>")));
            return;
        }
        var manager = Viewer.ManagesGlossary;
        var entries = Entries(g).ToList();
        var owned = entries.Select(e => (Entry: e, Owner: _owners.Of(e.Ref, e.Section))).ToList();
        var none = owned.Count(x => x.Owner is null);
        Kpis.Add(new("Entries with an owner", $"{owned.Count - none:#,0} of {owned.Count:#,0}", "terms, metrics and data sources", Term: "directory-owner", Metric: Glossary.None));
        Kpis.Add(new("Entries waiting for an owner", Num(none), none == 0 ? "every entry has one" : "listed below, first", none > 0 ? "warn" : null, Term: "directory-owner", Metric: Glossary.None));

        string SectionName(string? key) => key is null ? "" : g.Sections.FirstOrDefault(s => string.Equals(s.Key, key, StringComparison.OrdinalIgnoreCase))?.Name ?? key;
        object? AppliesTo(DirectoryOwner o) => o.Scope switch
        {
            DirectoryOwners.ScopeDirectory => "The whole directory",
            DirectoryOwners.ScopeSection => "Section: " + SectionName(o.KeyName),
            _ => entries.FirstOrDefault(e => string.Equals(e.Ref, o.KeyName, StringComparison.OrdinalIgnoreCase)) is { Ref.Length: > 0 } e ? new Link($"{e.Ref} {e.Name}", e.Href) : o.KeyName,
        };

        /* Who answers for what, as set. */
        string[] headers = manager ? ["Applies to", "Owner", "Contact", "Changed by", "Changed (UTC)", ""] : ["Applies to", "Owner", "Contact", "Changed by", "Changed (UTC)"];
        var set = new Table
        {
            Zone = Zone, Headers = headers, Sortable = false, EmptyText = "No owner is set yet." + (manager ? " Set the whole directory's first, then a section's or an entry's where another team answers for it." : ""),
            Tips = new Dictionary<string, string>
            {
                ["Applies to"] = "The whole directory, one section (its terms and metrics), or one entry. An entry's own owner comes first, then its section's, then the whole directory's.",
                ["Contact"] = "Where to reach the owner: a shared mailbox or a channel.",
                ["Changed by"] = "The Glossary manager who set it. Hidden while privacy mode is on.",
            },
            Terms = new Dictionary<string, string> { ["Applies to"] = Glossary.None, ["Owner"] = "directory-owner", ["Contact"] = Glossary.None, ["Changed by"] = Glossary.None, ["Changed (UTC)"] = Glossary.None },
        };
        foreach (var o in _owners.All)
        {
            object?[] row = [AppliesTo(o), o.Owner, o.Contact, PrivacyMode ? null : o.UpdatedBy, o.UpdatedUtc];
            if (manager)
                row = [.. row, new HtmlString(InlineForm("removeowner", Hidden("scope", o.Scope) + Hidden("key", o.KeyName) + RemoveBox("Remove the owner of " + (AppliesTo(o) is Link l ? l.Text : AppliesTo(o)))))];
            set.Rows.Add(row);
        }
        Panels.Add(new("Who answers for each entry", set.Render(),
            "The team or role that answers for an entry's wording and keeps it current: readers' questions about it go to them. Kept by team or role, not by person, so the directory still holds when people change jobs.")
            { Id = "owners" });

        if (manager)
        {
            var scopes = new List<(string Value, string Label)> { (DirectoryOwners.Whole, "The whole directory") };
            scopes.AddRange(g.Sections.Select(s => ("section:" + s.Key, "Section: " + s.Name)));
            scopes.Add(("entry", "One entry: give its number"));
            Panels.Add(new("Set an owner", new HtmlString(Form("owner",
                Select("scope", "Applies to", scopes, DirectoryOwners.Whole, tipBeside: true) +
                Input("entry", "Entry's number", null, 10, tipBeside: true) +
                Input("owner", "Owner (a team or a role)", null, 30, tipBeside: true) +
                Input("contact", "Contact", null, 30, tipBeside: true) +
                Button("Save the owner"))),
                "Setting an owner again for the same entry, section or the whole directory changes it. The change is recorded in the dashboard's audit log. It changes no definition: definitions change only in a release.")
                { Id = "set-owner" });
        }

        /* Every entry and its owner, those waiting for one first: the list a Glossary manager works through, and the CSV. */
        var all = new Table
        {
            Headers = ["Number", "Entry", "Kind", "Section", "Owner", "Set for"],
            Tips = new Dictionary<string, string>
            {
                ["Number"] = "The entry's permanent number: T for a term, M for a metric, D for a data source.",
                ["Kind"] = "Term (what a word means), Metric (how a figure is worked out) or Data source (where the data comes from).",
                ["Section"] = "The glossary section the entry is in. Data sources have none.",
                ["Set for"] = "Where the owner was set: this entry, its section, or the whole directory. Empty: waiting for an owner.",
            },
            Terms = new Dictionary<string, string> { ["Number"] = Glossary.None, ["Entry"] = Glossary.None, ["Kind"] = Glossary.None, ["Section"] = Glossary.None, ["Owner"] = "directory-owner", ["Set for"] = Glossary.None },
        };
        foreach (var (e, o) in owned.OrderBy(x => x.Owner is null ? 0 : 1).ThenBy(x => x.Entry.Ref, StringComparer.Ordinal))
            all.Rows.Add([e.Ref, new Link(e.Name, e.Href), e.Kind, SectionName(e.Section), o is { } x ? x.Owner.Owner : "Waiting for an owner",
                o is { } y ? y.From switch { DirectoryOwners.ScopeEntry => "This entry", DirectoryOwners.ScopeSection => "Its section", _ => "The whole directory" } : null]);
        CsvTable = all;
        Panels.Add(new("Every entry and its owner", all.Render(),
            "Every term, metric and data source with the team or role that answers for it. Those waiting for an owner come first.", Csv: CsvUrl()) { Id = "every-entry" });
    }

    /// <summary>What a form's "Applies to" and "Entry's number" name: the scope, the key the table keeps, and the words for it.</summary>
    static (string Scope, string Key, string What) OwnerTarget(Glossary.Catalog g, string? scope, string? entry)
    {
        scope = scope?.Trim() ?? "";
        if (scope == DirectoryOwners.Whole) return (DirectoryOwners.ScopeDirectory, DirectoryOwners.Whole, "The whole directory");
        if (scope.StartsWith("section:", StringComparison.Ordinal))
            return g.Sections.FirstOrDefault(s => string.Equals(s.Key, scope["section:".Length..], StringComparison.OrdinalIgnoreCase)) is { } sec
                ? (DirectoryOwners.ScopeSection, sec.Key, $"The {sec.Name} section")
                : throw new ArgumentException("choose one of the sections offered.");
        if (scope != "entry") throw new ArgumentException("choose what the owner applies to: the whole directory, a section, or one entry.");
        var q = entry?.Trim() ?? "";
        if (q.Length == 0) throw new ArgumentException("give the entry's number, such as T-012, M-210 or D-03.");
        if (q.Length > MaxQuestion || Glossary.RefAsked(q) is not { Kind: not null }) throw new ArgumentException("give the entry's number with its letter: T-012 for a term, M-210 for a metric, D-03 for a data source.");
        var hit = g.ByRef(q).FirstOrDefault();
        var found = hit.Kind switch
        {
            "term" => g.Get(hit.Key) is { } t ? (t.Ref, t.Name) : default,
            "metric" => g.Metric(hit.Key) is { } m ? (m.Ref, m.Name) : default,
            "source" => g.Source(hit.Key) is { } d ? (d.Ref, d.Name) : default,
            _ => default((string Ref, string Name)),
        };
        if (found.Ref is null) throw new ArgumentException($"no entry has the number {q}. A retired entry keeps its number but has no owner.");
        return (DirectoryOwners.ScopeEntry, found.Ref, $"{found.Ref} {found.Name}");
    }

    /// <summary>Sets or changes an owner: only a Glossary manager (or a full administrator), audited with what it was before.</summary>
    public Task<IActionResult> OnPostOwnerAsync(string? scope, string? entry, string? owner, string? contact) => RoleChangeAsync(null, async () =>
    {
        if (!Viewer.ManagesGlossary) throw new ArgumentException("only a Glossary manager sets owners.");
        var (s, key, what) = OwnerTarget(Glossary.Current, scope, entry);
        var o = DirectoryOwners.CleanOwner(owner);
        var c = DirectoryOwners.CleanContact(contact);
        var by = AuditLog.Fit(Viewer.Upn ?? Viewer.WindowsName, 256);
        var was = (await Db.QueryAsync<(string Owner, string? Contact)>("SELECT Owner, Contact FROM dash.DirectoryOwner WHERE Scope = @s AND KeyName = @key;", new { s, key })).FirstOrDefault();
        if (was.Owner is not null && was.Owner == o && was.Contact == c) return $"Nothing changed: {what} already has that owner.";
        if (was.Owner is null)
            await Db.ExecuteAsync("INSERT INTO dash.DirectoryOwner (Scope, KeyName, Owner, Contact, UpdatedBy) VALUES (@s, @key, @o, @c, @by);", new { s, key, o, c, by });
        else
            await Db.ExecuteAsync("UPDATE dash.DirectoryOwner SET Owner = @o, Contact = @c, UpdatedBy = @by, UpdatedUtc = SYSUTCDATETIME() WHERE Scope = @s AND KeyName = @key;", new { s, key, o, c, by });
        var contactText = c is null ? "" : $" (contact {c})";
        return was.Owner is null ? $"{what}: owner set to {o}{contactText}." : $"{what}: owner changed from {was.Owner}{(was.Contact is null ? "" : $" (contact {was.Contact})")} to {o}{contactText}.";
    });

    /// <summary>Removes an owner: the entries it covered fall back to their section's, or the whole directory's.</summary>
    public Task<IActionResult> OnPostRemoveOwnerAsync(string? scope, string? key) => RoleChangeAsync(null, async () =>
    {
        if (!Viewer.ManagesGlossary) throw new ArgumentException("only a Glossary manager removes owners.");
        if (scope is not (DirectoryOwners.ScopeDirectory or DirectoryOwners.ScopeSection or DirectoryOwners.ScopeEntry) || string.IsNullOrWhiteSpace(key))
            throw new ArgumentException("choose an owner to remove.");
        var was = (await Db.QueryAsync<string>("SELECT Owner FROM dash.DirectoryOwner WHERE Scope = @scope AND KeyName = @key;", new { scope, key })).FirstOrDefault();
        if (was is null) throw new ArgumentException("that owner is no longer set.");
        await Db.ExecuteAsync("DELETE FROM dash.DirectoryOwner WHERE Scope = @scope AND KeyName = @key;", new { scope, key });
        var what = scope == DirectoryOwners.ScopeDirectory ? "the whole directory" : scope == DirectoryOwners.ScopeSection ? $"the section {key}" : key;
        return $"Removed {was} as the owner of {what}. Its entries now show their section's or the whole directory's owner, where one is set.";
    });

    static string Crumb(string under, string tab) =>
        $"<p class=\"hcrumb\"><a href=\"{Address}{(tab == "terms" ? "" : "?tab=" + tab)}\">Glossary</a> › {E(under)}</p>";

    static string Tools(string query) =>
        $"<p class=\"gtools\"><a href=\"/glossary-terms?format=csv&amp;{query}\" download>Download these terms (CSV)</a> · <button type=\"button\" class=\"linkish\" data-print>Print</button></p>";

    /// <summary>The search box: a form that asks this page, so it works without script.</summary>
    static string Find(string q, string tab) =>
        $"<form method=\"get\" action=\"{Address}\" class=\"helpfind\" role=\"search\">" +
        (tab == "terms" ? "" : $"<input type=\"hidden\" name=\"tab\" value=\"{E(tab)}\" />") +
        $"<label for=\"gl-q\">{(tab == "metrics" ? "Figure" : tab == "sources" ? "Source" : "Word")}</label>" +
        $"<input type=\"search\" id=\"gl-q\" name=\"q\" value=\"{E(q)}\" maxlength=\"{MaxQuestion}\" placeholder=\"{(tab == "metrics" ? "For example: adoption or M-210" : tab == "sources" ? "For example: licenses or D-03" : "For example: session or T-012")}\" autocomplete=\"off\" />" +
        "<button type=\"submit\" class=\"btn\">Find</button></form>";

    /// <summary>Metrics as the directory shows them: what each shows, how it is calculated, who, which days, which data.</summary>
    internal static string Metrics(Glossary.Catalog g, IReadOnlyList<Metric> metrics, Func<string, string>? under = null, Func<Metric, string?>? target = null, Func<string, string?, string>? owner = null)
    {
        var sb = new StringBuilder("<dl class=\"gterms\">");
        foreach (var m in metrics)
        {
            sb.Append($"<dt id=\"metric-{E(m.Key)}\">{RefTag(m.Ref)}{E(m.Name)}{(m.Proposed ? " <span class=\"proposed\" title=\"Rests on a term waiting for the business owner's decision: this is today's rule\">Proposed</span>" : "")}</dt>");
            sb.Append($"<dd><p class=\"gshort\">{E(m.Short)}</p>");
            Line(sb, "How it's calculated:", m.Calculation);
            Line(sb, "Who is counted:", m.Counted);
            Line(sb, "Days:", m.Days);
            Line(sb, "Changed by:", m.Setting);
            if (m.Target is not null) Line(sb, "Target:", target?.Invoke(m) ?? TargetText(m.Target, null));
            foreach (var x in m.Examples) Line(sb, "Example:", x);
            var src = m.Sources.Select(k => g.Source(k)).Where(x => x is not null).ToList();
            if (src.Count > 0) sb.Append("<p class=\"gnot\">Data from " + string.Join(", ", src.Select(x => $"<a href=\"{Address}?tab=sources#source-{E(x!.Key)}\">{E(x.Name)}</a>")) + ".</p>");
            var terms = m.Terms.Select(k => g.Get(k)).Where(x => x is not null).ToList();
            if (terms.Count > 0) sb.Append("<p class=\"gnot\">Terms: " + string.Join(", ", terms.Select(x => $"<a href=\"{Address}/{E(x!.Section)}#term-{E(x.Key)}\">{E(x.Name)}</a>")) + ".</p>");
            if (owner is not null) sb.Append(owner(m.Ref, m.Section));
            sb.Append(History(m.Since, m.Changes));
            if (under is not null) sb.Append(under(m.Key));
            sb.Append("</dd>");
        }
        return sb.Append("</dl>").ToString();
    }

    /// <summary>The data sources: how each is captured, from where, how fresh, how far back, and the metrics built from it.</summary>
    internal static string Sources(Glossary.Catalog g, IReadOnlyList<GlossarySource> sources, Func<string, string>? under = null, Func<string, string?, string>? owner = null)
    {
        var sb = new StringBuilder("<dl class=\"gterms\">");
        foreach (var d in sources)
        {
            sb.Append($"<dt id=\"source-{E(d.Key)}\">{RefTag(d.Ref)}{E(d.Name)}</dt><dd><p class=\"gshort\">{E(d.Short)}</p>");
            Line(sb, "How it is captured:", d.Captured);
            Line(sb, "Comes from:", d.From);
            Line(sb, "How fresh:", d.Refresh);
            Line(sb, "Goes back:", d.History);
            Line(sb, "One record is:", d.Detail);
            Line(sb, "Kept:", d.Kept);
            Line(sb, "What it cannot tell:", d.Limits);
            var used = g.From(d.Key).ToList();
            if (used.Count > 0)
                sb.Append($"<details class=\"gused\"><summary>{used.Count:#,0} metrics use it</summary><p>" + string.Join(", ", used.Select(m =>
                    $"<a href=\"{Address}/{E(m.Section)}?tab=metrics#metric-{E(m.Key)}\">{E(m.Name)}</a>")) + "</p></details>");
            if (owner is not null) sb.Append(owner(d.Ref, null));
            sb.Append(History(d.Since, d.Changes));
            if (under is not null) sb.Append(under(d.Key));
            sb.Append("</dd>");
        }
        return sb.Append("</dl>").ToString();
    }

    static void Line(StringBuilder sb, string label, string? text)
    {
        if (!string.IsNullOrWhiteSpace(text)) sb.Append($"<p><span class=\"gexl\">{E(label)}</span> {E(text)}</p>");
    }

    /// <summary>Terms as the glossary shows them everywhere: the name, the meaning, then the longer text and examples.</summary>
    internal static string Terms(Glossary.Catalog g, IReadOnlyList<Term> terms, Func<Term, string>? under = null, Func<string, string?, string>? owner = null)
    {
        var sb = new StringBuilder("<dl class=\"gterms\">");
        foreach (var t in terms)
        {
            sb.Append($"<dt id=\"term-{E(t.Key)}\">{RefTag(t.Ref)}{E(t.Name)}{(t.Proposed ? " <span class=\"proposed\" title=\"Waiting for the business owner's decision: this is today's rule\">Proposed</span>" : "")}</dt>");
            sb.Append($"<dd><p class=\"gshort\">{E(t.Short)}</p>");
            if (t.More.Length > 0) sb.Append($"<p>{E(t.More)}</p>");
            if (t.Examples.Count > 0) sb.Append("<ul class=\"gex\">" + string.Concat(t.Examples.Select(x => $"<li><span class=\"gexl\">Example:</span> {E(x)}</li>")) + "</ul>");
            var not = t.NotSameAs.Select(k => g.Get(k)).Where(n => n is not null).ToList();
            if (not.Count > 0)
                sb.Append("<p class=\"gnot\">Not the same as " + string.Join(", ", not.Select(n => $"<a href=\"{Address}/{E(n!.Section)}#term-{E(n.Key)}\">{E(n.Name)}</a>")) + ".</p>");
            if (t.AlsoCalled.Count > 0) sb.Append($"<p class=\"galso\">Reports do not call it {E(string.Join(" or ", t.AlsoCalled.Select(a => "\"" + a + "\"")))}.</p>");
            if (owner is not null) sb.Append(owner(t.Ref, t.Section));
            sb.Append(History(t.Since, t.Changes));
            if (under is not null) sb.Append(under(t));
            sb.Append("</dd>");
        }
        return sb.Append("</dl>").ToString();
    }
}
