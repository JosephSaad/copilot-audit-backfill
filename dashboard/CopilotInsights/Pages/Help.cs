using System.Text;
using CopilotInsights.Infrastructure;
using Microsoft.AspNetCore.Html;

namespace CopilotInsights.Pages;

/// <summary>
/// Help: the guides as articles (<see cref="HelpLibrary"/>), found by a search or from their list, and what the guides
/// say of the report a person came from. It reads no usage data. An article is shown only to the people it is for:
/// one about a section to those with the section, the seat management guide to those with seat management, the
/// Admin and setup guides to administrators. An address of an article that is not open to the person is answered as
/// one that does not exist. The "?" at the top right of every page opens it for the page shown.
/// </summary>
public sealed class HelpModel(PageServices s) : InsightsPage(s)
{
    string? _title;
    public override string Title => _title ?? "Help";
    public override string Persona => "Help";
    public override bool UsesFilters => false;
    public override bool OpenToAdmins => true;
    public override string Intro => "How to do things here, and what the reports mean: the product's guides as articles. You see the articles for what you can open; an administrator also sees how to set things up and run them.";

    /// <summary>The longest question a search reads.</summary>
    public const int MaxQuestion = 120;

    protected override async Task BuildAsync()
    {
        Stale = null;   // Help shows no figures, so how old the data is says nothing here
        var menu = await SiteMenu.ForAsync(HttpContext, this);
        var reader = HelpReader.From(Viewer, menu.Groups);
        var library = HelpLibrary.Current;
        var doc = RouteData.Values["doc"] as string;
        var slug = RouteData.Values["slug"] as string;
        var q = Request.Query["q"].ToString().Trim();
        if (q.Length > MaxQuestion) q = q[..MaxQuestion];
        var about = PageAt(Viewer, menu.Groups, Request.Query["for"].ToString());

        if (!string.IsNullOrEmpty(slug))
        {
            if (library.Find(doc, slug, reader) is not { } article) { Missing(); return; }
            Article(library, reader, article);
            Panels.Add(new("Search Help", new HtmlString(Find(null, null))));
            return;
        }
        if (!string.IsNullOrEmpty(doc))
        {
            if (library.For(reader).FirstOrDefault(g => g.Key.Equals(doc, StringComparison.OrdinalIgnoreCase)) is not { } guide) { Missing(); return; }
            _title = guide.Title;
            Panels.Add(new("Articles in this guide", new HtmlString(Crumb(null) + List(guide)), guide.What));
            Panels.Add(new("Search Help", new HtmlString(Find(null, null))));
            return;
        }

        Panels.Add(new("Search Help", new HtmlString(Find(q, about?.Page.Path)),
            "Type a few words of what you want to do. Help searches the articles and the reports that are open to you."));
        if (q.Length > 0) Panels.Add(new("Results", new HtmlString(Results(library, reader, menu.Groups, q))));
        /* A word of the reports finds its glossary term too: the meaning in a line, and the way to the rest. */
        if (q.Length > 0 && Glossary.Current.Search(q, 5) is { Count: > 0 } terms)
            Panels.Add(new("Terms", new HtmlString("<ul class=\"harts\">" + string.Concat(terms.Select(t =>
                $"<li><a href=\"{GlossaryModel.Address}/{E(t.Section)}#term-{E(t.Key)}\"><b>{E(t.Name)}</b></a> <span class=\"what\">{E(t.Short)}</span></li>")) + "</ul>"),
                "What these words mean on the reports, from the glossary."));
        if (about is { } a) Panels.Add(new($"About {a.Page.Title}", new HtmlString(About(library, reader, a.Group, a.Page))));
        var guides = library.For(reader);
        if (guides.Count == 0)
            Panels.Add(new("Help articles", new HtmlString("<p>No Help article is built into this dashboard. The guides are in the docs folder of its source.</p>")));
        else
            Panels.Add(new("Help articles", new HtmlString(string.Concat(guides.Select((g, i) =>
                $"<details class=\"hguide\"{(i == 0 ? " open" : "")}><summary><b>{E(g.Title)}</b><span>{E(g.What)}</span><span class=\"n\">{g.Articles.Count:#,0}</span></summary>{List(g)}</details>"))),
                "Every article open to you, by guide. The guides are the product's own, as they stood when this dashboard was built."));
    }

    /// <summary>
    /// The page a person came from: a report in their menu, or an Admin page their Admin role covers. No other is
    /// described to them.
    /// </summary>
    internal static (NavGroup Group, NavPage Page)? PageAt(Viewer? viewer, IReadOnlyList<NavGroup> menu, string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        var at = path.Trim().TrimEnd('/');
        foreach (var g in menu.Where(g => g.Persona != AdminMenu.Persona))
            if (g.Pages.FirstOrDefault(p => string.Equals(p.Path, at, StringComparison.OrdinalIgnoreCase)) is { } p) return (g, p);
        if (viewer?.CanAdmin(at) == true && Nav.Groups.FirstOrDefault(g => g.Persona == AdminMenu.Persona) is { } admin
            && admin.Pages.FirstOrDefault(p => string.Equals(p.Path, at, StringComparison.OrdinalIgnoreCase)) is { } page) return (admin, page);
        return null;
    }

    void Missing()
    {
        _title = "Help";
        Response.StatusCode = StatusCodes.Status404NotFound;
        Panels.Add(new("No such article", new HtmlString(
            $"<p>There is no Help article at this address among those open to you. <a href=\"{HelpLibrary.Address}\">See the articles you can read</a>.</p>")));
        Panels.Add(new("Search Help", new HtmlString(Find(null, null))));
    }

    static string Crumb(HelpGuide? guide, string? under = null) =>
        $"<p class=\"hcrumb\"><a href=\"{HelpLibrary.Address}\">Help</a>" + (guide is null ? "" : $" › <a href=\"{HelpLibrary.Address}/{E(guide.Key)}\">{E(guide.Title)}</a>")
        + (under is null ? "" : $" › {E(under)}") + "</p>";

    /// <summary>The search box: a form that asks this page, so it works without script.</summary>
    string Find(string? q, string? from) =>
        $"<form method=\"get\" action=\"{HelpLibrary.Address}\" class=\"helpfind\" role=\"search\">" +
        $"<label for=\"help-q\">{((HtmlString)InfoTip.After("What do you want to do?", "A few words are enough, such as export a list, change the period or give someone access. Help finds the articles that have every word, a word in a title first, and the reports open to you whose name or description matches.", "Search Help")).Value}</label>" +
        $"<input type=\"search\" id=\"help-q\" name=\"q\" value=\"{E(q)}\" maxlength=\"{MaxQuestion}\" placeholder=\"For example: export a list\" autocomplete=\"off\" />" +
        (from is null ? "" : $"<input type=\"hidden\" name=\"for\" value=\"{E(from)}\" />") +
        "<button type=\"submit\" class=\"btn\">Search</button></form>";

    static string List(HelpGuide g)
    {
        var sb = new StringBuilder("<ul class=\"harts\">");
        string? under = null, last = null;
        foreach (var a in g.Articles)
        {
            /* The heading a part sits under, where the heading has no article of its own just above. */
            if (a.Under != under && a.Under is not null && a.Under != last) sb.Append($"<li class=\"hunder\">{E(a.Under)}</li>");
            under = a.Under;
            if (a.Under is null) last = a.Title;
            sb.Append($"<li{(a.Under is null ? "" : " class=\"sub\"")}><a href=\"{E(a.Address)}\">{E(a.Title)}</a></li>");
        }
        return sb.Append("</ul>").ToString();
    }

    static string Hits(HelpLibrary library, IEnumerable<HelpHit> hits) =>
        "<ul class=\"hhits\">" + string.Concat(hits.Select(h =>
            $"<li><a href=\"{E(h.Address)}\">{E(h.Article.Title)}</a> <small>{E(library.Guides.First(g => g.Key == h.Article.Doc).Title)}{(h.Article.Under is null ? "" : " › " + E(h.Article.Under))}</small><p>{E(h.Snippet)}</p></li>")) + "</ul>";

    string Results(HelpLibrary library, HelpReader reader, IReadOnlyList<NavGroup> menu, string q)
    {
        var words = HelpLibrary.Words(q);
        if (words.Count == 0) return "<p>Type a word or two of what you want to do, such as <i>export</i> or <i>period</i>.</p>";
        var sb = new StringBuilder();
        /* The reports in this person's menu whose name or description has every word. */
        var reports = menu.SelectMany(g => g.Pages.Select(p => (g, p)))
            .Where(x => words.All(w => $"{x.p.Title} {NavText.What(x.p)} {x.g.Persona}".Contains(w, StringComparison.OrdinalIgnoreCase)))
            .DistinctBy(x => x.p.Path).Take(8).ToList();
        if (reports.Count > 0)
            sb.Append("<h3>Reports</h3><ul class=\"hhits\">").Append(string.Concat(reports.Select(x =>
                $"<li><a href=\"{E(x.p.Path)}\">{E(x.p.Title)}</a> <small>{E(x.g.Persona)}</small><p>{E(NavText.What(x.p))} <a href=\"{HelpLibrary.Address}?for={Uri.EscapeDataString(x.p.Path)}\">About this report</a></p></li>"))).Append("</ul>");
        var hits = library.Search(reader, q);
        if (hits.Count > 0) sb.Append($"<h3>Articles</h3>").Append(Hits(library, hits));
        if (reports.Count == 0 && hits.Count == 0)
            sb.Append($"<p>Nothing open to you matches <b>{E(q)}</b>. Try fewer words, or another word for the same thing: <i>CSV</i> for a download, <i>team</i> for a part of the organization, <i>license</i> for a seat.</p>");
        return sb.ToString();
    }

    string About(HelpLibrary library, HelpReader reader, NavGroup group, NavPage page)
    {
        var sb = new StringBuilder($"<p class=\"hcrumb\">{E(group.Persona)} › <a href=\"{E(page.Path)}\">{E(page.Title)}</a></p>");
        if (NavText.What(page) is { } what) sb.Append($"<p>{E(what)}</p>");
        sb.Append("<dl class=\"habout\">");
        if (Guidance.For(page.Path) is { } tip) sb.Append($"<dt>Helps you</dt><dd>{E(tip.Helps)}</dd><dt>Do</dt><dd>{E(tip.Do)}</dd>");
        if (library.Row(group.Persona, page.Title) is { Count: > 2 } row && reader.Sections.Contains(group.Persona))
        {
            sb.Append($"<dt>What it answers</dt><dd>{Markdown.Inline(row[2])}</dd>");
            if (row.Count > 3 && row[3].Length > 0) sb.Append($"<dt>Counted by</dt><dd>{Markdown.Inline(row[3])}</dd>");
            if (row.Count > 4 && row[4].Length > 0) sb.Append($"<dt>Names people</dt><dd>{Markdown.Inline(row[4])}</dd>");
        }
        sb.Append("</dl>");
        /* The articles that speak of it: by "Section > Report", as the guides write it, and by its name when that is more than a word. */
        var mentions = library.Mentions(reader, $"{group.Persona} › {page.Title}")
            .Concat(page.Title.Contains(' ') ? library.Mentions(reader, page.Title) : []).DistinctBy(h => h.Article.Address).Take(6).ToList();
        if (mentions.Count > 0) sb.Append("<h3>Articles that speak of it</h3>").Append(Hits(library, mentions));
        return sb.ToString();
    }

    void Article(HelpLibrary library, HelpReader reader, HelpArticle a)
    {
        var guide = library.For(reader).First(g => g.Key == a.Doc);
        _title = a.Title;
        var body = Markdown.Html(library.Lines(a, reader), library.Links(a, reader));
        var at = guide.Articles.ToList().FindIndex(x => x.Slug == a.Slug);
        var beside = "<p class=\"hbeside\">"
            + (at > 0 ? $"<a href=\"{E(guide.Articles[at - 1].Address)}\">‹ {E(guide.Articles[at - 1].Title)}</a>" : "<span></span>")
            + (at < guide.Articles.Count - 1 ? $"<a href=\"{E(guide.Articles[at + 1].Address)}\">{E(guide.Articles[at + 1].Title)} ›</a>" : "<span></span>") + "</p>";
        Panels.Add(new(guide.Title, new HtmlString(Crumb(guide, a.Under) + $"<div class=\"doc\">{body}</div>" + beside), HelpLibrary.ForWhom(a) + "."));
    }
}
