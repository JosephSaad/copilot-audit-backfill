namespace CopilotInsights.Infrastructure;

/// <summary>
/// The link an administrator puts in the header of every page (Admin › Targets and assumptions › General): its words
/// and its address, two rows of dash.Setting. Shown only where both are set and the address is a web address.
/// </summary>
public static class HeaderLink
{
    public const string LabelSetting = "HeaderLinkLabel", UrlSetting = "HeaderLinkUrl";

    /// <summary>The longest label, and the longest address: what dash.Setting's Value holds.</summary>
    public const int MaxLabel = 60, MaxUrl = 400;

    /// <summary>The address as it is kept, or null where it is not an http:// or https:// address of at most 400 characters.</summary>
    public static string? Address(string? url)
    {
        var u = url?.Trim();
        return !string.IsNullOrEmpty(u) && u.Length <= MaxUrl && Uri.TryCreate(u, UriKind.Absolute, out var uri)
               && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp) ? u : null;
    }

    /// <summary>
    /// The link to show, or null. The address is checked here as well as when it is saved, so a row written by hand
    /// cannot put a script address in every page's header.
    /// </summary>
    public static (string Label, string Url)? From(IReadOnlyDictionary<string, string?> settings)
    {
        var label = settings.GetValueOrDefault(LabelSetting)?.Trim();
        return !string.IsNullOrEmpty(label) && Address(settings.GetValueOrDefault(UrlSetting)) is { } url ? (label, url) : null;
    }

    /// <summary>The link for this request's header. Settings that cannot be read leave it out rather than fail the page.</summary>
    public static async Task<(string Label, string Url)?> ForAsync(HttpContext ctx)
    {
        try { return From(await ctx.RequestServices.GetRequiredService<Settings>().AllAsync()); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ctx.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(HeaderLink)).LogWarning(ex, "The header link could not be read; the page is shown without it.");
            return null;
        }
    }
}
