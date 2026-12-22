using System.Text.RegularExpressions;
using CopilotInsights.Pages;
using Xunit;

namespace CopilotInsights.Tests;

/// <summary>The top bar pinned, Licensed since in every list of people, and the Person record laid out for the reader.</summary>
public class Release3919UiBasicsTests
{
    static string Repo(params string[] path)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "CHANGELOG.md"))) dir = dir.Parent;
        return File.ReadAllText(Path.Combine([dir!.FullName, .. path]));
    }
    static string Source(params string[] path) => Repo(["dashboard", "CopilotInsights", .. path]);

    [Fact]
    public void The_top_bar_stays_at_the_top_of_a_wide_window_only_and_never_on_paper()
    {
        var css = Source("wwwroot", "site.css");
        Assert.Contains(":root { --top-bar: 64px; --pin: 0px; }", css);
        Assert.Contains("@media screen and (min-width: 901px) {\n  :root { --pin: var(--top-bar); }\n  html { scroll-padding-top: var(--pin); }", css.Replace("\r\n", "\n"));
        Assert.Contains("@media screen and (min-width: 901px) { header.top { position: sticky; top: 0; z-index: 8; } }", css);
        /* Not pinned in any rule that would reach a narrow window or print. */
        Assert.Single(Regex.Matches(css, @"header\.top \{ position: sticky"));
        /* The bar sits under the section panel (9) and the help tip (10); its own menus open over the page from inside it. */
        Assert.Contains(".gpanel { position: fixed; z-index: 9;", css);
        Assert.Contains(".popmenu { position: absolute; z-index: 12;", css);
        Assert.Contains("max-height: calc(100vh - var(--top-bar) - 28px)", css);
    }

    [Fact]
    public void What_sticks_or_jumps_starts_below_the_bar()
    {
        var css = Source("wwwroot", "site.css");
        Assert.Contains("nav.side { position: sticky; top: var(--pin); align-self: start; height: calc(100vh - var(--pin));", css);
        Assert.Contains(".gpanel { position: fixed; z-index: 9; left: 228px; top: calc(var(--pin) + 8px);", css);
        Assert.Contains("max-height: calc(100vh - var(--pin) - 16px)", css);
        Assert.Contains(".panel > .notice { position: sticky; top: calc(var(--pin) + 8px);", css);
        Assert.Contains(".wb > .alert-ok, .wb > .alert-bad { position: sticky; top: calc(var(--pin, 0px) + 8px);", Source("wwwroot", "workbench.css"));
        /* No sticky offset is a fixed number of pixels that the bar would now cover. */
        Assert.DoesNotContain("nav.side { position: sticky; top: 0;", css);
    }

    [Fact]
    public void The_bar_is_measured_as_it_wraps_and_the_section_panel_opens_below_it()
    {
        var js = Source("wwwroot", "site.js");
        Assert.Contains("var bar = document.querySelector('header.top');", js);
        Assert.Contains("root.style.setProperty('--top-bar', h + 'px');", js);
        Assert.Contains("if (window.ResizeObserver) new ResizeObserver(measure).observe(bar);", js);
        Assert.Contains("panel.style.top = Math.max(barBottom() + 8, Math.min(top, window.innerHeight - h - 8)) + 'px';", js);
        Assert.DoesNotContain("Math.max(58,", js);
        /* The lines added are plain ASCII. */
        var from = js.IndexOf("// ---- The top bar", StringComparison.Ordinal);
        Assert.All(js[from..js.IndexOf("// ---- Staying where you were", from, StringComparison.Ordinal)], c => Assert.True(c < 128));
    }

    [Fact]
    public void A_person_record_reads_summary_use_interactions_then_the_folded_record()
    {
        var src = Source("Pages", "PeopleReports.cs");
        var at = src.IndexOf("public class PersonModel(PageServices s) : InsightsPage(s)", StringComparison.Ordinal);
        Assert.True(at > 0);
        int Find(string s) { var i = src.IndexOf(s, at, StringComparison.Ordinal); Assert.True(i > 0, s); return i; }
        var summary = Find("Panels.Add(new(\"Summary\", Summary(who, lastUsed),");
        var use = Find("Panels.Add(new(\"Use over time\",");
        var interactions = Find("Panels.Add(new(\"Interactions\",");
        var record = Find("Panels.Add(new(\"Directory and license\", Folded(record, history),");
        Assert.True(summary < use && use < interactions && interactions < record);
        /* The record and the history are no longer panels of their own above the use. */
        Assert.DoesNotContain("Panels.Add(new(\"Directory and license\", d.Render()", src);
        Assert.DoesNotContain("is { } history) Panels.Add(history);", src);
        /* Closed to begin with, its line saying what is inside, the history's help kept. */
        Assert.Contains("$\"<details class=\\\"fold\\\"><summary>{E(inside)}</summary>{Html(record)}\"", src);
        Assert.DoesNotContain("<details class=\\\"fold\\\" open", src);
        Assert.Contains("InfoTip.After(history.Title, history.Sub)", src);
        /* On paper the fold prints open. */
        Assert.Contains("@media print { details.fold > summary { display: none; } details.fold > *:not(summary) { display: block; }", Source("wwwroot", "site.css"));
    }

    [Fact]
    public void The_summary_names_its_fields_each_with_help()
    {
        var src = Source("Pages", "PeopleReports.cs");
        foreach (var label in new[] { "Name", "Department", "Manager", "Job title", "Licensed since", "Last used" })
            Assert.Matches("\\(\"" + Regex.Escape(label) + "\", \"[^\"]{20,}\"\\)", src);
        Assert.Contains("sb.Append($\"<div><dt>{InfoTip.After(label, help)}</dt><dd>{Value(values[i])}\");", src);
        Assert.Contains("who.LicensedSinceUtc?.Date, lastUsed?.Date is { } last ? last : \"Never\",", src);
        /* The last day of use: one row of the refresh's summary, or the person's own days, never the interactions. */
        Assert.Contains("FROM dash.UserActivity AS ua JOIN bi.DimDate AS dl ON dl.DateKey = ua.LastActiveKey WHERE ua.UserKey = @key;", src);
        Assert.Contains("FROM dash.UserDay AS ud JOIN bi.DimDate AS dl ON dl.DateKey = ud.DateKey WHERE ud.UserKey = @key AND ud.Interactions > 0;", src);
        /* Days active stays a headline figure, and every other figure with it. */
        foreach (var kpi in new[] { "Kpis.Add(new(\"Days active\",", "Kpis.Add(new(\"Interactions per active day\",", "\"Interactions in the period\"", "Kpis.Add(new(\"With a security signal\"," })
            Assert.Contains(kpi, src);
    }

    [Fact]
    public void Person_details_and_other_records_still_build_on_the_same_hooks()
    {
        var src = Source("Pages", "PeopleReports.cs");
        Assert.Contains("public class PersonModel(PageServices s) : InsightsPage(s)", src);   // not sealed
        foreach (var hook in new[] { "protected virtual bool ComplianceItems => true;", "protected virtual Panel? WhoseRecord(string? upn)",
                     "protected virtual (string FromWhere, object Args)? WhoQuery(string upn) =>", "protected virtual Task<string> NotFoundAsync(string upn) =>" })
            Assert.Contains(hook, src);
        /* Beside Whose record where the page has one, the whole width where it has none (Person details). */
        Assert.Contains("Panels.Count == 0 ? \"full\" : \"half\") { Id = \"summary\" });", src);
        var details = Source("Pages", "Leadership", "PersonDetails.cs");
        Assert.Contains(": Compliance.PersonModel(s)", details);
        Assert.Contains("protected override Panel? WhoseRecord(string? upn) => null;", details);
    }

    public static TheoryData<string[]> PeopleLists => new()
    {
        new[] { "Pages", "Admin", "Directory.cs" }, new[] { "Pages", "Agents", "Agents.cs" }, new[] { "Pages", "Compliance", "Compliance.cs" },
        new[] { "Pages", "Enablement", "Enablement.cs" }, new[] { "Pages", "Forecasting", "Planning.cs" }, new[] { "Pages", "Licensing", "Agent365.cs" },
        new[] { "Pages", "Licensing", "CreditUse.cs" }, new[] { "Pages", "Licensing", "Fading.cs" }, new[] { "Pages", "Licensing", "LicenseForCredits.cs" },
        new[] { "Pages", "Licensing", "Licensing.cs" }, new[] { "Pages", "Licensing", "NonPerson.cs" }, new[] { "Pages", "Licensing", "Overlap.cs" },
        new[] { "Pages", "Licensing", "Ranking.cs" }, new[] { "Pages", "Licensing", "Suites.cs" }, new[] { "Pages", "OperationsReports.cs" },
        new[] { "Pages", "PeopleReports.cs" },
    };

    [Theory]
    [MemberData(nameof(PeopleLists))]
    public void Each_list_of_people_shows_licensed_since_with_its_help(string[] file)
    {
        var src = Source(file);
        Assert.Contains("\"Licensed since\"", src);
        Assert.Contains("LicensedSinceHelp", src);
    }

    [Fact]
    public void Licensed_since_means_one_thing_and_sorts_blanks_last()
    {
        Assert.Equal("CASE WHEN x.S IS NULL THEN 1 ELSE 0 END /* kept */, x.S, x.N", InsightsPage.SinceOrder("x.S", "x.N"));
        /* Turned the other way, the newest first, and the blanks still last. */
        Assert.Equal("CASE WHEN x.S IS NULL THEN 1 ELSE 0 END /* kept */, x.S DESC, x.N DESC", CopilotInsights.Infrastructure.Paging.Reverse(InsightsPage.SinceOrder("x.S", "x.N")));
        Assert.Equal("a DESC, b, c DESC", CopilotInsights.Infrastructure.Paging.Reverse("a, b DESC, c ASC"));
        Assert.StartsWith("Licensed since: since when the person has held the Microsoft 365 Copilot license they hold today", InsightsPage.LicensedSinceHelp);
        /* Sorted on the server where the list pages there; the date is the record's own column, read in the same query. */
        foreach (var (file, sort) in new[]
                 {
                     (new[] { "Pages", "Licensing", "Ranking.cs" }, "[\"since\"] = SinceOrder(\"x.LicensedSinceUtc\", \"x.DisplayName, x.UserPrincipalName\"),"),
                     (new[] { "Pages", "Licensing", "Ranking.cs" }, "\"name\", \"upn\", \"dept\", \"licensed\", \"since\", \"use\","),
                 })
            Assert.Contains(sort, Source(file));
    }

    [Theory]
    [InlineData("Licensing", "CreditUse.cs", "if (since is not null && pg.Reversed) ordered = [.. ordered.Where(p => since.GetValueOrDefault(p.UserKey) is not null), .. ordered.Where(p => since.GetValueOrDefault(p.UserKey) is null)];")]
    [InlineData("Licensing", "Suites.cs", "if (pg.SortKey == \"since\" && pg.Reversed) ordered = [.. ordered.Where(r => r.Holder.CopilotSince is not null), .. ordered.Where(r => r.Holder.CopilotSince is null)];")]
    [InlineData("Licensing", "LicenseForCredits.cs", "if (pg.SortKey == \"since\" && pg.Reversed) ordered = [.. ordered.Where(r => r.LicensedSinceUtc is not null), .. ordered.Where(r => r.LicensedSinceUtc is null)];")]
    public void A_list_sorted_in_memory_keeps_the_blanks_last_both_ways(string folder, string file, string line) =>
        Assert.Contains(line, Source("Pages", folder, file));

    [Fact]
    public void Where_a_list_reads_the_date_after_paging_it_is_one_seek_per_row_shown()
    {
        var lookup = Source("Data", "LicensedSince.cs");
        Assert.Contains("FROM OPENJSON(@keys) WITH (UserKey INT '$') AS j JOIN bi.DimUser AS du ON du.UserKey = j.UserKey;", Regex.Replace(lookup, @"\s+", " "));
        var credit = Source("Pages", "Licensing", "CreditUse.cs");
        Assert.Contains("LicensedSince.ByKeyAsync(", credit);
        /* The Workbench's own meaning, for its seat reports: by the seat holder's key, the same rule as its seat lists. */
        var seats = Repo("governance", "src", "Governance.Application", "Queries", "SeatQueries.cs");
        Assert.Contains("public async Task<IReadOnlyDictionary<Guid, DateTime?>> LicensedSinceAsync(IEnumerable<Guid> memberObjectIds)", seats);
        Assert.Contains("JOIN intg.SeatHolder sh ON sh.MemberObjectId = j.Id AND sh.State IN ('Active','ActiveWithError')", seats);
    }

    [Theory]
    [InlineData("SeatReports", "SeatAuditDetail.cshtml")]
    [InlineData("SeatReports", "SeatMultipleGroups.cshtml")]
    [InlineData("Registry", "SeatStudio.cshtml")]
    public void The_workbench_lists_of_people_show_it_sort_by_it_and_export_it(string folder, string page)
    {
        var view = Source("Pages", "Workbench", folder, page);
        Assert.Contains("<partial name=\"_Th\" model='(\"since\", \"Licensed since\", \"Since when the person has held a Copilot seat:", view);
        Assert.Contains("<td data-label=\"Licensed since\">", view);
        var model = Source("Pages", "Workbench", folder, folder == "Registry" ? "Seats.cshtml.cs" : "SeatAudit.cshtml.cs");
        Assert.Contains("[\"since\"] = r => ", model);
        Assert.Contains("LicensedSince = ", model);
    }

    [Fact]
    public void The_seat_reports_read_the_date_for_the_page_shown_or_for_all_when_sorted_by_it()
    {
        var model = Source("Pages", "Workbench", "SeatReports", "SeatAudit.cshtml.cs");
        Assert.Equal(2, Regex.Matches(model, Regex.Escape("if (Sort == \"since\") Since = await seats.LicensedSinceAsync(")).Count);
        Assert.Equal(2, Regex.Matches(model, Regex.Escape("if (Sort != \"since\") Since = await seats.LicensedSinceAsync(Rows.Select(r => r.MemberObjectId));")).Count);
        Assert.Equal(2, Regex.Matches(model, Regex.Escape("if (Sort != \"since\") Since = await seats.LicensedSinceAsync(all.Select(r => r.MemberObjectId));")).Count);
    }

    [Fact]
    public void The_lists_this_release_leaves_alone_are_as_they_were()
    {
        Assert.DoesNotContain("Licensed since", Source("Pages", "Adhoc", "UserUsage.cs"));
        Assert.DoesNotContain("Licensed since", Source("Pages", "Leadership", "MyPeople.cs"));
    }
}
