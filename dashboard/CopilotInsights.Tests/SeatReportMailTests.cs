using System.Text;
using CopilotInsights.Data;
using CopilotInsights.Infrastructure;
using Governance.Web.Infrastructure;
using Xunit;

namespace CopilotInsights.Tests;

/// <summary>
/// A Copilot Seat Management report by email (My subscriptions): which pages can be subscribed to, what a
/// subscription keeps of the page's filters, what the email shows of the list, and that the list is built for the
/// person by the page's own export behind every gate a visit to the page passes, in the same order. A report of
/// AI Insights that names people is still not sent.
/// </summary>
public class SeatReportMailTests
{
    static string Root()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "dashboard", "CopilotInsights", "Pages"))) return Path.Combine(d.FullName, "dashboard", "CopilotInsights");
        throw new DirectoryNotFoundException("dashboard/CopilotInsights");
    }

    static string Source(params string[] path) => File.ReadAllText(Path.Combine([Root(), .. path]));

    static byte[] Csv(string text) => [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(text)];

    const string Line = "/workbench/Registry/Seats/0f8fad5b-d9cb-469f-a165-70867728950e";

    /* ---- which pages ---- */

    [Theory]
    [InlineData("/workbench/Registry/Seats", "Copilot seats")]
    [InlineData("/workbench/registry/seats/", "Copilot seats")]
    [InlineData(Line, "Copilot seats of a line of business")]
    [InlineData(Line + "/Studio", "Copilot Studio in a line of business")]
    [InlineData("/workbench/Reports/ReservationSummary", "Reservation summary")]
    [InlineData("/workbench/Reports/SeatChargeback", "Seat chargeback")]
    [InlineData("/workbench/Reports/SeatAudit", "Hierarchy audit")]
    [InlineData("/workbench/Reports/SeatAudit/Exceptions", "Exception report")]
    [InlineData("/workbench/Reports/SeatAudit/NewHires", "New hire report")]
    [InlineData("/workbench/Reports/SeatAudit/Detail", "Detailed audit")]
    [InlineData("/workbench/Reports/SeatMultipleGroups", "Duplicate review")]
    public void A_seat_report_can_be_subscribed_to(string path, string title)
    {
        var at = SeatReports.Match(path);
        Assert.NotNull(at);
        Assert.Equal(title, at.Report.Title);
        /* Kept as the site spells it, whatever was typed. */
        Assert.StartsWith("/workbench/Re", at.Path);
        Assert.False(at.Path.EndsWith('/'));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("/")]
    [InlineData("/subscriptions")]
    [InlineData("/leadership/summary")]
    [InlineData("/workbench")]
    [InlineData("/workbench/Admin/SeatMapping")]
    [InlineData("/workbench/Admin/SeatGroups")]
    [InlineData("/workbench/Admin/Roles")]
    [InlineData("/workbench/Admin/Settings")]
    [InlineData("/workbench/Operations/Findings")]
    [InlineData("/workbench/Operations/Sync")]
    [InlineData("/workbench/Registry/FundingOwners")]
    [InlineData("/workbench/Registry/Seats/not-a-line")]
    [InlineData(Line + "/Studio/more")]
    [InlineData("/workbench/Reports/SeatAudit/Detail/../../Admin/Roles")]
    [InlineData("/x/workbench/Reports/SeatAudit")]
    public void Nothing_else_of_the_Workbench_is_sent(string? path) => Assert.Null(SeatReports.Match(path));

    [Fact]
    public void A_line_of_business_keeps_its_own_address()
    {
        var at = SeatReports.Match(Line.ToUpperInvariant().Replace("/WORKBENCH/REGISTRY/SEATS", "/workbench/registry/seats"))!;
        Assert.Equal(Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e"), at.Id);
        Assert.Equal(Line, at.Path);
        Assert.Equal(Line + "/Studio", SeatReports.Match(Line + "/studio")!.Path);
    }

    [Fact]
    public void Every_seat_report_is_a_page_of_the_site_with_a_CSV_export()
    {
        var pages = Directory.GetFiles(Path.Combine(Root(), "Pages", "Workbench"), "*.cshtml", SearchOption.AllDirectories).Select(File.ReadAllText).ToList();
        var setup = Source("Workbench", "WorkbenchSetup.cs");
        foreach (var r in SeatReports.All)
        {
            var own = pages.FirstOrDefault(p => p.StartsWith($"@page \"/{r.Template}\"", StringComparison.Ordinal));
            Assert.True(own is not null || setup.Contains($"\"{r.Template}\"", StringComparison.Ordinal), $"{r.Title}: no page answers /{r.Template}");
            Assert.True(r.Columns.Length > 0, r.Title);
            Assert.True(r.Title.Length <= 60, r.Title);
        }
        /* The report the site answers each address with: the three audit lists are one page. */
        Assert.Contains("\"workbench/Reports/SeatAudit/Exceptions\"", setup);
        Assert.Contains("\"workbench/Reports/SeatAudit/NewHires\"", setup);
        /* Each page model the reports open has the export the mail runs. */
        foreach (var file in new[] { ("Registry", "Seats.cshtml.cs", 3), ("SeatReports", "ReservationSummary.cshtml.cs", 1), ("SeatReports", "SeatAudit.cshtml.cs", 3), ("Reports", "SeatChargeback.cshtml.cs", 1) })
            Assert.Equal(file.Item3, Count(Source("Pages", "Workbench", file.Item1, file.Item2), "public async Task<IActionResult> OnGetCsvAsync()"));
    }

    static int Count(string text, string what) => (text.Length - text.Replace(what, "").Length) / what.Length;

    [Fact]
    public void A_report_of_AI_Insights_is_sent_as_it_was()
    {
        /* The seat reports are not menu reports of AI Insights: its own rule for what may be sent is as it was. */
        foreach (var r in SeatReports.All) Assert.Null(Subscriptions.Report("/" + r.Template));
        Assert.NotNull(Subscriptions.Report("/leadership/brief"));
        Assert.Null(Subscriptions.Report("/adoption/not-started"));
        var data = Source("Data", "Subscriptions.cs");
        Assert.Contains("!p.Admin && p.Role is null && !p.ManyTenants", data);
    }

    /* ---- what a subscription keeps ---- */

    [Fact]
    public void A_subscription_keeps_only_the_reports_own_filters()
    {
        static KeyValuePair<string, string> Q(string k, string v) => new(k, v);
        var detail = SeatReports.Match("/workbench/Reports/SeatAudit/Detail")!.Report;
        Assert.Equal("status=review&group=Contoso%20Retail%20Tracking&q=o%27neil",
            SeatReports.KeepQuery(detail, [Q("q", "o'neil"), Q("status", "review"), Q("page", "3"), Q("sort", "name"), Q("month", "2026-01"), Q("handler", "csv"), Q("add", "/x"), Q("group", " Contoso Retail Tracking ")]));
        Assert.Null(SeatReports.KeepQuery(detail, [Q("page", "2"), Q("status", " ")]));
        /* The Exception report's status is its address; a certified month is never kept: the list is the one of the day. */
        var exceptions = SeatReports.Match("/workbench/Reports/SeatAudit/Exceptions")!.Report;
        Assert.DoesNotContain("status", exceptions.Keep);
        Assert.All(SeatReports.All, r => Assert.DoesNotContain("month", r.Keep));
        Assert.Equal("show=nolob", SeatReports.KeepQuery(SeatReports.Match("/workbench/Registry/Seats")!.Report, [Q("SHOW", "nolob"), Q("d", "90")]));
        Assert.Equal("/workbench/Reports/SeatMultipleGroups?show=licensed", SeatReports.Address("/workbench/Reports/SeatMultipleGroups", "show=licensed"));
        Assert.Equal("/workbench/Reports/SeatAudit", SeatReports.Address("/workbench/Reports/SeatAudit", null));
    }

    /* ---- what the email shows ---- */

    [Fact]
    public void A_CSV_file_is_read_as_it_was_written()
    {
        var (headers, rows) = CsvText.Parse(Csv("Name,SignIn,Note\r\n\"Morgan, Avery\",avery.morgan@contoso.com,\"said \"\"yes\"\"\r\nand more\"\r\nCasey Ivers,casey.ivers@contoso.com\r\n"));
        Assert.Equal(["Name", "SignIn", "Note"], headers);
        Assert.Equal(2, rows.Count);
        Assert.Equal(["Morgan, Avery", "avery.morgan@contoso.com", "said \"yes\"\r\nand more"], rows[0]);
        Assert.Equal(["Casey Ivers", "casey.ivers@contoso.com", ""], rows[1]);
        Assert.Empty(CsvText.Parse([]).Rows);
        Assert.Empty(CsvText.Parse(Csv("Name,SignIn\r\n")).Rows);
    }

    [Fact]
    public void The_reports_own_writer_and_the_reader_agree()
    {
        var bytes = Governance.Web.Infrastructure.CsvWriter.Write(new[]
        {
            new { EmployeeName = "Morgan, Avery", SignIn = "avery.morgan@contoso.com", HireDate = (DateTime?)new DateTime(2026, 11, 3) },
            new { EmployeeName = "=Casey \"CJ\" Ivers", SignIn = "casey.ivers@contoso.com", HireDate = (DateTime?)null },
        });
        var (headers, rows) = CsvText.Parse(bytes);
        Assert.Equal(["EmployeeName", "SignIn", "HireDate"], headers);
        Assert.Equal(2, rows.Count);
        Assert.Equal("Morgan, Avery", rows[0][0]);
        Assert.Contains("Casey \"CJ\" Ivers", rows[1][0]);
    }

    [Fact]
    public void Headings_read_as_words()
    {
        Assert.Equal("Current tracking group", SeatReports.Words("CurrentTrackingGroup"));
        Assert.Equal("Sign-in", SeatReports.Words("SignIn"));
        Assert.Equal("Line of business", SeatReports.Words("Lob"));
        Assert.Equal("Hire date", SeatReports.Words("HireDate"));
        Assert.Equal("Name", SeatReports.Words("DisplayName"));
    }

    [Fact]
    public void The_figures_count_the_whole_list()
    {
        var newHires = SeatReports.Match("/workbench/Reports/SeatAudit/NewHires")!.Report;
        var csv = new StringBuilder("EmployeeName,SignIn,CurrentTrackingGroup,LineOfBusiness,HireDate,HireDateSource\r\n");
        for (var i = 0; i < 120; i++) csv.Append($"Person {i},person{i}@contoso.com,Contoso Tracking {i % 3},{(i % 4 == 0 ? "" : "LOB" + i % 2)},2026-11-0{1 + i % 9},AD\r\n");
        var view = SubscriptionSender.ListFor(newHires, Csv(csv.ToString()));
        Assert.Equal(120, view.Total);
        Assert.Equal(ReportEmail.ListRows, view.Rows.Count);
        Assert.Equal(["Employee", "Sign-in", "Current tracking group", "Line of business", "Hire date", "Hire date source"], view.Headers);
        Assert.Equal(("Records", "120"), view.Figures[0]);
        Assert.Contains(("Line of business: LOB1", "60"), view.Figures);
        Assert.Contains(("Line of business: Not given", "30"), view.Figures);
        Assert.True(view.Figures.Count <= 6);
        Assert.Null(view.Subject);

        var seats = SeatReports.Match("/workbench/Registry/Seats")!.Report;
        var totals = SubscriptionSender.ListFor(seats, Csv("Lob,Code,TrackingGroup,Reserved,TrackingMembers,Assigned,Over,UnusedReserved,InactiveSeats,PendingIncrease,OpenFindings\r\nNorth,N1,g1,100,90,95,0,5,7,0,0\r\nSouth,S1,g2,\"1,200\",1300,1250,50,0,40,0,2\r\n"));
        Assert.Contains(("Reserved", "1,300"), totals.Figures);
        Assert.Contains(("Over", "50"), totals.Figures);
        Assert.True(totals.Headers.Count <= ReportEmail.ListColumns);

        /* A list of figures gives its first as the headline, and its title as the subject. */
        var audit = SeatReports.Match("/workbench/Reports/SeatAudit")!.Report;
        var metrics = SubscriptionSender.ListFor(audit, Csv("Metric,Value,Definition\r\nSeat holders checked,\"4,812\",Everyone\r\nPass rate,96.4%,Passed of checked\r\nReview,173,Not matching\r\nNew hires,58,Deferred\r\nUnmapped,2,No leader\r\n"));
        Assert.Equal([("Seat holders checked", "4,812"), ("Pass rate", "96.4%"), ("Review", "173"), ("New hires", "58")], metrics.Figures);
        Assert.Equal("Hierarchy audit", metrics.Subject);
    }

    [Fact]
    public void The_email_shows_the_first_rows_and_says_where_the_rest_is()
    {
        var rows = Enumerable.Range(1, 50).Select(i => (IReadOnlyList<string>)[$"Person {i} <b>", $"person{i}@contoso.com"]).ToList();
        var mail = ReportEmail.ComposeList("Copilot Seat Management", "New hire report", "The list as it was on Mon 7 Dec 2026, 08:00", [], [("Records", "1,240")],
            ["Employee", "Sign-in"], rows, 1240, "seat-audit-newhire-20261207-0800.csv", null, "https://insights.contoso.com/workbench/Reports/SeatAudit/NewHires", "https://insights.contoso.com/subscriptions", "every weekday at 08:00");
        Assert.Equal("New hire report: 1,240 records", mail.Subject);
        Assert.Equal(50, mail.RowsShown);
        Assert.Contains("The first 50 of 1,240 records are shown. All 1,240 are in the file sent with this email, seat-audit-newhire-20261207-0800.csv, with every column.", mail.Text);
        Assert.Contains("Person 7 &lt;b&gt;", mail.Html);
        Assert.DoesNotContain("<b>", mail.Html.Replace("</b>", ""));
        Assert.Contains("href=\"https://insights.contoso.com/workbench/Reports/SeatAudit/NewHires\"", mail.Html);
        Assert.Contains("It names people: handle it as you would the report.", mail.Text);
        Assert.Contains("built at each send with your access as it is then", mail.Text);

        var none = ReportEmail.ComposeList("Copilot Seat Management", "Exception report", "today", [], [("Records", "0")], ["Employee"], [], 0, null, null, null, null, "weekly");
        Assert.Equal("Exception report: 0 records", none.Subject);
        Assert.Contains("Nobody and nothing is on this list today.", none.Text);
        Assert.Equal("Hierarchy audit", ReportEmail.ComposeList("s", "t", "x", [], [], ["Metric"], [["Pass rate"]], 1, "f.csv", "Hierarchy audit", null, null, "weekly").Subject);
    }

    /* ---- the same access as a visit to the page ---- */

    [Fact]
    public void The_list_is_built_behind_every_gate_of_the_page_in_their_order()
    {
        var mail = Source("Workbench", "SeatReportMail.cs");
        string[] gates =
        [
            "if (SeatReports.Match(path) is not { } at) return new(",
            "if (!state.OnFor(tenants)) return new(",
            "viewers.Use(viewer);",
            "await principals.LoadAsync(http, principal, create: false);",
            "if (!principal.IsAuthenticated) return new(",
            "if (!WorkbenchScope.PageOpen(at.Path, seatsOnly)) return new(",
            "var hidden = await HiddenReports.GetAsync(settings);",
            "var closed = SeatPagesShown.ClosedTo(hidden, beta, viewer);",
            "if (SeatPagesShown.Off(SeatPagesShown.TurnedOff(hidden), at.Path) is { } off) return new(",
            "if (SeatPagesShown.Off(closed, at.Path) is { } early) return new(",
            "if (rules.Count == 0 || await AuthorizationPolicy.CombineAsync(policies, rules) is not { } policy) return new(NotOpen);",
            "if (!(await authorization.AuthorizeAsync(http.User, http, policy)).Succeeded) return new(NotOpen);",
            "var result = await (Task<IActionResult>)export.Invoke(model, null)!;",
            "if (result is not FileContentResult file)",
            "if (record) await audit.WriteAsync(viewer, \"Email\", at.Path, null,",
        ];
        var last = -1;
        foreach (var gate in gates)
        {
            var i = mail.IndexOf(gate, StringComparison.Ordinal);
            Assert.True(i > last, $"missing or out of order: {gate}");
            last = i;
        }
        /* The page's own rules are read from the page, not kept in a list here: what the site's authorization checks. */
        Assert.Contains("page.Endpoint?.Metadata.GetOrderedMetadata<IAuthorizeData>()", mail);
        Assert.Contains("page.EndpointMetadata?.OfType<IAuthorizeData>()", mail);
        /* Nobody is made a Workbench person by an email, and the reports turned off are read or the send fails. */
        Assert.DoesNotContain("create: true", mail);
        Assert.DoesNotContain("catch (Exception", mail.Replace("catch (Exception ex) when (ex is FormatException or NotSupportedException or ArgumentException or InvalidCastException)", ""));
    }

    [Fact]
    public void The_middlewares_the_mail_stands_in_for_are_the_ones_the_site_runs()
    {
        /* If a gate is added before a seat page, it must be added to the mail as well: this fails to say so. */
        var setup = Source("Workbench", "WorkbenchSetup.cs");
        var uses = System.Text.RegularExpressions.Regex.Matches(setup, @"UseMiddleware<(\w+)>").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(["PrincipalMiddleware", "WorkbenchScopeMiddleware", "SeatPagesShownMiddleware"], uses);
        Assert.Contains("services.AddScoped<SeatReportMail>();", setup);
        Assert.True(setup.IndexOf("if (!on) return;", StringComparison.Ordinal) < setup.IndexOf("services.AddScoped<SeatReportMail>();", StringComparison.Ordinal), "the mail is part of the Workbench: registered only where it is on");
    }

    [Fact]
    public void A_send_is_for_the_person_without_their_sign_in_and_pauses_when_refused()
    {
        var sender = Source("Infrastructure", "SubscriptionSender.cs");
        var seat = sender[sender.IndexOf("async Task<Outcome> SendSeatAsync(", StringComparison.Ordinal)..sender.IndexOf("public sealed record ListView(", StringComparison.Ordinal)];
        Assert.Contains("WithoutSignInAsync(s.Upn, s.SignInName, s.SignedInWith, ct)", seat);
        Assert.Contains("await seats.BuildAsync(viewer, s.Path, s.Query, record: true, ct)", seat);
        Assert.Contains("if (built.Denied is { } denied) return new(\"Paused\"", seat);
        Assert.Contains("person.Enabled == false", seat);
        Assert.Contains("MailConfig.Recipients(address)", seat);
        /* The file goes through the one size rule: as it is, zipped when large, left out when too large for mail. */
        Assert.Contains("var file = list.Total > 0 ? ReportEmail.ListFile(fileName, csv) : null;", sender);
        /* Only to the person's own address, as every subscription. */
        Assert.Contains("var address = await AddressAsync(db, s.Upn);", seat);
        /* The branch comes before the rule for AI Insights' reports, which refuses these addresses. */
        Assert.True(sender.IndexOf("SeatReports.Match(s.Path) is not null) return await SendSeatAsync", StringComparison.Ordinal) < sender.IndexOf("if (Subscriptions.Report(s.Path) is not { } report)", StringComparison.Ordinal));
        /* The check made when subscribing builds it the same way, apart from the request, and records nothing. */
        var check = sender[sender.IndexOf("public async Task<(string? Denied, string Title)> CheckSeatAsync(", StringComparison.Ordinal)..];
        Assert.Contains("using (ExecutionContext.SuppressFlow())", check);
        Assert.Contains("using var scope = scopes.CreateScope();", check);
        Assert.Contains("WithoutSignInAsync(upn, signIn, with, ct)", check);
        Assert.Contains("record: false", check);
    }

    [Fact]
    public void My_subscriptions_checks_a_seat_report_before_it_saves_one()
    {
        var page = Source("Pages", "Subscriptions.cs");
        var save = page[page.IndexOf("public Task<IActionResult> OnPostSaveAsync(", StringComparison.Ordinal)..page.IndexOf("public Task<IActionResult> OnPostPauseAsync(", StringComparison.Ordinal)];
        Assert.Contains(".CheckSeatAsync(me, Viewer.WindowsName, Viewer.SignedInWith, seat.Path, kept, HttpContext.RequestAborted);", save);
        Assert.Contains("if (denied is not null) throw new ArgumentException(denied);", save);
        Assert.Contains("kept = SeatReports.KeepQuery(seat.Report, asked);", save);
        /* The cap, the on/off switch and the person's own row are checked for a seat report as for any. */
        Assert.Contains("if (!await OnAsync()) throw new ArgumentException(", save);
        Assert.Contains("if (count >= cap) throw new ArgumentException(", save);
        Assert.True(save.IndexOf("CheckSeatAsync", StringComparison.Ordinal) < save.IndexOf("INSERT INTO dash.ReportSubscription", StringComparison.Ordinal));
        /* A report of AI Insights is checked as it was. */
        Assert.Contains("if (!Nav.SectionOpen(report.Path, later, hidden) || Pages.HiddenReports.IsOff(hidden, report.Path, later) || !later.Admitted)", save);
    }

    [Fact]
    public void The_list_goes_as_a_CSV_file_and_the_seat_pages_offer_it()
    {
        var mailer = Source("Infrastructure", "Mail.cs");
        Assert.Contains("body.Attachments.Add(name, data, name.EndsWith(\".zip\", StringComparison.OrdinalIgnoreCase) ? new ContentType(\"application\", \"zip\") : new ContentType(\"text\", \"csv\"));", mailer);
        var layout = Source("Pages", "Shared", "_Layout.cshtml");
        Assert.Contains("SeatReports.Match(path) is { } seatReport && WorkbenchMe.IsAuthenticated && viewer?.Upn is not null && Context.Response.StatusCode == 200", layout);
        Assert.Contains(">Email me this report</a>", layout);
        Assert.Contains(".wb p.wb-subscribe a.subscribe", Source("wwwroot", "workbench.css"));
        /* The form works without script: the period is not asked for a list, and the server sets it. */
        Assert.Contains("(list ? Hidden(\"days\", SeatReports.Days) : \"\")", Source("Pages", "Subscriptions.cs"));
        Assert.Contains("if (seat is not null) days = SeatReports.Days;", Source("Pages", "Subscriptions.cs"));
        Assert.Null(Subscriptions.Problem(SeatReports.Days, Subscriptions.Daily, null, null, new TimeSpan(8, 0, 0), new TimeSpan(7, 30, 0)));
    }
}
