using CopilotInsights.Tests.Review2412A;
using Xunit;
using SecurityIndex = CopilotInsights.Pages.Security.IndexModel;

namespace CopilotInsights.Tests;

/// <summary>
/// 3.9.8: Security signals covers every Purview AI signal the loaded data supports. Blocks by policy, the policy and the
/// most sensitive label on each flagged interaction, web searches apart from the signals, and a panel saying what is
/// covered, where, and what the rest would take.
/// </summary>
public class Release398Tests
{
    static string Sql(string file) => Source.Read("..", "..", "sql", file);
    static string Security() => Source.Read("Pages", "Security", "Security.cs");
    static string Index() { var s = Security(); return s[..s.IndexOf("public sealed class FlagsModel", StringComparison.Ordinal)]; }
    static string Flags() { var s = Security(); return s[s.IndexOf("public sealed class FlagsModel", StringComparison.Ordinal)..]; }

    [Fact]
    public void The_refresh_keeps_the_policy_rule_and_labels_of_each_flagged_interaction_and_nothing_else()
    {
        var schema = Sql("Create-CopilotDashboardSchema.sql");
        Assert.Contains("IF OBJECT_ID(N'dash.FlaggedItem', N'U') IS NULL", schema);
        Assert.Contains("CREATE CLUSTERED INDEX CX_DashFlaggedItem ON dash.FlaggedItem (DateKey, UserKey);", schema);
        var dash = Sql("Create-CopilotDashboardProcedure.sql");
        var step = dash[dash.IndexOf("IF OBJECT_ID(N'dash.FlaggedItem', N'U') IS NOT NULL", StringComparison.Ordinal)..];
        step = step[..step.IndexOf("DELETE FROM dash.AgentUse;", StringComparison.Ordinal)];
        /* Built from the flagged interactions only, for the same days, or whole the first time. */
        Assert.Contains("CASE WHEN EXISTS (SELECT 1 FROM dash.FlaggedItem) THEN @flagFrom ELSE NULL END", step);
        Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(step, "FROM dash.FlaggedInteraction AS fi").Count);
        /* Labels as dash.ResourceDay keeps them, so Admin's names and ranks apply. */
        Assert.Contains("'L', LOWER(CAST(l.LabelId AS NVARCHAR(36)))", step);
        /* Only blocked resources, and only the policies whose outcome was not None. */
        Assert.Contains("WHERE fi.HasBlockedResource = 1", step);
        Assert.Contains("a.PolicyOutcomes IS NOT NULL", step);
        Assert.Contains("WHERE v.[value] NOT IN (N'None', N'')", step);
        /* Named by name, else id, else type; a block whose details name none still counts. */
        Assert.Contains("COALESCE(NULLIF(pd.PolicyName, N''), NULLIF(pd.PolicyId, N'')", step);
        Assert.Contains("N'(policy not named)'", step);
        Assert.Contains("'R', CAST(LEFT(Policy + N': ' + RuleName, 400)", step);
        /* A database without the audit's element table (a CSV import) still refreshes. */
        Assert.Contains("IF OBJECT_ID(N'audit.RawLogAccessedResource', N'U') IS NOT NULL", step);
    }

    [Fact]
    public void Each_policy_bar_opens_the_flagged_list_filtered_to_it_counted_the_same_way()
    {
        var index = Index();
        /* The bar: flagged interactions with a blocked resource, in the period and the team, one under each policy. */
        Assert.Contains("FROM dash.FlaggedInteraction AS f {Ctx.Scope(\"f.UserKey\")}\nLEFT JOIN dash.FlaggedItem AS p ON p.DateKey = f.DateKey AND p.UserKey = f.UserKey AND p.RecordId = f.RecordId AND p.Kind = 'P'\nWHERE f.DateKey BETWEEN @k0 AND @k1 AND f.HasBlockedResource = 1", index.Replace("\r\n", "\n"));
        Assert.Contains("Open(\"/security/flags\", extra: \"kind=blocked&status=any&policy=\" + Uri.EscapeDataString(p.Policy ?? \"-\"))", index);
        /* The list: every triage, blocked kind, and the same policy row, or none for a policy not recorded. */
        var flags = Flags();
        Assert.Contains("const string sameFlag = \"pi.DateKey = f.DateKey AND pi.UserKey = f.UserKey AND pi.RecordId = f.RecordId\";", flags);
        Assert.Contains("AND EXISTS (SELECT 1 FROM dash.FlaggedItem AS pi WHERE {sameFlag} AND pi.Kind = 'P' AND pi.Item = @policy)", flags);
        Assert.Contains("AND f.HasBlockedResource = 1 AND NOT EXISTS (SELECT 1 FROM dash.FlaggedItem AS pi WHERE {sameFlag} AND pi.Kind = 'P')", flags);
        Assert.Contains("[\"blocked\"] = (\"Blocked interaction\", \"blocked-interaction\", \"f.HasBlockedResource = 1\")", flags);
        Assert.Contains("[\"any\"] = (\"Any\", \"1 = 1\")", flags);
        /* The filter is in both ways the list is read, so the count above it is the list's. */
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(flags, @"\{\(cases \? Triage\[triage\]\.Sql : ""1 = 1""\)\}\{filter\}").Count);
        /* The list is still Security's only. */
        Assert.Contains("public override string? RequiredRole => Roles.Security;", flags);
    }

    [Fact]
    public void Each_flag_shows_its_most_sensitive_label_ranked_now_and_can_be_filtered_by_it()
    {
        var flags = Flags();
        Assert.Contains("ORDER BY ISNULL(sl.Rank, 0) DESC, i.Item) AS tl", flags);
        Assert.Contains("AND i.Kind = 'L'", flags);
        Assert.Contains("label == \"-\" ? \" AND f.TopLabel IS NULL\" : \" AND f.TopLabel = @label\"", flags);
        Assert.Contains("\"Blocked by policy\", \"Most sensitive label\"", flags);
        /* Offered: the labels the period's flags have at the top, named as Compliance names them. */
        Assert.Contains("COALESCE(sl.Name, N'Label ' + LEFT(f.TopLabel, 8)) AS Name", flags);
        /* Before the installer adds the table the page reads as before. */
        Assert.Contains("HasAsync(\"dash.FlaggedItem\")", flags);
        Assert.Contains("CAST(NULL AS NVARCHAR(400))\")} AS TopLabel", flags);
    }

    [Fact]
    public void Web_searches_are_a_figure_and_a_series_of_their_own_never_added_to_the_signals()
    {
        var index = Index();
        Assert.Contains("Kpis.Add(new(\"Web searches\", Num(web),", index);
        Assert.Contains("new Series(\"Web search\", tr.Select(w => (double?)w.Web).ToList(), 4)", index);
        /* The signals chart keeps its three series, and no total or rate adds web searches. */
        var chart = index[index.IndexOf("Panels.Add(new(\"Flags over time\"", StringComparison.Ordinal)..];
        chart = chart[..chart.IndexOf("TrendNote}\"", StringComparison.Ordinal)];
        Assert.DoesNotContain("Web", chart);
        Assert.DoesNotContain("+ web", index);
        Assert.DoesNotContain("web +", index);
        /* It links nowhere: there is no list of web searches to open. */
        var kpi = index[index.IndexOf("Kpis.Add(new(\"Web searches\"", StringComparison.Ordinal)..];
        Assert.DoesNotContain("Href", kpi[..kpi.IndexOf('\n')]);
    }

    [Fact]
    public void The_coverage_panel_names_every_signal_where_it_is_and_what_the_rest_take()
    {
        var signals = SecurityIndex.Signals;
        string Needs(string start) => Assert.Single(signals, s => s.Signal.StartsWith(start, StringComparison.Ordinal)).Needs;
        Assert.Contains("ActivityRecordTypes", Needs("Data loss prevention"));
        Assert.Contains("Pay-as-you-go", Needs("Non-Microsoft AI apps (AIAppInteraction)"));
        Assert.Contains("UpdateCopilotSettings", Needs("Admin changes to Copilot settings"));
        Assert.Contains("Export-ActivityExplorerData", Needs("Sensitive info types"));
        Assert.Contains("no Graph API", Needs("Sensitive info types"));
        Assert.Contains("SecurityAlert.Read.All", Needs("Risky AI usage"));
        Assert.Contains("no API", Needs("Unethical or inappropriate AI interactions"));
        Assert.Equal(5, signals.Count(s => s.Where == "Not covered"));
        Assert.Contains("Which Purview signals this page covers", Index());
        /* The same list is in the docs. */
        var doc = File.ReadAllText(Path.Combine(Repo(), "docs", "SECURITY-COVERAGE.md"));
        foreach (var s in signals.Where(s => s.Where == "Not covered")) Assert.Contains(s.Signal, doc);
    }

    [Fact]
    public void The_demo_has_policies_named_and_not_and_a_label_on_the_blocked_file()
    {
        foreach (var file in new[] { "New-InsightsDemoData.sql", "New-InsightsDemoTenant.sql" })
        {
            var demo = File.ReadAllText(Path.Combine(Repo(), "dashboard", "demo", file));
            Assert.Contains("[Status], PolicyDetails, PolicyOutcomes, IsBlocked)", demo);
            Assert.Contains("\"PolicyName\":\"Copilot: keep payroll out\",\"Rules\":[{\"RuleName\":", demo);
            Assert.Contains("\"PolicyOutcomes\":[\"None\"]", demo);
            Assert.Contains("[{\"PolicyType\":\"Purview\",\"PolicyOutcomes\":[\"Blocked\"]", demo);
            Assert.Contains("f.BlockedResourceUrls, CAST('5e1f0c2a-0000-4000-8000-000000000003' AS UNIQUEIDENTIFIER)", demo);
        }
    }

    static string Repo()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "CHANGELOG.md"))) return d.FullName;
        throw new DirectoryNotFoundException("the repository");
    }
}
