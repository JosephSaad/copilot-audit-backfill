using Governance.Web.Infrastructure;
using Xunit;
using P = Governance.Web.Infrastructure.SeatAuditRules.Person;
using M = Governance.Web.Infrastructure.SeatAuditRules.Mapping;

namespace CopilotInsights.Tests;

/// <summary>
/// New hire report: a seat holder Entra ID has no hire date for is dated by the day their on-premises AD account was
/// created, which the nightly directory load records for everyone. Before, that date was read only for holders with no
/// manager in the directory, so a new joiner who had a manager could never be a new hire.
/// </summary>
public class NewHireDatesTests
{
    static string Repo(params string[] path)
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine([d.FullName, .. path]))) return File.ReadAllText(Path.Combine([d.FullName, .. path]));
        throw new FileNotFoundException(string.Join('/', path));
    }

    static readonly DateTime Today = new(2026, 12, 6);
    static readonly M Finance = new(Guid.NewGuid(), "SG.Finance Copilot License Tracking", "Finance", "robert@contoso.com", 2);
    static readonly List<P> Placed = [new("ann@contoso.com", "ann", 3), new("robert@contoso.com", "robert", 2), new("ceo@contoso.com", "ceo", 1)];

    static Dictionary<string, (DateTime Date, string From)> Dates() => new(StringComparer.OrdinalIgnoreCase);

    [Fact]
    public void A_holder_with_a_manager_and_a_new_AD_account_is_a_new_hire()
    {
        var dates = Dates();
        SeatHireDates.Take(dates, "ann@contoso.com", new DateTime(2026, 11, 3, 14, 30, 0), SeatHireDates.AdCreated);
        var since = dates["ann@contoso.com"];

        // Her chain passes, and she is new all the same: the check is deferred, as for a hire date from Entra ID.
        Assert.Equal(SeatAuditRules.NewHire, SeatAuditRules.Evaluate(Finance, Placed, since.Date, Today, 90, [Finance]).Status);
        // An account older than the window is checked like anyone.
        Assert.Equal(SeatAuditRules.Pass, SeatAuditRules.Evaluate(Finance, Placed, new DateTime(2024, 5, 1), Today, 90, [Finance]).Status);
        // With no date at all, the same: this is what every placed holder was before.
        Assert.Equal(SeatAuditRules.Pass, SeatAuditRules.Evaluate(Finance, Placed, null, Today, 90, [Finance]).Status);
        // New-hire days of 0 turns new hires off, whatever the date.
        Assert.Equal(SeatAuditRules.Pass, SeatAuditRules.Evaluate(Finance, Placed, Today, Today, 0, [Finance]).Status);
    }

    [Fact]
    public void The_best_source_known_wins_whatever_the_order_they_arrive_in()
    {
        var entra = new DateTime(2026, 10, 1); var attribute = new DateTime(2026, 10, 5); var created = new DateTime(2026, 9, 20);

        // Entra ID's hire date is kept over the AD account's day.
        var a = Dates();
        SeatHireDates.Take(a, "ann@contoso.com", entra, SeatHireDates.Entra);
        SeatHireDates.Take(a, "ann@contoso.com", created, SeatHireDates.AdCreated);
        SeatHireDates.Take(a, "ann@contoso.com", attribute, SeatHireDates.AdHireAttribute);
        Assert.Equal((entra, SeatHireDates.Entra), a["ann@contoso.com"]);

        // The AD hire-date attribute replaces the account's day, and Entra ID's replaces both.
        var b = Dates();
        SeatHireDates.Take(b, "ann@contoso.com", created, SeatHireDates.AdCreated);
        Assert.Equal((created, SeatHireDates.AdCreated), b["ann@contoso.com"]);
        SeatHireDates.Take(b, "ann@contoso.com", attribute, SeatHireDates.AdHireAttribute);
        Assert.Equal((attribute, SeatHireDates.AdHireAttribute), b["ann@contoso.com"]);
        SeatHireDates.Take(b, "ann@contoso.com", created, SeatHireDates.AdCreated);
        Assert.Equal((attribute, SeatHireDates.AdHireAttribute), b["ann@contoso.com"]);
        SeatHireDates.Take(b, "ann@contoso.com", entra, SeatHireDates.Entra);
        Assert.Equal((entra, SeatHireDates.Entra), b["ann@contoso.com"]);

        // The same source twice keeps the first: the nightly directory's day is not replaced by a later read of the same thing.
        var c = Dates();
        SeatHireDates.Take(c, "ann@contoso.com", created, SeatHireDates.AdCreated);
        SeatHireDates.Take(c, "ann@contoso.com", created.AddDays(4), SeatHireDates.AdCreated);
        Assert.Equal(created, c["ann@contoso.com"].Date);
    }

    [Fact]
    public void A_sign_in_is_matched_whatever_its_case_or_spaces_and_nothing_is_kept_for_no_one()
    {
        var d = Dates();
        SeatHireDates.Take(d, "  Ann@Contoso.com ", new DateTime(2026, 11, 3), SeatHireDates.AdCreated);
        Assert.True(d.ContainsKey("ann@contoso.com"));
        SeatHireDates.Take(d, null, new DateTime(2026, 11, 3), SeatHireDates.AdCreated);
        SeatHireDates.Take(d, "   ", new DateTime(2026, 11, 3), SeatHireDates.AdCreated);
        SeatHireDates.Take(d, "bob@contoso.com", null, SeatHireDates.Entra);
        Assert.Single(d);
    }

    [Fact]
    public void A_row_says_hired_only_for_a_hire_date()
    {
        Assert.Equal("hired", SeatHireDates.Word(SeatHireDates.Entra));
        Assert.Equal("hired", SeatHireDates.Word(SeatHireDates.AdHireAttribute));
        Assert.Equal("AD account created", SeatHireDates.Word(SeatHireDates.AdCreated));
        // A row frozen at a month's certification before sources were kept reads as it did.
        Assert.Equal("hired", SeatHireDates.Word(null));

        Assert.Equal("Entra ID hire date", SeatHireDates.Label(SeatHireDates.Entra));
        Assert.Equal("AD hire date attribute", SeatHireDates.Label(SeatHireDates.AdHireAttribute));
        Assert.Equal("AD account created", SeatHireDates.Label(SeatHireDates.AdCreated));
        Assert.Null(SeatHireDates.Label(null));

        var row = Repo("dashboard", "CopilotInsights", "Pages", "Workbench", "SeatReports", "SeatAuditDetail.cshtml");
        Assert.Contains("@SeatHireDates.Word(r.HireDateFrom) @Ui.Date(h)", row);
        Assert.DoesNotContain(">hired @Ui.Date(h)<", row);
    }

    [Fact]
    public void The_audit_reads_the_account_day_from_the_nightly_directory_and_does_without_it_on_an_older_schema()
    {
        var audit = Repo("dashboard", "CopilotInsights", "Workbench", "SeatAudit.cs");
        // Guarded: a database whose directory table has no such column yet reads no dates, and the audit still builds.
        Assert.Contains("IF COL_LENGTH(N'audit.UserDirectory', N'AccountCreatedUtc') IS NULL", audit);
        Assert.Contains("FROM audit.UserDirectory AS d", audit);
        Assert.Contains("SeatHireDates.Take(hired, r.Upn, r.Hired, SeatHireDates.Entra)", audit);
        Assert.Contains("SeatHireDates.Take(hired, r.Upn, r.Created, SeatHireDates.AdCreated)", audit);
        // A read of its own: when it fails the manager chains still stand, and the audit does not say the directory was not read.
        var chainsFailed = audit.IndexOf("\"reading manager chains from AI Insights' directory for the hierarchy audit\"", StringComparison.Ordinal);
        var created = audit.IndexOf("QueryAsync<(string Upn, DateTime? Created)>(CreatedSql", StringComparison.Ordinal);
        var createdFailed = audit.IndexOf("\"reading the days AD accounts were created from AI Insights' directory for the hierarchy audit\"", StringComparison.Ordinal);
        Assert.True(chainsFailed >= 0 && created > chainsFailed && createdFailed > created);
        Assert.DoesNotContain("read = false", audit[created..createdFailed]);

        // The column only adds to the schema: it takes NULL, and a table already there gets it.
        var schema = Repo("sql", "Create-CopilotEnrichmentSchema.sql");
        Assert.Contains("COL_LENGTH(N'audit.UserDirectory', N'AccountCreatedUtc') IS NULL", schema);
        Assert.Contains("ALTER TABLE audit.UserDirectory ADD AccountCreatedUtc DATETIME2(0) NULL;", schema);

        // The nightly load asks AD for it and writes it.
        var load = Repo("tools", "Export-UsersWithHierarchy-ToSql.ps1");
        Assert.Contains("'accountExpires', 'whenCreated')", load);
        Assert.Contains("$row['AccountCreatedUtc']", load);
    }

    [Fact]
    public void The_report_says_where_its_dates_come_from_and_why_it_is_empty_when_there_are_none()
    {
        var model = Repo("dashboard", "CopilotInsights", "Pages", "Workbench", "SeatReports", "SeatAudit.cshtml.cs");
        Assert.Contains("The date is Entra ID's hire date; where it has none, the day their AD account was created.", model);
        // Only when the directory was read: a failed read has its own note, and this one would give the wrong reason.
        Assert.Contains("public bool NoDates => Status == \"newhire\" && Outcome is { Rows.Count: > 0, DirectoryRead: true } o", model);
        // The export keeps its columns in their places: the source is added after the last.
        Assert.True(model.IndexOf("HireDateSource = SeatHireDates.Label(r.HireDateFrom)", StringComparison.Ordinal) > model.IndexOf("Details = r.Why", StringComparison.Ordinal));

        var page = Repo("dashboard", "CopilotInsights", "Pages", "Workbench", "SeatReports", "SeatAuditDetail.cshtml");
        Assert.Contains("@if (Model.NoDates)", page);
        Assert.Contains("This list fills after the next directory load.", page);
        // Who may open the report is as it was: every handler that loads the audit still asks first.
        var loads = System.Text.RegularExpressions.Regex.Matches(model, @"var all = await LoadAsync\(\);").Count;
        Assert.True(loads >= 2);
        Assert.Equal(loads, System.Text.RegularExpressions.Regex.Matches(model, @"if \(!SeatAuditAccess\.CanOpen\(Principal\)\) return Forbid\(\);\r?\n\s+var all = await LoadAsync\(\);").Count);
    }
}
