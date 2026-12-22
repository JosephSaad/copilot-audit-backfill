using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CopilotInsights.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace CopilotInsights.Pages;

/// <summary>
/// The glossary's terms for the page that shows them: site.js reads them to build "Terms on this page" from the terms
/// of the page's information icons, and to find a term a reader types. With format=csv, the terms named (keys=) or of
/// a section (section=) as a list to download, for whoever is given the figures. It reads no usage data and names
/// no one, so anyone signed in may read it.
/// </summary>
public sealed class GlossaryTermsModel : PageModel
{
    static (Glossary.Catalog Of, string Json, string Tag)? _body;

    /// <summary>The terms as JSON, made again only when the glossary changes (a Glossary manager's edit).</summary>
    static (string Json, string Tag) Body()
    {
        var g = Glossary.Current;
        if (_body is { } b && ReferenceEquals(b.Of, g)) return (b.Json, b.Tag);
        var json = JsonSerializer.Serialize(new
        {
            sections = g.Sections.Select(s => new { key = s.Key, name = s.Name }),
            terms = g.Terms.Select(t => new
            {
                key = t.Key,
                name = t.Name,
                section = t.Section,
                @short = t.Short,
                more = t.More,
                examples = t.Examples,
                alsoCalled = t.AlsoCalled,
                notSameAs = t.NotSameAs.Select(k => g.Get(k)).Where(n => n is not null).Select(n => new { key = n!.Key, name = n.Name }),
                proposed = t.Proposed,
            }),
            metrics = g.Metrics.Select(m => new
            {
                key = m.Key,
                name = m.Name,
                section = m.Section,
                @short = m.Short,
                calculation = m.Calculation,
                counted = m.Counted,
                days = m.Days,
                setting = m.Setting,
                examples = m.Examples,
                terms = m.Terms.Select(k => g.Get(k)).Where(n => n is not null).Select(n => new { key = n!.Key, name = n.Name }),
                sources = m.Sources.Select(k => g.Source(k)).Where(n => n is not null).Select(n => new { key = n!.Key, name = n.Name }),
                proposed = m.Proposed,
            }),
            sources = g.Sources.Select(d => new
            {
                key = d.Key,
                name = d.Name,
                @short = d.Short,
                captured = d.Captured,
                from = d.From,
                refresh = d.Refresh,
                history = d.History,
                detail = d.Detail,
                kept = d.Kept,
                limits = d.Limits,
            }),
        });
        var tag = "\"" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)))[..16] + "\"";
        _body = (g, json, tag);
        return (json, tag);
    }

    public IActionResult OnGet(string? format, string? keys, string? section, string? metrics, string? part)
    {
        if (string.Equals(format, "csv", StringComparison.OrdinalIgnoreCase))
            return part == "metrics" ? MetricsCsv(metrics, section) : part == "sources" ? SourcesCsv() : Csv(keys, section, metrics);
        var (json, tag) = Body();
        Response.Headers.CacheControl = "private, no-cache";
        Response.Headers.ETag = tag;
        if (Request.Headers.IfNoneMatch.ToString() == tag) return StatusCode(304);
        return Content(json, "application/json", Encoding.UTF8);
    }

    static HashSet<string> Keys(string? keys) =>
        (keys ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(400).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>The metrics named, or a section's, with how each is calculated and the data it comes from.</summary>
    IActionResult MetricsCsv(string? keys, string? section)
    {
        var g = Glossary.Current;
        var wanted = Keys(keys);
        var sb = new StringBuilder("Metric,What it shows,How it's calculated,Who is counted,Days,Data from,Terms,Status\r\n");
        foreach (var m in g.Metrics.Where(m => wanted.Contains(m.Key) || (section is not null && string.Equals(m.Section, section, StringComparison.OrdinalIgnoreCase))))
            sb.Append(string.Join(",", new[] { m.Name, m.Short, m.Calculation, m.Counted, m.Days,
                string.Join("; ", m.Sources.Select(k => g.Source(k)?.Name ?? k)), string.Join("; ", m.Terms.Select(k => g.Get(k)?.Name ?? k)), m.Proposed ? "Proposed" : "Agreed" }.Select(Cell))).Append("\r\n");
        return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray(), "text/csv", "Glossary - metrics.csv");
    }

    /// <summary>Every data source: how it is captured, where from, how fresh, how far back.</summary>
    IActionResult SourcesCsv()
    {
        var sb = new StringBuilder("Data source,What it holds,How it is captured,Comes from,How fresh,Goes back,One record is,Kept,What it cannot tell\r\n");
        foreach (var d in Glossary.Current.Sources)
            sb.Append(string.Join(",", new[] { d.Name, d.Short, d.Captured, d.From, d.Refresh, d.History, d.Detail, d.Kept, d.Limits }.Select(Cell))).Append("\r\n");
        return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray(), "text/csv", "Glossary - data sources.csv");
    }

    IActionResult Csv(string? keys, string? section, string? metrics)
    {
        var g = Glossary.Current;
        var wanted = Keys(keys);
        /* A page's download: its terms, then its metrics with their calculations, in one file. */
        var wantedMetrics = Keys(metrics);
        var terms = g.Terms.Where(t => wanted.Contains(t.Key) || (section is not null && string.Equals(t.Section, section, StringComparison.OrdinalIgnoreCase))).ToList();
        var sb = new StringBuilder();
        sb.Append("Term,Meaning,More,Example,Section,Status\r\n");
        foreach (var t in terms)
            sb.Append(string.Join(",", new[] { t.Name, t.Short, t.More, t.Examples.FirstOrDefault() ?? "", g.Sections.FirstOrDefault(s => s.Key == t.Section)?.Name ?? t.Section, t.Proposed ? "Proposed" : "Agreed" }.Select(Cell))).Append("\r\n");
        if (wantedMetrics.Count > 0)
        {
            sb.Append("\r\nMetric,What it shows,How it's calculated,Who is counted,Days,Data from\r\n");
            foreach (var m in g.Metrics.Where(m => wantedMetrics.Contains(m.Key)))
                sb.Append(string.Join(",", new[] { m.Name, m.Short, m.Calculation, m.Counted, m.Days, string.Join("; ", m.Sources.Select(k => g.Source(k)?.Name ?? k)) }.Select(Cell))).Append("\r\n");
        }
        var name = section is not null && g.Sections.FirstOrDefault(s => string.Equals(s.Key, section, StringComparison.OrdinalIgnoreCase)) is { } sec
            ? "Glossary - " + sec.Name : "Glossary - terms";
        return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray(), "text/csv", Safe(name) + ".csv");
    }

    /// <summary>A cell as a spreadsheet reads it, and never as a formula.</summary>
    static string Cell(string s)
    {
        s = s.Replace("\r", "").Replace("\n", " ");
        if (s.Length > 0 && "=+-@\t".Contains(s[0])) s = "'" + s;
        return "\"" + s.Replace("\"", "\"\"") + "\"";
    }

    static string Safe(string s) => string.Concat(s.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '-' : ch));
}
