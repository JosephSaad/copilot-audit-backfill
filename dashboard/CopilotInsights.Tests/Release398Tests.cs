using CopilotInsights.Tests.Review2412A;
using Governance.Web.Infrastructure;
using Xunit;

namespace CopilotInsights.Tests;

/// <summary>
/// A refused setup page says its own rule. Before 3.9.8 it gave the words for Copilot seats (FinOps, auditors, a line
/// of business's owner and seat admins), which none of the setup pages open to; who opens what did not change.
/// </summary>
public class Release398Tests
{
    [Theory]
    [InlineData("/workbench/Admin/SeatGroups")]
    [InlineData("/workbench/Admin/Roles")]
    [InlineData("/workbench/Admin/Settings")]
    [InlineData("/workbench/Admin/Raci")]
    [InlineData("/workbench/Admin/Intake")]
    [InlineData("/workbench/Admin/Text")]
    [InlineData("/WORKBENCH/admin/seatgroups")]
    [InlineData("/workbench/Admin/SeatGroups/anything")]
    public void A_setup_page_is_known_by_its_address(string path) => Assert.True(WorkbenchSetup.IsSetupPage(path));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("/workbench/Registry/Seats")]
    [InlineData("/workbench/Admin/SeatMapping")]
    [InlineData("/workbench/Admin/Integrations")]
    [InlineData("/workbench/Admin/SeatGroupsOther")]
    [InlineData("/workbench/AccessDenied")]
    public void Any_other_address_is_not_a_setup_page(string? path) => Assert.False(WorkbenchSetup.IsSetupPage(path));

    [Fact]
    public void The_rule_and_the_words_read_one_list()
    {
        var setup = Source.Read("Workbench", "WorkbenchSetup.cs");
        Assert.Contains("foreach (var page in SetupPages)", setup);
        Assert.Contains("o.Conventions.AuthorizePage($\"{PagesFolder}/{page}\", Policies.PlatformGovernance);", setup);
        Assert.Equal(["Admin/Raci", "Admin/Intake", "Admin/Roles", "Admin/Text", "Admin/SeatGroups", "Admin/Settings"], WorkbenchSetup.SetupPages);
    }

    [Fact]
    public void A_refused_setup_page_names_administrators_the_Platform_Owner_and_Steering()
    {
        var denied = Source.Read("Pages", "Workbench", "AccessDenied.cshtml");
        Assert.Contains("var setup = WorkbenchSetup.IsSetupPage(WorkbenchStatusPages.RefusedPath(HttpContext));", denied);
        Assert.Contains("This is a setup page. It opens to AI Insights administrators (the Admin role, given on Admin › Access) and to holders of the Platform Owner or Steering role", denied);
        Assert.Contains("and to nobody else", denied);
        /* The words for Copilot seats and for the Workbench are kept for every other page, and left out for a setup page. */
        Assert.Contains("@if (!setup) { <p>Copilot seats shows every line of business to FinOps", denied);
        Assert.Contains("@if (!setup) { <p>Your access does not include this part of the Workbench.", denied);
        /* The roles page is named as the menu names it in each form. */
        Assert.Contains("var rolesPage = Model.SeatsOnly ? \"Seat management roles\" : \"Workbench roles\";", denied);
    }
}
