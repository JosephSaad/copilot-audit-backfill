using CopilotInsights.Infrastructure;
using CopilotInsights.Pages;
using CopilotInsights.Pages.Adhoc;
using Xunit;

namespace CopilotInsights.Tests;

/// <summary>
/// From the list to the person: a name on Ad hoc reporting's User usage opens that person's Person record for the
/// list's dates, and the lists of named people kept for investigations (Access to labeled content, Flagged
/// interactions, an agent's People who used it) open it for their period. Only where the viewer may open Person record:
/// the Compliance or Ad hoc reporting role, the page not turned off or in beta for them. The CSV keeps the name as text.
/// </summary>
public class PersonRecordLinkTests
{
    static string Root()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "dashboard", "CopilotInsights", "Pages"))) return Path.Combine(d.FullName, "dashboard", "CopilotInsights");
        throw new DirectoryNotFoundException("dashboard/CopilotInsights");
    }

    static string Source(params string[] path) => File.ReadAllText(Path.Combine([Root(), .. path])).Replace("\r\n", "\n");

    static Viewer V(params string[] roles) =>
        new() { WindowsName = @"CONTOSO\me", Upn = "me@contoso.com", Level = 4, InDirectory = true, Roles = new HashSet<string>(roles, StringComparer.OrdinalIgnoreCase),
                SectionKeys = Granted.Sections(roles, []) };

    static bool OpensRecord(Viewer v) =>
        Nav.For(v, false).SelectMany(g => g.Pages).Any(p => p.Path == InsightsPage.PersonRecordPath);

    [Fact]
    public void The_lists_dates_go_with_the_link()
    {
        Assert.Equal("&from=2026-10-01&to=2026-10-31", new AdhocScope("manager", "m@contoso.com", false, null, null, new DateTime(2026, 10, 1), new DateTime(2026, 10, 31)).DatesQuery());
        Assert.Equal("&from=2026-10-01", new AdhocScope("manager", "m@contoso.com", false, null, null, new DateTime(2026, 10, 1), null).DatesQuery());
        Assert.Equal("", new AdhocScope("manager", "m@contoso.com", false, null, null, null, null).DatesQuery());
        /* No dates is every record, today's too: the record reads every day, not the period's All data, which ends on
           the last complete day. */
        Assert.Contains("PersonRecordCell(name, upn, null, Scope.From is null && Scope.To is null ? \"&dates=\" + Compliance.PersonModel.AllDates : Scope.DatesQuery());",
            Source("Pages", "Adhoc", "UserUsage.cs"));
        Assert.Equal("all", CopilotInsights.Pages.Compliance.PersonModel.AllDates);
    }

    [Fact]
    public void Only_a_viewer_who_may_open_person_record_gets_the_link()
    {
        Assert.Equal("/compliance/person", InsightsPage.PersonRecordPath);
        Assert.True(OpensRecord(V(Roles.Compliance)));
        Assert.True(OpensRecord(V(Roles.AdhocReporting)));
        Assert.False(OpensRecord(V(Roles.Security)));
        Assert.False(OpensRecord(V(Roles.Agents)));

        var page = Source("Pages", "InsightsPage.cs");
        /* The menu's test (Open) and the page turned off or in beta: the link only where the page would open. */
        Assert.Contains("CopilotInsights.Pages.HiddenReports.IsOff(HiddenReports, PersonRecordPath, Viewer)", page);
        Assert.Contains("|| Open(PersonRecordPath, \"upn=\" + Uri.EscapeDataString(upn) + dates, keepOrg: false, days) is not { } href ? name", page);
    }

    [Theory]
    [InlineData("Compliance/Compliance.cs", "t.Rows.Add([PersonRecordCell(r.DisplayName, r.UserPrincipalName), r.UserPrincipalName,")]
    [InlineData("Security/Security.cs", "t.Rows.Add([r.ActivityHour, PersonRecordCell(r.DisplayName, r.UserPrincipalName), r.UserPrincipalName,")]
    [InlineData("Agents/Agents.cs", "t.Rows.Add([PersonRecordCell(r.DisplayName, r.UserPrincipalName), r.UserPrincipalName,")]
    public void The_investigation_lists_open_the_record_for_their_period(string file, string row) =>
        Assert.Contains(row, Source(["Pages", .. file.Split('/')]));

    [Fact]
    public void Seat_management_lists_open_the_record_over_their_weeks()
    {
        Assert.Equal("/compliance/person?upn=avery%40contoso.com&from=2026-11-01&to=2026-11-28",
            PersonRecordLinks.Href("avery@contoso.com", new DateTime(2026, 11, 1), new DateTime(2026, 11, 28)));
        /* The menu's test: the roles that open Person record, privacy mode too (it stays open there). */
        Assert.True(PersonRecordLinks.Opens(V(Roles.Compliance), false, null));
        Assert.True(PersonRecordLinks.Opens(V(Roles.AdhocReporting), true, null));
        Assert.False(PersonRecordLinks.Opens(V(Roles.Security), false, null));
        Assert.False(PersonRecordLinks.Opens(null, false, null));
        Assert.Contains("HiddenReports.ForViewer(await HiddenReports.GetAsync(settings), await HiddenReports.BetaAsync(settings), viewer)", Source("Pages", "PersonRecordLinks.cs"));

        /* The people in the tracking group: over the weeks chosen, only someone AI Insights knows, by sign-in; Person
           record where the viewer may open it, else Seat holder details where they manage the line (Release3919SeatPersonTests). */
        var seats = Source("Pages", "Workbench", "Registry", "Seats.cshtml.cs");
        Assert.Contains("UsageCovered && UseOf(h) is not null\n            ? Links.Href(UpnOf(h), h.HasSeat && Links.Manages(D.FundingOwnerId), UsePeriod.From, UsePeriod.To) : null;", seats);
        Assert.Contains("if (r.Use is null) return null;", seats);
        Assert.Contains("return Links.Href(r.Upn, r.Holder.HasSeat && Links.Manages(D.FundingOwnerId), from, to);", seats);
        Assert.Equal(3, seats.Split("Links = await SeatPersonLinks.ForAsync(HttpContext, Principal, Log);").Length - 1);
        Assert.Contains("var record = await CopilotInsights.Pages.PersonRecordLinks.OpensAsync(http, log);", Source("Workbench", "SeatPersonLinks.cs"));
        Assert.Contains(": Record ? CopilotInsights.Pages.PersonRecordLinks.Href(u, from, to)", Source("Workbench", "SeatPersonLinks.cs"));
        Assert.Contains("@if (Model.RecordHref(h) is string rec) { <a href=\"@rec\">@Model.NameOf(h)</a> } else { @Model.NameOf(h) }",
            Source("Pages", "Workbench", "Registry", "SeatLob.cshtml"));
        Assert.Contains("@if (Model.RecordHref(r) is string rec) { <a href=\"@rec\">@Model.NameOf(r)</a> } else { @Model.NameOf(r) }",
            Source("Pages", "Workbench", "Registry", "SeatStudio.cshtml"));
    }

    [Fact]
    public void The_CSV_keeps_the_name_as_text()
    {
        var t = new Table { Headers = ["Person", "Sign-in"] };
        t.Rows.Add([new Link("Avery Morgan", "/compliance/person?d=0&upn=avery%40contoso.com&from=2026-10-01"), "avery@contoso.com"]);
        var csv = t.ToCsv();
        Assert.Contains("Avery Morgan", csv);
        Assert.DoesNotContain("/compliance/person", csv);
    }
}
