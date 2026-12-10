using CopilotInsights.Data;
using CopilotInsights.Pages.Agents;
using Governance.Application.Queries;
using Governance.Domain;
using Governance.Web.Infrastructure;
using Governance.Web.Pages.Admin;
using Governance.Web.Pages.Operations;
using Governance.Web.Pages.Registry;
using Governance.Web.Pages.Reports;
using Xunit;

namespace CopilotInsights.Tests;

/// <summary>
/// Who sees which line of business in the seat reports. A line of business's seat admins, its owner, its delegated
/// approver and its finance partner see its own rows; the central roles (FinOps, auditors, AI Insights administrators)
/// and the Platform Owner see every line. Hierarchy audit, Hierarchy mapping, Seat management roles and Sync and
/// freshness are the Platform Owner's alone. A line's owner is changed by that owner or the Platform Owner.
/// </summary>
public class LobScopingTests
{
    static string Repo(params string[] path)
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine([d.FullName, .. path]))) return File.ReadAllText(Path.Combine([d.FullName, .. path]));
        throw new FileNotFoundException(string.Join('/', path));
    }

    static HashSet<string> Set(params string[] v) => new(v, StringComparer.OrdinalIgnoreCase);

    /// <summary>Someone with the seat view in these lines of business only, through a role there (a LoB seat admin, say).</summary>
    static WebPrincipal Lob(params int[] lobs) => new()
    {
        IsAuthenticated = true, AppRoles = Set(AppRoles.Registry),
        ScopedPermissions = lobs.ToDictionary(l => l, _ => (IReadOnlySet<string>)Set(SeatAccess.View, Permissions.FundingOwnerView)),
    };

    static WebPrincipal Central(params string[] appRoles) => new() { IsAuthenticated = true, IsCentral = true, AppRoles = Set(appRoles), Permissions = Set(SeatAccess.View) };

    static WebPrincipal Owner() => new()
    {
        IsAuthenticated = true, AppRoles = Set(AppRoles.Registry),
        Roles = [new RoleGrant(Roles.PlatformOwner, ScopeTypes.Tenant, null)],
    };

    [Fact]
    public void A_line_of_business_role_sees_its_own_lines_and_the_central_roles_every_line()
    {
        var admin = Lob(7, 9);
        Assert.True(SeatReportAccess.CanOpen(admin));
        Assert.False(SeatReportAccess.SeesAll(admin));
        Assert.Equal([7, 9], SeatReportAccess.Scope(admin)!.Order());
        Assert.False(SeatReportAccess.IsPlatformOwner(admin));
        /* The role without the registry's pages opens nothing; nor does a signed-out visit. */
        Assert.False(SeatReportAccess.CanOpen(new WebPrincipal { IsAuthenticated = true, ScopedPermissions = Lob(7).ScopedPermissions }));
        Assert.False(SeatReportAccess.CanOpen(new WebPrincipal { AppRoles = Set(AppRoles.Auditor) }));
        Assert.False(SeatReportAccess.CanOpen(new WebPrincipal { IsAuthenticated = true, AppRoles = Set(AppRoles.Registry) }));
        /* FinOps, auditors and AI Insights administrators keep every line. */
        foreach (var r in new[] { AppRoles.Auditor, AppRoles.Central, AppRoles.Admin })
        {
            Assert.True(SeatReportAccess.SeesAll(Central(r)), r);
            Assert.Null(SeatReportAccess.Scope(Central(r)));
            Assert.False(SeatReportAccess.IsPlatformOwner(Central(r)), r);
        }
        Assert.True(SeatReportAccess.SeesAll(Owner()));
        Assert.True(SeatReportAccess.IsPlatformOwner(Owner()));
        Assert.Equal(SeatReportAccess.CanOpen(admin), SeatReportHandler.Allows(admin));
    }

    [Fact]
    public void Hierarchy_audit_and_mapping_seat_management_roles_and_sync_are_the_platform_owners()
    {
        foreach (var p in new[] { Lob(7), Central(AppRoles.Auditor), Central(AppRoles.Central, AppRoles.Operator, AppRoles.Admin) })
        {
            Assert.False(SeatAuditAccess.CanOpenAudit(p));
            Assert.False(RolesModel.MayOpen(p, seatsOnly: true, firstOwner: false));
            Assert.False(SyncModel.MayOpen(p, seatsOnly: true));
            Assert.False(SyncRunModel.MayReadSeats(p, seatsOnly: true));
        }
        Assert.True(SeatAuditAccess.CanOpenAudit(Owner()));
        Assert.True(RolesModel.MayOpen(Owner(), true, false));
        Assert.True(SyncModel.MayOpen(Owner(), true));
        /* While no Platform Owner is named, an AI Insights administrator names the first on Seat management roles. */
        Assert.True(RolesModel.MayOpen(Central(AppRoles.Admin), true, firstOwner: true));
        /* With the whole Workbench, its own grants decide, as before. */
        Assert.True(RolesModel.MayOpen(Lob(7), false, false));
        Assert.True(SyncModel.MayOpen(Lob(7), false));
        /* Each page refuses every handler, a visit or a change, not only the menu link. */
        var admin = Repo("dashboard", "CopilotInsights", "Pages", "Workbench", "Admin", "Admin.cshtml.cs");
        Assert.Contains("if (!MayOpen(Principal, true, first)) { context.Result = Forbid(); return; }", admin);
        var ops = Repo("dashboard", "CopilotInsights", "Pages", "Workbench", "Operations", "Operations.cshtml.cs");
        Assert.Contains("if (!MayOpen(Principal, SeatsOnly)) { context.Result = Forbid(); return; }", ops);
        Assert.Contains("if (!SyncModel.MayOpen(Principal, SeatsOnly)) { context.Result = Forbid(); return; }", ops);
        var audit = Repo("dashboard", "CopilotInsights", "Pages", "Workbench", "SeatReports", "SeatAudit.cshtml.cs");
        Assert.Contains("SeatAuditAccess.CanOpenAudit(Principal)", audit);
        Assert.Contains("SeatAuditAccess.CanOpenAudit(Principal)", Repo("dashboard", "CopilotInsights", "Pages", "Workbench", "SeatReports", "SeatMapping.cshtml.cs"));
    }

    [Fact]
    public void A_line_of_business_seat_admin_has_its_reports_by_name_and_none_of_the_platform_owners()
    {
        static List<string> Pages(WebPrincipal p) => [.. WorkbenchNav.For(p, on: true, seatsOnly: true).SelectMany(g => g.Pages).Select(x => x.Title)];
        var mine = Pages(Lob(7));
        foreach (var t in new[] { "Copilot seats", "Lines of business", "Exception report", "New hire report", "Detailed audit", "Duplicate review", "Reservation summary" })
            Assert.Contains(t, mine);
        foreach (var t in new[] { "Hierarchy audit", "Hierarchy mapping", "Seat management roles", "Sync and freshness" })
        {
            Assert.DoesNotContain(t, mine);
            Assert.DoesNotContain(t, Pages(Central(AppRoles.Auditor, AppRoles.Central, AppRoles.Operator, AppRoles.Admin)));
            Assert.Contains(t, Pages(Owner()));
        }
        Assert.Equal(mine.Order(StringComparer.OrdinalIgnoreCase), mine);
    }

    [Fact]
    public void Until_a_platform_owner_is_named_an_administrator_has_seat_management_roles_to_name_the_first()
    {
        static List<string> Pages(WebPrincipal p, bool first) => [.. WorkbenchNav.For(p, true, seatsOnly: true, firstOwner: first).SelectMany(g => g.Pages).Select(x => x.Title)];
        var admin = Central(AppRoles.Admin);
        Assert.Contains("Seat management roles", Pages(admin, first: true));
        Assert.DoesNotContain("Seat management roles", Pages(admin, first: false));
        /* Only the roles page: the other Platform Owner pages wait for the owner. */
        foreach (var t in new[] { "Hierarchy audit", "Hierarchy mapping", "Sync and freshness" })
            Assert.DoesNotContain(t, Pages(admin, first: true));
        /* Not for anyone who is not an administrator, even with no owner named. */
        Assert.DoesNotContain("Seat management roles", Pages(Central(AppRoles.Central, AppRoles.Operator), first: true));
        Assert.DoesNotContain("Seat management roles", Pages(Lob(7), first: true));
        var nav = Repo("dashboard", "CopilotInsights", "Workbench", "WorkbenchNav.cs");
        Assert.Contains("HasPlatformOwnerAsync()", nav);
        Assert.Contains("await FirstOwnerAsync(ctx, me, seats)", nav);
    }

    static SeatAuditRow Row(int? group, int? potential = null, string status = SeatAuditRules.IncorrectGroup, int[]? leaders = null) =>
        new() { FundingOwnerId = group, PotentialFundingOwnerId = potential, Status = status, LeaderFundingOwnerIds = leaders };

    [Fact]
    public void The_exception_and_new_hire_reports_keep_the_rows_about_the_viewers_line()
    {
        IReadOnlySet<int> mine = new HashSet<int> { 7 };
        /* In its group but should not be: kept, as its own. */
        Assert.True(SeatAuditAccess.Concerns(Row(7, 9), mine));
        Assert.Null(SeatAuditAccess.Why(Row(7, 9), mine));
        /* In another line's group but should be in this one: kept, and says why. */
        Assert.True(SeatAuditAccess.Concerns(Row(9, 7), mine));
        Assert.Equal("May belong in your line of business", SeatAuditAccess.Why(Row(9, 7), mine));
        /* A new hire elsewhere who reports up to this line's leader: kept. */
        var hire = Row(9, status: SeatAuditRules.NewHire, leaders: [3, 7]);
        Assert.True(SeatAuditAccess.Concerns(hire, mine));
        Assert.Equal("Reports up to your line of business's leader", SeatAuditAccess.Why(hire, mine));
        /* The leader chain counts for new hires only. */
        Assert.False(SeatAuditAccess.Concerns(Row(9, status: SeatAuditRules.IncorrectGroup, leaders: [7]), mine));
        /* Another line's own rows: left out. */
        Assert.False(SeatAuditAccess.Concerns(Row(9, 3), mine));
        Assert.False(SeatAuditAccess.Concerns(Row(null), mine));
        Assert.False(SeatAuditAccess.Concerns(Row(9, status: SeatAuditRules.NewHire, leaders: [3]), mine));
        /* Every line: every row, no reason shown. */
        Assert.True(SeatAuditAccess.Concerns(Row(9, 3), null));
        Assert.Null(SeatAuditAccess.Why(Row(9, 7), null));
    }

    [Fact]
    public void A_new_hire_is_tied_to_each_line_whose_leader_is_above_them()
    {
        var all = new List<SeatAuditRules.Mapping>
        {
            new(Guid.NewGuid(), "Group A", "Line A", "lead.a@contoso.com", 2, 7),
            new(Guid.NewGuid(), "Group B", "Line B", "lead.b@contoso.com", 3, 9),
            new(Guid.NewGuid(), "Group C", "Line C", null, 3, 11),
            new(Guid.NewGuid(), "Group D", "Line D", "lead.a@contoso.com", 2, null),
        };
        var chain = new List<SeatAuditRules.Person> { new("hire@contoso.com", "Hire", 5), new("mgr@contoso.com", "Manager", 4), new("LEAD.A@contoso.com", "Lead A", 2) };
        Assert.Equal([7], SeatAuditRules.LeadersAbove(chain, all));
        Assert.Empty(SeatAuditRules.LeadersAbove([], all));
    }

    [Fact]
    public void The_duplicate_review_keeps_people_in_one_of_the_viewers_groups()
    {
        IReadOnlySet<int> mine = new HashSet<int> { 7 };
        Assert.True(new SeatMultiGroupRow { FundingOwnerIds = "3,7" }.In(mine, []));
        Assert.False(new SeatMultiGroupRow { FundingOwnerIds = "3,9", TrackingGroups = "Group (Line A)" }.In(mine, ["Line A"]));   // the ids decide where there are any
        /* A list frozen before the ids were kept: by the line's name in the groups. */
        Assert.True(new SeatMultiGroupRow { TrackingGroups = "Group one (Line A); Group two (Line B)" }.In(mine, ["Line B"]));
        Assert.False(new SeatMultiGroupRow { TrackingGroups = "Group one (Line A)" }.In(mine, ["Line B", " "]));
    }

    [Fact]
    public void The_reservation_summary_keeps_the_viewers_lines_and_only_the_central_roles_certify()
    {
        IReadOnlySet<int> mine = new HashSet<int> { 7 };
        Assert.True(ReservationSummaryModel.Keeps(mine, 7));
        Assert.False(ReservationSummaryModel.Keeps(mine, 9));
        Assert.False(ReservationSummaryModel.Keeps(mine, null));
        Assert.True(ReservationSummaryModel.Keeps(null, null));
        var page = Repo("dashboard", "CopilotInsights", "Pages", "Workbench", "SeatReports", "ReservationSummary.cshtml.cs");
        Assert.Contains("if (!SeatReportAccess.SeesAll(Principal)) return Forbid();", page);
    }

    [Fact]
    public void The_lines_of_business_list_is_the_viewers_own_unless_central()
    {
        Assert.Null(FundingOwnersModel.Lines(Central()));
        Assert.Null(FundingOwnersModel.Lines(new WebPrincipal { IsAuthenticated = true, AppRoles = Set(AppRoles.Admin) }));
        Assert.Equal([7, 9], FundingOwnersModel.Lines(Lob(7, 9))!.Order());
        Assert.Empty(FundingOwnersModel.Lines(new WebPrincipal { IsAuthenticated = true, AppRoles = Set(AppRoles.Registry) })!);
    }

    [Fact]
    public void A_lines_owner_is_changed_by_that_owner_or_the_platform_owner_and_only_the_platform_owner_leaves_none()
    {
        var seats = Repo("governance", "src", "Governance.Application", "Commands", "SeatCommands.cs");
        Assert.Contains("if (!platform && !mine.Overlaps(OwnerRoles))", seats);
        Assert.Contains("throw new DomainException(\"Only this line of business's owner, or the Platform Owner, changes its owner.\");", seats);
        Assert.Contains("if (!platform && key.Length == 0)", seats);
        Assert.DoesNotContain("RequireAny(RegistryFinance, RegistryEdit)", seats.Split("SetBusinessOwnerAsync(Guid idem")[1].Split("public ")[0]);   // FinOps no longer changes it
        var registry = Repo("governance", "src", "Governance.Application", "Commands", "RegistryCommands.cs");
        Assert.Contains("Only this funding owner's business owner, or the Platform Owner, changes its business owner.", registry);
        var page = Repo("dashboard", "CopilotInsights", "Pages", "Workbench", "Registry", "Seats.cshtml.cs");
        Assert.Contains("CanClearOwner => Principal.HasRole(Roles.PlatformOwner)", page);
    }
}

/// <summary>
/// Which agents no tracker row links to the Agent registry lists: one in a production environment, or shared with at
/// least the people Admin › Agent tracker sets (5 unless changed), or shared with a group unless the rules say a group does not count.
/// </summary>
public class AgentRegistryListedTests
{
    static TrackerRules Rules(params (string Name, string? Value)[] s) => TrackerRules.From(s.ToDictionary(x => x.Name, x => x.Value));

    static TrackerAgent Agent(int people = 0, int groups = 0, string? env = "Team env", bool prod = false) =>
        new() { InventoryAgentId = Guid.NewGuid().ToString(), AgentName = "A", ViewerUsers = people, ViewerGroups = groups, IsShared = people > 0 || groups > 0, Environment = env, InProduction = prod };

    [Fact]
    public void Shared_with_fewer_than_five_people_and_no_group_is_not_listed()
    {
        var r = Rules();
        Assert.Equal(5, r.MinShared);
        Assert.True(r.GroupShares);                       // a group counts unless the rules say No
        Assert.False(r.Matters(Agent()));
        Assert.False(r.Matters(Agent(people: 1)));
        Assert.False(r.Matters(Agent(people: 4)));
        Assert.True(r.Matters(Agent(people: 5)));
        Assert.True(r.Matters(Agent(people: 2, groups: 3)));
        Assert.True(r.Matters(Agent(groups: 1)));
        /* With group shares not counting: only the people by name. */
        var named = Rules((TrackerRules.GroupSharesSetting, "No"));
        Assert.False(named.Matters(Agent(people: 2, groups: 3)));
        Assert.True(Rules((TrackerRules.GroupSharesSetting, "")).GroupShares);
        /* A production copy is listed whoever it is shared with. */
        Assert.True(r.Matters(Agent(prod: true)));
    }

    [Fact]
    public void The_rules_set_the_people_and_whether_a_group_counts()
    {
        var r = Rules((TrackerRules.MinSharedSetting, "20"), (TrackerRules.GroupSharesSetting, "Yes"));
        Assert.False(r.Matters(Agent(people: 19)));
        Assert.True(r.Matters(Agent(people: 20)));
        Assert.True(r.Matters(Agent(groups: 1)));
        /* Out of range or not a number: 5. */
        Assert.Equal(5, Rules((TrackerRules.MinSharedSetting, "0")).MinShared);
        Assert.Equal(5, Rules((TrackerRules.MinSharedSetting, "many")).MinShared);
        Assert.False(Rules((TrackerRules.GroupSharesSetting, "No")).GroupShares);
    }

    [Fact]
    public void Named_production_environments_decide_and_a_name_no_agent_is_in_is_said()
    {
        var r = Rules((TrackerRules.ProductionEnvironmentsSetting, "Prod env; Other prod"));
        Assert.True(r.Matters(Agent(env: "prod ENV")));
        Assert.False(r.Matters(Agent(env: "Team env", prod: true)));   // the names decide, not the workbook's flag
        Assert.Equal(["Other prod"], r.EnvironmentsNotFound([Agent(env: "Prod env"), Agent(env: null)]));
        Assert.Null(RegistryModel.RulesNote(r, []));
        Assert.Contains("Other prod", RegistryModel.RulesNote(r, ["Other prod"]));
        /* With none named, the page says the workbook's flag decides. */
        Assert.Contains("Production environments is not set", RegistryModel.RulesNote(Rules(), []));
    }

    [Fact]
    public void The_page_says_which_agents_it_lists()
    {
        Assert.Equal("in a production environment or shared with at least 5 people or a group", RegistryModel.ListedWhen(Rules()));
        Assert.Equal("in a production environment or shared with at least 5 people", RegistryModel.ListedWhen(Rules((TrackerRules.GroupSharesSetting, "No"))));
        Assert.Equal("in a production environment or shared with at least 1 person or a group",
            RegistryModel.ListedWhen(Rules((TrackerRules.MinSharedSetting, "1"), (TrackerRules.GroupSharesSetting, "Yes"))));
    }

    [Fact]
    public void The_settings_are_checked_before_they_are_saved()
    {
        Assert.Equal("12", TrackerSettings.Clean(TrackerRules.MinSharedSetting, " 12 "));
        Assert.Null(TrackerSettings.Clean(TrackerRules.MinSharedSetting, ""));
        Assert.Throws<ArgumentException>(() => TrackerSettings.Clean(TrackerRules.MinSharedSetting, "0"));
        Assert.Throws<ArgumentException>(() => TrackerSettings.Clean(TrackerRules.MinSharedSetting, "five"));
        Assert.Equal("Yes", TrackerSettings.Clean(TrackerRules.GroupSharesSetting, "yes"));
        Assert.Equal("No", TrackerSettings.Clean(TrackerRules.GroupSharesSetting, "No"));
        Assert.Throws<ArgumentException>(() => TrackerSettings.Clean(TrackerRules.GroupSharesSetting, "maybe"));
        /* Each is on Admin › Agent tracker with its information icon. */
        Assert.Contains(TrackerSettings.Rules, r => r.Name == TrackerRules.MinSharedSetting);
        Assert.Contains(TrackerSettings.Rules, r => r.Name == TrackerRules.GroupSharesSetting);
        var tips = CopilotInsights.Infrastructure.FieldTips.For(TrackerText.AdminPath, []);
        Assert.True(tips.ContainsKey(TrackerRules.MinSharedSetting));
        Assert.True(tips.ContainsKey(TrackerRules.GroupSharesSetting));
    }
}
