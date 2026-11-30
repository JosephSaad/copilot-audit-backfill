using CopilotInsights.Tests.Review2412A;
using Xunit;

namespace CopilotInsights.Tests;

/// <summary>
/// 3.7.5: a resource counts as blocked only when a Purview policy outcome other than None is recorded, and the weekly
/// report's Security Alerts count one per flag (jailbreak, prompt injection, policy block).
/// </summary>
public class BlockedRuleTests
{
    static string Sql(string file) => Source.Read("..", "..", "sql", file);

    [Fact]
    public void A_resource_is_blocked_only_by_a_policy_outcome_not_by_a_failed_status()
    {
        var flatten = Sql("Create-CopilotFlattenProcedure.sql");
        Assert.DoesNotContain("[Status] <> N'Success'", flatten);
        Assert.Contains("CASE WHEN r.PolicyOutcomes IS NOT NULL THEN 1 ELSE 0 END", flatten);
        Assert.Contains("WHEN SiteUrl IS NOT NULL AND PolicyOutcomes IS NOT NULL", flatten);
    }

    [Fact]
    public void Records_flattened_under_the_earlier_rule_are_restated_once_and_the_dashboard_rolls_up_every_day()
    {
        var bi = Sql("Create-CopilotBiProcedure.sql");
        Assert.Contains("CREATE OR ALTER PROCEDURE bi.usp_ApplyBlockedRule", bi);
        Assert.Contains("EXEC bi.usp_ApplyBlockedRule;", bi);
        Assert.Contains("N'BlockedResourceRule'", bi);
        var dash = Sql("Create-CopilotDashboardProcedure.sql");
        Assert.Contains("'DashBlockedRule'", dash);
        Assert.Contains("IF @fromKey IS NULL AND @blockedRule IS NOT NULL", dash);
    }

    [Fact]
    public void The_weekly_report_counts_security_alerts_one_per_flag()
    {
        var weekly = Sql("Create-WeeklyReport.sql");
        Assert.Contains("SUM(CAST(f.JailbreakDetected AS BIGINT) + CAST(f.PromptInjectionDetected AS BIGINT)", weekly);
        Assert.Contains("+ CAST(f.HasBlockedResource AS BIGINT))", weekly);
        Assert.DoesNotContain("f.JailbreakDetected = 1 OR f.PromptInjectionDetected = 1", weekly);
    }
}
