using Governance.Application.Queries;
using Governance.Web.Infrastructure;
using Xunit;

namespace CopilotInsights.Tests;

/// <summary>
/// Copilot Studio by line of business, four things kept apart: makers (in both Copilot Studio groups), active makers
/// (built in the period), active consumers (used a Copilot Studio agent), and the partly provisioned.
/// </summary>
public class SeatStudioTests
{
    static readonly Guid Ana = Guid.NewGuid(), Ben = Guid.NewGuid(), Cy = Guid.NewGuid(), Dee = Guid.NewGuid(), Eve = Guid.NewGuid();
    static SeatHolderRow Member(Guid id, string? upn, bool seat = false) => new() { MemberObjectId = id, UserPrincipalName = upn, HasSeat = seat };
    static SeatStudio.Use Use(Guid id, int actions = 0, int buildWeeks = 0, long uses = 0, int useWeeks = 0, int created = 0, string? upn = null)
        => new() { ObjectId = id, Upn = upn, Actions = actions, BuildWeeks = buildWeeks, Uses = uses, UseWeeks = useWeeks, Created = created };

    static StudioGroupState Groups(Guid[] license, Guid[] access, bool set = true)
    {
        var g = new StudioGroupState { LicenseGroupSet = set, AccessGroupSet = set };
        foreach (var x in license) g.InLicense.Add(x);
        foreach (var x in access) g.InAccess.Add(x);
        return g;
    }

    [Fact]
    public void The_period_is_whole_weeks_ending_on_the_last_finished_Friday()
    {
        Assert.Equal(13, SeatStudio.Weeks(null));
        Assert.Equal(13, SeatStudio.Weeks(7));
        Assert.Equal(26, SeatStudio.Weeks(26));
        Assert.Equal(2, SeatStudio.RegularWeeks(4));
        Assert.Equal(7, SeatStudio.RegularWeeks(13));
        // Tuesday 1 December 2026: the last whole week ended Friday 27 November.
        Assert.Equal(new DateTime(2026, 11, 27), SeatStudio.LastWeekEnding(new DateTime(2026, 12, 1, 15, 0, 0)));
        // On a Friday the week is not over yet: the week before.
        Assert.Equal(new DateTime(2026, 11, 20), SeatStudio.LastWeekEnding(new DateTime(2026, 11, 27)));
        Assert.Equal(new DateTime(2026, 11, 27), SeatStudio.LastWeekEnding(new DateTime(2026, 11, 28)));
        Assert.Equal(new DateTime(2026, 11, 6), SeatStudio.FirstWeekEnding(new DateTime(2026, 12, 1), 4));
    }

    [Fact]
    public void Makers_are_in_both_groups_and_one_group_is_partly_provisioned()
    {
        var members = new[] { Member(Ana, "ana@contoso.com", seat: true), Member(Ben, "ben@contoso.com"), Member(Cy, "cy@contoso.com"), Member(Dee, null), Member(Eve, "eve@contoso.com") };
        var uses = new[]
        {
            Use(Ana, actions: 40, buildWeeks: 9, created: 2),           // maker, builds regularly
            Use(Ben, actions: 3, buildWeeks: 1, uses: 12, useWeeks: 2), // builds without maker rights, also uses agents
            Use(Dee, uses: 30, useWeeks: 8, upn: "dee@contoso.com"),    // sign-in from the directory, a regular consumer
        };
        var groups = Groups(license: [Ana, Cy, Eve], access: [Ana, Eve]);
        var rows = SeatStudio.Rows(members, uses, groups, 13);
        var s = SeatStudio.Summarize(rows, 13, new DateTime(2026, 12, 1), groups, new SeatStudio.Coverage { Building = true, Using = true });

        Assert.Equal(5, s.Members);
        Assert.Equal(2, s.Makers);           // Ana, Eve
        Assert.Equal(1, s.Partly);           // Cy: license only
        Assert.Equal(2, s.ActiveMakers);     // Ana, Ben
        Assert.Equal(1, s.RegularMakers);    // Ana
        Assert.Equal(1, s.WithoutRights);    // Ben
        Assert.Equal(1, s.MakersIdle);       // Eve
        Assert.Equal(2, s.ActiveConsumers);  // Ben, Dee
        Assert.Equal(1, s.RegularConsumers); // Dee
        Assert.Equal(0, s.NoSignIn);         // Dee's sign-in came from the directory
        Assert.Equal(["Cy"], Names(SeatStudio.Filter(rows, "partly", true)));
        Assert.Equal(["Ben"], Names(SeatStudio.Filter(rows, "without", true)));
        Assert.Equal(["Eve"], Names(SeatStudio.Filter(rows, "idle", true)));
        Assert.Equal(["Ben", "Dee"], Names(SeatStudio.Filter(rows, "using", true)));
        Assert.Equal(["Ana", "Ben"], Names(SeatStudio.Filter(rows, null, true)));
    }

    [Fact]
    public void Without_the_groups_set_nobody_is_said_to_build_without_rights()
    {
        var members = new[] { Member(Ana, "ana@contoso.com"), Member(Ben, "ben@contoso.com") };
        var groups = Groups([], [], set: false);
        var rows = SeatStudio.Rows(members, [Use(Ana, actions: 5, buildWeeks: 2)], groups, 4);
        var s = SeatStudio.Summarize(rows, 4, new DateTime(2026, 12, 1), groups, new SeatStudio.Coverage());
        Assert.False(s.GroupsSet);
        Assert.Equal(0, s.Makers);
        Assert.Equal(0, s.WithoutRights);
        Assert.Equal(1, s.ActiveMakers);
        Assert.Equal(1, s.RegularMakers);
    }

    [Fact]
    public void Each_figure_splits_by_the_directory_employee_type()
    {
        var members = new[] { Member(Ana, "ana@contoso.com"), Member(Ben, "ben@contoso.com"), Member(Cy, "cy@contoso.com") };
        var uses = new[]
        {
            new SeatStudio.Use { ObjectId = Ana, Actions = 4, BuildWeeks = 2, EmployeeType = "Employee" },
            new SeatStudio.Use { ObjectId = Ben, Uses = 9, UseWeeks = 3, EmployeeType = "Contractor" },
            new SeatStudio.Use { ObjectId = Cy, EmployeeType = "employee" },
        };
        var groups = Groups([Ana], [Ana]);
        var rows = SeatStudio.Rows(members, uses, groups, 4);
        var s = SeatStudio.Summarize(rows, 4, new DateTime(2026, 12, 1), groups, new SeatStudio.Coverage());
        var employee = s.ByType.Single(t => t.Type.Equals("Employee", StringComparison.OrdinalIgnoreCase));
        Assert.Equal((2, 1, 1, 0), (employee.Members, employee.Makers, employee.ActiveMakers, employee.ActiveConsumers));
        Assert.Equal(1, s.ByType.Single(t => t.Type == "Contractor").ActiveConsumers);
        Assert.Equal(["Ana", "Cy"], Names(SeatStudio.OfType(rows, "EMPLOYEE")));
        Assert.Equal(3, SeatStudio.OfType(rows, null).Count());
    }

    [Fact]
    public void With_the_environments_list_a_maker_is_a_person_with_an_environment()
    {
        var members = new[] { Member(Ana, "ana@contoso.com"), Member(Ben, "ben@contoso.com"), Member(Cy, "cy@contoso.com"), Member(Dee, "dee@contoso.com") };
        var uses = new[]
        {
            new SeatStudio.Use { ObjectId = Ana, HasEnvironment = true, Actions = 5, BuildWeeks = 2 }, // environment and both groups, builds
            new SeatStudio.Use { ObjectId = Ben, HasEnvironment = true },                             // environment, no groups
            new SeatStudio.Use { ObjectId = Cy, Actions = 2, BuildWeeks = 1 },                         // both groups, no environment, builds
            new SeatStudio.Use { ObjectId = Dee },
        };
        var groups = Groups([Ana, Cy], [Ana, Cy]);
        var cover = new SeatStudio.Coverage { EnvironmentsLoadedUtc = new DateTime(2026, 12, 1) };
        var rows = SeatStudio.Rows(members, uses, groups, 4, cover.Environments);
        var s = SeatStudio.Summarize(rows, 4, new DateTime(2026, 12, 1), groups, cover);
        Assert.True(s.ByEnvironment);
        Assert.Equal(2, s.Makers);             // Ana, Ben: an environment
        Assert.Equal(2, s.InAd);               // Ana, Cy: both groups
        Assert.Equal(1, s.AdNoEnvironment);    // Cy
        Assert.Equal(1, s.EnvironmentNoAd);    // Ben
        Assert.Equal(1, s.WithoutRights);      // Cy builds without an environment
        Assert.Equal(1, s.MakersIdle);         // Ben
        Assert.Equal(["Cy"], Names(SeatStudio.Filter(rows, "adnoenv", s.MakersKnown)));
        Assert.Equal(["Ben"], Names(SeatStudio.Filter(rows, "envnoad", s.MakersKnown)));
    }

    [Fact]
    public void The_list_export_is_read_by_its_headings_one_row_a_person()
    {
        const string csv = "﻿ID,Title,Request Status,Modified,Created,Created By,Environment ID,Attestation\n" +
                           "1038,Ana@Contoso.com,Environment Created,2026-12-01,2026-12-01,\"Doe, Ana\",env-1,Yes\n" +
                           "1037,ana@contoso.com,Requested,2026-11-01,2026-11-01,\"Doe, Ana\",,No\n" +
                           "1036,ben@contoso.com,Requested,2026-11-02,2026-11-02,\"Roe, Ben\",,\n" +
                           "1035,,Requested,2026-11-02,2026-11-02,Nobody,env-9,\n";
        var p = Governance.Web.Infrastructure.StudioEnvironments.Parse(csv);
        Assert.Null(p.Problem);
        Assert.Equal(2, p.Rows.Count);
        Assert.Equal(1, p.Skipped);
        var ana = p.Rows.Single(r => r.Upn == "ana@contoso.com");
        Assert.Equal(("env-1", "Environment Created", (bool?)true), (ana.EnvironmentId, ana.Status, ana.Attested));
        Assert.Null(p.Rows.Single(r => r.Upn == "ben@contoso.com").EnvironmentId);
        Assert.NotNull(Governance.Web.Infrastructure.StudioEnvironments.Parse("Name,Other\nx,y\n").Problem);
    }

    [Fact]
    public void An_unknown_list_shows_the_active_makers()
    {
        Assert.Equal("building", SeatStudio.ListKey(null));
        Assert.Equal("building", SeatStudio.ListKey("nonsense"));
        Assert.Equal("partly", SeatStudio.ListKey("partly"));
    }

    static string[] Names(IEnumerable<SeatStudio.Row> rows) => rows.Select(r => r.Holder.MemberObjectId).Select(id =>
        id == Ana ? "Ana" : id == Ben ? "Ben" : id == Cy ? "Cy" : id == Dee ? "Dee" : "Eve").OrderBy(n => n).ToArray();
}
