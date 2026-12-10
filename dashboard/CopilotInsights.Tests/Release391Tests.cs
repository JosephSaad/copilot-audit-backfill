using CopilotInsights.Infrastructure;
using CopilotInsights.Pages;
using CopilotInsights.Tests.Review2412A;
using Governance.Domain;
using Governance.Web.Infrastructure;
using Xunit;

namespace CopilotInsights.Tests;

/// <summary>
/// A seat page has one name and says where it is: the name its menu link has, and the section this person's menu lists
/// it in. Who opens what is held in <see cref="AccessUnchangedTests"/>.
/// </summary>
public class Release391Tests
{
    /* The Platform Owner too: Hierarchy audit, Hierarchy mapping, Seat management roles and Sync and freshness are theirs alone. */
    static WebPrincipal Everything() => new()
    {
        IsAuthenticated = true, IsCentral = true, Permissions = new HashSet<string> { "seats.view" },
        AppRoles = new HashSet<string> { AppRoles.Central, AppRoles.Operator, AppRoles.Auditor, AppRoles.Admin },
        Roles = [new RoleGrant(Governance.Domain.Roles.PlatformOwner, Governance.Domain.ScopeTypes.Tenant, null)],
    };

    /// <summary>The pages of a menu that are Razor files, each with its source: the seat reports are built in code.</summary>
    static List<(NavPage Page, string Text)> Files(IEnumerable<NavPage> pages) =>
        [.. pages.Select(p => (Page: p, Text: Razor(p))).Where(x => x.Text is not null).Select(x => (x.Page, x.Text!))];

    static string? Razor(NavPage page)
    {
        try { return Source.Read([.. new[] { "Pages", "Workbench" }, .. (page.Path["/workbench/".Length..] + ".cshtml").Split('/')]); }
        catch (FileNotFoundException) { return null; }
    }

    [Fact]
    public void With_seats_only_a_page_is_titled_as_its_menu_link_and_says_which_section_it_is_in()
    {
        var menu = Assert.Single(WorkbenchNav.For(Everything(), on: true, seatsOnly: true));
        var files = Files(menu.Pages);
        Assert.Equal(["Copilot seats", "Lines of business", "Seat findings", "Seat groups", "Seat management roles", "Seat management settings", "Sync and freshness"], files.Select(f => f.Page.Title));
        foreach (var (page, source) in files)
        {
            /* The browser's title and the heading are one value, and that value is the menu's name for the page. */
            Assert.Contains("ViewData[\"Title\"] = ", source);
            Assert.Contains("\"" + page.Title + "\"", source[..source.IndexOf("<div class=\"page-head\">", StringComparison.Ordinal)]);
            Assert.Contains("<h1>@ViewData[\"Title\"]", source);
            /* The line above it is read from the person's own menu, never written into the page. */
            Assert.Contains("<div class=\"crumbs\">@await Model.CrumbAsync()</div>", source);
        }
        /* With the whole Workbench the two setup pages are named for it, as its menu names them. */
        Assert.Equal("Workbench roles", AdminMenu.Named("Seat management roles", seatsOnly: false));
        Assert.Equal("Workbench settings", AdminMenu.Named("Seat management settings", seatsOnly: false));
    }

    [Fact]
    public void The_line_above_a_title_names_the_section_the_persons_menu_lists_the_page_in()
    {
        /* Seats only, no Admin page of the dashboard's: every seat page is in the one section. */
        var seats = AdminMenu.Arrange(WorkbenchNav.For(Everything(), true, seatsOnly: true));
        Assert.All(seats.Groups.SelectMany(g => g.Pages), p => Assert.Equal(Sections.SeatManagement, AdminMenu.Crumb(seats, p.Path)));
        /* The whole Workbench: each page in its own section, as the menu shows it. */
        var whole = AdminMenu.Arrange(WorkbenchNav.For(Everything(), true, seatsOnly: false), seatsOnly: false);
        Assert.Equal("Ownership registry", AdminMenu.Crumb(whole, "/workbench/Registry/Seats"));
        Assert.Equal("Governance operations", AdminMenu.Crumb(whole, "/workbench/Operations/Findings"));
        Assert.Equal("Workbench settings", AdminMenu.Crumb(whole, "/workbench/Admin/Roles"));
        /* A page under one the menu lists is in that page's section; one the menu does not have, in the Workbench. */
        Assert.Equal(Sections.SeatManagement, AdminMenu.Crumb(seats, "/workbench/Admin/SeatGroups/"));
        Assert.Equal(Sections.SeatManagement, AdminMenu.Crumb(AdminMenu.Arrange([]), "/workbench/Admin/Roles"));
        Assert.Equal(Sections.WholeWorkbench, AdminMenu.Crumb(AdminMenu.Arrange([], seatsOnly: false), "/workbench/Admin/Roles"));
    }

    [Fact]
    public void Check_access_tells_an_administrator_by_configuration_so_when_they_check_themselves()
    {
        var page = Source.Read("Pages", "Admin", "Admin.cs");
        var check = page[page.IndexOf("async Task BuildCheckAsync()", StringComparison.Ordinal)..];
        Assert.Contains("You are a full administrator through the site's configuration", check);
        /* Only for the person signed in, and only when the configuration is what makes that sign-in an administrator:
           asked of the sign-in, by the rule that gives Admin at sign-in, not worked out from the grants the page lists. */
        Assert.Contains("else if (Viewer.IsAdmin && (string.Equals(upn, Viewer.Upn, StringComparison.OrdinalIgnoreCase) || string.Equals(who, Viewer.WindowsName, StringComparison.OrdinalIgnoreCase))", check);
        Assert.Contains("&& HttpContext.RequestServices.GetRequiredService<ViewerService>().AdminByConfiguration(User, Viewer.Upn, Viewer.WindowsName))", check);
        Assert.DoesNotContain("not through a grant", check);
        var viewer = Source.Read("Infrastructure", "Viewer.cs");
        Assert.Contains("if (AdminByConfiguration(user, upn, signInName)) access.Roles.Add(Roles.Admin);", viewer);
        Assert.Contains("IsBootstrapAdmin(upn, signInName, user) || EntraClaims.IsEntra(user) && EntraClaims.HasAppRole(user, _o.Entra.BootstrapAdminRole);", viewer);
    }
}
