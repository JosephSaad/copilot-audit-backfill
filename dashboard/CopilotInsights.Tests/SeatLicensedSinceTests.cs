using Xunit;

namespace CopilotInsights.Tests;

/// <summary>
/// Licensed since on Copilot Seat Management's people lists (a line of business's People in the tracking group, and
/// Seats no LOB claims): since when the person has held a seat, read as the reclaim rule reads it, shown, sorted and
/// in the CSV; blank without a seat.
/// </summary>
public class SeatLicensedSinceTests
{
    static string Repo()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "dashboard", "CopilotInsights", "Pages"))) return d.FullName;
        throw new DirectoryNotFoundException("dashboard/CopilotInsights");
    }

    static string Source(params string[] path) => File.ReadAllText(Path.Combine([Repo(), .. path])).Replace("\r\n", "\n");

    const string Rule = "MIN(CASE WHEN {0}.StateUpdatedUtc IS NULL OR {0}.FirstSeenUtc < {0}.StateUpdatedUtc THEN {0}.FirstSeenUtc ELSE {0}.StateUpdatedUtc END)";

    [Fact]
    public void The_date_is_the_reclaim_rules_held_since()
    {
        var reclaim = Source("governance", "src", "Governance.Application", "Integrations", "SeatSyncService.cs");
        var seats = Source("governance", "src", "Governance.Application", "Queries", "SeatQueries.cs");
        Assert.Contains(string.Format(Rule, "h"), reclaim);
        /* The same rule, in both lists' queries and in the lookup the seat reports use, over the active Copilot add-on seats; unknown where any seat predates FirstSeenUtc. */
        Assert.Equal(3, seats.Split(string.Format(Rule, "sh")).Length - 1);
        Assert.Equal(3, seats.Split("WHEN COUNT(CASE WHEN sh.FirstSeenUtc IS NULL AND sh.StateUpdatedUtc IS NULL THEN 1 END) > 0 THEN NULL").Length - 1);
        Assert.Equal(3, seats.Split("JOIN core.SeatSku ks ON ks.SkuId = sh.SkuId AND ks.Kind = 'COPILOT_ADDON' AND ks.IsActive = 1").Length - 1);
        /* No seat, no date: a tracking group member without one shows blank. */
        Assert.Contains("CASE WHEN h.MemberObjectId IS NULL THEN NULL ELSE ls.LicensedSinceUtc END AS LicensedSinceUtc", seats);
        Assert.Contains("public DateTime? LicensedSinceUtc { get; init; }", seats);
    }

    [Fact]
    public void Both_lists_show_sort_and_export_it()
    {
        var model = Source("dashboard", "CopilotInsights", "Pages", "Workbench", "Registry", "Seats.cshtml.cs");
        Assert.Contains("[\"since\"] = h => h.LicensedSinceUtc", model);
        Assert.Equal(2, model.Split("LicensedSince = h.LicensedSinceUtc?.ToString(\"yyyy-MM-dd\")").Length - 1);
        foreach (var page in new[] { "SeatLob.cshtml", "Seats.cshtml" })
        {
            var view = Source("dashboard", "CopilotInsights", "Pages", "Workbench", "Registry", page);
            Assert.Contains("<partial name=\"_ThT\" model='(\"since\", \"Licensed since\",", view);
            Assert.Contains("\"licensed-since\")' />", view);
            Assert.Contains("<td data-label=\"Licensed since\">@(h.LicensedSinceUtc is null ? \"\" : Ui.Date(h.LicensedSinceUtc))</td>", view);
        }
        Assert.Contains("<td colspan=\"7\" class=\"muted\">Nobody in this list.</td>", Source("dashboard", "CopilotInsights", "Pages", "Workbench", "Registry", "SeatLob.cshtml"));
        Assert.Contains("<td colspan=\"5\" class=\"muted\">None.</td>", Source("dashboard", "CopilotInsights", "Pages", "Workbench", "Registry", "Seats.cshtml"));
    }
}
