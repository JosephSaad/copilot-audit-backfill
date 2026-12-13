using CopilotInsights.Data;
using CopilotInsights.Infrastructure;
using Xunit;

namespace CopilotInsights.Tests;

/// <summary>
/// One definition for each word a page counts by: not licensed, a person counted, unused, heavy user, shared agent,
/// agent not used, agent without an owner, license cost, license price, blocked, today for licenses, saved. And which
/// release each web server runs, with AD asked before a profile save writes anything.
/// </summary>
public class Release3917Tests
{
    static string Root()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "dashboard", "CopilotInsights", "Pages"))) return d.FullName;
        throw new DirectoryNotFoundException("dashboard/CopilotInsights");
    }

    static string Repo(params string[] path) => File.ReadAllText(Path.Combine([Root(), .. path])).Replace("\r\n", "\n");

    static string Source(params string[] path) => Repo(["dashboard", "CopilotInsights", .. path]);

    const string HeldOnLastDay = "FROM bi.FactLicensedDay AS hl WHERE hl.UserKey = du.UserKey AND hl.DateKey = @k1";

    /* ---- Licenses and people ---- */

    [Theory]
    [InlineData("Pages", "Adoption", "Adoption.cs")]
    [InlineData("Pages", "Enablement", "Enablement.cs")]
    [InlineData("Pages", "OperationsReports.cs")]
    [InlineData("Pages", "Licensing", "Licensing.cs")]
    public void Not_licensed_is_no_license_held_on_the_periods_last_day(params string[] file)
    {
        var page = Source(file);
        Assert.Contains(HeldOnLastDay, page);
        Assert.DoesNotContain("CopilotLicenseToday = N'Licensed'", page);
    }

    [Theory]
    [InlineData("Pages", "Forecasting", "Planning.cs")]
    [InlineData("Pages", "Adoption", "ByLicense.cs")]
    [InlineData("Pages", "Leadership", "BoardPack.cs")]
    [InlineData("Data", "Metrics.cs")]
    public void A_person_is_counted_by_an_enabled_account_alone(params string[] file) =>
        Assert.DoesNotContain("DirectoryStatus = N'Found' AND", Source(file));

    [Fact]
    public void Unused_and_heavy_are_one_setting_each_on_every_license_rule()
    {
        var context = Source("Infrastructure", "ReportContext.cs");
        Assert.Contains("unusedDays = InactiveDays, heavyMin = HeavyDays", context);
        Assert.Equal(6, ReportContext.DefaultHeavyDays);

        var actions = Source("Pages", "Forecasting", "Actions.cs");
        Assert.Contains("lic.UserKey IS NULL AND a.D >= @heavyMin", actions);
        Assert.Contains("DATEADD(DAY, -@unusedDays, @d1)", actions);
        Assert.DoesNotContain("UpgradeDays", actions);
        Assert.DoesNotContain("RevokeAfterDays", actions);
        Assert.DoesNotContain("Renewal.Heavy", Source("Pages", "Forecasting", "Forecasting.cs"));

        /* Demand for licenses: the same heavy users as the upgrade list, over the last 30 days whatever the period. */
        var demand = Source("Pages", "Licensing", "Licensing.cs");
        Assert.Contains("int Heavy => Ctx.HeavyDays;", demand);
        Assert.Contains("Ctx.PerPerson(30, \"@k30\")} AS p WHERE p.ActiveDays >= @heavyMin", demand);
        Assert.DoesNotContain("Ctx.Days * 5 / 7 / 4", demand);
    }

    [Theory]
    [InlineData("Data", "CostData.cs")]
    [InlineData("Data", "SuiteData.cs")]
    [InlineData("Pages", "Platforms", "Foundry.cs")]
    [InlineData("Pages", "Platforms", "GitHub.cs")]
    [InlineData("Pages", "Leadership", "Costs.cs")]
    public void Idle_is_read_from_the_unused_after_days_for_every_product(params string[] file) =>
        Assert.DoesNotContain("CostIdleDays", Source(file));

    [Fact]
    public void The_heavy_days_setting_is_seeded_edited_and_in_the_register()
    {
        Assert.Contains("('HeavyDays', N'6',", Repo("sql", "Create-CopilotDashboardSchema.sql"));
        /* The older setting's row stays for older dashboards. */
        Assert.Contains("('CostIdleDays', N'30',", Repo("sql", "Create-CopilotDashboardSchema.sql"));
        var admin = Source("Pages", "Admin", "Operations.cs");
        Assert.Contains("Input(\"HeavyDays\", \"Heavy user: active days in the last 30\"", admin);
        Assert.Contains("<b>Heavy user.</b>", admin);
        Assert.Contains("HeavyDays is < 1 or > 30", admin);
        Assert.Contains(Assumptions.Settings, a => a.Key == "HeavyDays");
        Assert.DoesNotContain(Assumptions.Settings, a => a.Key == "CostIdleDays");
    }

    [Theory]
    [InlineData("Data", "NonHuman.cs")]
    [InlineData("Pages", "Licensing", "Departures.cs")]
    public void Today_for_licenses_is_the_latest_day_of_license_data(params string[] file) =>
        Assert.Contains("ld.DateKey = (SELECT MAX(DateKey) FROM bi.FactLicensedDay)", Source(file));

    /* ---- Agents ---- */

    [Fact]
    public void The_policy_rules_count_shared_unowned_and_unused_as_the_pages_do()
    {
        var policies = Source("Data", "AgentPolicies.cs");
        Assert.Contains("i.IsSharedWithAnyone = 1 AND i.InProduction = 0", policies);
        Assert.DoesNotContain("i.IsShared = 1", policies);
        /* The owner is the workbook's, else the one set in reference data, as Agents without an owner reads it. */
        Assert.Contains("COALESCE(i.OwnerUpn, al.Owner)", policies);
        Assert.Contains("LEFT JOIN dash.Person AS o ON o.Upn = ow.Owner", policies);
    }

    [Fact]
    public void Agent_checks_my_agents_and_the_registry_follow_the_one_rule()
    {
        var workbook = Source("Pages", "Agents", "Workbook.cs");
        Assert.Contains("(CASE WHEN (x.Owner1 IS NULL OR x.OwnerGone = 1) AND x.N > 0 THEN N'ownergone' END)", workbook);
        Assert.Contains("(CASE WHEN x.InProduction = 1 AND x.N = 0 AND x.IsAutonomous = 0 THEN N'produnused' END)", workbook);
        var mine = Source("Pages", "Agents", "Mine.cs");
        Assert.Contains("listed.Where(l => !l.IsAutonomous &&", mine);
        Assert.Contains("(string.IsNullOrWhiteSpace(agent.Owner) || agent.OwnerGone) ? \"No owner\"", Source("Data", "AgentTracker.cs"));
    }

    /* ---- Cost ---- */

    [Fact]
    public void The_cost_trend_charges_whole_months_as_the_periods_license_cost_does()
    {
        var costs = Source("Data", "CostData.cs");
        var months = costs[costs.IndexOf("async Task<List<CostMonth>> MonthsAsync", StringComparison.Ordinal)..];
        months = months[..months.IndexOf("async Task Add(", StringComparison.Ordinal)];
        Assert.DoesNotContain("DateTime.DaysInMonth", months);
        Assert.Contains("GROUP BY ld.DateKey / 100, ld.UserKey", months);
        Assert.Contains("r.People * copilotPrice", months);
        Assert.Contains("Kpis.Add(new(\"Contract cost\"", Source("Pages", "Forecasting", "Planning.cs"));
    }

    [Fact]
    public void A_seat_rate_or_idle_rule_that_differs_from_the_settings_is_a_conflict()
    {
        Assert.Empty(Assumptions.Conflicts(30m, null, null, null, "USD", seatRate: 30m, unusedDays: 28, seatInactiveDays: 28));
        var lines = Assumptions.Conflicts(30m, null, null, null, "USD", seatRate: 25m, unusedDays: 28, seatInactiveDays: 60);
        Assert.Equal(2, lines.Count);
        Assert.Contains("Seats.RatePerSeatMonth", lines[0]);
        Assert.Contains("25 USD", lines[0]);
        Assert.Contains("Seats.InactiveDays", lines[1]);
        Assert.Contains("28 days", lines[1]);
        Assert.Contains("60 days", lines[1]);
        /* Seat Management off: nothing to compare. */
        Assert.Empty(Assumptions.Conflicts(30m, null, null, null, "USD"));
        /* New installs start on the same number. */
        Assert.Contains("\"CALENDAR\", 28, \"D90\")", Repo("governance", "src", "Governance.Application", "Seats", "SeatPolicy.cs"));
        Assert.Contains("('Seats.InactiveDays',           N'28',", Repo("governance", "src", "Governance.Database", "Scripts", "070-seats.sql"));
    }

    [Fact]
    public void A_license_reclaimed_is_a_person_counted_once()
    {
        var planning = Source("Pages", "Forecasting", "Planning.cs");
        Assert.Contains("SELECT COUNT(DISTINCT Upn) FROM o WHERE Kind IN ('revoke', 'leaver', 'nonhuman') AND LicensedNow = 0;", planning);
        Assert.DoesNotContain("batches.Where(b => b.Kind is \"revoke\" or \"leaver\" or \"nonhuman\").Sum(Done)", planning);
    }

    /* ---- Words ---- */

    [Fact]
    public void Blocked_counts_interactions_and_content_signals_says_files()
    {
        var security = Source("Pages", "Security", "Security.cs");
        Assert.Contains("Kpis.Add(new(\"Blocked interactions\"", security);
        Assert.DoesNotContain("Blocked resource", security);
        Assert.Contains("Kpis.Add(new(\"Blocked files\"", Source("Pages", "Security", "SignalPages.cs"));
        Assert.Contains("Kpis.Add(new(\"Blocked interactions\"", Source("Pages", "Compliance", "Compliance.cs"));
    }

    [Fact]
    public void License_pages_say_license_and_chargeback_says_what_a_group_is()
    {
        var pool = Source("Pages", "Licensing", "Operations.cs");
        Assert.Contains("\"Copilot licenses bought\"", pool);
        Assert.Contains("\"Licenses assigned\"", pool);
        Assert.DoesNotContain("\"Copilot seats bought\"", pool);
        Assert.Contains("not a line of business: that is Copilot Seat Management's funding owner and its tracking group", pool);
    }

    /* ---- Which release each web server runs ---- */

    [Fact]
    public void The_build_knows_its_release_and_the_changelog_and_upgrade_check_agree()
    {
        var changelog = Repo("CHANGELOG.md");
        var first = changelog[changelog.IndexOf("## [", StringComparison.Ordinal)..];
        Assert.StartsWith($"## [{InsightsRelease.Version}]", first);
        Assert.Contains($"Version = '{InsightsRelease.Version}'", Repo("tools", "upgrade-check.psd1"));
    }

    [Fact]
    public void The_probe_keeps_its_plain_answer_and_gives_the_version_when_asked()
    {
        Assert.Equal(("ok", "text/plain"), HealthProbe.Body(true, false));
        Assert.Equal(("unavailable", "text/plain"), HealthProbe.Body(false, false));
        Assert.Equal(($"{{\"status\":\"ok\",\"version\":\"{InsightsRelease.Version}\"}}", "application/json"), HealthProbe.Body(true, true));
        Assert.Equal(($"{{\"status\":\"unavailable\",\"version\":\"{InsightsRelease.Version}\"}}", "application/json"), HealthProbe.Body(false, true));
        var probe = Source("Infrastructure", "HealthProbe.cs");
        Assert.Contains("http.Response.Headers[WebNodes.Header] = InsightsRelease.Version;", probe);
        /* Still no machine or database name in an answer nobody signs in for. */
        Assert.DoesNotContain("MachineName", probe);
    }

    [Fact]
    public void A_web_servers_state_is_current_another_version_or_not_seen()
    {
        var now = new DateTime(2026, 1, 10, 12, 0, 0, DateTimeKind.Utc);
        WebNode N(string version, int minutesAgo) => new("WEBSERVER1", @"C:\inetpub\CopilotInsights", version, now.AddHours(-3), now.AddMinutes(-minutesAgo));
        Assert.Equal("Current", WebNodes.State(N("3.9.17", 1), "3.9.17", now));
        Assert.Equal("Other version", WebNodes.State(N("3.9.16", 1), "3.9.17", now));
        Assert.Equal("Not seen", WebNodes.State(N("3.9.17", 11), "3.9.17", now));
        Assert.Equal("Current", WebNodes.State(N("3.9.17", 10), "3.9.17", now));
    }

    [Fact]
    public void A_web_server_reports_itself_from_pages_and_the_probe_and_health_lists_them()
    {
        Assert.Contains("WebNodes.Beat(", Source("Pages", "InsightsPage.cs"));
        Assert.Contains("WebNodes.Beat(", Source("Infrastructure", "HealthProbe.cs"));
        var nodes = Source("Infrastructure", "WebNodes.cs");
        Assert.Contains("IF OBJECT_ID(N'dash.WebNode', N'U') IS NOT NULL", nodes);   // an older database: skipped, not failed
        var admin = Source("Pages", "Admin", "Admin.cs");
        Assert.Contains("new(\"servers\", \"Web servers\")", admin);
        Assert.Contains("await WebNodes.ReadAsync(Db)", admin);
        var schema = Repo("sql", "Create-CopilotOperationsSchema.sql");
        Assert.Contains("IF OBJECT_ID(N'dash.WebNode', N'U') IS NULL", schema);
        Assert.Contains("GRANT INSERT, UPDATE, DELETE ON dash.WebNode TO CopilotInsightsApp;", schema);
        /* The site's start-up is not changed: a client keeps its own edit to it. */
        Assert.DoesNotContain("WebNodes", Source("Program.cs"));
    }

    /* ---- Profiles: AD asked before anything is written ---- */

    [Fact]
    public void Making_a_profile_asks_AD_before_it_writes()
    {
        var profiles = Source("Pages", "Admin", "Profiles.cs");
        var create = profiles[profiles.IndexOf("OnPostProfileCreateAsync", StringComparison.Ordinal)..];
        create = create[..create.IndexOf("OnPostProfileDeleteAsync", StringComparison.Ordinal)];
        var asks = create.IndexOf("GroupGrants.AdGroup(who)", StringComparison.Ordinal);
        var writes = create.IndexOf("INSERT INTO dash.AccessProfile", StringComparison.Ordinal);
        Assert.True(asks > 0 && writes > asks, "AD is asked about each holder before the profile is added");

        var save = profiles[profiles.IndexOf("OnPostProfileSaveAsync", StringComparison.Ordinal)..];
        save = save[..save.IndexOf("OnPostProfileCreateAsync", StringComparison.Ordinal)];
        Assert.True(save.IndexOf("GroupGrants.AdGroup(h.Principal)", StringComparison.Ordinal) < save.IndexOf("UPDATE dash.AccessProfile", StringComparison.Ordinal));
        Assert.Equal(1, save.Split("GroupGrants.AdGroup(").Length - 1);
    }
    [Fact]
    public void Revoke_and_train_never_name_the_same_person_and_the_unused_days_are_a_joined_column()
    {
        var actions = Source("Pages", "Forecasting", "Actions.cs");
        Assert.Contains("public const string NoPremiumUse = \"ISNULL(a.U, 0) = 0\";", actions);
        Assert.Contains("public const string PremiumUse = \"a.U > 0\";", actions);
        Assert.Contains("a.P BETWEEN 1 AND {LightMax} AND {PremiumUse}", actions);
        /* Both forms of the activity set carry U, from the unused window, beside the last 30 days. */
        Assert.Equal(2, actions.Split("FROM a30 FULL JOIN un ON un.UserKey = a30.UserKey").Length - 1);
        Assert.Contains("c.PerPerson(c.InactiveDays, \"@inactiveKey\")", actions);
        /* Suite fit asks the same test, not its own 30 days. */
        var suites = Source("Data", "SuiteData.cs");
        Assert.Contains("CASE WHEN {Pages.Forecasting.ActionsModel.NoPremiumUse} THEN 1 ELSE 0 END AS CopilotUnused", suites);
        Assert.Contains("var revoked = h.Unused && ", suites);
    }

    [Fact]
    public void The_named_list_on_demand_passes_the_thirty_day_key_and_the_seat_comparison_never_breaks_a_page()
    {
        Assert.Contains("Ctx.Args(new { q = pg.Like, k30 = ReportContext.Key(Ctx.End.AddDays(-29)) })", Source("Pages", "Licensing", "Licensing.cs"));
        foreach (var page in new[] { "Assumptions.cs", "Costs.cs" })
        {
            var text = Source("Pages", "Leadership", page);
            Assert.Contains("try { if (HttpContext.RequestServices.GetService<global::Governance.Web.Infrastructure.WorkbenchSeats>()?.Queries(true) is { } seatQueries) seatSettings = await seatQueries.SettingsAsync(); }", text);
            Assert.Contains("catch (Exception ex) when (ex is not OperationCanceledException)", text);
        }
        Assert.Contains("Math.Clamp(await settings.IntAsync(\"InactiveDays\", 28), 7, 180)", Source("Infrastructure", "ReportContext.cs"));
        Assert.Contains("HeavyDays ?? await S.Settings.IntAsync(\"HeavyDays\", ReportContext.DefaultHeavyDays)", Source("Pages", "Admin", "Operations.cs"));
    }

    [Fact]
    public void The_web_servers_tab_says_so_when_none_reported_and_names_the_versions_when_they_differ()
    {
        var admin = Source("Pages", "Admin", "Admin.cs");
        Assert.Contains("live.Count == 0 ? $\"<p class=\\\"warn\\\">No web server has reported in the last", admin);
        Assert.Contains("An upgrade is part way: finish it on the servers still on the older one.", admin);
        Assert.DoesNotContain("Finish the upgrade on the ones not on", admin);
    }
}
