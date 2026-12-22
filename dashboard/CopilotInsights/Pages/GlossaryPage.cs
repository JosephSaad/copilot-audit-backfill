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
    public override string Intro => "What each word on the reports means, in a line or two, with an example. A report's information icons show the meaning of its own words; this page finds any word, and prints or downloads a section's terms.";

    protected override Task BuildAsync()
    {
        Stale = null;   // no figures here, so how old the data is says nothing
        var g = Glossary.Current;
        var section = RouteData.Values["section"] as string;
        var q = Request.Query["q"].ToString().Trim();
        if (q.Length > MaxQuestion) q = q[..MaxQuestion];

        if (g.Terms.Count == 0)
        {
            Panels.Add(new("No glossary", new HtmlString("<p>This dashboard was built without its glossary (docs\\glossary.json). The information icons show each page's own text.</p>")));
            return Task.CompletedTask;
        }
        if (!string.IsNullOrEmpty(section))
        {
            if (g.Sections.FirstOrDefault(x => string.Equals(x.Key, section, StringComparison.OrdinalIgnoreCase)) is not { } sec)
            {
                Response.StatusCode = StatusCodes.Status404NotFound;
                Panels.Add(new("No such section", new HtmlString($"<p>The glossary has no section at this address. <a href=\"{Address}\">See its sections</a>.</p>")));
                return Task.CompletedTask;
            }
            _title = "Glossary: " + sec.Name;
            Panels.Add(new(sec.Name, new HtmlString(Crumb(sec.Name) + Terms(g, g.In(sec.Key).ToList()) + Tools("section=" + Uri.EscapeDataString(sec.Key))), sec.What));
            return Task.CompletedTask;
        }
        Panels.Add(new("Find a term", new HtmlString(Find(q)), "Type a word you saw on a report. The glossary finds the term, and the word it replaced if a report used to say it differently."));
        if (q.Length > 0)
        {
            var found = g.Search(q);
            Panels.Add(new("Terms found", new HtmlString(found.Count == 0
                ? "<p>No term has that word. Try a shorter one, or open a section below.</p>"
                : Terms(g, found))));
        }
        Panels.Add(new("Sections", new HtmlString("<ul class=\"gsections\">" + string.Concat(g.Sections.Select(x =>
            $"<li><a href=\"{Address}/{E(x.Key)}\"><b>{E(x.Name)}</b><span class=\"what\">{E(x.What)}</span><span class=\"n\">{g.In(x.Key).Count():#,0} terms</span></a></li>")) + "</ul>"),
            "Each section's terms on one page, to read, print or download for someone you give the figures to."));
        return Task.CompletedTask;
    }

    static string Crumb(string under) => $"<p class=\"hcrumb\"><a href=\"{Address}\">Glossary</a> › {E(under)}</p>";

    static string Tools(string query) =>
        $"<p class=\"gtools\"><a href=\"/glossary-terms?format=csv&amp;{query}\" download>Download these terms (CSV)</a> · <button type=\"button\" class=\"linkish\" data-print>Print</button></p>";

    /// <summary>The search box: a form that asks this page, so it works without script.</summary>
    static string Find(string q) =>
        $"<form method=\"get\" action=\"{Address}\" class=\"helpfind\" role=\"search\">" +
        $"<label for=\"gl-q\">Word</label>" +
        $"<input type=\"search\" id=\"gl-q\" name=\"q\" value=\"{E(q)}\" maxlength=\"{MaxQuestion}\" placeholder=\"For example: session\" autocomplete=\"off\" />" +
        "<button type=\"submit\" class=\"btn\">Find</button></form>";

    /// <summary>Terms as the glossary shows them everywhere: the name, the meaning, then the longer text and examples.</summary>
    internal static string Terms(Glossary.Catalog g, IReadOnlyList<Term> terms)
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
            sb.Append("</dd>");
        }
        return sb.Append("</dl>").ToString();
    }
}
