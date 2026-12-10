using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace CopilotInsights.Infrastructure;

/// <summary>
/// The guides' Markdown as HTML, for the Help articles: headings, paragraphs, lists, tables, code, quotes, bold, italic
/// and links, which is what the guides use. Everything is HTML-encoded: a tag written in a guide is shown as text, never
/// sent as markup. A link is kept only where <c>link</c> gives it an address (another article this person may read, or
/// a web address); any other is shown as its text. Pure, for the tests.
/// </summary>
public static partial class Markdown
{
    [GeneratedRegex(@"^(\s*)([-*+]|\d+\.)\s+(.*)$")] private static partial Regex Item();
    [GeneratedRegex(@"^(#{1,6})\s+(.*?)\s*#*\s*$")] private static partial Regex Heading();
    [GeneratedRegex(@"^\s*\|?\s*:?-+:?\s*(\|\s*:?-+:?\s*)*\|?\s*$")] private static partial Regex Rule();
    [GeneratedRegex(@"`([^`]+)`")] private static partial Regex Code();
    [GeneratedRegex(@"\[([^\]]+)\]\(([^)\s]+)\)")] private static partial Regex Link();
    [GeneratedRegex(@"\*\*(.+?)\*\*")] private static partial Regex Bold();
    [GeneratedRegex(@"(?<![\*\w])\*(?![\s\*])(.+?)(?<![\s\*])\*(?![\*\w])")] private static partial Regex Italic();
    [GeneratedRegex(@"^\*\*([^*]+?)\*\*")] private static partial Regex Lead();
    [GeneratedRegex(@"[^a-z0-9 \-]")] private static partial Regex NotSlug();
    [GeneratedRegex(@"<!--.*?-->", RegexOptions.Singleline)] private static partial Regex Comment();

    static string E(string? s) => WebUtility.HtmlEncode(s ?? "");

    /// <summary>A heading's anchor, as the guides' own links name it: lower case, letters, digits and hyphens.</summary>
    public static string Slug(string? text) =>
        NotSlug().Replace(Plain(text).ToLowerInvariant(), "").Trim().Replace(' ', '-');

    /// <summary>The text without its marks: for a title, a search and a snippet.</summary>
    public static string Plain(string? text)
    {
        var t = Comment().Replace(text ?? "", "");
        t = Link().Replace(t, "$1");
        t = Bold().Replace(t, "$1");
        t = Italic().Replace(t, "$1");
        return t.Replace("`", "").Replace("\\|", "|").Trim();
    }

    /// <summary>The words a paragraph opens with in bold (its own small title), without the full stop; null for none.</summary>
    public static string? LeadOf(string line) =>
        Lead().Match(line.TrimStart()) is { Success: true } m ? m.Groups[1].Value.Trim().TrimEnd('.', ':').Trim() : null;

    /// <summary>One line's marks as HTML.</summary>
    public static string Inline(string text, Func<string, string?>? link = null)
    {
        /* Code first, kept aside, so nothing inside it is read as a mark. */
        var code = new List<string>();
        var t = Code().Replace(text, m => { code.Add(m.Groups[1].Value); return $"\u0001{code.Count - 1}\u0002"; });
        t = E(t.Replace("\\|", "|"));
        t = Link().Replace(t, m =>
        {
            var label = m.Groups[1].Value;
            var url = WebUtility.HtmlDecode(m.Groups[2].Value);
            var href = link?.Invoke(url);
            if (href is null) return label;
            var outside = href.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || href.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
            return outside ? $"<a href=\"{E(href)}\" target=\"_blank\" rel=\"noopener noreferrer\">{label}</a>" : $"<a href=\"{E(href)}\">{label}</a>";
        });
        t = Bold().Replace(t, "<b>$1</b>");
        t = Italic().Replace(t, "<i>$1</i>");
        return Regex.Replace(t, "\u0001(\\d+)\u0002", m => $"<code>{E(code[int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)].Replace("\\|", "|"))}</code>");
    }

    /// <summary>A table row's cells: split at the bars that are not escaped, without the outer ones.</summary>
    public static List<string> Cells(string row)
    {
        var cells = new List<string>();
        var cell = new StringBuilder();
        var t = row.Trim();
        for (var i = 0; i < t.Length; i++)
        {
            if (t[i] == '\\' && i + 1 < t.Length && t[i + 1] == '|') { cell.Append("\\|"); i++; }
            else if (t[i] == '|') { cells.Add(cell.ToString().Trim()); cell.Clear(); }
            else cell.Append(t[i]);
        }
        cells.Add(cell.ToString().Trim());
        if (cells.Count > 0 && t.StartsWith('|')) cells.RemoveAt(0);
        if (cells.Count > 0 && t.EndsWith('|') && !t.EndsWith("\\|", StringComparison.Ordinal)) cells.RemoveAt(cells.Count - 1);
        return cells;
    }

    static bool IsFence(string line) => line.TrimStart().StartsWith("```", StringComparison.Ordinal);

    static int Indent(string line) => line.Length - line.TrimStart().Length;

    /// <summary>
    /// The lines as HTML. Headings are drawn <paramref name="shift"/> levels lower (an article's own title is the
    /// page's), each with its anchor; a paragraph that opens in bold has an anchor too, so a search opens at it.
    /// </summary>
    public static string Html(IEnumerable<string> lines, Func<string, string?>? link = null, int shift = 0) =>
        Html(lines, link, shift, new HashSet<string>(StringComparer.Ordinal));

    /// <summary>The lines as HTML, with the anchors already given out (a quote is drawn as lines of its own, inside the article's).</summary>
    static string Html(IEnumerable<string> lines, Func<string, string?>? link, int shift, HashSet<string> ids)
    {
        var src = Comment().Replace(string.Join("\n", lines), "").Split('\n');
        var sb = new StringBuilder();
        string Id(string text)
        {
            var s = Slug(text);
            if (s.Length == 0) return "";
            var id = s;
            for (var n = 1; !ids.Add(id); n++) id = $"{s}-{n}";
            return $" id=\"{E(id)}\"";
        }
        var lists = new Stack<(int Indent, bool Ordered)>();
        void CloseLists(int to = -1)
        {
            while (lists.Count > 0 && lists.Peek().Indent > to)
                sb.Append(lists.Pop().Ordered ? "</li></ol>" : "</li></ul>");
        }

        /* An item's text with the lines indented under it, read as one: a bold or an italic that wraps onto the next line still closes. */
        string ItemText(string first, ref int i)
        {
            var text = new StringBuilder(first.Trim());
            for (; i + 1 < src.Length; i++)
            {
                var n = src[i + 1].TrimEnd('\r');
                if (string.IsNullOrWhiteSpace(n) || Indent(n) < 2 || IsFence(n) || Item().IsMatch(n) || n.TrimStart().StartsWith('|') || n.TrimStart().StartsWith('>')) break;
                text.Append(' ').Append(n.Trim());
            }
            return text.ToString();
        }

        for (var i = 0; i < src.Length; i++)
        {
            var line = src[i].TrimEnd('\r');
            if (IsFence(line))
            {
                var code = new StringBuilder();
                var cut = Indent(line);
                for (i++; i < src.Length && !IsFence(src[i]); i++)
                {
                    var c = src[i].TrimEnd('\r');
                    code.Append(c.Length >= cut && string.IsNullOrWhiteSpace(c[..cut]) ? c[cut..] : c.TrimStart()).Append('\n');
                }
                /* Inside a list item when one is open, else on its own. */
                if (lists.Count == 0 || cut == 0) CloseLists();
                sb.Append("<pre class=\"code\"><code>").Append(E(code.ToString().TrimEnd('\n'))).Append("</code></pre>");
                continue;
            }
            if (string.IsNullOrWhiteSpace(line))
            {
                if (lists.Count == 0) continue;
                /* A blank line ends a list unless what follows is another item or is indented under it. */
                var next = Array.FindIndex(src, i + 1, l => !string.IsNullOrWhiteSpace(l));
                if (next < 0 || !(Item().IsMatch(src[next]) || Indent(src[next]) >= 2)) CloseLists();
                continue;
            }
            if (Item().Match(line) is { Success: true } item)
            {
                var indent = item.Groups[1].Length;
                var ordered = char.IsDigit(item.Groups[2].Value[0]);
                CloseLists(indent);
                if (lists.Count > 0 && lists.Peek().Indent == indent) sb.Append("</li>");
                else { lists.Push((indent, ordered)); sb.Append(ordered ? "<ol>" : "<ul>"); }
                sb.Append("<li>").Append(Inline(ItemText(item.Groups[3].Value, ref i), link));
                continue;
            }
            if (lists.Count > 0 && Indent(line) >= 2)
            {
                sb.Append(' ').Append(Inline(ItemText(line, ref i), link));   // the item goes on
                continue;
            }
            CloseLists();
            if (Heading().Match(line) is { Success: true } h)
            {
                var level = Math.Clamp(h.Groups[1].Length + shift, 2, 6);
                sb.Append($"<h{level}{Id(h.Groups[2].Value)}>").Append(Inline(h.Groups[2].Value, link)).Append($"</h{level}>");
                continue;
            }
            if (line.TrimStart().StartsWith('|') && i + 1 < src.Length && Rule().IsMatch(src[i + 1]) && src[i + 1].Contains('|'))
            {
                sb.Append("<div class=\"table-wrap doctable\"><table class=\"doc\"><thead><tr>");
                foreach (var c in Cells(line)) sb.Append("<th>").Append(Inline(c, link)).Append("</th>");
                sb.Append("</tr></thead><tbody>");
                var width = Cells(line).Count;
                for (i += 2; i < src.Length && src[i].TrimStart().StartsWith('|'); i++)
                {
                    var cells = Cells(src[i].TrimEnd('\r'));
                    sb.Append("<tr>");
                    for (var c = 0; c < Math.Max(width, cells.Count); c++) sb.Append("<td>").Append(c < cells.Count ? Inline(cells[c], link) : "").Append("</td>");
                    sb.Append("</tr>");
                }
                i--;
                sb.Append("</tbody></table></div>");
                continue;
            }
            if (line.TrimStart().StartsWith('>'))
            {
                /* Its lines drawn as Markdown of their own, so a code block or a list inside a quote is one. */
                var quote = new List<string>();
                for (; i < src.Length && src[i].TrimStart().StartsWith('>'); i++)
                {
                    var q = src[i].TrimEnd('\r').TrimStart()[1..];
                    quote.Add(q.StartsWith(' ') ? q[1..] : q);
                }
                i--;
                sb.Append("<blockquote>").Append(Html(quote, link, shift, ids)).Append("</blockquote>");
                continue;
            }
            if (Regex.IsMatch(line, @"^\s*(-{3,}|\*{3,}|_{3,})\s*$")) { sb.Append("<hr />"); continue; }

            var para = new List<string> { line.Trim() };
            for (; i + 1 < src.Length; i++)
            {
                var n = src[i + 1].TrimEnd('\r');
                if (string.IsNullOrWhiteSpace(n) || IsFence(n) || Heading().IsMatch(n) || Item().IsMatch(n) || n.TrimStart().StartsWith('|') || n.TrimStart().StartsWith('>')) break;
                para.Add(n.Trim());
            }
            var text = string.Join(" ", para);
            sb.Append($"<p{(LeadOf(text) is { } lead ? Id(lead) : "")}>").Append(Inline(text, link)).Append("</p>");
        }
        CloseLists();
        return sb.ToString();
    }
}
