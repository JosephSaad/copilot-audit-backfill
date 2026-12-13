using CopilotInsights.Tests.Review2412A;
using Xunit;
using SecurityIndex = CopilotInsights.Pages.Security.IndexModel;

namespace CopilotInsights.Tests;

/// <summary>
/// 3.9.13: every security signal the pulled Purview records carry, each on its own. Content signals and Agent signals
/// join Security signals, which gains deferred data loss checks and answers by model provider. Nothing new is loaded.
/// </summary>
public class Release3913Tests
{
    static string Pages() => Source.Read("Pages", "Security", "SignalPages.cs");
    static string Content() { var s = Pages(); return s[..s.IndexOf("public sealed class AgentsModel", StringComparison.Ordinal)]; }
    static string Agents() { var s = Pages(); return s[s.IndexOf("public sealed class AgentsModel", StringComparison.Ordinal)..]; }
    static string Index() { var s = Source.Read("Pages", "Security", "Security.cs"); return s[..s.IndexOf("public sealed class FlagsModel", StringComparison.Ordinal)]; }

    [Fact]
    public void Both_pages_are_in_the_security_section_with_their_text()
    {
        var security = Assert.Single(CopilotInsights.Pages.Nav.Groups, g => g.Persona == "Security");
        Assert.Contains(security.Pages, p => p.Path == "/security/content" && p.Title == "Content signals" && p.Role is null);
        Assert.Contains(security.Pages, p => p.Path == "/security/agents" && p.Title == "Agent signals" && p.Role is null);
        Assert.Contains("@page \"/security/content\"", Source.Read("Pages", "Security", "Content.cshtml"));
        Assert.Contains("@page \"/security/agents\"", Source.Read("Pages", "Security", "Agents.cshtml"));
    }

    [Fact]
    public void Nothing_new_is_loaded_and_the_raw_audit_tables_are_not_read()
    {
        /* The dashboard's database role reads bi, dash and a few audit tables, not the flattened records. */
        foreach (var page in new[] { Pages(), Index() })
        {
            Assert.DoesNotContain("audit.RawLog", page);
            Assert.DoesNotContain("audit.Raw", page);
        }
    }

    [Fact]
    public void Content_signals_read_the_interaction_s_own_label_with_none_found_by_its_null_id()
    {
        var content = Content();
        Assert.Contains("LEFT JOIN bi.DimSensitivityLabel AS l ON l.SensitivityLabelKey = f.SensitivityLabelKey", content);
        Assert.Contains("CASE WHEN l.LabelId IS NOT NULL THEN 1 ELSE 0 END", content);
        Assert.Contains("JOIN bi.DimSensitivityLabel AS l ON l.SensitivityLabelKey = f.SensitivityLabelKey AND l.LabelId IS NOT NULL", content);
        Assert.Contains("f.UsedWebSearch = 1 AND f.HasSensitivityLabel = 1", content);
        /* Named and ranked as Admin › Reference data has them; ids kept as dash.ResourceDay keeps them. */
        Assert.Contains("LOWER(CAST(l.LabelId AS NVARCHAR(36)))", content);
        Assert.Contains("LEFT JOIN dash.SensitivityLabel AS sl ON sl.LabelId = g.Item", content);
        /* Every read is in the period and the team. */
        Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(content, @"\{Ctx\.Scope\(""f\.UserKey""\)\}").Count);
        Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(content, "f.DateKey BETWEEN @k0 AND @k1").Count);
    }

    [Fact]
    public void Content_signals_name_sites_but_never_a_personal_one_without_the_compliance_role()
    {
        var content = Content();
        Assert.Contains("WHERE f.DateKey BETWEEN @k0 AND @k1 AND (f.XPIADetected = 1 OR f.IsBlocked = 1)", content);
        Assert.Contains("var named = Viewer.Has(Roles.Compliance) && !PrivacyMode;", content);
        Assert.Contains("Sites.Show(r.Site, named)", content);
        Assert.DoesNotContain("UserPrincipalName", content);
        Assert.DoesNotContain("NamesAsync", content);
    }

    [Fact]
    public void Agent_signals_name_makers_only_for_security_with_the_whole_organization_and_privacy_off()
    {
        var agents = Agents();
        Assert.Contains("var named = Viewer.Has(Roles.Security) && !PrivacyMode && Ctx.Root is null;", agents);
        Assert.Contains("named ? [\"When\", \"Signal\", \"Agent\", \"By\"] : [\"When\", \"Signal\", \"Agent\"]", agents);
        /* A maker's change is in a team's view where the maker is in the team; the admin center's are the organization's. */
        Assert.Contains("(e.Action IN ({AdminActions}) OR sc.UserKey IS NOT NULL)", agents);
        Assert.Contains("LEFT JOIN dash.fnScopeUsers(@root) AS sc ON sc.UserKey = e.ActorKey", agents);
        Assert.Contains("\"'Blocked', 'Unblocked', 'Deployed', 'Removed', 'AdminDeleted', 'AdminUpdated', 'Settings'\"", agents);
    }

    [Fact]
    public void Agent_signals_single_out_sign_in_changes_shares_admin_unblocks_settings_and_unaccountable_makers()
    {
        var agents = Agents();
        Assert.Contains("\"BotUpdateOperation-BotAuthUpdate\"", agents);
        Assert.Contains("WHEN e.Operation = N'{AuthUpdate}' THEN 'Sign-in changed'", agents);
        Assert.Contains("WHEN e.Action IN ('Unblocked', 'Deployed') THEN 'Unblocked or deployed'", agents);
        Assert.Contains("WHEN e.Action = 'Settings' THEN 'Tenant settings'", agents);
        Assert.Contains("(e.ActorUpn LIKE N'%#EXT#%' OR u.AccountEnabled = 0)", agents);
        /* Agents counted once each over the period, not added up point by point. */
        Assert.Contains("SELECT x.Kind, COUNT(DISTINCT x.Agent) FROM {picked} AS x", agents);
        /* Signals by agent from the refresh's list of flagged interactions, interactions with no agent left out. */
        Assert.Contains("JOIN dash.Agent AS a ON a.AgentKey = f.AgentKey AND a.AgentSource <> N'(no agent)'", agents);
        Assert.Contains("HasAsync(\"dash.FlaggedInteraction\")", agents);
        Assert.Contains("OBJECT_ID(N'bi.FactAgentEvent', N'U') IS NULL", agents);
    }

    [Fact]
    public void Security_signals_add_deferred_checks_and_model_providers_from_the_rollups_apart_from_the_signals()
    {
        var index = Index();
        Assert.Contains("FROM {Ctx.PerItemPoint('F')} AS u {Ctx.Scope(\"u.UserKey\")} WHERE u.Item = 3;", index);
        Assert.Contains("FROM {Ctx.PerItemPoint('M')} AS u {Ctx.Scope(\"u.UserKey\")}", index);
        Assert.Contains("Kpis.Add(new(\"Data loss checks deferred\"", index);
        Assert.Contains("Panels.Add(new(\"Answers by model provider\"", index);
        /* Neither joins the three signals' chart or totals. */
        var chart = index[index.IndexOf("Panels.Add(new(\"Security signals over time\"", StringComparison.Ordinal)..];
        chart = chart[..chart.IndexOf("TrendNote}\"));", StringComparison.Ordinal)];
        Assert.DoesNotContain("deferred", chart);
        Assert.DoesNotContain("provider", chart);
    }

    [Fact]
    public void The_coverage_panel_and_its_doc_name_each_new_signal_and_where_it_is()
    {
        var signals = SecurityIndex.Signals;
        Assert.Equal(3, signals.Count(s => s.Where.StartsWith("Content signals", StringComparison.Ordinal)));
        Assert.Equal(3, signals.Count(s => s.Where.StartsWith("Agent signals", StringComparison.Ordinal)));
        Assert.Contains(signals, s => s.Signal == "Data loss checks deferred");
        Assert.Contains(signals, s => s.Signal == "Model provider of each answer");
        Assert.Equal(5, signals.Count(s => s.Where == "Not covered"));
        var doc = File.ReadAllText(Path.Combine(Repo(), "docs", "SECURITY-COVERAGE.md"));
        foreach (var s in signals.Where(s => s.Where.Contains("Content signals") || s.Where.Contains("Agent signals"))) Assert.Contains(s.Signal, doc);
        Assert.Contains("Data loss checks deferred", doc);
        Assert.Contains("Model provider of each answer", doc);
    }

    [Fact]
    public void Grants_to_groups_only_refuse_a_person_and_pass_a_group()
    {
        Assert.Throws<ArgumentException>(() => CopilotInsights.Data.GroupGrants.Check(true, "User"));
        CopilotInsights.Data.GroupGrants.Check(true, "Group");
        CopilotInsights.Data.GroupGrants.Check(false, "User");
        Assert.Equal("GroupGrantsOnly", CopilotInsights.Data.GroupGrants.Setting);
    }

    [Fact]
    public void Grants_to_groups_only_refuse_an_AD_name_marked_Group_that_AD_does_not_call_a_group()
    {
        var was = CopilotInsights.Data.GroupGrants.AdGroup;
        try
        {
            CopilotInsights.Data.GroupGrants.AdGroup = p => p == @"CONTOSO\Dashboard-Security";
            CopilotInsights.Data.GroupGrants.Check(true, "Group", @"CONTOSO\Dashboard-Security");
            Assert.Throws<ArgumentException>(() => CopilotInsights.Data.GroupGrants.Check(true, "Group", @"CONTOSO\alice"));
            CopilotInsights.Data.GroupGrants.Check(false, "Group", @"CONTOSO\alice");
            CopilotInsights.Data.GroupGrants.Check(true, "Group", "entra:00000000-0000-0000-0000-000000000001");
            Assert.Throws<ArgumentException>(() => CopilotInsights.Data.GroupGrants.Check(true, "User", "alice@contoso.test"));
        }
        finally { CopilotInsights.Data.GroupGrants.AdGroup = was; }
    }

    [Fact]
    public void A_profile_edit_widens_only_when_it_gives_more()
    {
        static CopilotInsights.Data.ProfileRole R(string role, bool wide = false, string? pages = null, string? sections = null, bool named = false) => new(role, wide, pages, sections, named);
        var before = new List<CopilotInsights.Data.ProfileRole> { R("Security"), R("Admin", pages: "/admin/health") };
        Assert.False(CopilotInsights.Data.GroupGrants.Widens(before, before));
        Assert.False(CopilotInsights.Data.GroupGrants.Widens(before, [R("Security")]));
        Assert.True(CopilotInsights.Data.GroupGrants.Widens(before, [R("Security"), R("Compliance")]));
        Assert.True(CopilotInsights.Data.GroupGrants.Widens(before, [R("Security", wide: true)]));
        Assert.True(CopilotInsights.Data.GroupGrants.Widens(before, [R("Admin")]));
        Assert.True(CopilotInsights.Data.GroupGrants.Widens(before, [R("Admin", pages: "/admin/health,/admin/audit")]));
        Assert.False(CopilotInsights.Data.GroupGrants.Widens([R("Admin")], [R("Admin", pages: "/admin/health")]));
    }

    [Fact]
    public void Every_way_Access_and_Profiles_give_or_widen_a_grant_checks_groups_only_first()
    {
        var access = Source.Read("Pages", "Admin", "Admin.cs");
        /* A profile, a new sections grant, wider sections, a new role, wider Admin pages, Preview of every beta report. */
        Assert.Equal(6, System.Text.RegularExpressions.Regex.Matches(access, @"checkGroupsOnly\(\);").Count);
        Assert.Contains("var checkGroupsOnly = GroupGrants.ForSave(await GroupGrants.OnlyAsync(S.Settings), type, principal);", access);
        Assert.Contains("public Task<IActionResult> OnPostGroupsOnlyAsync(int GroupGrantsOnly)", access);
        Assert.Contains("Panels.Add(new(\"Grants to groups only\"", access);
        var profiles = Source.Read("Pages", "Admin", "Profiles.cs");
        Assert.Contains("GroupGrants.Check(await GroupGrants.OnlyAsync(S.Settings), type, principal);", profiles);
        Assert.Contains("!GroupGrants.AdGroup(who)", profiles);
        Assert.Contains("GroupGrants.Widens(await RolesOfAsync(pid), roles)", profiles);
    }

    [Fact]
    public void A_governance_tool_reads_two_views_and_nothing_else()
    {
        var sql = File.ReadAllText(Path.Combine(Repo(), "sql", "Create-CopilotOperationsSchema.sql"));
        Assert.Contains("CREATE OR ALTER VIEW dash.vGovernedGrant", sql);
        Assert.Contains("CREATE OR ALTER VIEW dash.vGovernedProfile", sql);
        Assert.Contains("CREATE ROLE CopilotGovernanceReader AUTHORIZATION dbo;", sql);
        var grants = System.Text.RegularExpressions.Regex.Matches(sql, @"GRANT [A-Z, ]+ ON [^\s']+ TO CopilotGovernanceReader;").Select(m => m.Value).ToList();
        Assert.Equal(["GRANT SELECT ON dash.vGovernedGrant TO CopilotGovernanceReader;", "GRANT SELECT ON dash.vGovernedProfile TO CopilotGovernanceReader;"], grants);
    }

    static string Repo()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "CHANGELOG.md"))) return d.FullName;
        throw new DirectoryNotFoundException("the repository");
    }
}
