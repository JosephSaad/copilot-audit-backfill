using CopilotInsights.Pages;
using CopilotInsights.Pages.Licensing;
using Xunit;

namespace CopilotInsights.Tests;

/// <summary>
/// Names in the Licensing lists open their detail: a person their record, a manager theirs, a department Departments,
/// an agent Agent detail, an agent's owner their agents. Each through the shared helper, which links only where the
/// viewer may open the detail; the sign-in beside a name stays text, and a CSV carries the text. Headline figures
/// that are a list's own count open that list. Directory changes says when history starts instead of a date range
/// that contradicts the period above it.
/// </summary>
public class UsabilityLicensingTests
{
    static string Root()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "dashboard", "CopilotInsights", "Pages"))) return d.FullName;
        throw new DirectoryNotFoundException("dashboard/CopilotInsights");
    }

    static string Source(string file) =>
        File.ReadAllText(Path.Combine(Root(), "dashboard", "CopilotInsights", "Pages", "Licensing", file)).Replace("\r\n", "\n");

    /* ---- A person's name opens their record; the sign-in stays text ---- */

    [Theory]
    [InlineData("Licensing.cs", "t.Rows.Add([PersonCell(r.DisplayName, r.UserPrincipalName), r.UserPrincipalName, r.Department, PersonCell(r.ManagerName, r.ManagerUpn), names.Name(r.CopilotSku),")]
    [InlineData("Licensing.cs", "t.Rows.Add([PersonCell(r.DisplayName, r.UserPrincipalName), r.UserPrincipalName, r.Department, PersonCell(r.ManagerName, r.ManagerUpn), r.ActiveDays, r.Interactions]);")]
    [InlineData("PayAsYouGo.cs", "t.Rows.Add([PersonCell(r.DisplayName, r.UserPrincipalName), r.UserPrincipalName, r.Department, PersonCell(r.ManagerName, r.ManagerUpn), names.Name(r.CopilotSku),")]
    [InlineData("Ranking.cs", "r.RankPremium, PersonCell(r.DisplayName, r.UserPrincipalName), r.UserPrincipalName, r.Department,")]
    [InlineData("Swap.cs", "t.Rows.Add([r.Unit, PersonCell(r.GiveName, r.GiveUpn), r.GiveUpn,")]
    [InlineData("Swap.cs", "PersonCell(r.TakeName, r.TakeUpn), r.TakeUpn, PersonCell(r.TakeManager, r.TakeManagerUpn),")]
    [InlineData("LicenseForCredits.cs", "t.Rows.Add([PersonCell(r.P.Name, r.P.Upn), r.P.Upn, r.P.Department, PersonCell(r.Manager, r.ManagerUpn),")]
    [InlineData("Fading.cs", "t.Rows.Add([PersonCell(r.DisplayName, r.UserPrincipalName), r.UserPrincipalName, r.Department, PersonCell(r.ManagerName, r.ManagerUpn),")]
    [InlineData("Operations.cs", "t.Rows.Add([PersonCell(r.DisplayName, r.UserPrincipalName), r.UserPrincipalName, r.Department, PersonCell(r.ManagerName, r.ManagerUpn), r.Reason,")]
    [InlineData("CreditUse.cs", "t.Rows.Add([PersonCell(p.Name, p.Upn), p.Upn, p.Department,")]
    [InlineData("Departures.cs", "t.Rows.Add([PersonCell(r.DisplayName, r.UserPrincipalName), r.UserPrincipalName, r.Department, PersonCell(r.ManagerName, r.ManagerUpn), r.LeaveUtc.Date,")]
    [InlineData("DirectoryChanges.cs", "t.Rows.Add([r.Day, PersonCell(r.DisplayName, r.Upn), r.Upn, r.Department, KindLabel(r.Kind),")]
    [InlineData("Overlap.cs", "t.Rows.Add([PersonCell(r.DisplayName, r.UserPrincipalName), r.UserPrincipalName, r.Department, r.LicensedSinceUtc?.Date, names.Name(r.CopilotSkus),")]
    [InlineData("Suites.cs", "t.Rows.Add([PersonCell(r.Name, r.Upn), r.Upn, r.Department, r.Holder.CopilotSince?.Date, r.Holder.Suite.Name,")]
    [InlineData("ReservationHolders.cs", "t.Rows.Add([PersonCell(r.DisplayName, r.UserPrincipalName), r.UserPrincipalName, r.Department, PersonCell(r.ManagerName, r.ManagerUpn),")]
    [InlineData("ReservationHolders.Workbench.cs", "t.Rows.Add([PersonCell(p.DisplayName ?? \"(not in the Workbench's directory)\", p.UserPrincipalName), p.UserPrincipalName,")]
    [InlineData("NonPerson.cs", "object?[] cells = [PersonCell(r.DisplayName, r.UserPrincipalName), r.UserPrincipalName, r.Department, r.EmployeeType,")]
    [InlineData("NonPerson.cs", "object?[] cells = [PersonCell(x.DisplayName, x.UserPrincipalName), x.UserPrincipalName, x.LicensedSinceUtc?.Date, x.Reason, by, x.ConfirmedUtc];")]
    public void A_list_of_people_links_each_name_and_keeps_the_sign_in_as_text(string file, string row) =>
        Assert.Contains(row, Source(file));

    /* ---- A manager opens their own record: the query gives their sign-in, and the sort and search stay on the name ---- */

    [Theory]
    [InlineData("Licensing.cs", "du.ManagerName, du.ManagerUpn, du.CopilotSku", "[\"manager\"] = \"du.ManagerName, du.DisplayName\"")]
    [InlineData("Licensing.cs", "du.ManagerName, du.ManagerUpn, a.D AS ActiveDays", "[\"manager\"] = \"du.ManagerName, du.DisplayName\"")]
    [InlineData("PayAsYouGo.cs", "du.ManagerName, du.ManagerUpn, du.CopilotSku", "[\"manager\"] = \"x.ManagerName, x.DisplayName\"")]
    [InlineData("Fading.cs", "du.ManagerName, du.ManagerUpn, du.LicensedSinceUtc, a.PD", "[\"manager\"] = \"x.ManagerName, x.DisplayName\"")]
    [InlineData("Departures.cs", "du.ManagerName, du.ManagerUpn, du.LicensedSinceUtc", "[\"manager\"] = \"x.ManagerName, x.DisplayName\"")]
    [InlineData("Departures.cs", "x.ManagerName, x.ManagerUpn, x.LeaveUtc", "[\"manager\"] = \"x.ManagerName, x.DisplayName\"")]
    [InlineData("ReservationHolders.cs", "u.ManagerName, u.ManagerUpn, u.LicensedSinceUtc", "[\"manager\"] = \"u.ManagerName, u.DisplayName\"")]
    [InlineData("LicenseForCredits.cs", "SELECT du.UserKey, du.ManagerName, du.ManagerUpn,", "\"manager\" => shown.OrderBy(r => r.Manager ?? \"\"")]
    [InlineData("Swap.cs", "t.ManagerName AS TakeManager, t.ManagerUpn AS TakeManagerUpn", "du.ManagerName, du.ManagerUpn, a.D, a.I,")]
    public void A_manager_column_reads_the_managers_sign_in_and_still_sorts_by_name(string file, string select, string sort)
    {
        var page = Source(file);
        Assert.Contains(select, page);
        Assert.Contains(sort, page);
        Assert.Contains("public string? ManagerUpn { get; set; }".Replace("ManagerUpn", file == "Swap.cs" ? "TakeManagerUpn" : "ManagerUpn"), page);
        /* The sign-in is read for the link only: nothing is filtered, searched or sorted by it. */
        Assert.DoesNotContain("ManagerUpn LIKE", page);
        Assert.DoesNotContain("ORDER BY du.ManagerUpn", page);
    }

    /* ---- Departments, agents, owners, and the people who made a change ---- */

    [Fact]
    public void A_row_that_is_a_department_opens_departments_on_it()
    {
        Assert.Contains("dt.Rows.Add([DepartmentCell(d.Name), d.Removed, d.Active, d.Back]);", Source("Changes.cs"));
        Assert.Contains("dt.Rows.Add([DepartmentCell(d.Name), d.O, d.D, d.U, d.O + d.D + d.U]);", Source("Agent365.cs"));
        /* Chargeback groups by one of six attributes: only a department has a page to open. */
        Assert.Contains("t.Rows.Add([by == \"Department\" ? DepartmentCell(r.Name) : r.Name, r.People,", Source("Operations.cs"));
    }

    [Fact]
    public void An_agent_and_an_owner_open_through_the_shared_helpers()
    {
        var credit = Source("CreditUse.cs");
        Assert.Contains("at.Rows.Add([AgentCell(a.Name, a.AgentKey), a.Source,", credit);
        Assert.DoesNotContain("Ctx.Url(\"/agents/detail\"", credit);   // the address is the helper's, with its access test
        var sizing = Source("Agent365.cs");
        Assert.Contains("lt.Rows.Add([OwnerCell(o.Name, o.Upn), o.Upn, o.Department, o.Since?.Date, o.Agents,", sizing);
        /* Named owners stay for the Licensing role, and never in privacy mode. */
        Assert.Contains("if (Viewer.Has(Roles.Licensing) && !PrivacyMode)", sizing);
    }

    [Theory]
    [InlineData("Changes.cs", "var names = await NamesAsync(admins.Select(a => a.By));", "? PersonCell(who, a.By) : a.By, a.Added, a.Removed, a.Last]);")]
    [InlineData("NonPerson.cs", "var names = await NamesAsync(confirmed.Select(x => x.ConfirmedBy));", "? PersonCell(who, x.ConfirmedBy) : x.ConfirmedBy;")]
    [InlineData("DirectoryChanges.cs", "var names = await NamesAsync(rows.Where(r => r.Kind == \"Manager\")", "manager ? PersonCell(names(r.FromValue), r.FromValue) : r.FromValue, manager ? PersonCell(names(r.ToValue), r.ToValue) : r.ToValue,")]
    public void A_sign_in_that_is_a_person_is_shown_by_name_and_linked(string file, string lookup, string cell)
    {
        var page = Source(file);
        Assert.Contains(lookup, page);
        Assert.Contains(cell, page);
    }

    [Fact]
    public void Who_made_the_changes_stays_behind_the_role_and_out_of_privacy_mode()
    {
        var page = Source("Changes.cs");
        var gate = page.IndexOf("if (Ctx.Viewer.Has(Roles.Licensing) && !PrivacyMode)", StringComparison.Ordinal);
        Assert.True(gate > 0 && gate < page.IndexOf("NamesAsync(admins", StringComparison.Ordinal));
        /* A service, or an account the directory does not know, is never made a link. */
        Assert.Contains("names(a.By) is { } who && !string.Equals(who, a.By, StringComparison.OrdinalIgnoreCase)", page);
        var demand = Source("Licensing.cs");
        Assert.Contains("var named = Viewer.Has(Roles.Licensing) && !PrivacyMode;", demand);
        Assert.Contains("if (!named) return;", demand);
    }

    /* ---- The CSV carries the text ---- */

    [Fact]
    public void A_linked_cell_exports_its_text_and_nothing_of_its_address()
    {
        var plain = new Table { Headers = ["Name", "Sign-in", "Manager"] };
        plain.Rows.Add(["Ada Park", "ada@example.com", "Lee Moss"]);
        var linked = new Table { Headers = ["Name", "Sign-in", "Manager"] };
        linked.Rows.Add([new Link("Ada Park", "/compliance/person?upn=ada%40example.com"), "ada@example.com", new Link("Lee Moss", "/compliance/person?upn=lee%40example.com")]);
        Assert.Equal(plain.ToCsv(), linked.ToCsv());
        Assert.DoesNotContain("/compliance/person", linked.ToCsv());
        Assert.Contains("<a href=\"/compliance/person?upn=ada%40example.com\">Ada Park</a>", linked.Render().Value);
    }

    /* ---- A figure that is a list's own count opens the list ---- */

    [Theory]
    [InlineData("Licensing.cs", "Href: pg.Total > 0 && pg.Search is null ? Ctx.Url(Request.Path, extra: $\"idle={idleDays}\") + \"#p-people\" : null, Metric: \"unused-licenses\"));")]
    [InlineData("Licensing.cs", "Href: named && users > 0 ? Ctx.Url(Request.Path) + \"#p-people\" : null, Metric: \"copilot-chat-users-without-license\"));")]
    [InlineData("Fading.cs", "Href: pg.Total > 0 && pg.Search is null ? Ctx.Url(Request.Path, extra: $\"drop={drop}\") + \"#p-people\" : null, Metric: \"people-with-fading-use\"));")]
    [InlineData("PayAsYouGo.cs", "Href: candidates > 0 ? Ctx.Url(Request.Path, extra: $\"max={max}\") + \"#p-people\" : null, Metric: \"payg-candidates\"));")]
    [InlineData("Swap.cs", "Href: counts.Swaps > 0 ? Ctx.Url(Request.Path, extra: $\"within={within}\") + \"#p-pairs\" : null, Metric: \"swaps-possible\"));")]
    [InlineData("Overlap.cs", "Href: people > 0 && pg.Search is null ? Ctx.Url(Request.Path) + \"#p-people\" : null, Metric: \"people-with-an-overlap\"));")]
    [InlineData("CreditUse.cs", "Href: billed.Count > 0 ? Ctx.Url(Request.Path) + \"#p-people\" : null, Metric: \"people-billed-credits\"));")]
    [InlineData("LicenseForCredits.cs", "Href: rows.Count > 0 ? Ctx.Url(Request.Path, extra: AllShown ? \"show=all\" : \"show=cheaper\") + \"#p-people\" : null, Metric: \"cheaper-with-a-license\"));")]
    [InlineData("NonPerson.cs", "string? Listed(string key, int n) => n > 0 ? Ctx.Url(Request.Path, extra: $\"why={key}\") + \"#\" + AccountsId : null;")]
    public void A_headline_count_opens_the_list_it_counts(string file, string href) =>
        Assert.Contains(href, Source(file));

    [Fact]
    public void The_lists_those_figures_open_have_the_ids_the_links_name()
    {
        /* A panel's id is its own where given, else its title's: the links above must land on a panel. */
        Assert.Equal("p-people", CopilotInsights.Infrastructure.PanelLinks.Slug("People"));
        Assert.Equal("p-pairs", CopilotInsights.Infrastructure.PanelLinks.Slug("Pairs"));
        foreach (var id in new[] { "p-people", "p-accounts", "p-changes" })
            Assert.Equal(id, CopilotInsights.Infrastructure.PanelLinks.Valid(id));
        Assert.Null(CopilotInsights.Infrastructure.PanelLinks.Valid("changes"));   // an id without the prefix is dropped, and the link went nowhere
        foreach (var file in new[] { "Licensing.cs", "Overlap.cs", "CreditUse.cs" })
            Assert.Contains("{ Id = \"p-people\" });", Source(file));
        Assert.Contains("{ Id = AccountsId });", Source("NonPerson.cs"));
        Assert.Contains("const string AccountsId = \"p-accounts\";", Source("NonPerson.cs"));
        var changes = Source("DirectoryChanges.cs");
        Assert.Contains("{ Id = \"p-changes\" });", changes);
        Assert.DoesNotContain("\"#changes\"", changes);
        /* The four rule figures, each with its own rule. */
        var non = Source("NonPerson.cs");
        foreach (var (key, n) in new[] { ("all", "c.Any"), ("guest", "c.Guest"), ("name", "c.Name"), ("chart", "c.Chart") })
            Assert.Contains($"Href: Listed(\"{key}\", {n})", non);
    }

    /* ---- Directory changes: the words agree with the period above them ---- */

    [Fact]
    public void With_only_the_first_day_kept_the_page_says_history_starts_then_and_gives_no_range()
    {
        var start = new DateTime(2026, 11, 13);
        var end = new DateTime(2026, 12, 12);
        var kept = new DateTime(2026, 12, 13);
        /* The first day kept is after the period, and the only day compared: the window is that one day. */
        var (from, to) = DirectoryChangesModel.Window(start, end, kept, kept);
        Assert.Equal((kept, kept), (from, to));
        Assert.True(DirectoryChangesModel.NothingToCompare(to, kept));
        var said = DirectoryChangesModel.DaysSaid(start, end, from, to, kept);
        Assert.Equal("since 13 Dec 2026, the first day kept", said);
        Assert.DoesNotContain(" to ", said);
        Assert.DoesNotContain("from 13 Dec 2026 to 13 Dec 2026", said);

        var src = Source("DirectoryChanges.cs");
        Assert.Contains("Notice = $\"History starts on {firstKept:d MMM yyyy}, the first day the dashboard kept the directory. There is no earlier day to compare it with yet", src);
        Assert.Contains("EmptyText = nothingYet ? $\"History starts on {firstKept:d MMM yyyy}, so there is no day to compare yet and no change to list.\"", src);
        /* A 0 under each figure then says "not yet". */
        Assert.Equal("no day to compare yet", DirectoryChangesModel.NothingYetNote);
        Assert.Contains("Num(n), nothingYet ? NothingYetNote : null,", src);
        /* The one range in words comes from DaysSaid. */
        Assert.DoesNotContain("$\"from {from:d MMM yyyy} to {to:d MMM yyyy}\"", src);
        Assert.Contains("var days = DaysSaid(Ctx.Start, Ctx.End, from, to, firstKept);", src);
    }

    [Fact]
    public void A_range_names_the_first_day_kept_and_the_latest_day_compared_where_they_differ_from_the_period()
    {
        var start = new DateTime(2026, 11, 13);
        var end = new DateTime(2026, 12, 12);
        /* History older than the period, compared to the period's last day: the period's own days, as the bar says them. */
        Assert.Equal("from 13 Nov 2026 to 12 Dec 2026",
            DirectoryChangesModel.DaysSaid(start, end, start, end, new DateTime(2026, 10, 1)));
        Assert.False(DirectoryChangesModel.NothingToCompare(end, new DateTime(2026, 10, 1)));
        /* History starting inside the period. */
        var kept = new DateTime(2026, 11, 20);
        var (from, to) = DirectoryChangesModel.Window(start, end, kept, end);
        Assert.Equal("from 20 Nov 2026, the first day kept, to 12 Dec 2026", DirectoryChangesModel.DaysSaid(start, end, from, to, kept));
        /* The directory compared a day after the period's last day. */
        (from, to) = DirectoryChangesModel.Window(start, end, new DateTime(2026, 10, 1), end.AddDays(1));
        Assert.Equal("from 13 Nov 2026 to 13 Dec 2026, the latest day compared", DirectoryChangesModel.DaysSaid(start, end, from, to, new DateTime(2026, 10, 1)));
        /* Both. */
        (from, to) = DirectoryChangesModel.Window(start, end, kept, end.AddDays(1));
        Assert.Equal("from 20 Nov 2026, the first day kept, to 13 Dec 2026, the latest day compared", DirectoryChangesModel.DaysSaid(start, end, from, to, kept));
        Assert.Contains("so only the days from then are covered, not the whole period chosen.", Source("DirectoryChanges.cs"));
    }
}
