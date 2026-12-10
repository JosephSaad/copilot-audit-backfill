using CopilotInsights.Pages;
using CopilotInsights.Tests.Review2412A;
using Governance.Domain;
using Governance.Web.Infrastructure;
using Xunit;

namespace CopilotInsights.Tests;

/// <summary>
/// Admin › Reports shown turns single Copilot seat pages off, as it does reports: gone from the menu and refused at
/// their address for everyone, and nobody gains a page by it.
/// </summary>
public class SeatPagesShownTests
{
    const string P = "/workbench";

    /* The Platform Owner too: Hierarchy audit, Hierarchy mapping, Seat management roles and Sync and freshness are theirs alone. */
    static WebPrincipal Everything() => new()
    {
        IsAuthenticated = true, IsCentral = true, Permissions = new HashSet<string> { "seats.view" },
        AppRoles = new HashSet<string> { AppRoles.Central, AppRoles.Operator, AppRoles.Auditor, AppRoles.Admin },
        Roles = [new RoleGrant(Governance.Domain.Roles.PlatformOwner, Governance.Domain.ScopeTypes.Tenant, null)],
    };

    static HashSet<string> Hidden(params string[] paths) => new(paths, StringComparer.OrdinalIgnoreCase);

    [Fact]
    public void The_pages_offered_are_the_menus_but_for_copilot_seats_and_the_setup_pages()
    {
        var menu = Assert.Single(WorkbenchNav.For(Everything(), on: true, seatsOnly: true));
        string[] kept = ["Copilot seats", "Lines of business", "Seat groups", "Seat management roles", "Seat management settings"];
        Assert.Equal(menu.Pages.Where(p => !kept.Contains(p.Title)).Select(p => (p.Title, p.Path)), SeatPagesShown.Pages.Select(p => (p.Title, p.Path)));
        Assert.Equal("Copilot Seat Management", SeatPagesShown.Choices.Persona);
        /* Each is an address open with seats only, and none is where a closed address is sent. */
        Assert.All(SeatPagesShown.Pages, p => Assert.True(Governance.Application.WorkbenchScope.PageOpen(p.Path, seatsOnly: true)));
        Assert.DoesNotContain(SeatPagesShown.Pages, p => p.Path == Governance.Application.WorkbenchScope.Home);
        /* A setting's name holds each: dash.Setting.Name is 64 characters. */
        Assert.All(SeatPagesShown.Pages, p => Assert.True((HiddenReports.Prefix + p.Path).Length <= 64));
    }

    [Fact]
    public void An_address_belongs_to_the_deepest_page_above_it()
    {
        Assert.Equal("Hierarchy audit", SeatPagesShown.At($"{P}/Reports/SeatAudit")?.Title);
        Assert.Equal("Hierarchy audit", SeatPagesShown.At($"{P}/reports/seataudit/")?.Title);
        Assert.Equal("New hire report", SeatPagesShown.At($"{P}/Reports/SeatAudit/NewHires")?.Title);
        Assert.Equal("Detailed audit", SeatPagesShown.At($"{P}/Reports/SeatAudit/Detail/anything")?.Title);
        Assert.Equal("Sync and freshness", SeatPagesShown.At($"{P}/Operations/Sync")?.Title);
        /* Not a page under it: another address that starts with the same letters. */
        Assert.Null(SeatPagesShown.At($"{P}/Operations/SyncRun"));
        Assert.Null(SeatPagesShown.At($"{P}/Registry/Seats"));
        Assert.Null(SeatPagesShown.At($"{P}/Admin/Roles"));
        Assert.Null(SeatPagesShown.At(null));
    }

    [Fact]
    public void A_page_turned_off_is_off_alone()
    {
        var hidden = Hidden($"{P}/Reports/SeatAudit/NewHires");
        Assert.Equal("New hire report", SeatPagesShown.Off(hidden, $"{P}/Reports/SeatAudit/NewHires")?.Title);
        Assert.Null(SeatPagesShown.Off(hidden, $"{P}/Reports/SeatAudit"));
        Assert.Null(SeatPagesShown.Off(hidden, $"{P}/Reports/SeatAudit/Detail"));
        Assert.Null(SeatPagesShown.Off(hidden, $"{P}/Reports/SeatAudit/Exceptions"));
        /* The page above turned off leaves the ones listed under it. */
        var audit = Hidden($"{P}/Reports/SeatAudit");
        Assert.NotNull(SeatPagesShown.Off(audit, $"{P}/Reports/SeatAudit"));
        Assert.Null(SeatPagesShown.Off(audit, $"{P}/Reports/SeatAudit/NewHires"));
        /* A row for a page that cannot be turned off turns nothing off. */
        Assert.Null(SeatPagesShown.Off(SeatPagesShown.ClosedTo(Hidden($"{P}/Registry/Seats", $"{P}/Admin/Roles"), null, null), $"{P}/Registry/Seats"));
        Assert.Null(SeatPagesShown.Off(Hidden($"{P}/Registry/Seats", $"{P}/Admin/Roles"), $"{P}/Admin/Roles"));
        Assert.Null(SeatPagesShown.Off(null, $"{P}/Reports/SeatAudit"));
        Assert.Null(SeatPagesShown.Off(Hidden(), $"{P}/Reports/SeatAudit"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_menu_loses_the_pages_turned_off_and_nobody_gains_one(bool seatsOnly)
    {
        var menu = WorkbenchNav.For(Everything(), on: true, seatsOnly);
        Assert.Same(menu, SeatPagesShown.Shown(menu, null));
        Assert.Same(menu, SeatPagesShown.Shown(menu, Hidden()));
        var hidden = Hidden($"{P}/Reports/SeatAudit", $"{P}/Operations/Sync");
        var shown = SeatPagesShown.Shown(menu, hidden);
        var before = menu.SelectMany(g => g.Pages).Select(p => p.Path).ToList();
        var after = shown.SelectMany(g => g.Pages).Select(p => p.Path).ToList();
        Assert.Equal(before.Where(p => !hidden.Contains(p)), after);
        Assert.All(after, p => Assert.Contains(p, before));
        /* Every page turned off: the pages that cannot be are still there. */
        var all = SeatPagesShown.Shown(menu, Hidden([.. SeatPagesShown.Pages.Select(p => p.Path)])).SelectMany(g => g.Pages).Select(p => p.Path).ToList();
        Assert.Contains($"{P}/Registry/Seats", all);
        Assert.Contains($"{P}/Admin/Roles", all);
        Assert.DoesNotContain(all, p => SeatPagesShown.At(p) is not null);
    }

    [Fact]
    public void A_section_left_with_no_page_is_gone()
    {
        IReadOnlyList<NavGroup> one = [new("Copilot Seat Management", "", [new("Hierarchy audit", $"{P}/Reports/SeatAudit")])];
        Assert.Empty(SeatPagesShown.Shown(one, Hidden($"{P}/Reports/SeatAudit")));
    }

    [Fact]
    public void The_site_applies_it_to_the_menu_the_address_and_the_buttons()
    {
        /* The menu of every page, read for each page. */
        Assert.Contains("SeatPagesShown.Shown(workbench, await HiddenReports.GetAsync(", Source.Read("Pages", "AdminMenu.cs"));
        /* The address: after the person is loaded and the scope decided. */
        var setup = Source.Read("Workbench", "WorkbenchSetup.cs");
        Assert.True(setup.IndexOf("b.UseMiddleware<WorkbenchScopeMiddleware>();", StringComparison.Ordinal) < setup.IndexOf("b.UseMiddleware<SeatPagesShownMiddleware>();", StringComparison.Ordinal));
        var code = Source.Read("Workbench", "SeatPagesShown.cs");
        Assert.Contains("http.Response.StatusCode = StatusCodes.Status403Forbidden;", code);
        Assert.Contains("else http.Response.StatusCode = StatusCodes.Status404NotFound;", code);
        /* The page that answers says it is turned off, not that the person lacks something. */
        var denied = Source.Read("Pages", "Workbench", "AccessDenied.cshtml");
        Assert.Contains("SeatPagesShownMiddleware.OffKey", denied);
        Assert.Contains("<h1>@off is turned off</h1>", denied);
        /* The buttons between the audit's pages. */
        var detail = Source.Read("Pages", "Workbench", "SeatReports", "SeatAuditDetail.cshtml");
        foreach (var page in new[] { "Detail", "Exceptions", "NewHires" })
            Assert.Contains($"@if (Model.PageShown(\"/workbench/Reports/SeatAudit/{page}\"))", detail);
        Assert.Contains("@if (Model.PageShown(\"/workbench/Reports/SeatAudit/Exceptions\"))", Source.Read("Pages", "Workbench", "SeatReports", "SeatAudit.cshtml"));
    }

    [Fact]
    public void Reports_shown_lists_them_where_the_workbench_is_set_up_and_saves_them()
    {
        var page = Source.Read("Pages", "Admin", "Admin.cs");
        Assert.Contains("var seat = await SeatChoicesAsync() is { } sc ?", page);
        Assert.Contains("WorkbenchState>().OnFor(tenants)) return null;", page);
        /* Each may be marked Beta; Copilot seats only that (SeatPagesBetaTests). */
        Assert.Contains("pages.Select(p => (p, true)).Concat(seatPages.Select(p => (p, p.Path != seats.Path)))", page);
        /* The reports of AI Insights are offered as before: no seat page among them. */
        Assert.DoesNotContain(HiddenReports.Choices.SelectMany(g => g.Pages), p => p.Path.StartsWith(P, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void The_access_form_opens_on_a_user_with_its_boxes_level()
    {
        var access = Source.Read("Pages", "Admin", "Admin.cs");
        Assert.Contains("Select(\"type\", \"Type\", [\"User\", \"Group\"], \"User\", tipBeside: true)", access);
        Assert.Contains("EntraGroupBox(tipBeside: true)", access);
        Assert.Contains("Select(\"type\", \"Type\", [\"User\", \"Group\"], \"User\")", Source.Read("Pages", "Admin", "Profiles.cs"));
        /* A label's words and its icon are one piece of the label, so the last word is not put on a line of its own. */
        var forms = Source.Read("Pages", "InsightsPage.cs");
        Assert.Contains("var text = tip is null ? E(label) : Beside(label, tip);", forms);
        Assert.Contains("$\"<span class=\\\"lt\\\">{((HtmlString)InfoTip.After(label, tip)).Value}</span>\"", forms);
    }
}
