using System.Net;
using System.Text.RegularExpressions;

namespace CopilotInsights.Infrastructure;

/// <summary>
/// Keeps a person at the panel they acted in. Every panel has an id; a form or a link inside one that loads the same
/// page again (a save, a search, a sort, a page of a list, a filter) carries that id, so the page opens at the panel
/// and not at its top. Without script that is the browser's own jump to the id. With script (site.js) the page opens
/// exactly where it was left, which the same id tells it is safe to do.
/// </summary>
public static partial class PanelLinks
{
    /// <summary>The hidden field a form sent from a panel carries: the panel's id, which the redirect back names.</summary>
    public const string Field = "__panel";

    /// <summary>What an id starts with, so a panel named "Main" or "Tip" cannot take an id the layout uses.</summary>
    public const string Prefix = "p-";

    /// <summary>A panel's id from its title: "Who can open the dashboard" is p-who-can-open-the-dashboard.</summary>
    public static string Slug(string? title)
    {
        var sb = new System.Text.StringBuilder(Prefix);
        var dash = true;   // no dash straight after the prefix, and never two together
        foreach (var ch in title ?? "")
        {
            if (ch is >= 'a' and <= 'z' or >= '0' and <= '9') { sb.Append(ch); dash = false; }
            else if (ch is >= 'A' and <= 'Z') { sb.Append((char)(ch + 32)); dash = false; }
            else if (!dash) { sb.Append('-'); dash = true; }
            if (sb.Length >= 64) break;
        }
        var id = sb.ToString().TrimEnd('-');
        return id.Length <= Prefix.Length ? Prefix + "panel" : id;
    }

    /// <summary>The id as given if it is one of ours (lower-case letters, digits and dashes after the prefix), else null: it goes into an address.</summary>
    public static string? Valid(string? id) => id is { Length: > 2 and <= 80 } && Ours().IsMatch(id) ? id : null;

    /// <summary>
    /// The ids of a page's panels in order: each its own id or its title's, a second panel of the same name numbered.
    /// </summary>
    public static IReadOnlyList<string> Ids(IEnumerable<(string? Id, string Title)> panels)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var ids = new List<string>();
        foreach (var (given, title) in panels)
        {
            var id = Valid(given) ?? Slug(title);
            var unique = id;
            for (var n = 2; !seen.Add(unique); n++) unique = $"{id}-{n}";
            ids.Add(unique);
        }
        return ids;
    }

    /// <summary>
    /// A panel's HTML with the panel's id carried by what loads this page again from inside it:
    /// a form that posts gets the hidden field (<see cref="Field"/>); a form that gets, and a link, to this page's own
    /// address with a query get the id as their fragment. A download (handler=), a link elsewhere, and anything that
    /// already names a fragment are left as they are.
    /// </summary>
    /// <param name="path">The page's address without the site's base, as the request has it.</param>
    /// <param name="pathBase">The site's base when it runs in a virtual directory, else empty: links may or may not carry it yet.</param>
    public static string Anchor(string html, string id, string path, string? pathBase = null)
    {
        if (string.IsNullOrEmpty(html) || Valid(id) is null) return html;
        if (!html.Contains("<form", StringComparison.OrdinalIgnoreCase) && !html.Contains("href=\"", StringComparison.OrdinalIgnoreCase)) return html;
        var own = Trim(path);
        var based = Trim((pathBase ?? "") + path);
        bool Here(string address)
        {
            /* The address as written in HTML: only its path matters, and "?..." alone is this page. */
            var cut = address.IndexOf('?');
            var p = Trim(cut < 0 ? address : address[..cut]);
            return p.Length == 0 || string.Equals(p, own, StringComparison.OrdinalIgnoreCase) || string.Equals(p, based, StringComparison.OrdinalIgnoreCase);
        }
        html = FormTag().Replace(html, m =>
        {
            var tag = m.Value;
            if (Post().IsMatch(tag))
                return tag.Contains("data-nopanel", StringComparison.Ordinal) ? tag : $"{tag}<input type=\"hidden\" name=\"{Field}\" value=\"{id}\"/>";
            if (!Get().IsMatch(tag)) return tag;
            var action = Action().Match(tag);
            if (!action.Success) return tag[..^1] + $" action=\"#{id}\">";
            var to = WebUtility.HtmlDecode(action.Groups[1].Value);
            return to.Contains('#') || !Here(to) ? tag : tag[..action.Groups[1].Index] + action.Groups[1].Value + "#" + id + tag[(action.Groups[1].Index + action.Groups[1].Length)..];
        });
        return Href().Replace(html, m =>
        {
            var to = WebUtility.HtmlDecode(m.Groups[1].Value);
            return !to.Contains('?') || to.Contains("handler=", StringComparison.OrdinalIgnoreCase) || !Here(to) ? m.Value : $"href=\"{m.Groups[1].Value}#{id}\"";
        });
    }

    static string Trim(string p) => p.Length > 1 ? p.TrimEnd('/') : p;

    [GeneratedRegex("^p-[a-z0-9]+(-[a-z0-9]+)*$")]
    private static partial Regex Ours();
    [GeneratedRegex("<form\\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex FormTag();
    [GeneratedRegex("\\bmethod=\"post\"", RegexOptions.IgnoreCase)]
    private static partial Regex Post();
    [GeneratedRegex("\\bmethod=\"get\"", RegexOptions.IgnoreCase)]
    private static partial Regex Get();
    [GeneratedRegex("\\baction=\"([^\"]*)\"", RegexOptions.IgnoreCase)]
    private static partial Regex Action();
    /* An href with no fragment: one that has a # is not matched at all. */
    [GeneratedRegex("\\bhref=\"([^\"#]*)\"", RegexOptions.IgnoreCase)]
    private static partial Regex Href();
}
