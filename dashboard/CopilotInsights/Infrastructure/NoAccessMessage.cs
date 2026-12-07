using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Html;

namespace CopilotInsights.Infrastructure;

/// <summary>
/// The message an administrator writes for people without access (Admin › Access › Rules): a heading and a body in their
/// own words, and whether the administrators' names go with it. Kept as rows of dash.Setting; with both blank, every
/// page keeps the dashboard's standard wording. The words are plain text: shown HTML-encoded, each line a paragraph,
/// and only web addresses (http, https) and email addresses become links.
/// </summary>
public static class NoAccessMessage
{
    public const string HeadingSetting = "NoAccessHeading", BodySetting = "NoAccessBody", AdminsSetting = "NoAccessAdmins";

    /// <summary>The longest heading and the longest body an administrator may save, in characters.</summary>
    public const int MaxHeading = 100, MaxBody = 2000;

    /// <summary>What one dash.Setting row holds: a longer body is kept across the rows after the first.</summary>
    public const int RowLength = 400;

    /// <summary>
    /// The rows the body is kept in, in order: five hold the longest body, and the sixth leaves room for a cut moved back
    /// one character so a character made of two halves (an emoji) is never split between rows.
    /// </summary>
    public static readonly IReadOnlyList<string> BodyRows = [BodySetting, "NoAccessBody2", "NoAccessBody3", "NoAccessBody4", "NoAccessBody5", "NoAccessBody6"];

    /// <summary>The start page's standard wording, shown where no message of an administrator's own is set.</summary>
    public const string StandardHeading = "No access yet.",
        StandardBody = "No section of the dashboard is granted to you. An administrator grants sections in Admin › Access.";

    /// <summary>The message as set: a blank heading or body is null (the standard one is used in its place).</summary>
    public sealed record Message(string? Heading, string? Body, bool ShowAdministrators)
    {
        /// <summary>Whether an administrator wrote anything: if not, every page shows what it showed before.</summary>
        public bool Custom => Heading is not null || Body is not null;

        public static readonly Message Standard = new(null, null, true);
    }

    /// <summary>The message the settings hold. The administrators' names are always shown with the standard wording.</summary>
    public static Message From(IReadOnlyDictionary<string, string?> settings)
    {
        var heading = Heading(settings.GetValueOrDefault(HeadingSetting));
        var body = Body(string.Concat(BodyRows.Select(r => settings.GetValueOrDefault(r))));
        var custom = heading is not null || body is not null;
        return new(heading, body, !custom || settings.GetValueOrDefault(AdminsSetting)?.Trim() != "0");
    }

    /// <summary>
    /// The rows to save for what an administrator typed: the heading, the body cut into rows, and "0" where the names are
    /// left out. Refused, in plain words, when the heading or the body is too long.
    /// </summary>
    public static IReadOnlyDictionary<string, string?> ToSettings(string? heading, string? body, bool showAdministrators)
    {
        var h = Heading(heading);
        var b = Body(body);
        static string N(int n) => n.ToString("#,0", System.Globalization.CultureInfo.InvariantCulture);
        if (h is { Length: > MaxHeading }) throw new ArgumentException($"the heading is at most {N(MaxHeading)} characters, and this one has {N(h.Length)}.");
        if (b is { Length: > MaxBody }) throw new ArgumentException($"the message is at most {N(MaxBody)} characters, and this one has {N(b.Length)}.");
        var values = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            [HeadingSetting] = h,
            [AdminsSetting] = showAdministrators ? null : "0",
        };
        var rows = Rows(b);
        for (var i = 0; i < BodyRows.Count; i++) values[BodyRows[i]] = i < rows.Count ? rows[i] : null;
        return values;
    }

    /// <summary>The body cut into pieces a row holds, each cut moved back where it would split a character in two.</summary>
    public static IReadOnlyList<string> Rows(string? body)
    {
        var rows = new List<string>();
        for (var at = 0; body is not null && at < body.Length;)
        {
            var len = Math.Min(RowLength, body.Length - at);
            if (len == RowLength && at + len < body.Length && char.IsHighSurrogate(body[at + len - 1])) len--;
            rows.Add(body.Substring(at, len));
            at += len;
        }
        return rows;
    }

    /// <summary>A heading on one line: line breaks and runs of spaces become one space. Blank is null.</summary>
    public static string? Heading(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var sb = new StringBuilder(text.Length);
        foreach (var ch in text)
            if (char.IsWhiteSpace(ch) || char.IsControl(ch)) { if (sb.Length > 0 && sb[^1] != ' ') sb.Append(' '); }
            else sb.Append(ch);
        var h = sb.ToString().Trim();
        return h.Length == 0 ? null : h;
    }

    /// <summary>A body with its line breaks as one kind (\n), no other control characters, and no blank lines at its ends. Blank is null.</summary>
    public static string? Body(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var sb = new StringBuilder(text.Length);
        var s = text.Replace("\r\n", "\n").Replace('\r', '\n');
        foreach (var ch in s)
            if (ch == '\n') sb.Append(ch);
            else if (ch == '\t') sb.Append(' ');
            else if (!char.IsControl(ch)) sb.Append(ch);
        var b = sb.ToString().Trim();
        return b.Length == 0 ? null : b;
    }

    /* A web address up to the first space, quote or angle bracket, or an email address (with or without mailto:).
       Run without backtracking, so no text, however long or odd, makes it slow. */
    static readonly Regex Address = new(
        @"https?://[^\s""'<>]+|(?:mailto:)?[a-z0-9._%+-]+@[a-z0-9-]+(?:\.[a-z0-9-]+)*\.[a-z]{2,}",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    static string E(string text) => WebUtility.HtmlEncode(text);

    /// <summary>
    /// Plain text as HTML: every character encoded, each non-blank line a paragraph, and http, https and email addresses
    /// made links. Nothing else becomes a link (javascript:, data: and the like stay text), and no HTML in the text is
    /// ever kept as HTML.
    /// </summary>
    public static IHtmlContent Html(string? text)
    {
        var body = Body(text);
        if (body is null) return HtmlString.Empty;
        var html = new StringBuilder();
        foreach (var line in body.Split('\n'))
        {
            var l = line.Trim();
            if (l.Length == 0) continue;
            html.Append("<p>");
            var at = 0;
            foreach (Match m in Address.Matches(l))
            {
                var (link, kept) = Link(m.Value);
                html.Append(E(l[at..m.Index]));
                if (link is null) html.Append(E(m.Value));
                else html.Append(link).Append(E(m.Value[kept..]));
                at = m.Index + m.Length;
            }
            html.Append(E(l[at..])).Append("</p>");
        }
        return new HtmlString(html.ToString());
    }

    /// <summary>
    /// A link for one address found, and how much of it the link takes: punctuation that ends a sentence after a web
    /// address ("see https://help.contoso.com/access.") stays text. Null where it is not an http, https or email address.
    /// </summary>
    static (string? Link, int Kept) Link(string found)
    {
        if (found.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            var url = found.TrimEnd('.', ',', ';', ':', '!', '?');
            while (url.Length > 0 && url[^1] is ')' or ']' or '}' && Count(url, url[^1]) > Count(url, Opening(url[^1]))) url = url[..^1];
            return Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp) && u.Host.Length > 0
                ? ($"<a href=\"{E(url)}\" rel=\"noopener noreferrer\">{E(url)}</a>", url.Length)
                : (null, 0);
        }
        var address = found.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) ? found[7..] : found;
        return address.Length <= 254 ? ($"<a href=\"mailto:{E(address)}\">{E(found)}</a>", found.Length) : (null, 0);
    }

    static char Opening(char closing) => closing switch { ')' => '(', ']' => '[', _ => '{' };
    static int Count(string s, char c) => s.Count(x => x == c);

    /// <summary>
    /// What a refused page adds under its reason: the administrator's heading and words, or nothing where none are set,
    /// so the page is as it was.
    /// </summary>
    public static IHtmlContent Block(Message message) =>
        !message.Custom ? HtmlString.Empty
            : new HtmlString("<div class=\"own\">" + (message.Heading is null ? "" : $"<p><b>{E(message.Heading)}</b></p>") + ((HtmlString)Html(message.Body)).Value + "</div>");

    /// <summary>The message for this request. Settings that cannot be read leave the standard wording rather than fail the page.</summary>
    public static async Task<Message> ForAsync(HttpContext ctx)
    {
        try { return From(await ctx.RequestServices.GetRequiredService<Settings>().AllAsync()); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ctx.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(NoAccessMessage)).LogWarning(ex, "The message for people without access could not be read; the standard wording is shown.");
            return Message.Standard;
        }
    }
}
