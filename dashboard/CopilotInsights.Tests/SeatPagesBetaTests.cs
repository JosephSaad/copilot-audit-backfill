using CopilotInsights.Infrastructure;
using CopilotInsights.Pages;
using CopilotInsights.Tests.Review2412A;
using Governance.Web.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Razor.TagHelpers;
using Xunit;
using AppRoles = Governance.Domain.AppRoles;
using Roles = CopilotInsights.Infrastructure.Roles;

namespace CopilotInsights.Tests;

/// <summary>
/// A Copilot seat page, Copilot seats itself included, marked Beta in Admin › Reports shown as a report is: closed to
/// everyone but full administrators and the Preview role, on top of the Workbench's own access, which a preview never
/// replaces. With no seat page marked Beta, nothing changes for anyone.
/// </summary>
public class SeatPagesBetaTests
{
    const string P = "/workbench";
    const string Seats = P + "/Registry/Seats", Audit = P + "/Reports/SeatAudit", NewHires = P + "/Reports/SeatAudit/NewHires", Sync = P + "/Operations/Sync";

    static ViewerService.GrantRow Grant(string role, string? pages = null) => new("someone@contoso.com", "User", role, pages, false, null, null, false);

    static Viewer V(params ViewerService.GrantRow[] grants)
    {
        var a = AccessRules.Resolve(grants);
        return new()
        {
            WindowsName = @"CONTOSO\someone", Upn = "someone@contoso.com", Level = 4, InDirectory = true, Roles = a.Roles,
            Admitted = AccessRules.MayUseDashboard(4, a.Roles, 0), SectionKeys = a.Sections, OrgWideSections = a.OrgWideSections,
            OrgWideRoles = a.OrgWideRoles, PreviewPaths = a.Preview, PreviewsAll = a.PreviewAll,
        };
    }

    static Viewer Plain() => V(Grant(Roles.Governance));
    static Viewer Previewer() => V(Grant(Roles.Governance), Grant(Roles.Preview));
    static Viewer Admin() => V(Grant(Roles.Admin));

    static HashSet<string> Set(params string[] paths) => new(paths, StringComparer.OrdinalIgnoreCase);

    /* What the Workbench opens with every seat role: the seat reports, Copilot seats, the setup pages. */
    /* The Platform Owner too: Hierarchy audit, Hierarchy mapping, Seat management roles and Sync and freshness are theirs alone. */
    static WebPrincipal Everything() => new()
    {
        IsAuthenticated = true, IsCentral = true, Permissions = new HashSet<string> { "seats.view" },
        AppRoles = new HashSet<string> { AppRoles.Central, AppRoles.Operator, AppRoles.Auditor, AppRoles.Admin },
        Roles = [new Governance.Domain.RoleGrant(Governance.Domain.Roles.PlatformOwner, Governance.Domain.ScopeTypes.Tenant, null)],
    };

    static List<string> Paths(IReadOnlyList<NavGroup> menu) => [.. menu.SelectMany(g => g.Pages).Select(p => p.Path)];

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_beta_seat_page_is_refused_without_a_preview_although_the_workbench_allows_it(bool seatsOnly)
    {
        var menu = WorkbenchNav.For(Everything(), on: true, seatsOnly);
        Assert.Contains(Audit, Paths(menu));
        var beta = Set(Audit);
        var closed = SeatPagesShown.ClosedTo(Set(), beta, Plain());
        Assert.Equal("Hierarchy audit", SeatPagesShown.Off(closed, Audit)?.Title);
        Assert.DoesNotContain(Audit, Paths(SeatPagesShown.Shown(menu, Set(), beta, Plain())));
        /* The pages beside it are not touched. */
        Assert.Null(SeatPagesShown.Off(closed, NewHires));
        Assert.Contains(Sync, Paths(SeatPagesShown.Shown(menu, Set(), beta, Plain())));
        /* Someone not known (no viewer, as for a person not signed in) previews nothing. */
        Assert.NotNull(SeatPagesShown.Off(SeatPagesShown.ClosedTo(null, beta, null), Audit));
    }

    [Fact]
    public void A_beta_seat_page_opens_with_a_preview_and_the_workbench_access_together()
    {
        var menu = WorkbenchNav.For(Everything(), on: true, seatsOnly: true);
        var beta = Set(Audit, Seats);
        foreach (var who in new[] { Previewer(), Admin() })
        {
            var closed = SeatPagesShown.ClosedTo(Set(), beta, who);
            Assert.Null(SeatPagesShown.Off(closed, Audit));
            Assert.Null(SeatPagesShown.Off(closed, Seats));
            Assert.Equal(Paths(menu), Paths(SeatPagesShown.Shown(menu, Set(), beta, who)));
            /* And the page shows them its Beta badge. */
            Assert.Equal("Hierarchy audit", SeatPagesShown.Previewed(Set(), beta, who, Audit)?.Title);
        }
        Assert.Null(SeatPagesShown.Previewed(Set(), beta, Plain(), Audit));
        Assert.Null(SeatPagesShown.Previewed(Set(), beta, Previewer(), NewHires));
        /* A Preview grant from before that names some reports names no seat page: it opens none. */
        var older = V(Grant(Roles.Governance), Grant(Roles.Preview, "/leadership/act"));
        Assert.False(older.PreviewsAll);
        Assert.NotNull(SeatPagesShown.Off(SeatPagesShown.ClosedTo(Set(), beta, older), Audit));
    }

    [Fact]
    public void A_preview_alone_never_opens_a_seat_page_the_workbench_refuses()
    {
        /* Nothing is added: the menu with a preview is the Workbench's own menu, or less. */
        var nobody = WorkbenchNav.For(new WebPrincipal { IsAuthenticated = true }, on: true, seatsOnly: true);
        var beta = Set([.. SeatPagesShown.BetaPages.Select(p => p.Path)]);
        Assert.Empty(SeatPagesShown.Shown(nobody, Set(), beta, Previewer()));
        foreach (var seatsOnly in new[] { true, false })
        {
            var menu = WorkbenchNav.For(Everything(), on: true, seatsOnly);
            Assert.All(Paths(SeatPagesShown.Shown(menu, Set(), beta, Admin())), p => Assert.Contains(p, Paths(menu)));
        }
        /* At the address it only refuses: the Workbench's scope runs before it, and its page rules after it. */
        var setup = Source.Read("Workbench", "WorkbenchSetup.cs");
        Assert.True(setup.IndexOf("b.UseMiddleware<WorkbenchScopeMiddleware>();", StringComparison.Ordinal) < setup.IndexOf("b.UseMiddleware<SeatPagesShownMiddleware>();", StringComparison.Ordinal));
        Assert.Contains("o.Conventions.AuthorizeFolder($\"{PagesFolder}/SeatReports\", Policies.SeatReports);", setup);
        var program = Source.Read("Program.cs");
        Assert.True(program.IndexOf("WorkbenchSetup.UseWorkbench(app);", StringComparison.Ordinal) < program.IndexOf("app.UseAuthorization();", StringComparison.Ordinal));
        var code = Source.Read("Workbench", "SeatPagesShown.cs");
        var middleware = code[code.IndexOf("public sealed class SeatPagesShownMiddleware", StringComparison.Ordinal)..code.IndexOf("public sealed class SeatPageBetaTagHelper", StringComparison.Ordinal)];
        Assert.DoesNotContain("Succeed(", code);
        Assert.DoesNotContain("AppRoles", middleware);
        Assert.Contains("await next(http);", middleware);
        /* The Copilot seats rule for each person is still the Workbench's own. */
        Assert.False(Governance.Web.Pages.Registry.SeatsModel.CanOpen(new WebPrincipal { IsAuthenticated = true }));
    }

    [Fact]
    public void Turned_off_still_wins_over_beta()
    {
        var hidden = Set(Audit);
        var beta = Set(Audit);
        foreach (var who in new[] { Previewer(), Admin(), Plain() })
            Assert.Equal("Hierarchy audit", SeatPagesShown.Off(SeatPagesShown.ClosedTo(hidden, beta, who), Audit)?.Title);
        Assert.Null(SeatPagesShown.Previewed(hidden, beta, Admin(), Audit));
        /* At the address it is said as turned off, to everyone. */
        var code = Source.Read("Workbench", "SeatPagesShown.cs");
        Assert.Contains("var off = SeatPagesShown.Off(SeatPagesShown.TurnedOff(hidden), path);", code);
        Assert.Contains("if ((off ?? SeatPagesShown.Off(closed, path)) is { } page)", code);
        Assert.Contains("if (off is null) http.Items[BetaKey] = true;", code);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void With_no_seat_page_in_beta_nothing_changes(bool seatsOnly)
    {
        var menu = WorkbenchNav.For(Everything(), on: true, seatsOnly);
        var hidden = Set(Sync, NewHires);
        /* A beta report of AI Insights is not a seat page. */
        foreach (var beta in new IReadOnlySet<string>?[] { null, Set(), Set("/leadership/act") })
            foreach (var who in new[] { Plain(), Previewer(), Admin(), null })
            {
                Assert.False(SeatPagesShown.AnyBeta(beta));
                Assert.Same(hidden, SeatPagesShown.ClosedTo(hidden, beta, who));
                Assert.Equal(Paths(SeatPagesShown.Shown(menu, hidden)), Paths(SeatPagesShown.Shown(menu, hidden, beta, who)));
                Assert.Same(menu, SeatPagesShown.Shown(menu, Set(), beta, who));
                Assert.Null(SeatPagesShown.Previewed(hidden, beta, who, Audit));
            }
        /* Only the middleware reads the person, and only with a seat page in beta. */
        Assert.Contains("if (SeatPagesShown.AnyBeta(beta) && http.User.Identity?.IsAuthenticated == true)", Source.Read("Workbench", "SeatPagesShown.cs"));
    }

    [Fact]
    public void Copilot_seats_can_be_beta_but_not_turned_off()
    {
        Assert.Equal(Seats, SeatPagesShown.Seats.Path);
        Assert.Equal(Seats, SeatPagesShown.BetaPages[0].Path);
        Assert.Equal(SeatPagesShown.Pages, SeatPagesShown.BetaPages.Skip(1));
        Assert.DoesNotContain(SeatPagesShown.Pages, p => p.Path == Seats);
        Assert.True((HiddenReports.BetaPrefix + Seats).Length <= 64);
        /* A row turning it off, written by hand, turns nothing off. */
        Assert.Null(SeatPagesShown.Off(SeatPagesShown.ClosedTo(Set(Seats), Set(), Plain()), Seats));
        Assert.DoesNotContain(Seats, SeatPagesShown.TurnedOff(Set(Seats, Audit))!);
        /* In beta: closed with its line-of-business pages and their Copilot Studio pages, and nothing else. */
        var closed = SeatPagesShown.ClosedTo(Set(), Set(Seats), Plain());
        var lob = Seats + "/" + Guid.Empty;
        Assert.Equal("Copilot seats", SeatPagesShown.Off(closed, Seats)?.Title);
        Assert.Equal("Copilot seats", SeatPagesShown.Off(closed, lob)?.Title);
        Assert.Equal("Copilot seats", SeatPagesShown.Off(closed, lob + "/Studio")?.Title);
        Assert.Null(SeatPagesShown.Off(closed, Audit));
        Assert.Null(SeatPagesShown.Off(closed, P + "/Registry/FundingOwners"));
        Assert.Null(SeatPagesShown.Off(closed, P + "/Registry/SeatsElsewhere"));
        /* The menu keeps the pages the seats are set up on. */
        var shown = Paths(SeatPagesShown.Shown(WorkbenchNav.For(Everything(), on: true, seatsOnly: true), Set(), Set(Seats), Plain()));
        Assert.DoesNotContain(Seats, shown);
        Assert.Contains(P + "/Registry/FundingOwners", shown);
        Assert.Contains(P + "/Admin/Roles", shown);
        /* The admin page offers its Beta box and no box to turn it off. */
        var admin = Source.Read("Pages", "Admin", "Admin.cs");
        Assert.Contains("<input type=\\\"checkbox\\\" checked disabled/>", admin);
        Assert.Contains("if (mayTurnOff && hide != CopilotInsights.Pages.HiddenReports.Is(before, p.Path))", admin);
    }

    [Fact]
    public void A_closed_address_lands_on_a_page_that_says_it_is_in_beta()
    {
        /* With seats only, a closed Workbench address goes to Copilot seats; there it is refused, not sent on again. */
        Assert.Equal(Seats, Governance.Application.WorkbenchScope.Home);
        var denied = Source.Read("Pages", "Workbench", "AccessDenied.cshtml");
        Assert.Contains("SeatPagesShownMiddleware.BetaKey", denied);
        Assert.Contains("<h1>@off is in beta</h1>", denied);
        Assert.Contains("<h1>@off is turned off</h1>", denied);
        /* No button back into Copilot seats where it is closed to them. */
        Assert.Contains("var seats = Model.PageShown(\"/workbench/Registry/Seats\");", denied);
        Assert.Contains("@if (seats) { <a class=\"btn\" href=\"/workbench/Registry/Seats\">Copilot seats</a> }", denied);
        /* The pages' links between seat pages read the set for this person. */
        Assert.Contains("http.Items[HiddenKey] = closed;", Source.Read("Workbench", "SeatPagesShown.cs"));
        foreach (var page in new[] { "ReservationSummary.cshtml", "SeatAudit.cshtml", "SeatMultipleGroups.cshtml" })
            Assert.Contains("Copilot Seat Management</text>", Source.Read("Pages", "Workbench", "SeatReports", page));
        /* The menu and the start page's cards: one menu, read for this person. */
        Assert.Contains("SeatPagesShown.Shown(workbench, await HiddenReports.GetAsync(settings), await HiddenReports.BetaAsync(settings), viewer)", Source.Read("Pages", "AdminMenu.cs"));
        /* A figure on AI Insights' pages that opens Copilot seats. */
        var links = WorkbenchSeats.Links(Everything(), whole: true, SeatPagesShown.ClosedTo(Set(), Set(Seats), Plain()));
        Assert.Null(links.Seats);
        Assert.Null(links.NoLob);
        Assert.False(links.CanOpenLob(1));
        Assert.NotNull(WorkbenchSeats.Links(Everything(), whole: true, Set()).Seats);
        Assert.NotNull(WorkbenchSeats.Links(Everything(), whole: true).Seats);
    }

    [Fact]
    public void Reports_shown_saves_the_beta_rows_and_audits_them()
    {
        var admin = Source.Read("Pages", "Admin", "Admin.cs");
        var save = admin[admin.IndexOf("public Task<IActionResult> OnPostSaveAsync(string[] show, string[]? beta)", StringComparison.Ordinal)..];
        save = save[..save.IndexOf("/* ---- Access", StringComparison.Ordinal)];
        /* Through the audited change, the seat pages with the reports, Copilot seats among them. */
        Assert.Contains("=> AdminChangeAsync(async () =>", save);
        Assert.Contains("var seatPages = await SeatChoicesAsync() is null ? [] : global::Governance.Web.Infrastructure.SeatPagesShown.BetaPages;", save);
        Assert.Contains("await SetAsync(CopilotInsights.Pages.HiddenReports.BetaPrefix + p.Path, isBeta,", save);
        Assert.Contains("DELETE FROM dash.Setting WHERE Name = @name;", save);
        Assert.Contains("$\" Now beta: {string.Join(\", \", toBeta)}.\"", save);
        Assert.Contains("Out of beta", save);
        Assert.DoesNotContain("mayBeBeta", save);
        /* Every seat page is offered a Beta box; the help no longer says they have none. */
        Assert.DoesNotContain("with no beta", admin);
        Assert.DoesNotContain("A seat page is shown or turned off: it has no beta.", admin);
        Assert.Contains("sc with { Pages = global::Governance.Web.Infrastructure.SeatPagesShown.BetaPages }", admin);
    }

    [Fact]
    public void A_beta_seat_page_is_named_where_beta_reports_are_listed()
    {
        Assert.Equal("Copilot seats, Hierarchy audit", HiddenReports.Titles($"{Seats},{Audit}"));
        Assert.Equal("Board pack, Copilot seats", HiddenReports.Titles($"/leadership/boardpack,{Seats}"));
        Assert.Equal($"{Seats},{Audit}", HiddenReports.FormatKeys([Audit, Seats, "/nowhere"], Set(Seats, Audit)));
        Assert.Null(HiddenReports.FormatKeys([Audit], Set()));
        /* An older grant naming reports reads as before. */
        Assert.Equal("What to act on", HiddenReports.Titles("/leadership/act"));
        Assert.Equal("/unknown", HiddenReports.Titles("/unknown"));
        /* The reports of AI Insights are offered as before: no seat page among them. */
        Assert.DoesNotContain(HiddenReports.Choices.SelectMany(g => g.Pages), p => p.Path.StartsWith(P, StringComparison.OrdinalIgnoreCase));
    }

    static TagHelperOutput Heading(HttpContext http)
    {
        var helper = new SeatPageBetaTagHelper { ViewContext = new ViewContext { HttpContext = http } };
        var output = new TagHelperOutput("h1", [], (_, _) => Task.FromResult<TagHelperContent>(new DefaultTagHelperContent()));
        helper.Process(new TagHelperContext([], new Dictionary<object, object>(), "t"), output);
        return output;
    }

    [Fact]
    public void A_person_who_previews_a_beta_seat_page_sees_its_badge_once()
    {
        var http = new DefaultHttpContext();
        http.Request.Path = NewHires;
        Assert.Equal("", Heading(http).PostContent.GetContent());
        http.Items[SeatPagesShownMiddleware.PreviewKey] = "New hire report";
        Assert.Contains("<span class=\"beta\"", Heading(http).PostContent.GetContent());
        Assert.Equal("", Heading(http).PostContent.GetContent());
        /* Not on the page that answers for a refused one. */
        var denied = new DefaultHttpContext();
        denied.Request.Path = P + "/AccessDenied";
        denied.Items[SeatPagesShownMiddleware.PreviewKey] = "New hire report";
        Assert.Equal("", Heading(denied).PostContent.GetContent());
        /* The badge as a beta report's. */
        Assert.Contains(">Beta</span>", SeatPageBetaTagHelper.Badge);
    }
}
