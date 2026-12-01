using Governance.Application.Queries;
using Governance.Web.Infrastructure;
using Xunit;

namespace CopilotInsights.Tests;

/// <summary>Copilot Studio by line of business: access is the seat, use is building, regular is half the weeks.</summary>
public class SeatStudioTests
{
    static SeatHolderRow Holder(string? upn, bool seat = true) => new() { MemberObjectId = Guid.NewGuid(), UserPrincipalName = upn, HasSeat = seat };
    static SeatStudio.Use Use(string upn, int actions, int weeks, int created = 0) => new() { Upn = upn, ActionsInPeriod = actions, WeeksActive = weeks, AgentsCreated = created };

    [Fact]
    public void The_period_is_one_of_the_offered_weeks_and_regular_is_half_of_them()
    {
        Assert.Equal(13, SeatStudio.Weeks(null));
        Assert.Equal(13, SeatStudio.Weeks(7));
        Assert.Equal(4, SeatStudio.Weeks(4));
        Assert.Equal(26, SeatStudio.Weeks(26));
        Assert.Equal(2, SeatStudio.RegularWeeks(4));
        Assert.Equal(7, SeatStudio.RegularWeeks(13));
        Assert.Equal(13, SeatStudio.RegularWeeks(26));
        // The last 4 x 7 days, today included.
        Assert.Equal(new DateTime(2026, 11, 4), SeatStudio.From(new DateTime(2026, 12, 1, 15, 30, 0), 4));
    }

    [Fact]
    public void Access_is_the_seat_holders_with_a_sign_in_once_each()
    {
        var access = SeatStudio.Access([Holder("a@contoso.com"), Holder("A@contoso.com"), Holder("b@contoso.com", seat: false), Holder(null)]);
        Assert.Single(access);
    }

    [Fact]
    public void Building_is_matched_by_sign_in_whatever_the_case_and_summed_up()
    {
        var holders = new[] { Holder("Ana@contoso.com"), Holder("ben@contoso.com"), Holder("cy@contoso.com"), Holder("dee@contoso.com", seat: false) };
        var uses = new[] { Use("ana@contoso.com", 40, 9, created: 2), Use("ben@contoso.com", 3, 1), Use("dee@contoso.com", 50, 13, created: 5) };
        var rows = SeatStudio.Rows(holders, uses, 13);
        var s = SeatStudio.Summarize(rows, 13, new SeatStudio.Coverage { Loaded = true });
        Assert.Equal(3, s.Access);     // dee has no seat
        Assert.Equal(2, s.Built);
        Assert.Equal(1, s.Regular);    // ana: 9 of 13 weeks
        Assert.Equal(1, s.Ever);
        Assert.Equal(["Ana@contoso.com"], SeatStudio.Filter(rows, "regular").Select(r => r.Holder.UserPrincipalName));
        Assert.Equal(["cy@contoso.com"], SeatStudio.Filter(rows, "none").Select(r => r.Holder.UserPrincipalName));
        Assert.Equal(2, SeatStudio.Filter(rows, null).Count());
        Assert.Equal(3, SeatStudio.Filter(rows, "all").Count());
    }
}
