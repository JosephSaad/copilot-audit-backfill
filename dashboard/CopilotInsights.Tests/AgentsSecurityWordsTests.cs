using CopilotInsights.Data;
using Xunit;

namespace CopilotInsights.Tests;

/// <summary>
/// Security, agents, compliance, governance and the other AI tools: one word for each thing, and idle GitHub seats
/// counted, like every other product's idle, with the unused-after days back from the data's last day.
/// </summary>
public class AgentsSecurityWordsTests
{
    static string Repo(params string[] path)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "CHANGELOG.md"))) dir = dir.Parent;
        return File.ReadAllText(Path.Combine([dir!.FullName, .. path]));
    }
    static string Source(params string[] path) => Repo(["dashboard", "CopilotInsights", .. path]);

    [Fact]
    public void An_idle_GitHub_seat_is_counted_back_from_the_day_the_seat_list_was_read()
    {
        var seatDay = new DateTime(2026, 11, 30);
        /* Used 20 days before the list was read: not idle, however long ago that is now. */
        Assert.False(PlatformRules.IsIdleSeat(seatDay.AddDays(-20), seatDay.AddDays(-300), seatDay, 28));
        Assert.True(PlatformRules.IsIdleSeat(seatDay.AddDays(-29), seatDay.AddDays(-300), seatDay, 28));
        Assert.True(PlatformRules.IsIdleSeat(null, seatDay.AddDays(-40), seatDay, 28));
        Assert.False(PlatformRules.IsIdleSeat(null, seatDay.AddDays(-5), seatDay, 28));

        Assert.Contains("DATEADD(DAY, 1 - @idleDays, CAST(CAST(@seatDay AS DATE) AS DATETIME2))", PlatformRules.IdleSeatSql);
        Assert.Contains("MAX(sd.LoadedUtc) FROM audit.GitHubCopilotSeat", PlatformRules.SeatDaySql);
        Assert.DoesNotContain("SYSUTCDATETIME", PlatformRules.IdleSeatSql);

        /* The pages and Costs and savings use the one rule, with no fixed 30 days and no clock. */
        var github = Source("Pages", "Platforms", "GitHub.cs");
        Assert.Contains("protected const string IdleSql = PlatformRules.IdleSeatSql;", github);
        Assert.DoesNotContain("SYSUTCDATETIME", github);
        Assert.DoesNotContain("DATEADD(DAY, -30", github);
        var cost = Source("Data", "CostData.cs");
        Assert.Contains("{PlatformRules.IdleSeatSql}", cost);
        Assert.Contains("var seatDay = await db.ScalarAsync<DateTime?>($\"SELECT {PlatformRules.SeatDaySql};\");", cost);
        Assert.Contains("var args = Ctx.Args(new { idleDays, seatDay, business, enterprise });", github);
        Assert.Contains("in the last 28 days", CostRules.IdleSeats(180, 36, 684, 28, "USD")!.Evidence);
    }

    [Fact]
    public void Hold_both_Copilots_counts_both_products_over_the_unused_after_days_to_each_ones_last_day()
    {
        var github = Source("Pages", "Platforms", "GitHub.cs");
        Assert.Contains("p.LastActivityUtc >= DATEADD(DAY, 1 - @idleDays, CAST(CAST(@seatDay AS DATE) AS DATETIME2))", github);
        Assert.Contains("u.DateKey BETWEEN @kUsed AND @k1", github);
        Assert.Contains("kUsed = ReportContext.Key(Ctx.End.AddDays(1 - idleDays))", github);
    }

    [Fact]
    public void Security_names_flags_flagged_interactions_and_blocked_files_apart()
    {
        var security = Source("Pages", "Security", "Security.cs");
        var signals = Source("Pages", "Security", "SignalPages.cs");
        foreach (var s in new[] { security, signals, Source("Pages", "Compliance", "Compliance.cs") })
            Assert.DoesNotContain("blocked resource", s, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("[\"all\"] = (\"Flagged interactions\", \"flagged-interaction\"", security);
        Assert.Contains("Panels.Add(new(\"Flags over time\"", security);
        Assert.DoesNotContain("\"Security signals over time\"", security);
        Assert.Contains("Panels.Add(new(\"Flags by agent\"", signals);
        Assert.DoesNotContain("\"Security signals by agent\"", signals);
        Assert.Contains("\"Sharing changes\"", signals);
    }

    [Fact]
    public void Agents_platforms_and_chargeback_use_the_glossary_words()
    {
        Assert.Contains("\"Agents blocked or deployed by an administrator\"", Source("Pages", "Agents", "Build.cs"));
        Assert.DoesNotContain("\"Admin actions on agents\"", Source("Pages", "Agents", "Build.cs"));
        var foundry = Source("Pages", "Platforms", "Foundry.cs");
        Assert.Contains("\"Provisioned capacity under-used\"", foundry);
        Assert.DoesNotContain("Reserved capacity", foundry);
        var apps = Source("Pages", "Governance", "AiApps.cs");
        Assert.Contains("\"Owning team\"", apps);
        Assert.DoesNotContain("line of business", apps, StringComparison.OrdinalIgnoreCase);
        var chargeback = Source("Pages", "Leadership", "CreditChargeback.cs");
        Assert.Contains("$\"Charged to credit groups ({cur})\"", chargeback);
        Assert.DoesNotContain("Charged to lines of business", chargeback);
        Assert.Contains("\"Web searches\"", Source("Pages", "Governance", "Governance.cs"));
        Assert.DoesNotContain("\"Searched the web\"", Source("Pages", "Governance", "Governance.cs"));
    }
}
