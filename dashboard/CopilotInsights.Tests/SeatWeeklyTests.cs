using Governance.Application.Queries;
using Governance.Web.Infrastructure;
using Governance.Web.Pages.Registry;
using Xunit;

namespace CopilotInsights.Tests;

/// <summary>
/// A line of business's people list by their Copilot use in the weeks chosen (Inactive, Low use, interactions and active
/// days), and the weekly reservation: who opens it, whose lines they see, who certifies a week.
/// </summary>
public class SeatWeeklyTests
{
    static string Repo(params string[] path)
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine([d.FullName, .. path]))) return File.ReadAllText(Path.Combine([d.FullName, .. path]));
        throw new FileNotFoundException(string.Join('/', path));
    }

    static readonly Guid Ana = Guid.NewGuid(), Ben = Guid.NewGuid(), Cy = Guid.NewGuid(), Dee = Guid.NewGuid(), Eve = Guid.NewGuid();
    static readonly DateTime From = new(2026, 9, 12);
    static SeatHolderRow H(Guid id, string upn, bool seat, DateTime? last = null) => new() { MemberObjectId = id, UserPrincipalName = upn, HasSeat = seat, LastActivityDate = last };
    static readonly SeatHolderRow[] All =
    [
        H(Ana, "ana@contoso.com", true, new DateTime(2026, 12, 1)),    // 40 interactions: active
        H(Ben, "ben@contoso.com", true, new DateTime(2026, 11, 20)),   // 3 interactions: low use
        H(Cy, "cy@contoso.com", true, new DateTime(2026, 6, 1)),       // none in the weeks: inactive
        H(Dee, "dee@contoso.com", true),                               // never used: inactive
        H(Eve, "eve@contoso.com", false),                              // no seat
    ];
    static readonly Dictionary<Guid, SeatUsage.Use> Use = new()
    {
        [Ana] = new() { ObjectId = Ana, Interactions = 40, ActiveDays = 12 },
        [Ben] = new() { ObjectId = Ben, Interactions = 3, ActiveDays = 2 },
    };
    static string[] List(string? filter, bool covered = true) => SeatLobModel.Filter(All, filter, Use, From, 10, covered).Select(h => h.UserPrincipalName!).ToArray();

    [Fact]
    public void The_tabs_come_in_order_with_low_use_after_inactive()
        => Assert.Equal(["seat", "inactive", "low", "noseat", "all"], SeatLobModel.Lists.Select(l => l.Key));

    [Fact]
    public void Each_list_by_the_use_in_the_weeks()
    {
        Assert.Equal(["ana@contoso.com", "ben@contoso.com", "cy@contoso.com", "dee@contoso.com"], List(null));
        Assert.Equal(["cy@contoso.com", "dee@contoso.com"], List("inactive"));
        Assert.Equal(["ben@contoso.com"], List("low"));
        Assert.Equal(["eve@contoso.com"], List("noseat"));
        Assert.Equal(5, List("all").Length);
    }

    [Fact]
    public void Low_use_is_under_the_setting_and_never_inactive_too()
    {
        Assert.True(SeatUsage.Low(All[1], Use[Ben], From, 10, true));
        Assert.False(SeatUsage.Low(All[1], Use[Ben], From, 3, true));    // 3 is not fewer than 3
        Assert.False(SeatUsage.Low(All[2], null, From, 10, true));       // inactive, not low
        Assert.False(SeatUsage.Low(All[4], null, From, 10, true));       // no seat
        Assert.False(SeatUsage.Low(All[0], null, From, 10, true));       // used Copilot, but AI Insights has no record of the sign-in
        Assert.True(SeatUsage.Low(All[0], new() { ObjectId = Ana }, From, 10, true));   // known to AI Insights, no interaction in the weeks
    }

    [Fact]
    public void Without_ai_insights_records_low_use_lists_nobody_and_inactive_goes_by_the_usage_report()
    {
        Assert.Empty(List("low", covered: false));
        // Ana's usage report shows December: not inactive even with no AI Insights record of her.
        Assert.False(SeatUsage.Inactive(All[0], null, From));
        Assert.True(SeatUsage.Inactive(All[2], null, From));
    }

    [Fact]
    public void The_use_columns_sort_by_interactions_and_active_days()
    {
        var keys = SeatLobModel.HolderKeys(Use);
        Assert.Equal(40L, keys["n"](All[0]));
        Assert.Equal(-1L, keys["n"](All[3]));   // not in AI Insights: below a known 0
        Assert.Equal(2, keys["days"](All[1]));
    }

    [Fact]
    public void The_weeks_are_whole_saturday_to_friday_weeks()
    {
        var (from, to) = SeatUsage.Period(13, new DateTime(2026, 12, 9));
        Assert.Equal((DayOfWeek.Saturday, DayOfWeek.Friday), (from.DayOfWeek, to.DayOfWeek));
        Assert.Equal(13 * 7 - 1, (to - from).Days);
        Assert.True(to < new DateTime(2026, 12, 9));
    }

    [Theory]
    [InlineData("2026-12-09", "2026-12-11")]   // any day names the week ending on its Friday
    [InlineData("2026-12-11", "2026-12-11")]
    [InlineData("11/12/2026", null)]
    [InlineData(null, null)]
    public void A_week_is_asked_for_by_any_day_in_it(string? text, string? friday)
        => Assert.Equal(friday is null ? null : DateTime.Parse(friday), SeatWeeklyModel.ParseWeek(text));

    [Fact]
    public void The_week_shown_first_is_the_last_one_ended()
    {
        DateTime[] weeks = [new(2026, 12, 18), new(2026, 12, 11), new(2026, 12, 4)];
        Assert.Equal(new DateTime(2026, 12, 11), SeatWeeklyModel.DefaultWeek(weeks));
        Assert.Equal(new DateTime(2026, 12, 18), SeatWeeklyModel.DefaultWeek([new(2026, 12, 18)]));
        Assert.Null(SeatWeeklyModel.DefaultWeek([]));
    }

    [Fact]
    public void Whoever_opens_copilot_seats_opens_the_weekly_reservation_seeing_only_their_lines()
    {
        var page = Repo("dashboard", "CopilotInsights", "Pages", "Workbench", "Registry", "SeatWeekly.cshtml.cs");
        Assert.Equal(2, page.Split("if (!SeatsModel.CanOpen(Principal)) return Forbid();").Length - 1);   // the page and its CSV
        Assert.Contains("var scope = SeatAccess.Scope(Principal);", page);
        Assert.Contains("Lines = scope is null ? View.Lines : View.Lines.Where(l => l.FundingOwnerId is int fo && scope.Contains(fo)).ToList();", page);
        Assert.Contains("SeatCommands.WeekCertifierRoles.Contains(r.RoleCode) && r.ScopeId == fo", page);
        Assert.StartsWith("@page \"/workbench/Registry/Seats/Weekly\"", Repo("dashboard", "CopilotInsights", "Pages", "Workbench", "Registry", "SeatWeekly.cshtml"));
    }

    [Fact]
    public void A_line_of_business_page_certifies_only_its_own_week()
    {
        var page = Repo("dashboard", "CopilotInsights", "Pages", "Workbench", "Registry", "Seats.cshtml.cs");
        Assert.Contains("public bool CanCertifyWeek => HasLobRole(SeatCommands.WeekCertifierRoles) || Principal.HasRole(Roles.PlatformOwner);", page);
        Assert.Contains("commands.CertifySeatWeekAsync(Idem, w, Governance.Application.Seats.SeatMonths.LobKey(d.FundingOwnerId), reason)", page);
        // The command checks the roles again from the database, line by line.
        var cmd = Repo("governance", "src", "Governance.Application", "Commands", "SeatCommands.cs");
        Assert.Contains("if (!WeekCertifierRoles.Any(mine.Contains)) throw new DomainException(", cmd);
        Assert.Contains("if (key is null && !platform) throw new DomainException(", cmd);
        Assert.Contains("if (!await IsPlatformOwnerAsync(uow)) throw new DomainException(\"Only the Platform Owner reopens a certified week.\");", cmd);
    }

    [Fact]
    public void The_use_columns_are_read_in_one_go_for_the_whole_tracking_group()
    {
        var page = Repo("dashboard", "CopilotInsights", "Pages", "Workbench", "Registry", "Seats.cshtml.cs");
        Assert.Equal(2, page.Split("await ReadUsageAsync(d.Holders);").Length - 1);   // the page and its CSV, once each
        var sql = Repo("dashboard", "CopilotInsights", "Workbench", "SeatUsage.cs");
        Assert.Contains("JOIN dash.UserWeek AS w ON w.UserKey = u.UserKey AND w.WeekEnding BETWEEN @first AND @last", sql);
    }
}
