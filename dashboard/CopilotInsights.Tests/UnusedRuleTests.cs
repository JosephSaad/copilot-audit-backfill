using CopilotInsights.Data;
using Xunit;

namespace CopilotInsights.Tests;

/// <summary>
/// Unused means one thing for every product: no use in the unused-after days (InactiveDays, 28 unless changed),
/// counted back from the data's last day, and every text that names the rule says that many days.
/// </summary>
public class UnusedRuleTests
{
    static string Src(params string[] path)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "CHANGELOG.md"))) dir = dir.Parent;
        return File.ReadAllText(Path.Combine([dir!.FullName, "dashboard", "CopilotInsights", .. path])).Replace("\r\n", "\n");
    }

    [Fact]
    public void Unused_is_counted_back_from_the_data_last_day_not_from_now()
    {
        var sql = CostRules.UnusedSince("a.LastActiveUtc");
        Assert.Equal("a.LastActiveUtc < DATEADD(DAY, 1 - @idleDays, CAST(@asOf AS DATETIME2))", sql);
        Assert.DoesNotContain("SYSUTCDATETIME", sql);
    }

    [Fact]
    public void Other_products_idle_licenses_use_one_window_the_unused_after_days()
    {
        var cost = Src("Data", "CostData.cs");
        Assert.DoesNotContain("DATEADD(DAY, -@idleDays, SYSUTCDATETIME())", cost);
        Assert.Contains("OR {CostRules.UnusedSince(\"a.LastActiveUtc\")})\"", cost);
        Assert.Contains("var asOf = c.End.Date;", cost);
        var suite = Src("Data", "SuiteData.cs");
        Assert.Contains("CostRules.UnusedSince(\"LastActiveUtc\")", suite);

        var o = CostRules.IdleLicenses(CostAreas.PowerBi, "Power BI Pro", 1382, 172, 14, "USD", idleDays: 45)!;
        Assert.Contains("have not used Power BI in the last 45 days", o.Evidence);
        Assert.DoesNotContain("30 days", o.Evidence);
    }

    [Fact]
    public void Github_idle_seats_say_the_unused_after_days()
    {
        var o = CostRules.IdleSeats(180, 36, 684, 28, "USD")!;
        Assert.Contains("in the last 28 days", o.Evidence);
        Assert.DoesNotContain("30 days", o.Evidence);
        /* Costs and savings counts idle seats with the GitHub pages' own rule, from the day the seat list was read. */
        var cost = Src("Data", "CostData.cs");
        Assert.Contains("CostRules.IdleSeats(g.Seats, g.Idle, g.IdleSpend, idleDays, cur)", cost);
        Assert.Contains("{PlatformRules.IdleSeatSql}", cost);
    }

    [Fact]
    public void Revoke_and_give_a_license_texts_say_what_the_rule_counts()
    {
        var actions = Src("Pages", "Forecasting", "Actions.cs");
        Assert.Contains("no Premium use in {Ctx.InactiveDays} days", actions);
        Assert.DoesNotContain("no Premium use in 30 days", actions);
        Assert.Contains("all of it without a license", actions);
        Assert.DoesNotContain("and Copilot Chat used on {Ctx.HeavyDays}", actions);
    }

    [Fact]
    public void The_forecast_now_figure_is_named_for_what_it_is()
    {
        var f = Src("Pages", "Forecasting", "Forecasting.cs");
        Assert.Contains("held on {nowWeek:d MMM}, the last whole week's end", f);
    }
    [Fact]
    public void Every_unused_rule_counts_whole_days_back_from_its_own_data()
    {
        /* GitHub: the seat list's date and the 27 days before it, whatever hour the list was read. */
        var seatDay = new DateTime(2026, 12, 20, 18, 30, 0);
        Assert.False(PlatformRules.IsIdleSeat(new DateTime(2026, 11, 23, 1, 0, 0), null, seatDay, 28));
        Assert.True(PlatformRules.IsIdleSeat(new DateTime(2026, 11, 22, 23, 0, 0), null, seatDay, 28));
        Assert.Contains("DATEADD(DAY, 1 - @idleDays, CAST(CAST(@seatDay AS DATE) AS DATETIME2))", PlatformRules.IdleSeatSql);
        Assert.Contains("DATEADD(DAY, 1 - @idleDays, CAST(@asOf AS DATETIME2))", CostRules.UnusedSince("x"));
        /* Power Platform: counted back from its own export's day, and a row with recent active days is never idle. */
        var cost = Src("Data", "CostData.cs");
        Assert.Contains("(a.LastActiveUtc IS NULL AND ISNULL(a.ActiveDays30, 0) = 0)", cost);
        Assert.Contains("new { items, idleDays, asOf = ppDay }", cost);
        var suites = Src("Data", "SuiteData.cs");
        Assert.Contains("var idleDays = c.InactiveDays;", suites);
        Assert.Contains("asOf = ppDay", suites);
    }
}
