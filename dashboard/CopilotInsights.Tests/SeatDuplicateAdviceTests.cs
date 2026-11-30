using Governance.Application.Queries;
using Governance.Web.Infrastructure;
using Governance.Web.Pages.Reports;
using Xunit;

namespace CopilotInsights.Tests;

/// <summary>Duplicate review recommends the tracking group to keep from the hierarchy audit's result for each group.</summary>
public class SeatDuplicateAdviceTests
{
    static readonly Guid Person = Guid.NewGuid(), GroupA = Guid.NewGuid(), GroupB = Guid.NewGuid(), GroupC = Guid.NewGuid();

    static SeatAuditRow Row(Guid group, string name, string status, int? level = 2, string? potential = null) => new()
    {
        MemberObjectId = Person, GroupPublicId = group, GroupName = name, LobName = name + " LOB", Status = status, ExpectedLevel = level,
        ExpectedLeaderName = name + " leader", ActualAtLevelName = status == SeatAuditRules.Pass ? name + " leader" : "Someone else",
        PotentialGroup = potential, PotentialLeaderName = potential is null ? null : potential + " leader",
    };

    [Fact]
    public void The_one_group_that_passes_is_kept_and_the_others_removed()
    {
        var a = SeatDuplicateAdvice.For([Row(GroupA, "GroupA", SeatAuditRules.Pass), Row(GroupB, "GroupB", SeatAuditRules.Mismatch)]);
        Assert.Equal(SeatDuplicateAdvice.Keep, a.Kind);
        Assert.Equal("GroupA", a.Group);
        Assert.Contains("GroupA leader is their level 2 leader", a.Text);
        Assert.Contains("Remove from GroupB", a.Text);
    }

    [Fact]
    public void When_an_L2_and_an_L3_group_both_pass_the_deeper_L3_group_is_kept()
    {
        var a = SeatDuplicateAdvice.For([Row(GroupA, "GroupA", SeatAuditRules.Pass, 2), Row(GroupB, "GroupB", SeatAuditRules.Pass, 3)]);
        Assert.Equal(SeatDuplicateAdvice.Keep, a.Kind);
        Assert.Equal("GroupB", a.Group);
    }

    [Fact]
    public void Two_groups_passing_at_the_same_level_are_left_to_decide_by_hand()
    {
        var a = SeatDuplicateAdvice.For([Row(GroupA, "GroupA", SeatAuditRules.Pass, 2), Row(GroupB, "GroupB", SeatAuditRules.Pass, 2)]);
        Assert.Equal(SeatDuplicateAdvice.Choose, a.Kind);
        Assert.Null(a.Group);
    }

    [Fact]
    public void When_neither_group_passes_the_group_the_audit_suggests_is_recommended()
    {
        var a = SeatDuplicateAdvice.For([Row(GroupA, "GroupA", SeatAuditRules.IncorrectGroup, potential: "GroupC"), Row(GroupB, "GroupB", SeatAuditRules.Mismatch)]);
        Assert.Equal(SeatDuplicateAdvice.Move, a.Kind);
        Assert.Equal("GroupC", a.Group);
        Assert.Contains("remove from GroupA, GroupB", a.Text);
    }

    [Fact]
    public void New_hires_missing_data_and_no_match_give_no_group()
    {
        Assert.Equal(SeatDuplicateAdvice.NewHire, SeatDuplicateAdvice.For([Row(GroupA, "GroupA", SeatAuditRules.NewHire), Row(GroupB, "GroupB", SeatAuditRules.NewHire)]).Kind);
        Assert.Equal(SeatDuplicateAdvice.Missing, SeatDuplicateAdvice.For([Row(GroupA, "GroupA", SeatAuditRules.MissingData), Row(GroupB, "GroupB", SeatAuditRules.Mismatch)]).Kind);
        Assert.Equal(SeatDuplicateAdvice.NoMatch, SeatDuplicateAdvice.For([Row(GroupA, "GroupA", SeatAuditRules.Mismatch), Row(GroupB, "GroupB", SeatAuditRules.DifferentLevel)]).Kind);
        Assert.Equal(SeatDuplicateAdvice.NotAudited, SeatDuplicateAdvice.For([]).Kind);
    }

    [Fact]
    public void Only_people_in_two_or_more_tracking_groups_get_advice()
    {
        var other = Guid.NewGuid();
        var people = new[]
        {
            new SeatMultiGroupRow { MemberObjectId = Person, TrackingGroupCount = 2 },
            new SeatMultiGroupRow { MemberObjectId = other, TrackingGroupCount = 1, LicenseSourceCount = 2 },
        };
        var advice = SeatMultipleGroupsModel.AdviceFor(people, [Row(GroupA, "GroupA", SeatAuditRules.Pass), Row(GroupB, "GroupB", SeatAuditRules.Mismatch)]);
        Assert.Single(advice);
        Assert.Equal("GroupA", advice[Person].Group);
    }
}
