using System.Text;
using CopilotInsights.Data;
using CopilotInsights.Infrastructure;
using CopilotInsights.Pages;
using Xunit;

namespace CopilotInsights.Tests;

/// <summary>
/// A person is found by a first name, a last name or an email address in every box that takes one, from the page's own
/// list; and a person's record says plainly whether they hold a Copilot license today.
/// </summary>
public class Release401Tests
{
    static string Repo(params string[] path)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "CHANGELOG.md"))) dir = dir.Parent;
        return File.ReadAllText(Path.Combine([dir!.FullName, .. path]));
    }

    static string Source(params string[] path) => Repo(["dashboard", "CopilotInsights", .. path]);

    [Fact]
    public void The_release_is_named_in_the_changelog_the_upgrade_check_and_whats_new()
    {
        Assert.Equal("4.0.1", InsightsRelease.Version);
        Assert.Contains("## [4.0.1]", Repo("CHANGELOG.md"));
        var check = Repo("tools", "upgrade-check.psd1");
        Assert.Contains("Version = '4.0.1'", check);
        Assert.Contains("DashboardText = 'Find a person by last name or email'", check);
        Assert.Contains("@{ Path = 'dashboard\\CopilotInsights\\Data\\PersonLookup.cs'; Contains = 'ud.Mail LIKE @starts' }", check);
        Assert.Equal("Find a person by last name or email", WhatsNew.Items[0].Title);
        Assert.InRange(WhatsNew.Items.Count, 1, 6);
    }

    [Theory]
    [InlineData("William Smith", "william.smith@contoso.com", "bill.smith@contoso.com", "bil", true)]   // the address, not the name
    [InlineData("William Smith", "william.smith@contoso.com", "bill.smith@contoso.com", "smi", true)]   // the last name
    [InlineData("William Smith", "william.smith@contoso.com", "bill.smith@contoso.com", "wil", true)]   // the first name
    [InlineData("William Smith", "wsmith@contoso.com", null, "wsm", true)]                               // the sign-in
    [InlineData("William Smith", "william.smith@contoso.com", "bill.smith@contoso.com", "ill", false)]  // not inside a word
    [InlineData("William Smith", "william.smith@contoso.com", null, "bil", false)]                      // no address loaded
    public void A_person_matches_by_first_or_last_name_sign_in_or_email_address(string name, string upn, string? mail, string term, bool found) =>
        Assert.Equal(found, PersonLookup.Matches(name, upn, mail, term));

    [Fact]
    public void Every_kind_of_lookup_searches_the_email_address_from_its_start_where_the_directory_is_loaded()
    {
        var src = Source("Data", "PersonLookup.cs");
        /* One rule for every kind of box: the name's first or last word, the sign-in, then the address by its index. */
        /* Only where the site's account may read the directory: a missing grant leaves the name search working. */
        Assert.Contains("var directory = await db.ScalarAsync<int?>(\"SELECT HAS_PERMS_BY_NAME(N'audit.UserDirectory', N'OBJECT', N'SELECT');\") == 1;", src);
        Assert.Contains(@"(directory ? @"" OR {1} IN (SELECT ud.UserPrincipalName FROM audit.UserDirectory AS ud WHERE ud.Mail LIKE @starts ESCAPE '\')"" : """")", src);
        Assert.DoesNotContain("const string Named", src);
        /* Each of the five queries reads the address to show it, and none scans the address for a word inside it. */
        Assert.Equal(5, src.Split("{Mail(\"").Length - 1);
        Assert.DoesNotContain("ud.Mail LIKE @word", src);
        Assert.DoesNotContain("LIKE '%' + ", src);
    }

    [Fact]
    public void The_list_shows_each_persons_department_and_address_and_for_a_manager_the_team()
    {
        Assert.Equal("Finance · bill.smith@contoso.com",
            PersonLookup.Detail(new PersonMatch("william.smith@contoso.com", "William Smith", "Finance", 0, "bill.smith@contoso.com"), team: false));
        Assert.Equal("william.smith@contoso.com · 1,240 people",
            PersonLookup.Detail(new PersonMatch("william.smith@contoso.com", "William Smith", " ", 1240), team: true));
        Assert.Equal("Finance · x@contoso.com · 1 person", PersonLookup.Detail(new PersonMatch("x@contoso.com", null, "Finance", 1), team: true));
        var page = Source("Pages", "InsightsPage.cs");
        Assert.Contains("name = p.Name ?? p.Upn, detail = CopilotInsights.Data.PersonLookup.Detail(p, team),", page);
        /* The label stays for an older script still cached in a browser. */
        Assert.Contains("value = p.Upn, label = CopilotInsights.Data.PersonLookup.Label(p, team),", page);
    }

    [Fact]
    public void A_box_that_takes_a_person_has_its_own_list_not_the_browsers()
    {
        var page = Source("Pages", "InsightsPage.cs");
        var box = page[page.IndexOf("protected string PersonBox(", StringComparison.Ordinal)..];
        box = box[..box.IndexOf("int _boxes;", StringComparison.Ordinal)];
        /* The browser's datalist kept only the names that begin with what was typed: a last name or an address found nothing. */
        Assert.DoesNotContain("datalist", box);
        Assert.DoesNotContain("list=\\\"", box);
        Assert.Contains("role=\\\"combobox\\\" aria-autocomplete=\\\"list\\\" aria-expanded=\\\"false\\\" aria-controls=\\\"{id}\\\"", box);
        Assert.Contains("<span class=\\\"lookup-list\\\" id=\\\"{id}\\\" role=\\\"listbox\\\" hidden></span>", box);
        Assert.Contains("placeholder=\\\"3 letters of a name or email\\\"", box);

        var js = Source("wwwroot", "site.js");
        var script = js[js.IndexOf("document.querySelectorAll('input[data-lookup][aria-controls]')", StringComparison.Ordinal)..];
        script = script[..script.IndexOf("document.querySelectorAll('input[data-lookup][list]')", StringComparison.Ordinal)];
        foreach (var key in new[] { "'ArrowDown'", "'ArrowUp'", "'Enter'", "'Escape'" })
            Assert.Contains(key, script);
        /* Text only: names and addresses are never written as markup. */
        Assert.Contains("n.textContent = r.name || r.label || r.value;", script);
        Assert.Contains("d.textContent = r.detail;", script);
        Assert.DoesNotContain("innerHTML", script);
        /* Once the words change, the people offered for the old ones go at once (Enter cannot choose one while the new
           search is on its way), and a reply is shown only if the box still holds the words it answers. */
        Assert.Contains("if (q !== shown) { rows = []; shown = ''; close(); }", script);
        Assert.Contains("if (asked === q && words() === q && document.activeElement === box) offer(found, q);", script);
        /* A closed list opens again with the down arrow: the same people for the same words, else a new search. */
        Assert.Contains("if (rows.length && words() === shown) show();", script);
        Assert.Contains("else { shown = ''; asked = ''; box.dispatchEvent(new Event('input')); }", script);
        Assert.True(Encoding.UTF8.GetByteCount(script) == script.Length, "site.js stays ASCII");
        /* The group box in Admin keeps the browser's own list. */
        Assert.Contains("<datalist id=\\\"entra-groups\\\"></datalist>", Source("Pages", "Admin", "Admin.cs"));
        Assert.Contains(".lookup-list {", Source("wwwroot", "site.css"));
    }

    [Fact]
    public void Every_box_that_takes_a_person_says_name_or_email()
    {
        Assert.Contains("Type three letters of the person's first or last name or email address and choose", Source("Pages", "PeopleReports.cs"));
        Assert.Contains("Type three letters of the manager's first or last name or email address and choose", Source("Pages", "Leadership", "Compare.cs"));
        foreach (var guide in new[] { "DASHBOARD.md", "OPERATIONS.md" })
            Assert.Contains("type three letters of their first name, their last name or their email address", Repo("docs", guide));
    }

    [Fact]
    public void The_Workbench_finder_searches_the_email_address_too()
    {
        var sql = Source("Pages", "Workbench", "People.cshtml.cs");
        Assert.Equal(2, sql.Split("(p.DisplayName LIKE @like OR p.Upn LIKE @prefix OR d.Mail LIKE @prefix)").Length - 1);
        Assert.Contains("by name, sign-in or email address.", Source("Pages", "Workbench", "_FindPerson.cshtml"));
    }

    [Theory]
    [InlineData("Licensed", "2026-03-02", "Licensed since 2026-03-02")]
    [InlineData("Licensed", null, "Licensed, start date not known")]
    [InlineData("Not licensed", null, "Not licensed")]
    [InlineData("Not licensed", "2025-01-06", "Not licensed")]   // a date left from a license taken away is not shown
    [InlineData("Unknown", null, "Not known")]
    [InlineData(null, null, "Not known")]
    public void A_persons_license_is_never_a_bare_blank(string? today, string? since, string shown) =>
        Assert.Equal(shown, LicensedSince.State(today, since is null ? null : DateTime.Parse(since, System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public void The_records_summary_shows_the_license_as_a_tag_with_since_when()
    {
        Assert.Equal("<span class=\"tag good\">Licensed</span><span class=\"psub\">since 2026-03-02</span>",
            LicensedSince.Summary("Licensed", new DateTime(2026, 3, 2), true).Value);
        Assert.Equal("<span class=\"tag good\">Licensed</span><span class=\"psub\">since 2026-03-02, on a disabled account</span>",
            LicensedSince.Summary("Licensed", new DateTime(2026, 3, 2), false).Value);
        Assert.Equal("<span class=\"tag\">Not licensed</span><span class=\"psub\">no Copilot license today</span>",
            LicensedSince.Summary("Not licensed", null, true).Value);
        Assert.Equal("<span class=\"tag\">Not known</span><span class=\"psub\">not read by the license tool yet</span>",
            LicensedSince.Summary("Unknown", null, null).Value);
        Assert.Equal("Copilot license", LicensedSince.Field);
        Assert.DoesNotContain("Blank", LicensedSince.Help);

        /* Person record and the Workbench's page for a line's seat holder read the same column and say it the same way. */
        foreach (var page in new[] { Source("Pages", "PeopleReports.cs"), Source("Pages", "Workbench", "Registry", "SeatPerson.cshtml.cs") })
        {
            Assert.Contains("du.AccountEnabled, du.LicensedSinceUtc, du.CopilotLicenseToday, du.FirstSeenUtc", page);
            Assert.Contains("CopilotInsights.Data.LicensedSince.Summary(who.CopilotLicenseToday, who.LicensedSinceUtc, who.AccountEnabled)", page);
            Assert.Contains("(CopilotInsights.Data.LicensedSince.Field, CopilotInsights.Data.LicensedSince.Help),", page);
            Assert.Contains("d.Rows.Add([\"Licensed since\", CopilotInsights.Data.LicensedSince.Cell(who.CopilotLicenseToday, who.LicensedSinceUtc)]);", page);
            Assert.Contains("HtmlString h => h.Value ?? \"\",", page);
            Assert.DoesNotContain("Blank for someone with no Copilot license", page);
        }
        Assert.Equal("Not licensed", LicensedSince.Cell("Not licensed", new DateTime(2025, 1, 6)));
        Assert.Equal(new DateTime(2026, 3, 2), LicensedSince.Cell("Licensed", new DateTime(2026, 3, 2)));
    }
}
