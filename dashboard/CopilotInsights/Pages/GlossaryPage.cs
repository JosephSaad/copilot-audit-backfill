using System.Text;
using CopilotInsights.Infrastructure;
using Microsoft.AspNetCore.Html;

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
    public override string Intro => "What each word on the reports means, how each figure is calculated, and where the data comes from, in a line or two with an example. A report's information icons show its own; this page finds any, and prints or downloads a section.";

    public override IReadOnlyList<PageTab> Tabs => [new("terms", "Terms"), new("metrics", "Metrics"), new("sources", "Data sources")];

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
        await ReadFeedbackAsync();
        if (tab == "sources")
        {
            Panels.Add(new("Data sources", new HtmlString(Sources(g, g.Sources, k => Under("Source", k)) + Tools("part=sources")),
                "Where the figures come from: how each source is captured, from which system, how fresh it is and how far back it goes."));
            return;
        }
        var metricsTab = tab == "metrics";
        if (!string.IsNullOrEmpty(section))
        {
            if (g.Sections.FirstOrDefault(x => string.Equals(x.Key, section, StringComparison.OrdinalIgnoreCase)) is not { } sec)
            {
                Response.StatusCode = StatusCodes.Status404NotFound;
                Panels.Add(new("No such section", new HtmlString($"<p>The glossary has no section at this address. <a href=\"{Address}\">See its sections</a>.</p>")));
                return;
            }
            _title = "Glossary: " + sec.Name;
            var body = metricsTab
                ? Metrics(g, g.MetricsIn(sec.Key).ToList(), k => Under("Metric", k)) + Tools("part=metrics&amp;section=" + Uri.EscapeDataString(sec.Key))
                : Terms(g, g.In(sec.Key).ToList(), Under) + Tools("section=" + Uri.EscapeDataString(sec.Key));
            Panels.Add(new(sec.Name, new HtmlString(Crumb(sec.Name, tab) + body), sec.What));
            YourFeedback(g, sec.Key);
            return;
        }
        Panels.Add(new(metricsTab ? "Find a metric" : "Find a term", new HtmlString(Find(q, tab)), metricsTab
            ? "Type the name of a figure you saw on a report. The metric directory says how it is calculated, who is counted, over which days and from which data."
            : "Type a word you saw on a report. The glossary finds the term, and the word it replaced if a report used to say it differently."));
        if (q.Length > 0)
        {
            if (metricsTab)
            {
                var found = g.Metrics.Where(m => m.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || m.Short.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || m.Words.Any(w => w.Contains(q, StringComparison.OrdinalIgnoreCase))).Take(12).ToList();
                Panels.Add(new("Metrics found", new HtmlString(found.Count == 0 ? "<p>No metric has that word. Try a shorter one, or open a section below.</p>" : Metrics(g, found, k => Under("Metric", k)))));
            }
            else
            {
                var found = g.Search(q);
                Panels.Add(new("Terms found", new HtmlString(found.Count == 0 ? "<p>No term has that word. Try a shorter one, or open a section below.</p>" : Terms(g, found, Under))));
            }
        }
        YourFeedback(g, null);
        ReviewPanel();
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

    static string Crumb(string under, string tab) =>
        $"<p class=\"hcrumb\"><a href=\"{Address}{(tab == "terms" ? "" : "?tab=" + tab)}\">Glossary</a> › {E(under)}</p>";

    static string Tools(string query) =>
        $"<p class=\"gtools\"><a href=\"/glossary-terms?format=csv&amp;{query}\" download>Download these terms (CSV)</a> · <button type=\"button\" class=\"linkish\" data-print>Print</button></p>";

    /// <summary>The search box: a form that asks this page, so it works without script.</summary>
    static string Find(string q, string tab) =>
        $"<form method=\"get\" action=\"{Address}\" class=\"helpfind\" role=\"search\">" +
        (tab == "terms" ? "" : $"<input type=\"hidden\" name=\"tab\" value=\"{E(tab)}\" />") +
        $"<label for=\"gl-q\">{(tab == "metrics" ? "Figure" : "Word")}</label>" +
        $"<input type=\"search\" id=\"gl-q\" name=\"q\" value=\"{E(q)}\" maxlength=\"{MaxQuestion}\" placeholder=\"For example: session\" autocomplete=\"off\" />" +
        "<button type=\"submit\" class=\"btn\">Find</button></form>";

    /// <summary>Metrics as the directory shows them: what each shows, how it is calculated, who, which days, which data.</summary>
    internal static string Metrics(Glossary.Catalog g, IReadOnlyList<Metric> metrics, Func<string, string>? under = null)
    {
        var sb = new StringBuilder("<dl class=\"gterms\">");
        foreach (var m in metrics)
        {
            sb.Append($"<dt id=\"metric-{E(m.Key)}\">{E(m.Name)}{(m.Proposed ? " <span class=\"proposed\" title=\"Rests on a term waiting for the business owner's decision: this is today's rule\">Proposed</span>" : "")}</dt>");
            sb.Append($"<dd><p class=\"gshort\">{E(m.Short)}</p>");
            Line(sb, "How it's calculated:", m.Calculation);
            Line(sb, "Who is counted:", m.Counted);
            Line(sb, "Days:", m.Days);
            Line(sb, "Changed by:", m.Setting);
            foreach (var x in m.Examples) Line(sb, "Example:", x);
            var src = m.Sources.Select(k => g.Source(k)).Where(x => x is not null).ToList();
            if (src.Count > 0) sb.Append("<p class=\"gnot\">Data from " + string.Join(", ", src.Select(x => $"<a href=\"{Address}?tab=sources#source-{E(x!.Key)}\">{E(x.Name)}</a>")) + ".</p>");
            var terms = m.Terms.Select(k => g.Get(k)).Where(x => x is not null).ToList();
            if (terms.Count > 0) sb.Append("<p class=\"gnot\">Terms: " + string.Join(", ", terms.Select(x => $"<a href=\"{Address}/{E(x!.Section)}#term-{E(x.Key)}\">{E(x.Name)}</a>")) + ".</p>");
            if (under is not null) sb.Append(under(m.Key));
            sb.Append("</dd>");
        }
        return sb.Append("</dl>").ToString();
    }

    /// <summary>The data sources: how each is captured, from where, how fresh, how far back, and the metrics built from it.</summary>
    internal static string Sources(Glossary.Catalog g, IReadOnlyList<GlossarySource> sources, Func<string, string>? under = null)
    {
        var sb = new StringBuilder("<dl class=\"gterms\">");
        foreach (var d in sources)
        {
            sb.Append($"<dt id=\"source-{E(d.Key)}\">{E(d.Name)}</dt><dd><p class=\"gshort\">{E(d.Short)}</p>");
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
    internal static string Terms(Glossary.Catalog g, IReadOnlyList<Term> terms, Func<Term, string>? under = null)
    {
        var sb = new StringBuilder("<dl class=\"gterms\">");
        foreach (var t in terms)
        {
            sb.Append($"<dt id=\"term-{E(t.Key)}\">{E(t.Name)}{(t.Proposed ? " <span class=\"proposed\" title=\"Waiting for the business owner's decision: this is today's rule\">Proposed</span>" : "")}</dt>");
            sb.Append($"<dd><p class=\"gshort\">{E(t.Short)}</p>");
            if (t.More.Length > 0) sb.Append($"<p>{E(t.More)}</p>");
            if (t.Examples.Count > 0) sb.Append("<ul class=\"gex\">" + string.Concat(t.Examples.Select(x => $"<li><span class=\"gexl\">Example:</span> {E(x)}</li>")) + "</ul>");
            var not = t.NotSameAs.Select(k => g.Get(k)).Where(n => n is not null).ToList();
            if (not.Count > 0)
                sb.Append("<p class=\"gnot\">Not the same as " + string.Join(", ", not.Select(n => $"<a href=\"{Address}/{E(n!.Section)}#term-{E(n.Key)}\">{E(n.Name)}</a>")) + ".</p>");
            if (t.AlsoCalled.Count > 0) sb.Append($"<p class=\"galso\">Reports do not call it {E(string.Join(" or ", t.AlsoCalled.Select(a => "\"" + a + "\"")))}.</p>");
            if (under is not null) sb.Append(under(t));
            sb.Append("</dd>");
        }
        return sb.Append("</dl>").ToString();
    }
}
