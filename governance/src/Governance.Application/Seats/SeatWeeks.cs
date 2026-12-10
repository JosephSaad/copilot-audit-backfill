using Governance.Application.Data;

namespace Governance.Application.Seats;

/// <summary>One line of a week: a line of business (FO:id) or the seats no tracking group claims (NOLOB), certified or a draft.</summary>
public sealed class SeatWeekLine
{
    public string RowKey { get; init; } = "";
    public int? FundingOwnerId { get; init; }
    public Guid? PublicId { get; init; }
    public string Name { get; init; } = "";
    public string? TrackingGroup { get; init; }
    public bool IsCentralCost { get; init; }
    public bool IsNoLob => RowKey == SeatMonths.NoLobKey;
    /// <summary>Charged to the line of business: not central cost and not No LOB.</summary>
    public bool Charged => !IsNoLob && !IsCentralCost;
    public int Reserved { get; init; }
    public int PeakSeats { get; init; }
    public int LowSeats { get; init; }
    public decimal AvgSeats { get; init; }
    public int WeekEndSeats { get; init; }
    public int DaysMeasured { get; init; }
    public int ChargeSeats { get; init; }
    public decimal Charge { get; init; }
    public decimal Overage { get; init; }
    /// <summary>CERTIFIED or DRAFT.</summary>
    public string Status { get; init; } = "DRAFT";
    public bool Certified => Status == "CERTIFIED";
    public string? CertifiedByName { get; init; }
    public DateTime? CertifiedUtc { get; init; }
    public string? Reason { get; init; }
    /// <summary>What the seats cost at the rate even where nobody is charged: the peak for central cost and No LOB.</summary>
    /// <summary>The weekly rate a seat this line is charged at: the one it was certified at, else today's.</summary>
    public decimal Rate { get; init; }
    public string Currency { get; init; } = "USD";
    /// <summary>What the line costs at its own rate: its charge, or for central cost and No LOB its peak at the rate.</summary>
    public decimal Cost() => Charged ? Charge : Math.Round(PeakSeats * Rate, 2);
}

/// <summary>A Saturday-to-Friday week of seats: each line certified (frozen) or a draft built from the days measured so far.</summary>
public sealed class SeatWeekView
{
    /// <summary>The Friday that ends the week.</summary>
    public DateTime WeekEnding { get; init; }
    public DateTime WeekStart => WeekEnding.AddDays(-6);
    /// <summary>NOT_TRACKED (before Seats.TrackingStart), else OPEN.</summary>
    public string Status { get; init; } = "OPEN";
    public bool Tracked => Status != "NOT_TRACKED";
    /// <summary>The Friday is over.</summary>
    public bool Ended { get; init; }
    /// <summary>A line can be certified: from the Monday after the week (<see cref="SeatWeeks.CertifyFrom"/>).</summary>
    public bool CertifyOpen { get; init; }
    public int DaysMeasured { get; init; }
    /// <summary>The days that could have been measured: from the tracking start (or the Saturday) to today (or the Friday).</summary>
    public int DaysExpected { get; init; }
    public IReadOnlyList<DateTime> MissingDays { get; init; } = Array.Empty<DateTime>();
    /// <summary>The weekly rate: the monthly rate a seat times 12, over 52.</summary>
    public decimal Rate { get; init; }
    public string Currency { get; init; } = "USD";
    public IReadOnlyList<SeatWeekLine> Lines { get; init; } = Array.Empty<SeatWeekLine>();
    public bool AllCertified => Lines.Count > 0 && Lines.All(l => l.Certified);
    public decimal ChargedToLobs => Lines.Where(l => l.Charged).Sum(l => l.Charge);
}

/// <summary>
/// Seats week by week, Saturday to Friday as the weekly Copilot report counts them, from the same days the months are
/// built from. A line of business pays the larger of its peak in the week and its reservation, at the weekly rate (the
/// monthly rate times 12, over 52); the overage is the peak above the reservation. Each line is certified on its own,
/// by its seat admin or business owner, or every line by the Platform Owner, from the Monday after the week; once
/// certified, it is frozen in core.SeatWeek. The months are built and certified as before, apart from the weeks.
/// </summary>
public static class SeatWeeks
{
    /// <summary>The Friday that ends the week holding <paramref name="day"/> (the day itself on a Friday). Pure.</summary>
    public static DateTime WeekEnding(DateTime day)
    {
        var d = day.Date;
        return d.AddDays(((int)DayOfWeek.Friday - (int)d.DayOfWeek + 7) % 7);
    }

    /// <summary>The Friday ending the last whole week before <paramref name="today"/> (a week is whole once its Friday is over). Pure.</summary>
    public static DateTime LastEnded(DateTime today) => WeekEnding(today.Date).AddDays(-7);

    /// <summary>The first day a week can be certified: the Monday after its Friday, once the weekend's reads are in. Pure.</summary>
    public static DateTime CertifyFrom(DateTime weekEnding) => weekEnding.Date.AddDays(3);

    /// <summary>The weekly rate a seat: the monthly rate times 12, over 52, to four places. Pure.</summary>
    public static decimal WeeklyRate(decimal monthly) => Math.Round(monthly * 12m / 52m, 4);

    /// <summary>A line's row key, or null when the text is not one (FO:id or NOLOB). Pure.</summary>
    public static string? RowKey(string? key)
        => key == SeatMonths.NoLobKey ? key
           : key is not null && key.StartsWith("FO:", StringComparison.Ordinal) && int.TryParse(key.AsSpan(3), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id) && id > 0
               ? SeatMonths.LobKey(id) : null;

    /// <summary>The weeks from the tracking start's week to this week, newest first.</summary>
    public static async Task<IReadOnlyList<DateTime>> WeeksAsync(Uow uow, DateTime utcNow)
    {
        var start = WeekEnding(await SeatMonths.TrackingStartAsync(uow));
        var now = WeekEnding(await SeatMonths.LocalTodayAsync(uow, utcNow));
        var list = new List<DateTime>();
        for (var w = now; w >= start; w = w.AddDays(-7)) list.Add(w);
        return list;
    }

    /// <summary>A week as it stands: each certified line as it was frozen, every other line built from the week's days up to today.</summary>
    public static async Task<SeatWeekView> WeekAsync(Uow uow, DateTime weekEnding, DateTime utcNow, SeatSettings settings)
    {
        weekEnding = WeekEnding(weekEnding);
        var today = await SeatMonths.LocalTodayAsync(uow, utcNow);
        var start = await SeatMonths.TrackingStartAsync(uow);
        var rate = WeeklyRate(settings.RatePerSeatMonth);
        if (weekEnding < start)
            return new SeatWeekView { WeekEnding = weekEnding, Status = "NOT_TRACKED", Rate = rate, Currency = settings.Currency, Ended = weekEnding < today };
        var from = weekEnding.AddDays(-6) < start ? start : weekEnding.AddDays(-6);
        var to = weekEnding < today ? weekEnding : today;
        var (drafts, measured, _) = await SeatMonths.LinesAsync(uow, from, to, rate);
        var frozen = (await uow.QueryAsync<SeatWeekLine>(
            """
            SELECT w.RowKey, w.FundingOwnerId, fo.PublicId, w.Name, w.TrackingGroup, w.IsCentralCost, w.Reserved, w.PeakSeats, w.LowSeats, w.AvgSeats,
                   w.WeekEndSeats, w.DaysMeasured, w.ChargeSeats, w.Charge, w.Overage, w.Rate, w.Currency, 'CERTIFIED' AS Status, p.DisplayName AS CertifiedByName, w.CertifiedUtc, w.Reason
            FROM core.SeatWeek w LEFT JOIN core.FundingOwner fo ON fo.FundingOwnerId = w.FundingOwnerId LEFT JOIN sec.Person p ON p.PersonId = w.CertifiedByPersonId
            WHERE w.WeekEnding = @weekEnding
            """, new { weekEnding })).ToDictionary(l => l.RowKey);
        var lines = drafts.Select(d => frozen.GetValueOrDefault(d.RowKey) ?? Draft(d, rate, settings.Currency))
            .Concat(frozen.Values.Where(f => drafts.All(d => d.RowKey != f.RowKey)))
            .OrderBy(l => l.IsNoLob ? 1 : 0).ThenBy(l => l.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        var missing = new List<DateTime>();
        for (var d = from; d <= to; d = d.AddDays(1)) if (!measured.Contains(d)) missing.Add(d);
        return new SeatWeekView
        {
            WeekEnding = weekEnding, Ended = weekEnding < today, CertifyOpen = today >= CertifyFrom(weekEnding),
            DaysMeasured = measured.Count, DaysExpected = to < from ? 0 : (int)(to - from).TotalDays + 1, MissingDays = missing,
            Rate = rate, Currency = settings.Currency, Lines = lines,
        };
    }

    /// <summary>A draft line of a week from its days, at today's weekly rate: the charge and overage to the cent. Pure.</summary>
    public static SeatWeekLine Draft(SeatMonthLine d, decimal rate, string currency) => new()
    {
        RowKey = d.RowKey, FundingOwnerId = d.FundingOwnerId, PublicId = d.PublicId, Name = d.Name, TrackingGroup = d.TrackingGroup, IsCentralCost = d.IsCentralCost,
        Reserved = d.Reserved, PeakSeats = d.PeakSeats, LowSeats = d.LowSeats, AvgSeats = d.AvgSeats, WeekEndSeats = d.MonthEndSeats, DaysMeasured = d.DaysMeasured,
        ChargeSeats = d.ChargeSeats, Charge = Math.Round(d.Charge, 2), Overage = Math.Round(d.Overage, 2), Rate = rate, Currency = currency,
    };

    /// <summary>One line of business's weeks, newest first, each as the week shows it: for its own page.</summary>
    public static async Task<IReadOnlyList<(SeatWeekView Week, SeatWeekLine? Line)>> LobWeeksAsync(Uow uow, int fundingOwnerId, int count, DateTime utcNow, SeatSettings settings)
    {
        var key = SeatMonths.LobKey(fundingOwnerId);
        var list = new List<(SeatWeekView, SeatWeekLine?)>();
        foreach (var w in (await WeeksAsync(uow, utcNow)).Take(count))
        {
            var view = await WeekAsync(uow, w, utcNow, settings);
            list.Add((view, view.Lines.FirstOrDefault(l => l.RowKey == key)));
        }
        return list;
    }

    /// <summary>Freezes a line of a week as it stands.</summary>
    public static Task FreezeAsync(Uow uow, SeatWeekView view, SeatWeekLine l, int? personId, string? reason)
        => uow.ExecuteAsync(
            """
            INSERT core.SeatWeek (WeekEnding, RowKey, FundingOwnerId, Name, TrackingGroup, IsCentralCost, Reserved, PeakSeats, LowSeats, AvgSeats, WeekEndSeats,
                                  DaysMeasured, DaysInWeek, ChargeSeats, Rate, Currency, Charge, Overage, Reason, CertifiedByPersonId)
            VALUES (@WeekEnding, @RowKey, @FundingOwnerId, @Name, @TrackingGroup, @IsCentralCost, @Reserved, @PeakSeats, @LowSeats, @AvgSeats, @WeekEndSeats,
                    @DaysMeasured, @DaysExpected, @ChargeSeats, @Rate, @Currency, @Charge, @Overage, @reason, @personId)
            """,
            new
            {
                view.WeekEnding, l.RowKey, l.FundingOwnerId, l.Name, l.TrackingGroup, l.IsCentralCost, l.Reserved, l.PeakSeats, l.LowSeats, l.AvgSeats, l.WeekEndSeats,
                l.DaysMeasured, view.DaysExpected, l.ChargeSeats, l.Rate, l.Currency, l.Charge, l.Overage, reason, personId,
            });
}
