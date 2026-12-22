using System.Net;
using Microsoft.AspNetCore.Html;

namespace CopilotInsights.Infrastructure;

/// <summary>
/// An information icon whose text shows on hover, keyboard focus or a tap (site.js), is read by screen readers
/// from the button's label, and prints inline, so a printed page keeps what the screen hides.
/// </summary>
public static class InfoTip
{
    public static IHtmlContent Icon(string? text, string about, string? term = null)
    {
        if (string.IsNullOrWhiteSpace(text)) return HtmlString.Empty;
        var t = WebUtility.HtmlEncode(text);
        return new HtmlString(Button(t, about, term) + Note(t));
    }

    /// <summary>
    /// A label with its icon: the icon is tied to the label's last word, so where the label wraps the icon goes
    /// with that word and is never left on a line by itself. With no text there is no icon, and the label is as it was.
    /// </summary>
    public static IHtmlContent After(string label, string? text, string? about = null, string? term = null)
    {
        var l = WebUtility.HtmlEncode(label);
        if (string.IsNullOrWhiteSpace(text)) return new HtmlString(l);
        var t = WebUtility.HtmlEncode(text);
        var cut = l.LastIndexOf(' ') + 1;
        return new HtmlString($"{l[..cut]}<span class=\"nb\">{l[cut..]}{Button(t, about ?? label, term)}</span>{Note(t)}");
    }

    /// <summary>
    /// A column heading's icon: its label is short ("About" and the column), so a screen reader that repeats the
    /// heading for each cell does not repeat the help; the help is the icon's description, shown under it on hover,
    /// focus or a tap. It has no printed note: a page with many columns would print a paragraph in every heading.
    /// </summary>
    public static IHtmlContent Column(string? text, string column, string? term = null)
    {
        if (string.IsNullOrWhiteSpace(text)) return HtmlString.Empty;
        return new HtmlString($"<button type=\"button\" class=\"infob\" data-tip=\"{WebUtility.HtmlEncode(text)}\"{Term(term)} aria-label=\"About {WebUtility.HtmlEncode(column)}\" aria-describedby=\"tip\">i</button>");
    }

    /// <summary>
    /// The glossary term an icon explains (<see cref="Glossary"/>): the page's "Terms on this page" lists the terms of
    /// its icons, and selecting such an icon opens the term there, with its longer explanation and examples.
    /// </summary>
    static string Term(string? term) => string.IsNullOrEmpty(term) ? "" : $" data-term=\"{WebUtility.HtmlEncode(term)}\"";

    static string Button(string t, string about, string? term = null) =>
        $"<button type=\"button\" class=\"infob\" data-tip=\"{t}\"{Term(term)} aria-label=\"{WebUtility.HtmlEncode(about)}: {t}\">i</button>";

    static string Note(string t) => $"<span class=\"print-only print-note\">{t}</span>";
}
