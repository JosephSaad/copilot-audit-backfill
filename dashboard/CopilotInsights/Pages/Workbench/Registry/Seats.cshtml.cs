using Governance.Application;
using Governance.Application.Data;
using Governance.Application.Queries;
using Governance.Domain;
using Governance.Web.Infrastructure;
using Governance.Application.Commands;
using Governance.Application.Queries;
using Microsoft.AspNetCore.Mvc;

namespace Governance.Web.Pages.Registry;

/// <summary>Copilot seats across LOBs: what is bought, reserved and assigned, and what is left.</summary>
public class SeatsModel(SeatQueries seats, CopilotInsights.Infrastructure.Db insights) : GovPage
{
    [BindProperty(SupportsGet = true, Name = "show")] public string? Show { get; set; }
    public SeatSummary Summary { get; private set; } = new();
    public IReadOnlyList<SeatLobRow> Lobs { get; private set; } = Array.Empty<SeatLobRow>();
    /// <summary>Seats no LOB claims: this page of them (50), and how many in all.</summary>
    public IReadOnlyList<SeatHolderRow> Unattributed { get; private set; } = Array.Empty<SeatHolderRow>();
    public int UnattributedTotal { get; private set; }
    public int UnattributedPages => Math.Max(1, (UnattributedTotal + SeatLobModel.HolderPageSize - 1) / SeatLobModel.HolderPageSize);
    public IReadOnlyDictionary<string, (string Name, string Upn)> DirectoryNames { get; private set; } = new Dictionary<string, (string Name, string Upn)>();
    public string NameOf(SeatHolderRow h) => SeatNames.NameOf(h, DirectoryNames);
    public string UpnOf(SeatHolderRow h) => SeatNames.UpnOf(h, DirectoryNames);
    public bool SeesAll => SeatAccess.SeesAll(Principal);
    /// <summary>The Platform Owner, who names or changes any line's business owner: the list links to it. A business owner does it on their own line's page.</summary>
    public bool ChangesOwners => Principal.HasRole(Roles.PlatformOwner);

    public static bool CanOpen(Governance.Web.Infrastructure.WebPrincipal p) => p.SeesRegistry && (SeatAccess.SeesAll(p) || p.FundingOwnersWith(SeatAccess.View).Any());

    /// <summary>Where a name in the seats no line claims may lead: Person record, else Seat holder details for a central seat role.</summary>
    public SeatPersonLinks.Choice Links { get; private set; } = SeatPersonLinks.Choice.None;

    /// <summary>
    /// A holder no line of business claims: their Person record where the viewer may open it, else their Seat holder
    /// details for a central seat role, over the seat lists' usual weeks (this list has no weeks of its own); else null.
    /// </summary>
    public string? RecordHref(SeatHolderRow h)
    {
        var (from, to) = SeatUsage.Period(SeatStudio.Weeks(null), DateTime.UtcNow.Date);
        return Links.Href(UpnOf(h), Links.Manages(null), from, to);
    }

    public async Task<IActionResult> OnGetAsync()
    {
        if (!CanOpen(Principal)) return Forbid();
        Summary = await seats.SummaryAsync();
        Lobs = await seats.LobsAsync();
        if (Show == "nolob" && SeesAll)
        {
            var all = ListSort.By((await seats.UnattributedAsync()).OrderBy(h => h.UserPrincipalName ?? "\uffff", StringComparer.OrdinalIgnoreCase), Sort, Desc, SeatLobModel.HolderKeys(new Dictionary<Guid, SeatUsage.Use>())).ToList();
            UnattributedTotal = all.Count;
            PageNo = Math.Clamp(PageNo, 1, UnattributedPages);
            Unattributed = all.Skip((PageNo - 1) * SeatLobModel.HolderPageSize).Take(SeatLobModel.HolderPageSize).ToList();
            DirectoryNames = await SeatNames.ForAsync(insights, Log, Unattributed);
            Links = await SeatPersonLinks.ForAsync(HttpContext, Principal, Log);
        }
        return Page();
    }

    public async Task<IActionResult> OnGetCsvAsync()
    {
        if (!CanOpen(Principal)) return Forbid();
        if (Show == "nolob")
        {
            if (!SeesAll) return Forbid();
            var all = await seats.UnattributedAsync();
            DirectoryNames = await SeatNames.ForAsync(insights, Log, all);
            return Csv(all.Select(h => new { DisplayName = NameOf(h), UserPrincipalName = UpnOf(h), HowAssigned = h.Direct ? "directly" : "license group", h.State, h.Error, LicensedSince = h.LicensedSinceUtc?.ToString("yyyy-MM-dd"), LastCopilotActivity = h.LastActivityDate?.ToString("yyyy-MM-dd") }), "copilot-seats-no-lob");
        }
        var rows = (await seats.LobsAsync()).Select(r => new
        {
            Lob = r.Name, r.Code, r.TrackingGroup, Reserved = r.ReservedSeats, r.TrackingMembers, Assigned = r.AssignedSeats, Over = r.OverSeats,
            UnusedReserved = r.UnusedReserved, InactiveSeats = r.Inactive, PendingIncrease = r.PendingSeats, OpenFindings = r.OpenFindings,
        });
        return Csv(rows, "copilot-seats");
    }
}

/// <summary>One LOB: reservation against actual seats, history, holders, reclaim answers and seat admins.</summary>
public class SeatLobModel(SeatQueries seats, SeatCommands commands, CopilotInsights.Infrastructure.Db insights) : GovPage
{
    public const int HolderPageSize = 50;
    [BindProperty(SupportsGet = true)] public Guid Id { get; set; }
    [BindProperty(SupportsGet = true, Name = "holders")] public string? HolderFilter { get; set; }
    /// <summary>The page of the list on show (the Workbench list page number, ?page=).</summary>
    public int HolderPageNo { get; private set; } = 1;
    /// <summary>The people in the chosen list (with a seat, inactive, no seat, everyone), this page of them, and how many in all.</summary>
    public IReadOnlyList<SeatHolderRow> HolderPage { get; private set; } = Array.Empty<SeatHolderRow>();
    public int HolderTotal { get; private set; }
    public int HolderPages => Math.Max(1, (HolderTotal + HolderPageSize - 1) / HolderPageSize);
    /// <summary>Names from AI Insights' nightly AD directory, by sign-in, for people the Workbench has not recorded.</summary>
    public IReadOnlyDictionary<string, (string Name, string Upn)> DirectoryNames { get; private set; } = new Dictionary<string, (string Name, string Upn)>();
    public string NameOf(SeatHolderRow h) => SeatNames.NameOf(h, DirectoryNames);
    public string UpnOf(SeatHolderRow h) => SeatNames.UpnOf(h, DirectoryNames);

    /// <summary>The headings a holder list sorts by (?sort=): the person's interactions and active days in the weeks among them.</summary>
    public static IReadOnlyDictionary<string, Func<SeatHolderRow, IComparable?>> HolderKeys(IReadOnlyDictionary<Guid, SeatUsage.Use> usage) => new Dictionary<string, Func<SeatHolderRow, IComparable?>>
    {
        ["person"] = h => h.UserPrincipalName, ["seat"] = h => h.HasSeat, ["state"] = h => h.State, ["since"] = h => h.LicensedSinceUtc, ["last"] = h => h.LastActivityDate,
        ["how"] = h => h.Direct, ["n"] = h => usage.GetValueOrDefault(h.MemberObjectId)?.Interactions ?? -1, ["days"] = h => usage.GetValueOrDefault(h.MemberObjectId)?.ActiveDays ?? -1,
    };

    /// <summary>The lists: with a seat, inactive, low use, no seat and everyone, as the tabs name them (?holders=).</summary>
    public static readonly IReadOnlyList<(string Key, string Label)> Lists = [("seat", "With a seat"), ("inactive", "Inactive"), ("low", "Low use"), ("noseat", "No seat"), ("all", "Everyone")];

    /// <summary>
    /// The list a filter names, by sign-in: Inactive and Low use by the use in the weeks from <paramref name="from"/>
    /// (<see cref="SeatUsage"/>), Low use only where AI Insights' records cover them. Pure, for the tests.
    /// </summary>
    public static IEnumerable<SeatHolderRow> Filter(IEnumerable<SeatHolderRow> all, string? filter, IReadOnlyDictionary<Guid, SeatUsage.Use> usage, DateTime from, int lowUse, bool covered) => (filter switch
    {
        "noseat" => all.Where(h => !h.HasSeat),
        "inactive" => all.Where(h => SeatUsage.Inactive(h, usage.GetValueOrDefault(h.MemberObjectId), from)),
        "low" => all.Where(h => SeatUsage.Low(h, usage.GetValueOrDefault(h.MemberObjectId), from, lowUse, covered)),
        "all" => all,
        _ => all.Where(h => h.HasSeat),
    }).OrderBy(h => h.UserPrincipalName ?? "\uffff", StringComparer.OrdinalIgnoreCase);

    /// <summary>The weeks the use is counted over (?weeks=4, 13 or 26): Inactive, Low use and the use columns.</summary>
    [BindProperty(SupportsGet = true, Name = "weeks")] public int? UseWeeksAsked { get; set; }
    public int UseWeeks => SeatStudio.Weeks(UseWeeksAsked);
    /// <summary>Each person's interactions and active days in the weeks, by Entra object ID.</summary>
    public IReadOnlyDictionary<Guid, SeatUsage.Use> Usage { get; private set; } = new Dictionary<Guid, SeatUsage.Use>();
    /// <summary>The last week AI Insights' records reach in the weeks; null when it holds none of them.</summary>
    public DateTime? UsageTo { get; private set; }
    public bool UsageCovered => UsageTo is not null;
    /// <summary>Why the use is missing: a read that failed (its reference).</summary>
    public string? UsageNote { get; private set; }
    public int LowUse { get; private set; } = 10;
    public (DateTime From, DateTime To) UsePeriod => SeatUsage.Period(UseWeeks, DateTime.UtcNow.Date);
    public SeatUsage.Use? UseOf(SeatHolderRow h) => Usage.GetValueOrDefault(h.MemberObjectId);
    /// <summary>Seat holders in the tracking group whose sign-in AI Insights has no record of: their use is not counted.</summary>
    public int NotInInsights { get; private set; }

    /// <summary>Where a name may lead: Person record where the viewer may open it, else Seat holder details where they manage this line.</summary>
    public SeatPersonLinks.Choice Links { get; private set; } = SeatPersonLinks.Choice.None;
    /// <summary>Whether a name opens the person's Person record in AI Insights: only where the viewer may open it.</summary>
    public bool LinksRecord => Links.Record;

    /// <summary>
    /// The person's Person record over the weeks chosen, so its figures are the row's, where AI Insights knows them, their
    /// sign-in is known and the viewer may open the page; else their Seat holder details over the same weeks, where they
    /// hold a seat and the viewer manages this line of business; else null, and the name stays text.
    /// </summary>
    public string? RecordHref(SeatHolderRow h) =>
        UsageCovered && UseOf(h) is not null
            ? Links.Href(UpnOf(h), h.HasSeat && Links.Manages(D.FundingOwnerId), UsePeriod.From, UsePeriod.To) : null;

    /// <summary>A reclaim's person, as their row in the list of people links them; null where they are not in it.</summary>
    public string? ReclaimHref(SeatReclaimRow r) => HoldersByPerson.TryGetValue(r.PersonId, out var h) ? RecordHref(h) : null;
    Dictionary<int, SeatHolderRow> HoldersByPerson { get; set; } = [];

    /// <summary>The line of business's latest weeks, newest first: the week in progress, then the weeks ended.</summary>
    public IReadOnlyList<(Governance.Application.Seats.SeatWeekView Week, Governance.Application.Seats.SeatWeekLine? Line)> Weeks { get; private set; } = [];
    public string? WeeksNote { get; private set; }

    /// <summary>Everyone in the tracking groups' use in the weeks, read in one go; a failed read leaves the columns empty and says so.</summary>
    private async Task ReadUsageAsync(IEnumerable<SeatHolderRow> holders)
    {
        try
        {
            (Usage, UsageTo) = await SeatUsage.ReadAsync(insights, holders, UseWeeks, DateTime.UtcNow.Date);
            NotInInsights = holders.Count(h => h.HasSeat && !Usage.ContainsKey(h.MemberObjectId));
        }
        catch (Exception ex) { UsageNote = Incident.Note(Log, ex, "reading the people's Copilot use from AI Insights"); }
    }

    private Task<IReadOnlyDictionary<string, (string Name, string Upn)>> NamesAsync(IEnumerable<SeatHolderRow> rows) => SeatNames.ForAsync(insights, Log, rows);

    /// <summary>The reservation figure opened for a correction (?edit=), under the history.</summary>
    [BindProperty(SupportsGet = true, Name = "edit")] public Guid? EditId { get; set; }
    public SeatLobDetail D { get; private set; } = new();
    public IReadOnlyList<Option> People { get; private set; } = Array.Empty<Option>();
    public int InactiveDays { get; private set; } = 28;

    /// <summary>The Copilot Studio period on show, in weeks (?studio=4, 13 or 26).</summary>
    [BindProperty(SupportsGet = true, Name = "studio")] public int? StudioWeeksAsked { get; set; }
    public int StudioWeeks => SeatStudio.Weeks(StudioWeeksAsked);
    /// <summary>Copilot Studio access and building among the seat holders; null when AI Insights has none of its records.</summary>
    public SeatStudio.Summary? Studio { get; private set; }
    /// <summary>Why the Copilot Studio figures are missing: not loaded, or a read that failed (its reference).</summary>
    public string? StudioNote { get; private set; }

    private bool HasLobRole(params string[] roles) => Principal.Roles.Any(r => roles.Contains(r.RoleCode) && r.ScopeId == D.FundingOwnerId);
    public bool CanBaseline => !SeatsOnly && Principal.Can(Permissions.RegistryFinance) && D.Reservations.Count == 0;
    /// <summary>Copilot seats only: the Platform Owner alone sets and corrects the reservation here (there is no request journey).</summary>
    public bool CanSetReservation => SeatsOnly && Principal.HasRole(Roles.PlatformOwner);
    /// <summary>
    /// The business owner hands the role over here, or the Platform Owner names one (an owner who has left, a line with
    /// none yet); only the Platform Owner clears it. FinOps no longer does. The command checks the same.
    /// </summary>
    public bool CanSetOwner => HasLobRole(Roles.LobBusinessOwner, Roles.SharedServiceOwner) || Principal.HasRole(Roles.PlatformOwner);
    public bool CanClearOwner => Principal.HasRole(Roles.PlatformOwner);
    public bool CanAnswerReclaim => HasLobRole(Roles.LobBusinessOwner, Roles.SharedServiceOwner, Roles.DelegatedApprover);
    public bool CanManageAdmins => HasLobRole(SeatAccess.LobSeatAdmin, Roles.LobBusinessOwner, Roles.SharedServiceOwner) || Principal.HasRole(Roles.PlatformOwner);
    public bool CanAskChange => Principal.Can(Permissions.RequestCreate, D.FundingOwnerId) || HasLobRole(Roles.LobBusinessOwner, Roles.SharedServiceOwner, Roles.DelegatedApprover, Roles.LobFinancePartner, SeatAccess.LobSeatAdmin) || Principal.Can(Permissions.RegistryFinance);
    /// <summary>Its seat admins and business owners certify its weeks; the Platform Owner certifies any line.</summary>
    public bool CanCertifyWeek => HasLobRole(SeatCommands.WeekCertifierRoles) || Principal.HasRole(Roles.PlatformOwner);

    public async Task<IActionResult> OnGetAsync()
    {
        var d = await seats.LobAsync(Id);
        if (d is null) return NotFound();
        D = d;
        var settings = await seats.SettingsAsync();
        (InactiveDays, LowUse) = (settings.InactiveDays, settings.LowUseInteractions);
        if (CanManageAdmins || CanSetOwner) People = await seats.PeopleAsync();
        await ReadUsageAsync(d.Holders);
        var list = ListSort.By(Filter(d.Holders, HolderFilter, Usage, UsePeriod.From, LowUse, UsageCovered), Sort, Desc, HolderKeys(Usage)).ToList();
        HolderTotal = list.Count;
        HolderPageNo = Math.Clamp(PageNo, 1, HolderPages);
        HolderPage = list.Skip((HolderPageNo - 1) * HolderPageSize).Take(HolderPageSize).ToList();
        DirectoryNames = await NamesAsync(HolderPage);
        Links = await SeatPersonLinks.ForAsync(HttpContext, Principal, Log);
        HoldersByPerson = d.Holders.Where(h => h.PersonId is not null).GroupBy(h => h.PersonId!.Value).ToDictionary(g => g.Key, g => g.OrderByDescending(h => h.HasSeat).First());
        (Studio, StudioNote) = await SeatStudioModel.SummaryAsync(seats, insights, Log, d, StudioWeeks);
        try { Weeks = await seats.LobWeeksAsync(d.FundingOwnerId, 6); }
        catch (Exception ex) { WeeksNote = Incident.Note(Log, ex, "building the line of business's weeks"); }
        return Page();
    }

    /// <summary>The list on show (with a seat, inactive, low use, no seat or everyone), every page of it.</summary>
    public async Task<IActionResult> OnGetCsvAsync()
    {
        var d = await seats.LobAsync(Id);
        if (d is null) return NotFound();
        D = d;
        LowUse = (await seats.SettingsAsync()).LowUseInteractions;
        await ReadUsageAsync(d.Holders);
        var list = ListSort.By(Filter(d.Holders, HolderFilter, Usage, UsePeriod.From, LowUse, UsageCovered), Sort, Desc, HolderKeys(Usage)).ToList();
        DirectoryNames = await NamesAsync(list);
        var which = Lists.Any(l => l.Key == HolderFilter) ? HolderFilter : "seat";
        var (from, to) = UsePeriod;
        return Csv(list.Select(h => new
        {
            DisplayName = NameOf(h), UserPrincipalName = UpnOf(h), Seat = h.HasSeat ? "yes" : "no", h.State, h.Error, Direct = h.Direct ? "yes" : "no",
            LicensedSince = h.LicensedSinceUtc?.ToString("yyyy-MM-dd"), LastCopilotActivity = h.LastActivityDate?.ToString("yyyy-MM-dd"),
            Interactions = UsageCovered ? UseOf(h)?.Interactions : null, ActiveDays = UsageCovered ? UseOf(h)?.ActiveDays : null,
            PeriodFrom = from.ToString("yyyy-MM-dd"), PeriodTo = to.ToString("yyyy-MM-dd"),
        }), $"seats-{d.Code}-{which}");
    }

    /// <summary>Certifies this line of business's line of an ended week (its seat admin or business owner, or the Platform Owner).</summary>
    public async Task<IActionResult> OnPostCertifyWeekAsync(string week, string? reason)
    {
        if (SeatWeeklyModel.ParseWeek(week) is not DateTime w) return BadRequest();
        var d = await seats.LobAsync(Id);
        if (d is null) return NotFound();
        return await Act(() => commands.CertifySeatWeekAsync(Idem, w, Governance.Application.Seats.SeatMonths.LobKey(d.FundingOwnerId), reason),
            _ => $"The week {w.AddDays(-6):d MMM} to {w:d MMM yyyy} certified for {d.LobName}. Its figures are kept as they are now.", _ => Back("weekly"));
    }

    public Task<IActionResult> OnPostSetReservationAsync(int seatCount, DateTime effectiveFrom, string? notes)
        => Act(() => commands.SetReservationAsync(Idem, Id, seatCount, effectiveFrom, notes), $"Reservation set: {seatCount:N0} seats from {effectiveFrom:d MMM yyyy}.");

    public Task<IActionResult> OnPostDeleteReservationAsync(Guid reservation)
        => Act(() => commands.DeleteReservationAsync(Idem, reservation), "Deleted from the reservation history. The figure before it now runs on in its place.");

    public Task<IActionResult> OnPostEditReservationAsync(Guid reservation, int seatCount, DateTime effectiveFrom, string? notes)
        => Act(() => commands.EditReservationAsync(Idem, reservation, seatCount, effectiveFrom, notes), $"Reservation corrected: {seatCount:N0} seats from {effectiveFrom:d MMM yyyy}.");

    public Task<IActionResult> OnPostOwnerAsync(string? owner)
        => Act(() => commands.SetBusinessOwnerAsync(Idem, Id, owner), string.IsNullOrWhiteSpace(owner) ? "Business owner cleared." : "Business owner changed. The previous owner no longer holds the role.");

    public Task<IActionResult> OnPostBaselineAsync(int seatCount, DateTime effectiveFrom, string? notes)
        => Act(() => commands.RecordInitialReservationAsync(Idem, Id, seatCount, effectiveFrom, notes), "First reservation recorded. Later changes go through a seat reservation request.");

    public Task<IActionResult> OnPostReclaimAsync(Guid reclaim, bool take, string? reason)
        => Act(() => commands.DecideReclaimAsync(Idem, reclaim, take, reason), take ? "Reclaim sent: an ITSM task removes the OIM role. The seat shows as removed after the next license read." : "Kept. The person keeps the seat.");

    public Task<IActionResult> OnPostAddAdminAsync(string person)
        => Act(() => commands.AddSeatAdminAsync(Idem, Id, person), "Seat admin added. They can now track this LOB's seats and name other seat admins.");

    public Task<IActionResult> OnPostEndAdminAsync(Guid assignment)
        => Act(() => commands.EndSeatAdminAsync(Idem, assignment), "Seat admin ended.");
}

/// <summary>
/// Names for seat holders the Workbench has not recorded (it keeps only people who opened it or were named to a role):
/// read from the directory AI Insights loads from AD each night, by sign-in, else by directory object ID (a group
/// member without a seat has no sign-in from the license read). A failure leaves the names out.
/// </summary>
public static class SeatNames
{
    /// <summary>The names found, keyed by sign-in and by "oid:" + object ID; each with the sign-in the directory has.</summary>
    public static async Task<IReadOnlyDictionary<string, (string Name, string Upn)>> ForAsync(CopilotInsights.Infrastructure.Db insights, ILogger log, IEnumerable<SeatHolderRow> rows)
    {
        var missing = rows.Where(h => h.DisplayName is null).ToList();
        var upns = missing.Where(h => !string.IsNullOrWhiteSpace(h.UserPrincipalName)).Select(h => h.UserPrincipalName!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var oids = missing.Where(h => string.IsNullOrWhiteSpace(h.UserPrincipalName) && h.MemberObjectId != Guid.Empty).Select(h => h.MemberObjectId).Distinct().ToList();
        var map = new Dictionary<string, (string Name, string Upn)>(StringComparer.OrdinalIgnoreCase);
        if (upns.Count + oids.Count == 0) return map;
        try
        {
            var found = await insights.QueryAsync<(string Upn, string? DisplayName, Guid? ObjectId)>(
                """
                IF COL_LENGTH(N'dash.Person', N'ObjectId') IS NULL
                    SELECT p.Upn, p.DisplayName, CAST(NULL AS uniqueidentifier) AS ObjectId FROM dash.Person AS p WHERE p.Upn IN (SELECT j.value FROM OPENJSON(@upns) AS j);
                ELSE EXEC sp_executesql N'
                    SELECT p.Upn, p.DisplayName, p.ObjectId FROM dash.Person AS p WHERE p.Upn IN (SELECT j.value FROM OPENJSON(@upns) AS j)
                    UNION
                    SELECT p.Upn, p.DisplayName, p.ObjectId FROM dash.Person AS p WHERE p.ObjectId IN (SELECT TRY_CAST(j.value AS uniqueidentifier) FROM OPENJSON(@oids) AS j);',
                    N'@upns nvarchar(max), @oids nvarchar(max)', @upns = @upns, @oids = @oids;
                """,
                new { upns = System.Text.Json.JsonSerializer.Serialize(upns), oids = System.Text.Json.JsonSerializer.Serialize(oids) });
            foreach (var f in found.Where(f => !string.IsNullOrWhiteSpace(f.DisplayName)))
            {
                map.TryAdd(f.Upn, (f.DisplayName!, f.Upn));
                if (f.ObjectId is Guid o) map.TryAdd("oid:" + o.ToString("D"), (f.DisplayName!, f.Upn));
            }
        }
        catch (Exception ex)
        {
            Incident.Note(log, ex, "reading names from AI Insights directory");
        }
        return map;
    }

    private static (string Name, string Upn)? Find(SeatHolderRow h, IReadOnlyDictionary<string, (string Name, string Upn)> names)
        => h.UserPrincipalName is { Length: > 0 } u ? (names.TryGetValue(u, out var a) ? a : null)
           : names.TryGetValue("oid:" + h.MemberObjectId.ToString("D"), out var b) ? b : null;

    public static string NameOf(SeatHolderRow h, IReadOnlyDictionary<string, (string Name, string Upn)> names) => h.DisplayName
        ?? Find(h, names)?.Name
        ?? "Not in the directory";

    /// <summary>The sign-in: from the license read, else from the directory, else the directory object ID.</summary>
    public static string UpnOf(SeatHolderRow h, IReadOnlyDictionary<string, (string Name, string Upn)> names) => h.UserPrincipalName
        ?? Find(h, names)?.Upn
        ?? h.MemberObjectId.ToString("D");
}

/// <summary>
/// Copilot Studio for one line of business: everyone in its tracking group with their Copilot Studio groups (maker =
/// in both), their building and their use of Copilot Studio agents over the period, in the list a figure names.
/// Opened from the line of business's page, by the same people.
/// </summary>
public class SeatStudioModel(SeatQueries seats, CopilotInsights.Infrastructure.Db insights) : GovPage
{
    public const int PageSize = 50;
    [BindProperty(SupportsGet = true)] public Guid Id { get; set; }
    [BindProperty(SupportsGet = true, Name = "show")] public string? Show { get; set; }
    [BindProperty(SupportsGet = true, Name = "studio")] public int? WeeksAsked { get; set; }
    /// <summary>One employee type only (?type=), as the directory writes it.</summary>
    [BindProperty(SupportsGet = true, Name = "type")] public string? Type { get; set; }
    public int Weeks => SeatStudio.Weeks(WeeksAsked);
    public string ListKey => SeatStudio.ListKey(Show);
    public SeatLobDetail D { get; private set; } = new();
    public SeatStudio.Summary? Summary { get; private set; }
    public string? Note { get; private set; }
    public IReadOnlyList<SeatStudio.Row> PageRows { get; private set; } = Array.Empty<SeatStudio.Row>();
    public int Total { get; private set; }
    public int PageShown { get; private set; } = 1;
    public int Pages => Math.Max(1, (Total + PageSize - 1) / PageSize);
    public IReadOnlyDictionary<string, (string Name, string Upn)> DirectoryNames { get; private set; } = new Dictionary<string, (string Name, string Upn)>();
    public string NameOf(SeatStudio.Row r) => SeatNames.NameOf(r.Holder, DirectoryNames);
    public string UpnOf(SeatStudio.Row r) => r.Upn ?? SeatNames.UpnOf(r.Holder, DirectoryNames);

    /// <summary>Where a name may lead: Person record where the viewer may open it, else Seat holder details where they manage this line.</summary>
    public SeatPersonLinks.Choice Links { get; private set; } = SeatPersonLinks.Choice.None;
    /// <summary>Whether a name opens the person's Person record in AI Insights: only where the viewer may open it.</summary>
    public bool LinksRecord => Links.Record;

    /// <summary>
    /// The person's Person record over the period's weeks, every app and agent, where AI Insights knows them and the
    /// viewer may open the page; else their Seat holder details over the same weeks, where they hold a seat and the viewer
    /// manages this line of business; else null, and the name stays text.
    /// </summary>
    public string? RecordHref(SeatStudio.Row r)
    {
        if (r.Use is null) return null;
        var (from, to) = SeatUsage.Period(Weeks, DateTime.UtcNow.Date);
        return Links.Href(r.Upn, r.Holder.HasSeat && Links.Manages(D.FundingOwnerId), from, to);
    }
    /// <summary>The Platform Owner or whoever edits the registry sets the Copilot Studio groups on Seat groups.</summary>
    public bool CanSetGroups => Principal.Can(Permissions.AdminConfigure) || Principal.Can(Permissions.RegistryEdit);

    /// <summary>The headings the list sorts by (?sort=).</summary>
    public static readonly IReadOnlyDictionary<string, Func<SeatStudio.Row, IComparable?>> Keys = new Dictionary<string, Func<SeatStudio.Row, IComparable?>>
    {
        ["person"] = r => r.Upn, ["since"] = r => r.Holder.LicensedSinceUtc, ["type"] = r => r.EmployeeType, ["maker"] = r => (r.HasEnvironment ? 4 : 0) + (r.InLicense ? 2 : 0) + (r.InAccess ? 1 : 0), ["actions"] = r => r.Actions, ["bweeks"] = r => r.BuildWeeks,
        ["created"] = r => r.Created, ["uses"] = r => r.Uses, ["uweeks"] = r => r.UseWeeks, ["agents"] = r => r.AgentsUsed, ["last"] = r => Max(r.LastBuild, r.LastUse),
    };

    static DateTime? Max(DateTime? a, DateTime? b) => a is null ? b : b is null ? a : a > b ? a : b;

    /// <summary>The figures for a line of business's page, or null and why.</summary>
    public static async Task<(SeatStudio.Summary? Summary, string? Note)> SummaryAsync(SeatQueries seats, CopilotInsights.Infrastructure.Db insights, ILogger log, SeatLobDetail d, int weeks)
    {
        var (rows, summary, note) = await RowsAsync(seats, insights, log, d, weeks);
        return (summary, note);
    }

    static async Task<(List<SeatStudio.Row> Rows, SeatStudio.Summary? Summary, string? Note)> RowsAsync(SeatQueries seats, CopilotInsights.Infrastructure.Db insights, ILogger log, SeatLobDetail d, int weeks)
    {
        try
        {
            var today = DateTime.UtcNow.Date;
            var groups = await seats.StudioGroupsAsync(d.FundingOwnerId);
            var (coverage, uses) = await SeatStudio.ReadAsync(insights, d.Holders, weeks, today);
            var rows = SeatStudio.Rows(d.Holders, uses, groups, weeks, coverage.Environments);
            return (rows, SeatStudio.Summarize(rows, weeks, today, groups, coverage), null);
        }
        catch (Exception ex)
        {
            return ([], null, "The Copilot Studio figures could not be read. " + CopilotInsights.Infrastructure.Incident.Note(log, ex, "reading Copilot Studio makers and use"));
        }
    }

    async Task<List<SeatStudio.Row>?> LoadAsync()
    {
        var d = await seats.LobAsync(Id);
        if (d is null) return null;
        D = d;
        var (rows, summary, note) = await RowsAsync(seats, insights, Log, d, Weeks);
        Summary = summary; Note = note;
        if (summary is null) return [];
        var list = SeatStudio.Filter(SeatStudio.OfType(rows, Type), Show, summary.MakersKnown);
        var q = Search?.Trim();
        if (!string.IsNullOrEmpty(q))
            list = list.Where(r => (r.Upn ?? "").Contains(q, StringComparison.OrdinalIgnoreCase) || (r.Holder.DisplayName ?? "").Contains(q, StringComparison.OrdinalIgnoreCase));
        return (Sort is null
            ? list.OrderByDescending(r => r.Actions).ThenByDescending(r => r.Uses).ThenBy(r => r.Upn ?? "￿", StringComparer.OrdinalIgnoreCase)
            : ListSort.By(list, Sort, Desc, Keys)).ToList();
    }

    public async Task<IActionResult> OnGetAsync()
    {
        var list = await LoadAsync();
        if (list is null) return NotFound();
        Total = list.Count;
        PageShown = Math.Clamp(PageNo, 1, Pages);
        PageRows = list.Skip((PageShown - 1) * PageSize).Take(PageSize).ToList();
        DirectoryNames = await SeatNames.ForAsync(insights, Log, PageRows.Select(r => r.Holder));
        Links = await SeatPersonLinks.ForAsync(HttpContext, Principal, Log);
        return Page();
    }

    /// <summary>The list on show, every page of it.</summary>
    public async Task<IActionResult> OnGetCsvAsync()
    {
        var list = await LoadAsync();
        if (list is null) return NotFound();
        DirectoryNames = await SeatNames.ForAsync(insights, Log, list.Select(r => r.Holder));
        return Csv(list.Select(r => new
        {
            DisplayName = NameOf(r), UserPrincipalName = UpnOf(r), LicensedSince = r.Holder.LicensedSinceUtc?.ToString("yyyy-MM-dd"), r.EmployeeType, PeriodWeeks = Weeks,
            StudioLicenseGroup = r.InLicense ? "yes" : "no", StudioAccessGroup = r.InAccess ? "yes" : "no", PersonalEnvironment = r.HasEnvironment ? "yes" : "no", Maker = r.Maker ? "yes" : "no",
            BuildingActions = r.Actions, WeeksBuilding = r.BuildWeeks, AgentsCreated = r.Created, AgentsPublished = r.Published,
            LastBuilding = r.LastBuild?.ToString("yyyy-MM-dd"),
            StudioAgentInteractions = r.Uses, WeeksUsing = r.UseWeeks, StudioAgentsUsed = r.AgentsUsed, LastUseWeekEnding = r.LastUse?.ToString("yyyy-MM-dd"),
        }), $"copilot-studio-{D.Code}-{ListKey}-{Weeks}w");
    }
}
