using CopilotInsights.Infrastructure;
using Xunit;

namespace CopilotInsights.Tests;

/// <summary>The administrator's own link in the header of every page: kept in dash.Setting, shown only as a web address.</summary>
public class HeaderLinkTests
{
    static string Repo(params string[] path)
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine([d.FullName, .. path]))) return File.ReadAllText(Path.Combine([d.FullName, .. path]));
        throw new FileNotFoundException(string.Join('/', path));
    }

    static Dictionary<string, string?> Set(string? label, string? url) =>
        new(StringComparer.OrdinalIgnoreCase) { [HeaderLink.LabelSetting] = label, [HeaderLink.UrlSetting] = url };

    [Theory]
    [InlineData("https://contoso.sharepoint.com/sites/copilot")]
    [InlineData("http://intranet.contoso.com/copilot?tab=help")]
    [InlineData("  https://contoso.com/  ")]
    public void A_web_address_is_kept(string url) => Assert.Equal(url.Trim(), HeaderLink.Address(url));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:text/html,<script>alert(1)</script>")]
    [InlineData("vbscript:msgbox(1)")]
    [InlineData("file:///c:/windows/win.ini")]
    [InlineData("mailto:someone@contoso.com")]
    [InlineData("/admin/access")]
    [InlineData("//contoso.com/x")]
    [InlineData("contoso.com")]
    public void Anything_else_is_refused(string? url) => Assert.Null(HeaderLink.Address(url));

    [Fact]
    public void An_address_longer_than_the_setting_holds_is_refused()
    {
        var start = "https://contoso.com/";
        Assert.NotNull(HeaderLink.Address(start + new string('a', HeaderLink.MaxUrl - start.Length)));
        Assert.Null(HeaderLink.Address(start + new string('a', HeaderLink.MaxUrl - start.Length + 1)));
    }

    [Fact]
    public void The_link_shows_only_with_both_its_label_and_a_web_address()
    {
        Assert.Equal(("Copilot hub", "https://contoso.com/copilot"), HeaderLink.From(Set(" Copilot hub ", " https://contoso.com/copilot ")));
        Assert.Null(HeaderLink.From(Set(null, "https://contoso.com/copilot")));
        Assert.Null(HeaderLink.From(Set("  ", "https://contoso.com/copilot")));
        Assert.Null(HeaderLink.From(Set("Copilot hub", null)));
        Assert.Null(HeaderLink.From(new Dictionary<string, string?>()));
    }

    [Fact]
    public void A_row_written_by_hand_cannot_put_a_script_in_the_header() =>
        Assert.Null(HeaderLink.From(Set("Copilot hub", "javascript:alert(1)")));

    [Fact]
    public void The_header_of_every_page_shows_it_safely()
    {
        var layout = Repo("dashboard", "CopilotInsights", "Pages", "Shared", "_Layout.cshtml");
        Assert.Contains("HeaderLink.ForAsync(Context) is { } headerLink", layout);
        /* Razor encodes both; a new tab that cannot reach back into the dashboard. */
        Assert.Contains("<a class=\"hlink\" href=\"@headerLink.Url\" target=\"_blank\" rel=\"noopener noreferrer\">@headerLink.Label", layout);
        Assert.Contains("(opens in a new tab)", layout);
        Assert.DoesNotContain("Html.Raw(headerLink", layout);
        /* In the header itself, so before the list of reports and on Workbench pages too. */
        Assert.True(layout.IndexOf("class=\"hlink\"", StringComparison.Ordinal) < layout.IndexOf("</header>", StringComparison.Ordinal));
        Assert.Contains("a.hlink {", Repo("dashboard", "CopilotInsights", "wwwroot", "site.css"));
    }

    [Fact]
    public void An_administrator_sets_it_on_a_page_with_both_boxes_checked_and_explained()
    {
        var page = Repo("dashboard", "CopilotInsights", "Pages", "Admin", "Operations.cs");
        Assert.Contains("Panels.Add(new(\"Header link\", new HtmlString(Form(\"headerlink\",", page);
        Assert.Contains("OnPostHeaderLinkAsync(string? HeaderLinkLabel, string? HeaderLinkUrl) => AdminChangeAsync(", page);
        Assert.Contains("if (label is null != url is null) throw new ArgumentException(", page);
        Assert.Contains("HeaderLink.Address(url) is null) throw new ArgumentException(", page);
        Assert.Contains("[HeaderLink.LabelSetting] = label, [HeaderLink.UrlSetting] = url,", page);
        /* The form's field names are the settings' names, and each has its information icon's text. */
        Assert.Equal("HeaderLinkLabel", HeaderLink.LabelSetting);
        Assert.Equal("HeaderLinkUrl", HeaderLink.UrlSetting);
        Assert.True(FieldTips.Fixed.ContainsKey(HeaderLink.LabelSetting));
        Assert.True(FieldTips.Fixed.ContainsKey(HeaderLink.UrlSetting));
        Assert.Contains("HeaderLinkLabel", Repo("docs", "OPERATIONS.md"));
    }
}
