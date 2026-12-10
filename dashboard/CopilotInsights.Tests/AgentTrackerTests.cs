using CopilotInsights.Data;
using CopilotInsights.Infrastructure;
using CopilotInsights.Pages;
using Xunit;

namespace CopilotInsights.Tests;

/// <summary>
/// The agent onboarding tracker's pages: COE Measures, the registry's status, the tracker check's nine checks and
/// the rules Admin › Agent tracker saves, worked out on a made-up tracker and inventory.
/// </summary>
public class AgentTrackerTests
{
    static readonly DateTime Today = new(2026, 12, 1);

    static TrackerAgent Agent(string id, string name, string? env, bool prod, string? owner = "maker@contoso.com", string state = "Active",
                              int viewers = 0, bool shared = false, bool quarantined = false) =>
        new() { InventoryAgentId = id, AgentKey = id.GetHashCode(), AgentName = name, Environment = env, InProduction = prod, Owner = owner,
                OwnerState = owner is null ? "None" : state, ViewerUsers = viewers, IsShared = shared, IsQuarantined = quarantined };

    static TrackerData Data(int? assets = 3, string? missing = null, List<TrackerColumn>? columns = null, bool required = true)
    {
        var inventory = new List<TrackerAgent>
        {
            Agent("a1", "Invoice Helper", "Contoso", true, "tech@contoso.com", viewers: 30),
            Agent("a1d", "Invoice Helper", "Contoso Dev", false, "tech@contoso.com"),
            Agent("a2", "HR Bot", "HR Services", true, "gone@contoso.com", "Left", viewers: 5),
            Agent("a3", "Untracked Prod", "Contoso", true),
            Agent("a4", "Shared Sandbox", "Maker Sandbox", false, shared: true, viewers: 4),
            Agent("a5", "Private Thing", "Maker Sandbox", false),
            Agent("a6", "Quarantined One", "Contoso", true, "q@contoso.com", quarantined: true),
            Agent("a7", "Lead Scorer", "Contoso Dev", false, "tech7@contoso.com"),
        };
        var items = new List<TrackerItem>
        {
            new() { ItemId = 1, AgentName = "Invoice Helper", TrackerAgentId = "a1", MatchKind = "Id", InventoryAgentId = "a1", LifecycleStage = "Production", Category = "Productivity",
                    QualifiedIntakeDate = new(2026, 1, 1), ProductionDate = new(2026, 3, 1), ExpectedHours = 100, ValueMeasure = "Survey", ValidatedHours = 80, ValidatedAmount = 5000,
                    ReusedAsset = "Invoice template", EstimatedBuildHours = 40, ActualBuildHours = 10, LastReviewDate = new(2026, 6, 1), SharedUsers = 30,
                    BusinessOwner = "boss@contoso.com", TechnicalOwner = "tech@contoso.com", BusinessOwnerActive = true, TechnicalOwnerActive = true },
            new() { ItemId = 2, AgentName = "HR Bot", MatchKind = "NameOwner", InventoryAgentId = "a2", LifecycleStage = "Production", Category = "Productivity",
                    QualifiedIntakeDate = new(2025, 2, 1), ProductionDate = new(2025, 2, 11), ExpectedHours = 50, SharedUsers = 2,
                    BusinessOwner = "hr@contoso.com", TechnicalOwner = "other@contoso.com", BusinessOwnerActive = true, TechnicalOwnerActive = false,
                    ExceptionApproved = true, ExceptionExpires = new(2026, 1, 1) },
            new() { ItemId = 3, AgentName = "Lead Finder", MatchKind = "None", LifecycleStage = "Build", Category = "Experiment", QualifiedIntakeDate = new(2026, 5, 1), ExceptionApproved = true },
            new() { ItemId = 4, AgentName = "Old Thing", MatchKind = "None", LifecycleStage = "Retired", Category = "Productivity", QualifiedIntakeDate = new(2025, 1, 1),
                    ValidatedHours = 999, ExceptionApproved = true },
            new() { ItemId = 5, AgentName = "Helper", MatchKind = "Ambiguous", LifecycleStage = "Intake" },
            new() { ItemId = 6, AgentName = "Quarantined One", TrackerAgentId = "a6", MatchKind = "Id", InventoryAgentId = "a6", LifecycleStage = "Pilot", Category = "Productivity",
                    QualifiedIntakeDate = new(2026, 4, 1) },
            new() { ItemId = 7, AgentName = "Lead Scorer", TrackerAgentId = "a7", MatchKind = "Id", InventoryAgentId = "a7", LifecycleStage = "Production", TechnicalOwner = "tech7@contoso.com" },
        };
        var links = new List<TrackerLink>
        {
            new() { ItemId = 1, InventoryAgentId = "a1", Environment = "Contoso", IsProduction = true, MatchKind = "Id" },
            new() { ItemId = 1, InventoryAgentId = "a1d", Environment = "Contoso Dev", MatchKind = "Id" },
            new() { ItemId = 2, InventoryAgentId = "a2", Environment = "HR Services", IsProduction = true, MatchKind = "NameOwner" },
            new() { ItemId = 6, InventoryAgentId = "a6", Environment = "Contoso", IsProduction = true, MatchKind = "Id" },
            new() { ItemId = 6, InventoryAgentId = "a1", Environment = "Contoso", IsProduction = true, MatchKind = "Id" },
            new() { ItemId = 7, InventoryAgentId = "a7", Environment = "Contoso Dev", MatchKind = "Id" },
        };
        return new TrackerData
        {
            Load = new TrackerLoad { LoadId = 1, LoadedUtc = Today, Source = "SharePoint", RowsRead = 7, Assets = assets, ColumnsMissing = missing },
            Items = items, Links = links, Inventory = inventory, Directory = true, Columns = columns ?? [],
            Answers = [new() { ItemId = 1, ControlName = "Security review", Value = "Yes" }, new() { ItemId = 1, ControlName = "Privacy review", Value = "approved" },
                       new() { ItemId = 2, ControlName = "Security review", Value = "No" }],
            ControlColumns = required ? [new() { ColumnName = "Security review", Required = true }, new() { ColumnName = "Privacy review", Required = false }]
                                      : [new() { ColumnName = "Privacy review", Required = false }],
            AssetStatuses = ["Approved", "Draft", "approved"],
        };
    }

    static readonly Dictionary<string, string?> Defaults = new()
    {
        [TrackerRules.PassValuesSetting] = "Yes;Approved;Complete;Completed;Not required", [TrackerRules.ProductionStagesSetting] = "Production",
        [TrackerRules.ClosedStagesSetting] = "Retired;Cancelled;Rejected", [TrackerRules.ReviewMonthsSetting] = "12", [TrackerRules.ExemptCategoriesSetting] = "Experiment",
        [TrackerRules.ReuseApprovedSetting] = "Approved", [TrackerRules.QualifiedControlSetting] = null, [TrackerRules.ProductionEnvironmentsSetting] = null,
    };

    static TrackerBook Book(TrackerData? d = null, Dictionary<string, string?>? s = null) => new(d ?? Data(), TrackerRules.From(s ?? Defaults), Today);

    static TrackerMeasure M(TrackerBook b, int n) => b.Measures.Single(m => m.Number == n);

    [Fact]
    public void The_thirteen_measures_on_a_made_up_tracker()
    {
        var b = Book();
        Assert.Equal(13, b.Measures.Count);
        Assert.Equal(Enumerable.Range(1, 13), b.Measures.Select(m => m.Number));
        Assert.All(b.Measures, m => Assert.Null(m.NotRecorded));
        /* 1: rows 1, 2, 3 and 6 have a qualified intake date; 4 is closed, 5 and 7 have none. */
        Assert.Equal(4, M(b, 1).Value);
        /* 2: rows 1, 2 and 7 at Production; 1 and 2 have a production copy. */
        Assert.Equal(3, M(b, 2).Value);
        Assert.Equal(2, M(b, 2).BesideRows);
        /* 3: 59 and 10 days: the median is 34.5. */
        Assert.Equal(34.5, M(b, 3).Value);
        /* 4: applicable rows 1, 2 and 6 (3 is in an exempt category); only 1 has both an expected value and how it is measured. */
        Assert.Equal(1, M(b, 4).Numerator);
        Assert.Equal(3, M(b, 4).Denominator);
        Assert.Equal(1 / 3.0, M(b, 4).Value);
        /* 5 and 6: the closed row's 999 hours are left out. */
        Assert.Equal(80, M(b, 5).Value);
        Assert.Equal(5000, M(b, 6).Value);
        /* 7: one applicable row built from a reused asset. */
        Assert.Equal(1 / 3.0, M(b, 7).Value);
        /* 8: two of three catalog assets approved, whatever the case. */
        Assert.Equal(2, M(b, 8).Value);
        Assert.False(M(b, 8).Linked);
        /* 9: 40 estimated less 10 actual. */
        Assert.Equal(30, M(b, 9).Value);
        Assert.True(M(b, 9).Estimate);
        /* 10: row 1 meets the required review; 2 answered No and is overdue; 7 has no answer. */
        Assert.Equal(1, M(b, 10).Numerator);
        Assert.Equal(3, M(b, 10).Denominator);
        /* 11: row 3's exception has no expiry; row 2's expired; the closed row 4's is left out. */
        Assert.Equal(1, M(b, 11).Value);
        /* 12: row 2 has no review date: it fell due 12 months after its production date. */
        Assert.Equal(1, M(b, 12).Value);
        /* 13: rows 1 and 2 name both owners; only row 1's are both still in the directory. */
        Assert.Equal(2, M(b, 13).Numerator);
        Assert.Equal(3, M(b, 13).Denominator);
        Assert.Equal(1, M(b, 13).BesideRows);
    }

    [Fact]
    public void Each_measure_opens_the_registry_on_the_same_rows()
    {
        var b = Book();
        foreach (var m in b.Measures.Where(m => m.Linked))
        {
            Assert.Contains(TrackerBook.MeasureFilters, f => f.Key == m.Key);
            Assert.Equal(m.Rows, b.Lines.Count(l => l.Measures.Contains(m.Key)));
            if (m.BesideKey is { } k)
            {
                Assert.Contains(TrackerBook.MeasureFilters, f => f.Key == k);
                Assert.Equal(m.BesideRows, b.Lines.Count(l => l.Measures.Contains(k)));
            }
        }
        /* A closed row is in none of them. */
        Assert.Empty(b.Lines.Single(l => l.Item?.ItemId == 4).Measures);
    }

    [Fact]
    public void A_field_the_list_cannot_give_is_not_recorded_never_zero()
    {
        var columns = TrackerFields.All.Select((f, i) => new TrackerColumn { Field = f.Field, SortOrder = i + 1, ColumnName = f.Label }).ToList();
        columns.Single(c => c.Field == "ValidatedAmount").ColumnName = null;
        var b = Book(Data(assets: null, missing: "Validated value, hours a year", columns: columns, required: false));
        Assert.Null(M(b, 1).NotRecorded);
        /* The list has no such column. */
        Assert.Contains("has no column", M(b, 5).NotRecorded);
        Assert.Null(M(b, 5).Value);
        /* No column is set for the field. */
        Assert.Contains("no list column is set", M(b, 6).NotRecorded);
        Assert.Null(M(b, 6).Value);
        /* The reuse catalog was not read. */
        Assert.NotNull(M(b, 8).NotRecorded);
        Assert.Null(M(b, 8).Value);
        /* No review column is required. */
        Assert.Contains("required", M(b, 10).NotRecorded);
        Assert.Null(M(b, 10).Value);

        /* Every row's value empty: not recorded either. */
        var d = Data();
        foreach (var i in d.Items) i.ReusedAsset = null;
        Assert.Contains("is empty", M(Book(d), 7).NotRecorded);
    }

    [Fact]
    public void Review_due_falls_back_to_the_last_review_then_the_production_date()
    {
        var b = Book(s: new(Defaults) { [TrackerRules.ReviewMonthsSetting] = "6" });
        Assert.Equal(new DateTime(2027, 1, 1), b.ReviewDue(new TrackerItem { NextReviewDate = new(2027, 1, 1), LastReviewDate = new(2026, 1, 1) }));
        Assert.Equal(new DateTime(2026, 7, 1), b.ReviewDue(new TrackerItem { LastReviewDate = new(2026, 1, 1), ProductionDate = new(2020, 1, 1) }));
        Assert.Equal(new DateTime(2020, 7, 1), b.ReviewDue(new TrackerItem { ProductionDate = new(2020, 1, 1) }));
        Assert.Null(b.ReviewDue(new TrackerItem()));
        /* Out of range, the interval is 12 months. */
        Assert.Equal(12, TrackerRules.From(new Dictionary<string, string?> { [TrackerRules.ReviewMonthsSetting] = "99" }).ReviewMonths);
    }

    [Fact]
    public void The_status_rule()
    {
        Assert.Equal("Not found", TrackerBook.StatusOf(true, null, false));
        Assert.Equal("Quarantined", TrackerBook.StatusOf(true, Agent("x", "X", "E", true, quarantined: true), true));
        Assert.Equal("No owner", TrackerBook.StatusOf(true, Agent("x", "X", "E", true, owner: null), true));
        Assert.Equal("In production", TrackerBook.StatusOf(false, Agent("x", "X", "E", true), true));
        Assert.Equal("In build", TrackerBook.StatusOf(true, Agent("x", "X", "E", false), false));

        var b = Book();
        string Status(int item) => b.Lines.Single(l => l.Item?.ItemId == item).Status;
        Assert.Equal("In production", Status(1));
        Assert.Equal("Not found", Status(3));
        Assert.Equal("Quarantined", Status(6));
        Assert.Equal("In build", Status(7));
        /* Not on the tracker: the production copy; not the agent shared with 4 people (5 unless the rules say otherwise),
           nor the private one, nor the copies rows link to. */
        Assert.Equal(["Untracked Prod"], b.Lines.Where(l => !l.OnTracker).Select(l => l.Name));
        Assert.Equal(8, b.Lines.Count);
    }

    [Fact]
    public void The_production_environments_decide_the_production_copy()
    {
        var b = Book(s: new(Defaults) { [TrackerRules.ProductionEnvironmentsSetting] = "HR Services" });
        Assert.True(b.Lines.Single(l => l.Item?.ItemId == 2).HasProductionCopy);
        Assert.False(b.Lines.Single(l => l.Item?.ItemId == 1).HasProductionCopy);
    }

    [Fact]
    public void The_nine_checks()
    {
        var b = Book();
        Assert.Equal(9, TrackerBook.Checks.Count);
        int N(string check) => b.Findings.Count(f => f.Check == check);
        Assert.Equal(1, N("not-found"));             // row 3; the closed row 4 is left out
        Assert.Equal(1, N("ambiguous"));             // row 5
        Assert.Equal(1, N("name-only"));             // row 2
        Assert.Equal(1, N("prod-untracked"));        // a3
        Assert.Equal(1, N("stage-no-copy"));         // row 7
        Assert.Equal(1, N("copy-not-stage"));        // row 6, at Pilot
        Assert.Equal(1, N("owner"));                 // row 2: differs, and the agent's owner left
        Assert.Equal(1, N("shared"));                // row 2: 5 people, the list says 2
        Assert.Equal(1, N("several-rows"));          // a1, on rows 1 and 6
        Assert.Equal(TrackerBook.Checks.Select(c => c.Key).Order(), b.Findings.Select(f => f.Check).Distinct().Order());
        Assert.Equal("a3", b.Findings.Single(f => f.Check == "prod-untracked").AgentId);
        /* No owner's sign-in in the text, for privacy mode. */
        Assert.DoesNotContain("@", b.Findings.Single(f => f.Check == "owner").Detail);
    }

    [Fact]
    public void A_row_out_of_the_viewers_part_is_left_out()
    {
        var d = Data();
        d.Items.Single(i => i.ItemId == 3).InScope = false;
        d.Inventory.Single(a => a.InventoryAgentId == "a3").InScope = false;
        var b = Book(d);
        Assert.DoesNotContain(b.Lines, l => l.Item?.ItemId == 3 || l.Agent?.InventoryAgentId == "a3");
        Assert.Equal(0, b.Findings.Count(f => f.Check is "not-found" or "prod-untracked"));
    }

    /// <summary>
    /// One agent on several rows, for a viewer who sees only part of the organization: the finding names the rows of
    /// their part and counts the others, without their item, name or stage; with no row of theirs, there is no finding.
    /// </summary>
    [Fact]
    public void An_agent_on_several_rows_names_only_the_rows_of_the_viewers_part()
    {
        var d = Data();
        d.Items.Single(i => i.ItemId == 6).InScope = false;          // a1 is on rows 1 and 6
        var found = Book(d).Findings.Single(f => f.Check == "several-rows");
        Assert.Equal("a1", found.AgentId);
        Assert.Contains("item 1 (Invoice Helper, Production)", found.Detail);
        Assert.Contains("and 1 outside your part of the organization", found.Detail);
        Assert.DoesNotContain("item 6", found.Detail);
        Assert.DoesNotContain("Quarantined One", found.Detail);
        Assert.DoesNotContain("Pilot", found.Detail);

        d.Items.Single(i => i.ItemId == 1).InScope = false;
        Assert.DoesNotContain(Book(d).Findings, f => f.Check == "several-rows");

        /* Someone with the whole organization is told every row, as before. */
        var all = Book().Findings.Single(f => f.Check == "several-rows").Detail;
        Assert.Contains("item 1 (Invoice Helper, Production); item 6 (Quarantined One, Pilot).", all);
        Assert.DoesNotContain("outside your part", all);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("61")]
    [InlineData("twelve")]
    public void The_review_interval_is_one_to_sixty_months(string raw) =>
        Assert.Throws<ArgumentException>(() => TrackerSettings.Clean(TrackerRules.ReviewMonthsSetting, raw));

    [Fact]
    public void The_rules_are_checked_before_they_are_saved()
    {
        Assert.Equal("60", TrackerSettings.Clean(TrackerRules.ReviewMonthsSetting, " 60 "));
        Assert.Equal("Yes;Approved", TrackerSettings.Clean(TrackerRules.PassValuesSetting, " Yes; yes ;Approved;"));
        Assert.Null(TrackerSettings.Clean(TrackerRules.ExemptCategoriesSetting, "  "));
        var tooLong = Assert.Throws<ArgumentException>(() => TrackerSettings.Clean(TrackerRules.ClosedStagesSetting, string.Join(";", Enumerable.Range(1, 80).Select(i => "Stage" + i))));
        Assert.Contains("400", tooLong.Message);
        Assert.Throws<ArgumentException>(() => TrackerSettings.Clean(TrackerRules.PassValuesSetting, "Yes\nNo"));
        Assert.Throws<ArgumentException>(() => TrackerSettings.Clean(TrackerRules.QualifiedControlSetting, "Intake approved", ["Security review"]));
        Assert.Equal("Security review", TrackerSettings.Clean(TrackerRules.QualifiedControlSetting, "security REVIEW", ["Security review"]));
        Assert.Equal("Name=Title;Status=State", TrackerSettings.Clean(TrackerRules.ReuseColumnsSetting, "name=Title; Status = State"));
        Assert.Throws<ArgumentException>(() => TrackerSettings.Clean(TrackerRules.ReuseColumnsSetting, "Owner=Owner"));
        Assert.Throws<ArgumentException>(() => TrackerSettings.Clean(TrackerRules.ReuseColumnsSetting, "Status=State"));
        Assert.Throws<ArgumentException>(() => TrackerSettings.Clean("SomethingElse", "x"));
        Assert.Equal(11, TrackerSettings.Rules.Count);
        Assert.Null(TrackerSettings.Column("Agent name", " "));
        Assert.Throws<ArgumentException>(() => TrackerSettings.Column("Agent name", new string('x', 201)));
        Assert.Throws<ArgumentException>(() => TrackerSettings.Column("Agent name", "A;B"));
    }

    [Fact]
    public void The_load_sentence_names_the_missing_columns_and_hides_who_in_privacy_mode()
    {
        var l = new TrackerLoad { Source = "SharePoint", LoadedBy = "svc@contoso.com", RowsRead = 12, MatchedById = 5, MatchedByName = 4, Ambiguous = 1, Unmatched = 2, Copies = 14, Assets = null, ColumnsMissing = "Wave; Due date" };
        var s = Pages.Agents.TrackerText.LoadSentence(l, "today", privacy: true);
        Assert.Contains("12 rows read", s);
        Assert.Contains("Columns the list does not have: Wave, Due date.", s);
        Assert.DoesNotContain("svc@contoso.com", s);
        Assert.Contains("svc@contoso.com", Pages.Agents.TrackerText.LoadSentence(l, "today", privacy: false));
    }
}

/// <summary>Who opens the tracker's pages: whoever is granted the Agent onboarding section, and nobody by Agents alone (AgentOnboardingAccessTests has the rest); Admin › Agent tracker, administrators only.</summary>
public class AgentTrackerAccessTests
{
    static readonly string[] Pages = ["/agents/registry", "/agents/tracker", "/agents/coe"];

    static Viewer V(int? level, string[] sections, params string[] roles)
    {
        var grants = roles.Select(r => new ViewerService.GrantRow("me@contoso.com", "User", r, null, false, null)).ToList();
        if (sections.Length > 0) grants.Add(new ViewerService.GrantRow("me@contoso.com", "User", Roles.Sections, null, false, null, string.Join(",", sections)));
        var a = AccessRules.Resolve(grants);
        return new() { WindowsName = @"CONTOSO\me", Upn = "me@contoso.com", Level = level, InDirectory = true, Roles = new HashSet<string>(roles, StringComparer.OrdinalIgnoreCase),
                       SectionKeys = a.Sections, OrgWideSections = a.OrgWideSections };
    }

    static NavPage Page(string path) => Nav.Groups.SelectMany(g => g.Pages).Single(p => p.Path == path);

    [Fact]
    public void Each_page_is_in_the_agent_onboarding_section_and_no_other()
    {
        var onboarding = Nav.Groups.Single(g => g.Key == Sections.AgentOnboarding);
        Assert.Equal(Pages, onboarding.Pages.Select(p => p.Path));
        Assert.Equal(["Agent registry", "Onboarding tracker check", "COE Measures"], onboarding.Pages.Select(p => p.Title));
        Assert.Null(onboarding.Role);
        foreach (var p in Pages)
        {
            Assert.Same(onboarding, Nav.SectionOf(p));
            Assert.Single(Nav.SectionsOf(p));
            /* A page like Agent inventory: no role of its own, no list that needs named people ticked. */
            Assert.Equal(Page("/agents/inventory") with { Title = Page(p).Title, Path = p }, Page(p));
        }
    }

    [Fact]
    public void The_menu_offers_them_only_with_the_agent_onboarding_section()
    {
        var viewers = new[]
        {
            V(4, []), V(1, []), V(4, [Sections.Leadership]), V(4, [], Roles.Agents), V(1, [], Roles.Agents), V(5, [Sections.Agents]),
            V(4, [], Roles.Admin), V(4, [], Roles.Licensing, Roles.Security), V(null, [], Roles.Agents),
            V(5, [Sections.AgentOnboarding]), V(1, [Sections.AgentOnboarding]), V(null, [Sections.AgentOnboarding]), V(4, [Sections.AgentOnboarding, Sections.Leadership], Roles.Licensing),
        };
        foreach (var v in viewers)
            foreach (var privacy in new[] { false, true })
            {
                var paths = Nav.For(v, privacy).SelectMany(g => g.Pages).Select(p => p.Path).ToList();
                foreach (var p in Pages)
                {
                    Assert.Equal(v.Sees(Sections.AgentOnboarding), paths.Contains(p));
                    Assert.Equal(v.Sees(Sections.AgentOnboarding), Nav.SectionOpen(p, v));
                }
            }
        Assert.Contains("/agents/registry", Nav.For(V(4, [Sections.AgentOnboarding])).SelectMany(g => g.Pages).Select(p => p.Path));
        Assert.DoesNotContain("/agents/registry", Nav.For(V(4, [], Roles.Agents)).SelectMany(g => g.Pages).Select(p => p.Path));
        Assert.DoesNotContain("/agents/registry", Nav.For(V(4, [Sections.Agents])).SelectMany(g => g.Pages).Select(p => p.Path));
        Assert.DoesNotContain("/agents/registry", Nav.For(V(4, [Sections.Leadership])).SelectMany(g => g.Pages).Select(p => p.Path));
    }

    [Fact]
    public void Admin_agent_tracker_is_for_administrators_in_the_settings_entry()
    {
        var page = Page("/admin/agent-tracker");
        Assert.True(page.Admin);
        Assert.Equal("Settings", AdminMenu.Entries.Single(e => e.Items.Any(i => i.Path == "/admin/agent-tracker")).Title);
        Assert.Contains(AdminPages.Choices, p => p.Path == "/admin/agent-tracker");
        Assert.True(Nav.Allowed(page, V(4, [], Roles.Admin)));
        Assert.False(Nav.Allowed(page, V(4, [Sections.Agents], Roles.Agents)));
        Assert.DoesNotContain("/admin/agent-tracker", Nav.For(V(4, [Sections.Agents], Roles.Agents)).SelectMany(g => g.Pages).Select(p => p.Path));
    }

    [Fact]
    public void Each_page_is_written_up()
    {
        foreach (var p in Pages)
        {
            Assert.NotNull(NavText.What(Page(p)));
            Assert.NotNull(Guidance.For(p));
        }
        Assert.NotNull(NavText.What(Page("/admin/agent-tracker")));
        foreach (var (field, _) in TrackerFields.All) Assert.True(FieldTips.Fixed.ContainsKey("/admin/agent-tracker|" + field), field);
        foreach (var f in new[] { "on", "stage", "category", "area", "status", "match" }) Assert.True(FieldTips.Fixed.ContainsKey("/agents/registry|" + f), f);
    }

    static string Repo(params string[] path)
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine([d.FullName, .. path]))) return File.ReadAllText(Path.Combine([d.FullName, .. path]));
        throw new FileNotFoundException(string.Join('/', path));
    }

    [Fact]
    public void The_pages_read_through_the_query_cache_kept_under_each_load()
    {
        var src = Repo("CopilotInsights", "Pages", "Agents", "Tracker.cs");
        Assert.Contains("Db.ReadAsync(TrackerSql.Batch(", src);
        Assert.Contains("FROM dash.AgentTrackerLoad", src);
        Assert.Contains(DataStamp.Live, t => t.Table == "dash.AgentTrackerLoad");
        Assert.True(DataStamp.Volatile(TrackerSql()));
        /* The viewer's part of the organization, as the other agent pages: by @root. */
        Assert.Contains("@root IS NULL", TrackerSql());
        foreach (var (route, model) in new[] { ("registry", "Registry"), ("tracker", "TrackerCheck"), ("coe", "Coe") })
            Assert.Contains($"@page \"/agents/{route}\"", Repo("CopilotInsights", "Pages", "Agents", model + ".cshtml"));
        Assert.Contains("@page \"/admin/agent-tracker\"", Repo("CopilotInsights", "Pages", "Admin", "AgentTracker.cshtml"));
        /* The admin page's saves are audited admin changes. */
        var admin = Repo("CopilotInsights", "Pages", "Admin", "AgentTracker.cs");
        Assert.Equal(4, admin.Split("=> AdminChangeAsync(").Length - 1);
        Assert.Contains(": AdminPage(s)", admin);
    }

    /// <summary>
    /// A linked figure opens a page showing the same number: a share, a sum or a median is not the count of its rows,
    /// so the registry, opened from a measure, repeats the measure's figure and its working above the rows.
    /// </summary>
    [Fact]
    public void The_registry_opened_from_a_measure_shows_the_measures_own_figure()
    {
        var pages = Repo("CopilotInsights", "Pages", "Agents", "Tracker.cs");
        Assert.Contains("Book.Measures.FirstOrDefault(m => m.Linked && m.NotRecorded is null && m.Key == measure.Key)", pages);
        Assert.Contains("{E(behind.Label)}: <b>{E(Shown(behind))}</b> ({E(Working(behind))}). ", pages);
        /* One wording for the card and the list: both call the shared base page. */
        Assert.Contains("protected static string Shown(TrackerMeasure m)", pages);
        Assert.Contains("protected static string Working(TrackerMeasure m)", pages);
        Assert.Contains("var formula = Working(m);", pages);
    }

    static string TrackerSql() => CopilotInsights.Pages.Agents.TrackerSql.Batch(
        new ReportContext { Viewer = V(4, [], Roles.Agents), Days = 30, Start = new(2026, 9, 1), End = new(2026, 9, 30), MinGroupSize = 5, InactiveDays = 30 }, directory: true, use: false);
}
