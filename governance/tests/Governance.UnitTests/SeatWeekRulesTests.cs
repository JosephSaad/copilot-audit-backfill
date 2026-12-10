using Governance.Application.Commands;
using Governance.Application.Queries;
using Governance.Application.Seats;
using Governance.Domain;

namespace Governance.UnitTests;

/// <summary>The weekly reservation's weeks (Saturday to Friday), its rate, its lines and who certifies them.</summary>
public class SeatWeekRulesTests
{
    [Theory]
    [InlineData("2026-12-05", "2026-12-11")]   // Saturday: the first day of the week
    [InlineData("2026-12-09", "2026-12-11")]
    [InlineData("2026-12-11", "2026-12-11")]   // Friday: the last
    [InlineData("2026-12-12", "2026-12-18")]
    [InlineData("2026-12-26", "2027-01-01")]   // across the year
    public void A_week_runs_saturday_to_friday(string day, string friday)
        => Assert.Equal(DateTime.Parse(friday), SeatWeeks.WeekEnding(DateTime.Parse(day)));

    [Theory]
    [InlineData("2026-12-12", "2026-12-11")]   // the Saturday after: last week has ended
    [InlineData("2026-12-14", "2026-12-11")]
    [InlineData("2026-12-11", "2026-12-04")]   // the Friday itself is still in its week
    public void The_last_week_ended(string today, string friday)
        => Assert.Equal(DateTime.Parse(friday), SeatWeeks.LastEnded(DateTime.Parse(today)));

    [Fact]
    public void A_week_is_certified_from_the_monday_after_it()
    {
        Assert.Equal(new DateTime(2026, 12, 14), SeatWeeks.CertifyFrom(new DateTime(2026, 12, 11)));
        Assert.Equal(DayOfWeek.Monday, SeatWeeks.CertifyFrom(new DateTime(2026, 12, 11)).DayOfWeek);
    }

    [Theory]
    [InlineData("30.00", "6.9231")]   // the monthly rate times 12, over 52
    [InlineData("52.00", "12.0000")]
    [InlineData("0", "0")]
    public void The_weekly_rate(string monthly, string weekly)
        => Assert.Equal(decimal.Parse(weekly), SeatWeeks.WeeklyRate(decimal.Parse(monthly)));

    [Theory]
    [InlineData("FO:12", "FO:12")]
    [InlineData("NOLOB", "NOLOB")]
    [InlineData("FO:x", null)]
    [InlineData("TENANT", null)]   // the tenant row is not a line
    [InlineData("", null)]
    [InlineData(null, null)]
    public void A_line_is_a_line_of_business_or_no_lob(string? key, string? kept) => Assert.Equal(kept, SeatWeeks.RowKey(key));

    [Fact]
    public void A_draft_week_rounds_its_charge_to_cents()
    {
        var l = SeatWeeks.Draft(new SeatMonthLine { RowKey = "FO:1", FundingOwnerId = 1, Name = "Contoso line", Reserved = 50, PeakSeats = 60, LowSeats = 40,
            ChargeSeats = 60, Charge = 415.386m, Overage = 69.231m }, 6.9231m, "CAD");
        Assert.Equal((415.39m, 69.23m, "DRAFT", false, 6.9231m, "CAD"), (l.Charge, l.Overage, l.Status, l.Certified, l.Rate, l.Currency));
    }

    [Fact]
    public void Central_cost_and_no_lob_cost_their_peak_at_their_own_rate()
    {
        var central = SeatWeeks.Draft(new SeatMonthLine { RowKey = "FO:2", FundingOwnerId = 2, Name = "Central", IsCentralCost = true, PeakSeats = 10, Charge = 0m }, 6.9231m, "USD");
        Assert.Equal(69.23m, central.Cost());
        var certified = new SeatWeekLine { RowKey = "NOLOB", Name = "No LOB", PeakSeats = 10, Rate = 5m, Status = "CERTIFIED" };
        Assert.Equal(50m, certified.Cost());   // the rate it was certified at, whatever the rate is now
    }

    [Fact]
    public void Its_seat_admins_and_business_owners_certify_a_week_and_nobody_else_on_the_line()
    {
        Assert.Equal([SeatAccess.LobSeatAdmin, Roles.LobBusinessOwner, Roles.SharedServiceOwner], SeatCommands.WeekCertifierRoles);
        Assert.DoesNotContain(Roles.DelegatedApprover, SeatCommands.WeekCertifierRoles);
        Assert.DoesNotContain(Roles.LobFinancePartner, SeatCommands.WeekCertifierRoles);
    }
}
