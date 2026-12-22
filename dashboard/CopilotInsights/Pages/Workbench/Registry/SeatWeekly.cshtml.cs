using System.Globalization;
using Governance.Application;
using Governance.Application.Commands;
using Governance.Application.Queries;
using Governance.Application.Seats;
using Governance.Domain;
using Governance.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Governance.Web.Pages.Registry;

/// <summary>
/// The weekly reservation (?week=yyyy-MM-dd, the Friday ending it): each line of business's Copilot seats over a
/// Saturday-to-Friday week, as the weekly Copilot report counts weeks, against the same reservation as the months. A
/// line pays the larger of its peak in the week and its reservation at the weekly rate (the monthly rate times 12, over
/// 52). From the Monday after the week, each line is certified by its seat admin or business owner, or every line by
/// the Platform Owner; certified, it never changes unless the Platform Owner reopens it. Open to whoever opens Copilot
/// seats, each seeing the lines of business they see there.
/// </summary>
public class SeatWeeklyModel(SeatQueries seats, SeatCommands commands) : GovPage
{
    [BindProperty(SupportsGet = true, Name = "week")] public string? WeekText { get; set; }
    public IReadOnlyList<DateTime> Weeks { get; private set; } = Array.Empty<DateTime>();
    public SeatWeekView? View { get; private set; }
    /// <summary>The lines this person sees: every line, or those of their lines of business.</summary>
    public IReadOnlyList<SeatWeekLine> Lines { get; private set; } = Array.Empty<SeatWeekLine>();
    public bool SeesAll => SeatAccess.SeesAll(Principal);
    public bool IsPlatformOwner => Principal.HasRole(Roles.PlatformOwner);

    /// <summary>Whether this person certifies a line: the Platform Owner any line; a seat admin or business owner their own line of business's.</summary>
    public bool CanCertify(SeatWeekLine l) => IsPlatformOwner
        || l.FundingOwnerId is int fo && Principal.Roles.Any(r => SeatCommands.WeekCertifierRoles.Contains(r.RoleCode) && r.ScopeId == fo);

    /// <summary>The week a date names: the Friday ending it. Pure.</summary>
    public static DateTime? ParseWeek(string? text)
        => DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? SeatWeeks.WeekEnding(d) : null;

    /// <summary>The week shown when none is asked for: the last one ended (the one to certify), else the week in progress. Pure.</summary>
    public static DateTime? DefaultWeek(IReadOnlyList<DateTime> weeks) => weeks.Count > 1 ? weeks[1] : weeks.Count == 1 ? weeks[0] : null;

    private async Task LoadAsync()
    {
        Weeks = await seats.SeatWeeksAsync();
        var asked = ParseWeek(WeekText);
        var week = asked is DateTime a && Weeks.Contains(a) ? a : DefaultWeek(Weeks);
        if (week is not DateTime w) return;
        View = await seats.SeatWeekAsync(w);
        var scope = SeatAccess.Scope(Principal);
        Lines = scope is null ? View.Lines : View.Lines.Where(l => l.FundingOwnerId is int fo && scope.Contains(fo)).ToList();
    }

    public async Task<IActionResult> OnGetAsync()
    {
        if (!SeatsModel.CanOpen(Principal)) return Forbid();
        await LoadAsync();
        return Page();
    }

    public async Task<IActionResult> OnGetCsvAsync()
    {
        if (!SeatsModel.CanOpen(Principal)) return Forbid();
        await LoadAsync();
        var v = View;
        return Csv(Lines.Select(l => new
        {
            WeekStart = v!.WeekStart.ToString("yyyy-MM-dd"), WeekEnding = v.WeekEnding.ToString("yyyy-MM-dd"), l.Status, Lob = l.Name, l.TrackingGroup,
            Kind = l.IsNoLob ? "No line of business" : l.IsCentralCost ? "Central cost" : "Charged",
            ReservedLicenses = l.Reserved, PeakSeats = l.PeakSeats, LowSeats = l.LowSeats, AverageSeats = l.AvgSeats, WeekEndSeats = l.WeekEndSeats,
            ChargedSeats = l.ChargeSeats, WeeklyCharge = l.Charge, Overage = l.Overage, DaysMeasured = l.DaysMeasured, WeeklyRate = l.Rate, l.Currency,
            CertifiedBy = l.CertifiedByName, Certified = l.CertifiedUtc?.ToString("yyyy-MM-dd HH:mm"),
        }), v is null ? "weekly-reservation" : $"weekly-reservation-{v.WeekEnding:yyyy-MM-dd}");
    }

    /// <summary>Certifies one line of an ended week (line=FO:id or NOLOB), or with no line every line (the Platform Owner).</summary>
    public Task<IActionResult> OnPostCertifyAsync(string week, string? line, string? reason)
        => ParseWeek(week) is DateTime w
            ? Act(() => commands.CertifySeatWeekAsync(Idem, w, string.IsNullOrEmpty(line) ? null : line, reason),
                n => $"The week {w.AddDays(-6):d MMM} to {w:d MMM yyyy}: {n} line{(n == "1" ? "" : "s")} certified. Their figures are kept as they are now.",
                _ => RedirectToPage(new { week = w.ToString("yyyy-MM-dd") }))
            : Task.FromResult<IActionResult>(BadRequest());

    /// <summary>Reopens one certified line of a week, or every line (the Platform Owner, with a reason).</summary>
    public Task<IActionResult> OnPostReopenAsync(string week, string? line, string? reason)
        => ParseWeek(week) is DateTime w
            ? Act(() => commands.ReopenSeatWeekAsync(Idem, w, string.IsNullOrEmpty(line) ? null : line, reason),
                n => $"The week {w.AddDays(-6):d MMM} to {w:d MMM yyyy}: {n} line{(n == "1" ? "" : "s")} reopened, built from its days again.",
                _ => RedirectToPage(new { week = w.ToString("yyyy-MM-dd") }))
            : Task.FromResult<IActionResult>(BadRequest());
}
