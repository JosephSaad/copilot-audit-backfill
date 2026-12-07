using System.Diagnostics;
using CopilotInsights.Infrastructure;
using CopilotInsights.Tests.Review2412A;
using Microsoft.AspNetCore.Html;
using Xunit;

namespace CopilotInsights.Tests;

/// <summary>
/// The administrator's own message for people without access: blank keeps the standard wording everywhere, the words
/// are shown as plain text with only web and email addresses as links, the save is an audited admin change open to the
/// same people as the other settings on Admin › Access › Rules, and the start page, refused pages and Copilot Seat
/// Management's refusal page show it.
/// </summary>
public class NoAccessMessageTests
{
    static string Repo(params string[] path)
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine([d.FullName, .. path]))) return File.ReadAllText(Path.Combine([d.FullName, .. path]));
        throw new FileNotFoundException(string.Join('/', path));
    }

    static string H(IHtmlContent html) => ((HtmlString)html).Value ?? "";

    static string Render(string? text) => H(NoAccessMessage.Html(text));

    static Dictionary<string, string?> Set(params (string Name, string? Value)[] rows)
    {
        var d = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (n, v) in rows) d[n] = v;
        return d;
    }

    /* ---- Blank keeps today's wording ---- */

    [Fact]
    public void Nothing_set_is_the_standard_wording_with_the_administrators_named()
    {
        var m = NoAccessMessage.From(Set());
        Assert.False(m.Custom);
        Assert.True(m.ShowAdministrators);
        Assert.Equal(NoAccessMessage.Message.Standard, m);
        Assert.Equal("", H(NoAccessMessage.Block(m)));
    }

    [Fact]
    public void Blank_or_spaces_only_is_the_standard_wording()
    {
        var m = NoAccessMessage.From(Set((NoAccessMessage.HeadingSetting, "   "), (NoAccessMessage.BodySetting, " \r\n \t "), ("NoAccessBody2", "")));
        Assert.False(m.Custom);
        Assert.Equal("", H(NoAccessMessage.Block(m)));
    }

    [Fact]
    public void Leaving_the_names_out_has_no_effect_without_a_message_of_ones_own() =>
        Assert.True(NoAccessMessage.From(Set((NoAccessMessage.AdminsSetting, "0"))).ShowAdministrators);

    [Fact]
    public void Saving_the_form_blank_writes_nothing_on_a_site_that_set_nothing()
    {
        var values = NoAccessMessage.ToSettings("  ", "\r\n", showAdministrators: true);
        Assert.All(values, kv => Assert.Null(kv.Value));
        Assert.Contains(NoAccessMessage.HeadingSetting, values.Keys);
        Assert.All(NoAccessMessage.BodyRows, r => Assert.Contains(r, values.Keys));
    }

    [Fact]
    public void The_start_page_keeps_its_standard_wording_word_for_word()
    {
        var index = Source.Read("Pages", "Index.cshtml");
        Assert.Contains("<div class=\"denied\"><b>No access yet.</b> No section of the dashboard is granted to you. An administrator grants sections in Admin › Access.", index);
        Assert.Equal("No access yet.", NoAccessMessage.StandardHeading);
        Assert.Equal("No section of the dashboard is granted to you. An administrator grants sections in Admin › Access.", NoAccessMessage.StandardBody);
        /* The standard wording is the branch taken whenever no message of an administrator's own is set. */
        Assert.Contains("@if (Model.NoAccess && own.Custom)", index);
        Assert.Contains("else if (Model.NoAccess)", index);
    }

    /* ---- A message of one's own ---- */

    [Fact]
    public void A_heading_or_a_body_alone_is_a_message_of_ones_own_and_the_names_follow_by_default()
    {
        var heading = NoAccessMessage.From(Set((NoAccessMessage.HeadingSetting, " Ask for access ")));
        Assert.True(heading.Custom);
        Assert.Equal("Ask for access", heading.Heading);
        Assert.Null(heading.Body);
        Assert.True(heading.ShowAdministrators);
        var body = NoAccessMessage.From(Set((NoAccessMessage.BodySetting, "Write to avery.morgan@contoso.com"), (NoAccessMessage.AdminsSetting, "0")));
        Assert.True(body.Custom);
        Assert.False(body.ShowAdministrators);
    }

    [Fact]
    public void A_refused_page_adds_the_heading_and_the_words_under_its_reason()
    {
        var block = H(NoAccessMessage.Block(new("Ask for access", "Use https://help.contoso.com/access\nor write to avery.morgan@contoso.com.", true)));
        Assert.Equal("<div class=\"own\"><p><b>Ask for access</b></p>" +
                     "<p>Use <a href=\"https://help.contoso.com/access\" rel=\"noopener noreferrer\">https://help.contoso.com/access</a></p>" +
                     "<p>or write to <a href=\"mailto:avery.morgan@contoso.com\">avery.morgan@contoso.com</a>.</p></div>", block);
    }

    /* ---- Safe rendering ---- */

    [Fact]
    public void Each_line_is_a_paragraph_and_blank_lines_are_dropped() =>
        Assert.Equal("<p>One</p><p>Two</p><p>Three</p>", Render("One\r\n\r\nTwo\rThree\n\n"));

    [Theory]
    [InlineData("<script>alert(1)</script>", "<p>&lt;script&gt;alert(1)&lt;/script&gt;</p>")]
    [InlineData("<img src=x onerror=alert(1)>", "<p>&lt;img src=x onerror=alert(1)&gt;</p>")]
    [InlineData("Say \"hi\" & 'bye'", "<p>Say &quot;hi&quot; &amp; &#39;bye&#39;</p>")]
    [InlineData("javascript:alert(1)", "<p>javascript:alert(1)</p>")]
    [InlineData("data:text/html,<script>alert(1)</script>", "<p>data:text/html,&lt;script&gt;alert(1)&lt;/script&gt;</p>")]
    [InlineData("vbscript:msgbox(1) file:///c:/windows/win.ini ftp://files.contoso.com", "<p>vbscript:msgbox(1) file:///c:/windows/win.ini ftp://files.contoso.com</p>")]
    [InlineData("www.contoso.com and //contoso.com/x", "<p>www.contoso.com and //contoso.com/x</p>")]
    public void Html_and_other_addresses_stay_text(string text, string expected) => Assert.Equal(expected, Render(text));

    [Fact]
    public void A_web_address_cannot_break_out_of_its_link()
    {
        var html = Render("https://help.contoso.com/a\"onmouseover=\"alert(1) and <a href=\"javascript:alert(1)\">https://help.contoso.com/b</a>");
        Assert.Contains("<a href=\"https://help.contoso.com/a\" rel=\"noopener noreferrer\">https://help.contoso.com/a</a>&quot;onmouseover=&quot;alert(1)", html);
        Assert.Contains("&lt;a href=&quot;javascript:alert(1)&quot;&gt;<a href=\"https://help.contoso.com/b\" rel=\"noopener noreferrer\">https://help.contoso.com/b</a>&lt;/a&gt;", html);
        Assert.DoesNotContain("href=\"javascript", html);
        Assert.DoesNotContain("<script", html);
        Assert.DoesNotContain("onmouseover=\"", html);
    }

    [Theory]
    [InlineData("See https://help.contoso.com/access.", "<p>See <a href=\"https://help.contoso.com/access\" rel=\"noopener noreferrer\">https://help.contoso.com/access</a>.</p>")]
    [InlineData("(https://help.contoso.com/access)", "<p>(<a href=\"https://help.contoso.com/access\" rel=\"noopener noreferrer\">https://help.contoso.com/access</a>)</p>")]
    [InlineData("http://intranet.contoso.com/form?a=1&b=2", "<p><a href=\"http://intranet.contoso.com/form?a=1&amp;b=2\" rel=\"noopener noreferrer\">http://intranet.contoso.com/form?a=1&amp;b=2</a></p>")]
    [InlineData("HTTPS://HELP.CONTOSO.COM", "<p><a href=\"HTTPS://HELP.CONTOSO.COM\" rel=\"noopener noreferrer\">HTTPS://HELP.CONTOSO.COM</a></p>")]
    [InlineData("mailto:avery.morgan@contoso.com", "<p><a href=\"mailto:avery.morgan@contoso.com\">mailto:avery.morgan@contoso.com</a></p>")]
    [InlineData("Write to avery.morgan@contoso.com, or call.", "<p>Write to <a href=\"mailto:avery.morgan@contoso.com\">avery.morgan@contoso.com</a>, or call.</p>")]
    public void Web_and_email_addresses_become_links(string text, string expected) => Assert.Equal(expected, Render(text));

    [Fact]
    public void Very_long_text_is_encoded_whole_and_quickly()
    {
        var odd = string.Concat(Enumerable.Repeat("a@a.a@<b>https://\"x", 20_000)) + new string('a', 50_000) + "@" + new string('-', 50_000);
        var clock = Stopwatch.StartNew();
        var html = Render(odd);
        clock.Stop();
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"took {clock.Elapsed}");
        Assert.DoesNotContain("<b>", html);
        Assert.StartsWith("<p>", html);
        Assert.EndsWith("</p>", html);
    }

    /* ---- Length and storage ---- */

    [Fact]
    public void Too_long_is_refused_in_plain_words()
    {
        NoAccessMessage.ToSettings(new string('h', NoAccessMessage.MaxHeading), new string('b', NoAccessMessage.MaxBody), true);
        var heading = Assert.Throws<ArgumentException>(() => NoAccessMessage.ToSettings(new string('h', NoAccessMessage.MaxHeading + 1), null, true));
        Assert.StartsWith("the heading is at most 100 characters", heading.Message);
        var body = Assert.Throws<ArgumentException>(() => NoAccessMessage.ToSettings(null, new string('b', NoAccessMessage.MaxBody + 1), true));
        Assert.StartsWith("the message is at most 2,000 characters", body.Message);
        Assert.Null(body.ParamName);
    }

    [Fact]
    public void A_line_break_counts_as_one_character()
    {
        var lines = string.Join("\r\n", Enumerable.Repeat(new string('b', 99), 20));   // 20 x 99 + 19 = 1,999
        NoAccessMessage.ToSettings(null, lines, true);
    }

    [Fact]
    public void A_long_body_is_kept_across_rows_and_read_back_exactly()
    {
        /* Spaces and an emoji at the cuts, which a trimmed or split row would lose. */
        var body = new string('x', NoAccessMessage.RowLength - 1) + "\U0001F600" + " " + new string('y', NoAccessMessage.RowLength - 2) + " \n" +
                   string.Concat(Enumerable.Repeat("Write to avery.morgan@contoso.com ", 40))[..(NoAccessMessage.MaxBody - 2 * NoAccessMessage.RowLength - 3)].TrimEnd() + "z";
        Assert.True(body.Length <= NoAccessMessage.MaxBody);
        var values = NoAccessMessage.ToSettings("Ask", body, false);
        Assert.All(values.Values, v => Assert.True(v is null || v.Length <= NoAccessMessage.RowLength));
        Assert.All(values.Values, v => Assert.False(v is { Length: > 0 } && char.IsHighSurrogate(v[^1])));
        var read = NoAccessMessage.From(values);
        Assert.Equal(body, read.Body);
        Assert.Equal("Ask", read.Heading);
        Assert.False(read.ShowAdministrators);
        Assert.Equal("0", values[NoAccessMessage.AdminsSetting]);
    }

    [Fact]
    public void The_longest_body_fits_the_rows_whatever_its_characters()
    {
        var emoji = string.Concat(Enumerable.Repeat("\U0001F600", NoAccessMessage.MaxBody / 2));
        var values = NoAccessMessage.ToSettings(null, emoji, true);
        Assert.Equal(emoji, NoAccessMessage.From(values).Body);
        var shifted = "a" + emoji[..^2];
        Assert.Equal(shifted, NoAccessMessage.From(NoAccessMessage.ToSettings(null, shifted, true)).Body);
    }

    [Fact]
    public void A_heading_stays_on_one_line() =>
        Assert.Equal("Ask for access", NoAccessMessage.Heading(" Ask\r\n for\t access "));

    /* ---- The save: an audited admin change, open to the same people as Rules' other settings ---- */

    [Fact]
    public void It_is_saved_on_Rules_as_an_audited_admin_change()
    {
        var page = Source.Read("Pages", "Admin", "NoAccess.cs");
        Assert.Contains("public sealed partial class AccessModel", page);
        Assert.Contains("public Task<IActionResult> OnPostNoAccessAsync(string? NoAccessHeading, string? NoAccessBody, string? NoAccessAdmins) => AdminChangeAsync(async () =>", page);
        Assert.Contains("NoAccessMessage.ToSettings(NoAccessHeading, NoAccessBody, NoAccessAdmins is not null)", page);
        Assert.Contains("S.Settings.Invalidate();", page);
        Assert.Contains("Form(\"noaccess\",", page);
        /* Shown on the Rules tab, beside the other settings there. */
        var admin = Source.Read("Pages", "Admin", "Admin.cs");
        Assert.Contains("if (On(\"rules\")) await BuildRulesAsync();", admin);
        var rules = admin[admin.IndexOf("async Task BuildRulesAsync()", StringComparison.Ordinal)..];
        Assert.Contains("await BuildNoAccessAsync(set);", rules[..rules.IndexOf("\n    }", StringComparison.Ordinal)]);
    }

    [Fact]
    public void It_is_open_to_the_same_people_as_the_other_settings_on_Rules()
    {
        var admin = Source.Read("Pages", "Admin", "Admin.cs");
        /* Every Access handler but the Profiles part's ("profile...") needs the Access page: the settings, the limit, and this. */
        Assert.Contains("protected override bool MayChangeAdmin => Request.Query[\"handler\"].ToString().StartsWith(\"profile\", StringComparison.OrdinalIgnoreCase) ? MayProfiles : MayPeople;", admin);
        Assert.False("noaccess".StartsWith("profile", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("OnPostSettingsAsync(string? OrgTopUpn, int MinGroupSize)", admin);
        /* An admin change is refused, and audited as refused, to anyone the page's rule does not let change it. */
        var page = Source.Read("Pages", "InsightsPage.cs");
        var change = page[page.IndexOf("protected async Task<IActionResult> AdminChangeAsync(bool transactional", StringComparison.Ordinal)..];
        change = change[..change.IndexOf("\n    }", StringComparison.Ordinal)];
        Assert.Contains("if (!await PrepareAsync()) return Page();", change);
        Assert.Contains("if (!MayChangeAdmin)", change);
        Assert.Contains("\"admin change refused\"", change);
        Assert.Contains("AuditedAsync(\"Admin\", transactional, change)", change);
    }

    [Fact]
    public void Every_field_is_explained_and_named_as_its_setting()
    {
        Assert.Equal("NoAccessHeading", NoAccessMessage.HeadingSetting);
        Assert.Equal("NoAccessBody", NoAccessMessage.BodySetting);
        Assert.Equal("NoAccessAdmins", NoAccessMessage.AdminsSetting);
        foreach (var name in new[] { NoAccessMessage.HeadingSetting, NoAccessMessage.BodySetting, NoAccessMessage.AdminsSetting })
            Assert.True(FieldTips.Fixed.ContainsKey(name), name);
        Assert.Contains("standard wording", FieldTips.Fixed[NoAccessMessage.HeadingSetting]);
        var page = Source.Read("Pages", "Admin", "NoAccess.cs");
        Assert.Contains("<textarea name=\\\"{NoAccessMessage.BodySetting}\\\"", page);
        Assert.Contains("FieldTip(NoAccessMessage.HeadingSetting,", page);
        Assert.Contains("FieldTip(NoAccessMessage.BodySetting,", page);
        Assert.Contains("FieldTip(NoAccessMessage.AdminsSetting,", page);
        var guide = Repo("docs", "OPERATIONS.md");
        Assert.Contains("NoAccessHeading", guide);
        Assert.Contains("NoAccessBody", guide);
        Assert.Contains("NoAccessAdmins", guide);
    }

    /* ---- The places that show it ---- */

    [Fact]
    public void A_refused_report_or_Admin_page_keeps_its_reason_and_adds_the_message()
    {
        foreach (var view in new[] { Source.Read("Pages", "Shared", "_Report.cshtml"), Source.Read("Pages", "NotFound.cshtml"), Source.Read("Pages", "Index.cshtml") })
        {
            Assert.Contains("await NoAccessMessage.ForAsync(", view);
            var reason = view.IndexOf("<b>Not available to you.</b> @Model.Denied", StringComparison.Ordinal);
            Assert.True(reason >= 0);
            Assert.True(view.IndexOf("@NoAccessMessage.Block(own)", reason, StringComparison.Ordinal) > reason);
            Assert.Contains("@if (own.ShowAdministrators && Model.Administrators.Count > 0)", view);
            Assert.DoesNotContain("Html.Raw(own", view);
            Assert.DoesNotContain("Html.Raw(NoAccess", view);
        }
    }

    [Fact]
    public void Copilot_Seat_Management_refusal_page_keeps_its_reasons_and_adds_the_message()
    {
        var denied = Source.Read("Pages", "Workbench", "AccessDenied.cshtml");
        Assert.Contains("NoAccessMessage.Block(await CopilotInsights.Infrastructure.NoAccessMessage.ForAsync(HttpContext))", denied);
        /* Under the reason in both of its forms (seats only, the whole Workbench), and not on a page turned off for everyone. */
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(denied, @"^\s*@own\s*$", System.Text.RegularExpressions.RegexOptions.Multiline).Count);
        Assert.Contains("var own = off is null ?", denied);
        Assert.Contains("Copilot seats also needs Copilot Seat Management opened for the person in Admin › Access", denied);
        Assert.Contains("an administrator grants in Admin › Access", denied);
        Assert.DoesNotContain("Html.Raw", denied);
    }

    [Fact]
    public void The_start_page_shows_the_message_in_place_of_the_standard_wording()
    {
        var index = Source.Read("Pages", "Index.cshtml");
        Assert.Contains("var own = Model.NoAccess ? await NoAccessMessage.ForAsync(HttpContext) : NoAccessMessage.Message.Standard;", index);
        Assert.Contains("<b>@(own.Heading ?? NoAccessMessage.StandardHeading)</b> @NoAccessMessage.Html(own.Body ?? NoAccessMessage.StandardBody)", index);
    }
}
