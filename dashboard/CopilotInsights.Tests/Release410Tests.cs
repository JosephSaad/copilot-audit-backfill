using System.Text.RegularExpressions;
using CopilotInsights.Data;
using CopilotInsights.Infrastructure;
using CopilotInsights.Pages;
using Xunit;

namespace CopilotInsights.Tests;

/// <summary>
/// Owners on the Reporting Directory, kept in the database and found entry first, then section, then the whole
/// directory; and the business wins read from a SharePoint list, counted as validated only with a date, in hours and
/// counts (never money), and kept apart from every usage figure.
/// </summary>
public class Release410Tests
{
    static string Repo(params string[] path)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "CHANGELOG.md"))) dir = dir.Parent;
        return File.ReadAllText(Path.Combine([dir!.FullName, .. path]));
    }

    static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "CHANGELOG.md"))) dir = dir.Parent;
        return dir!.FullName;
    }

    static string Source(params string[] path) => Repo(["dashboard", "CopilotInsights", .. path]);

    static DirectoryOwner O(string scope, string key, string owner) => new(scope, key, owner, null, "admin", DateTime.UtcNow);

    static BusinessWin W(string status, decimal? amount, string? unit, string? team = "Finance") =>
        new(1, "A win", null, team, null, null, null, null, amount, null, unit, null, null, status, null, null, null, null, null, null, null, null);

    /* ---- Owners ---- */

    [Fact]
    public void An_entry_takes_its_own_owner_then_its_sections_then_the_whole_directorys()
    {
        var owners = new DirectoryOwners([
            O(DirectoryOwners.ScopeDirectory, DirectoryOwners.Whole, "Data and analytics team"),
            O(DirectoryOwners.ScopeSection, "licenses", "License management"),
            O(DirectoryOwners.ScopeEntry, "M-210", "Adoption lead")]);
        Assert.Equal(("Adoption lead", DirectoryOwners.ScopeEntry), owners.Of("m-210", "licenses") is { } a ? (a.Owner.Owner, a.From) : default);
        Assert.Equal(("License management", DirectoryOwners.ScopeSection), owners.Of("T-001", "LICENSES") is { } b ? (b.Owner.Owner, b.From) : default);
        Assert.Equal(("Data and analytics team", DirectoryOwners.ScopeDirectory), owners.Of("D-03", null) is { } c ? (c.Owner.Owner, c.From) : default);
        Assert.Null(DirectoryOwners.Empty.Of("T-001", "licenses"));
        Assert.Equal("", DirectoryOwners.Empty.Line(Glossary.Current, "T-001", null));
        Assert.Equal(DirectoryOwners.ScopeDirectory, owners.All[0].Scope);
    }

    [Fact]
    public void An_owner_is_a_team_or_a_role_not_a_person_and_not_too_long()
    {
        Assert.Equal("Center of Excellence", DirectoryOwners.CleanOwner("  Center of Excellence "));
        Assert.Throws<ArgumentException>(() => DirectoryOwners.CleanOwner(" "));
        Assert.Throws<ArgumentException>(() => DirectoryOwners.CleanOwner("someone@contoso.com"));
        Assert.Throws<ArgumentException>(() => DirectoryOwners.CleanOwner(new string('x', DirectoryOwners.OwnerMax + 1)));
        Assert.Equal("coe@contoso.com", DirectoryOwners.CleanContact(" coe@contoso.com "));
        Assert.Null(DirectoryOwners.CleanContact(""));
        Assert.Throws<ArgumentException>(() => DirectoryOwners.CleanContact(new string('x', DirectoryOwners.ContactMax + 1)));
    }

    [Fact]
    public void Owners_are_set_by_glossary_managers_audited_and_shown_under_every_entry()
    {
        var page = Source("Pages", "GlossaryPage.cs");
        Assert.Contains("new(\"owners\", \"Owners\")", page);
        Assert.Contains("OnPostOwnerAsync", page);
        Assert.Contains("OnPostRemoveOwnerAsync", page);
        Assert.Contains("Viewer.ManagesGlossary", page);
        Assert.Contains("RoleChangeAsync(", page);
        Assert.Contains("CsvTable", page);
        /* Terms on this page shows the owner too, from the same rows. */
        var terms = Source("Pages", "GlossaryTerms.cs");
        Assert.Contains("DirectoryOwners.ReadAsync(db)", terms);
        var js = Source("wwwroot", "site.js");
        Assert.Contains("function ownerLine(d, t)", js);
        Assert.Contains("ownerLine(d, t);", js);
        /* The site may change owners, and only owners, in the directory's tables. */
        var grants = Repo("sql", "Create-CopilotOperationsSchema.sql");
        Assert.Contains("GRANT INSERT, UPDATE, DELETE ON dash.DirectoryOwner TO CopilotInsightsApp", grants);
        Assert.Contains("## Who owns each entry", Repo("docs", "REPORTING-DIRECTORY-PROCESS.md"));
    }

    /* ---- Business wins ---- */

    [Fact]
    public void Validated_hours_a_year_add_only_validated_wins_in_hours_a_year()
    {
        var wins = new[]
        {
            W(BusinessWins.Validated, 100, "HoursYear"),
            W(BusinessWins.Validated, 40, "HoursOnce"),
            W(BusinessWins.Validated, 12, "Percent"),
            W(BusinessWins.Claimed, 900, "HoursYear"),
            W(BusinessWins.UnderReview, 50, "HoursYear"),
            W(BusinessWins.Rejected, 70, "HoursYear"),
            W(BusinessWins.Validated, null, "HoursYear"),
        };
        Assert.Equal(100m, BusinessWins.ValidatedHoursAYear(wins));
        Assert.Equal(2, wins.Count(BusinessWins.Awaiting));
        Assert.Equal("12%", BusinessWins.AmountText(wins[2]));
        Assert.Equal("", BusinessWins.AmountText(wins[6]));
    }

    [Fact]
    public void Evidence_links_only_to_web_addresses()
    {
        Assert.Equal("https://contoso.sharepoint.com/sites/coe/win.docx", BusinessWins.EvidenceHref(" https://contoso.sharepoint.com/sites/coe/win.docx "));
        Assert.NotNull(BusinessWins.EvidenceHref("http://intranet.contoso.com/a"));
        Assert.Null(BusinessWins.EvidenceHref("javascript:alert(1)"));
        Assert.Null(BusinessWins.EvidenceHref("file://server/share/a.docx"));
        Assert.Null(BusinessWins.EvidenceHref("see the team site"));
        Assert.Null(BusinessWins.EvidenceHref(null));
    }

    [Fact]
    public void A_status_word_list_falls_back_to_its_default_and_metric_numbers_split_once_each()
    {
        Assert.Equal(["Validated", "Approved", "Confirmed"], BusinessWins.Words(" ", BusinessWins.DefaultValidatedWords));
        Assert.Equal(["Signed off"], BusinessWins.Words("Signed off;", BusinessWins.DefaultValidatedWords));
        Assert.Equal(["M-210", "M-001"], BusinessWins.MetricRefs("M-210; M-001, m-210"));
    }

    [Fact]
    public void No_usage_adoption_or_license_figure_reads_the_wins()
    {
        /* The wins are the business's own account: read by their two pages and an agent's count of them, nowhere else. */
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            Path.Combine("Data", "BusinessWins.cs"), Path.Combine("Pages", "Leadership", "BusinessWins.cs"),
            Path.Combine("Pages", "Admin", "BusinessWins.cs"), Path.Combine("Pages", "Agents", "Agents.cs"),
        };
        var root = Path.Combine(RepoRoot(), "dashboard", "CopilotInsights");
        var readers = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar))
            .Where(f => File.ReadAllText(f).Contains("dash.BusinessWin", StringComparison.OrdinalIgnoreCase))
            .Select(f => Path.GetRelativePath(root, f)).ToList();
        Assert.NotEmpty(readers);
        Assert.All(readers, f => Assert.Contains(f, allowed));
        /* Nor does the nightly refresh that builds the usage tables. */
        Assert.DoesNotContain("BusinessWin", Repo("sql", "Create-CopilotDashboardProcedure.sql"));
    }

    [Fact]
    public void The_wins_carry_no_money_and_a_unit_is_one_of_four()
    {
        var schema = Repo("sql", "Create-CopilotDashboardSchema.sql");
        Assert.Contains("CHECK (Unit IN ('HoursYear', 'HoursOnce', 'Count', 'Percent'))", schema);
        Assert.Contains("CHECK (Status IN ('Claimed', 'UnderReview', 'Validated', 'Rejected'))", schema);
        var page = Source("Pages", "Leadership", "BusinessWins.cs");
        Assert.DoesNotContain("Currency", page);
        Assert.DoesNotContain("Fmt.Money", page);
    }

    [Fact]
    public void The_wins_page_names_its_metrics_and_names_people_only_where_leadership_names_are_allowed()
    {
        var page = Source("Pages", "Leadership", "BusinessWins.cs");
        foreach (var m in new[] { "validated-business-wins", "validated-hours-a-year", "wins-awaiting-validation", "teams-with-a-validated-win" })
        {
            Assert.Contains($"\"{m}\"", page);
            Assert.NotNull(Glossary.Current.Metric(m));
        }
        Assert.Contains("!PrivacyMode && Viewer.NamesIn(Sections.Leadership)", page);
        Assert.Contains("NeedsWholeOrganization => true", page);
        foreach (var t in new[] { "business-win", "claimed-win", "validated-win", "directory-owner" }) Assert.NotNull(Glossary.Current.Get(t));
        Assert.NotNull(Glossary.Current.Source("business-wins"));
        Assert.Contains(Nav.Groups.SelectMany(g => g.Pages), p => p.Path == BusinessWins.Address && p.WholeOrg);
        Assert.Contains(Nav.Groups.SelectMany(g => g.Pages), p => p.Path == BusinessWins.AdminAddress && p.Admin);
    }

    [Fact]
    public void The_site_may_save_the_wins_list_settings_and_the_tracker_settings_it_could_not_before()
    {
        var grants = Repo("sql", "Create-CopilotOperationsSchema.sql");
        Assert.Contains("GRANT UPDATE ON dash.BusinessWinColumn TO CopilotInsightsApp", grants);
        Assert.Contains("GRANT UPDATE ON dash.AgentTrackerColumn TO CopilotInsightsApp", grants);
        Assert.Contains("GRANT INSERT, UPDATE, DELETE ON dash.AgentTrackerControlColumn TO CopilotInsightsApp", grants);
        /* The wins themselves are written by the import only. */
        Assert.DoesNotMatch(new Regex(@"GRANT [A-Z, ]*(INSERT|UPDATE|DELETE)[A-Z, ]* ON dash\.BusinessWin TO"), grants);
    }

    [Fact]
    public void A_status_list_is_never_saved_empty_so_the_import_never_falls_back_to_its_starting_words()
    {
        var page = Source("Pages", "Admin", "BusinessWins.cs");
        Assert.Contains("if (v is null) throw new ArgumentException($\"{label}: give at least one status.", page);
        Assert.Contains("a status means one thing", page);
    }

    /* ---- The release ---- */

    [Fact]
    public void The_release_is_named_in_the_changelog_the_upgrade_check_and_whats_new()
    {
        Assert.Equal("4.1.0", InsightsRelease.Version);
        Assert.Contains("## [4.1.0]", Repo("CHANGELOG.md"));
        var check = Repo("tools", "upgrade-check.psd1");
        Assert.Contains("Version = '4.1.0'", check);
        Assert.Contains("DashboardText = 'Business wins from your SharePoint list'", check);
        Assert.Equal("Business wins from your SharePoint list", WhatsNew.Items[0].Title);
        Assert.InRange(WhatsNew.Items.Count, 1, 6);
    }
}
