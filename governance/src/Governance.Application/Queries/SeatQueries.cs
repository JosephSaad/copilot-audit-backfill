using Dapper;
using Governance.Application.Data;
using Governance.Application.Seats;
using Governance.Domain;

namespace Governance.Application.Queries;

/// <summary>Seat permissions and the LOB seat admin role (rows in 210-seed-seats.sql).</summary>
public static class SeatAccess
{
    public const string View = "seats.view";
    public const string AdminAssign = "seats.admin.assign";
    public const string LobSeatAdmin = "LOB_SEAT_ADMIN";

    /// <summary>Tenant-wide seat view: central roles holding seats.view (FinOps, Platform Owner, auditors).</summary>
    public static bool SeesAll(ICurrentPrincipal p) => p.IsCentral && (p.Permissions.Contains(View) || p.Permissions.Contains(Permissions.RegistryFinance) || p.Permissions.Contains(Permissions.AdminConfigure));

    public static bool CanView(ICurrentPrincipal p, int fundingOwnerId) => SeesAll(p) || p.Can(View, fundingOwnerId);

    /// <summary>The LOBs this person may see, or null when they see every LOB.</summary>
    public static int[]? Scope(ICurrentPrincipal p) => SeesAll(p) ? null : p.FundingOwnersWith(View).ToArray();
}

public sealed class SeatSummary
{
    /// <summary>The active funding owner that pays for seats no line of business claims (Seats.NoLobChargedTo), or null.</summary>
    public string? NoLobOwnerName { get; init; }
    public int? Purchased { get; init; }
    public int? Consumed { get; init; }
    public DateTime? SkuReadUtc { get; init; }
    public int ReservedTotal { get; init; }
    public int BufferSeats { get; init; }
    public int PendingIncrease { get; init; }
    public int? Unallocated { get; init; }
    public DateTime NextAnniversary { get; init; }
    public DateTime WindowOpens { get; init; }
    public bool WindowOpen { get; init; }
    public DateTime? LastReadUtc { get; init; }
    public string? LastReadStatus { get; init; }
    public bool Stale { get; init; }
    public SeatSettings Settings { get; init; } = SeatSettings.Default;
    /// <summary>Open seat findings tied to no line of business and not about No LOB: license errors, direct assignments, leavers, groups not found and the like.</summary>
    public int TenantFindings { get; init; }
}

public sealed class SeatLobRow
{
    public int? FundingOwnerId { get; init; }
    public Guid? PublicId { get; init; }
    public string? Code { get; init; }
    public string Name { get; init; } = "";
    public string? TrackingGroup { get; init; }
    public int ReservedSeats { get; init; }
    public int TrackingMembers { get; init; }
    public int AssignedSeats { get; init; }
    public int OverSeats { get; init; }
    public int Inactive { get; init; }
    public int OpenFindings { get; init; }
    public int PendingSeats { get; init; }
    /// <summary>Central cost: shown, charged to no line of business, left out of the hierarchy audit unless its tracking group has an expected leader.</summary>
    public bool IsCentralCost { get; init; }
    public string? BusinessOwnerName { get; init; }
    public int UnusedReserved => Math.Max(0, ReservedSeats - AssignedSeats);
}

public sealed class SeatReservationRow
{
    public Guid PublicId { get; init; }
    public int Seats { get; init; }
    public int? PreviousSeats { get; init; }
    public string ChangeKind { get; init; } = "";
    public DateTime EffectiveFrom { get; init; }
    public DateTime? EffectiveTo { get; init; }
    public string? ApprovedByName { get; init; }
    public string? FlexPoolReview { get; init; }
    public string? Notes { get; init; }
    public string? RequestNumber { get; init; }
    public Guid? RequestPublicId { get; init; }
    public DateTime CreatedUtc { get; init; }
}

public sealed class SeatHolderRow
{
    public Guid MemberObjectId { get; init; }
    public int? PersonId { get; init; }
    public string? DisplayName { get; init; }
    public string? UserPrincipalName { get; init; }
    public bool HasSeat { get; init; }
    public string? State { get; init; }
    public string? Error { get; init; }
    public bool Direct { get; init; }
    public DateTime? LastActivityDate { get; init; }
    /// <summary>
    /// Since when the person has held a Copilot seat, as the reclaim rule reads it: the earliest of the license state's
    /// date in Entra and the day the seat read first saw the seat. Null without a seat, or where a seat was read before
    /// that day was kept (the seat read cannot tell).
    /// </summary>
    public DateTime? LicensedSinceUtc { get; init; }
    public bool AccountEnabled { get; init; } = true;
    public int TotalRows { get; init; }
}

public sealed class SeatReclaimRow
{
    public Guid PublicId { get; init; }
    public int PersonId { get; init; }
    public string DisplayName { get; init; } = "";
    public string? UserPrincipalName { get; init; }
    public DateTime? LastActivityDate { get; init; }
    public int? InactiveDays { get; init; }
    public string Status { get; init; } = "";
    public string? Reason { get; init; }
    public string? DecidedByName { get; init; }
    public DateTime? DecidedUtc { get; init; }
    public string? TicketNumber { get; init; }
    public DateTime CreatedUtc { get; init; }
}

public sealed class SeatAdminRow
{
    public Guid PublicId { get; init; }
    public int PersonId { get; init; }
    public string DisplayName { get; init; } = "";
    public string? UserPrincipalName { get; init; }
    public DateTime EffectiveFrom { get; init; }
    public string? GrantedByName { get; init; }
}

public sealed class SeatTrendPoint
{
    public DateTime PeriodMonth { get; init; }
    public int ReservedSeats { get; init; }
    public int AssignedSeats { get; init; }
    public string Status { get; init; } = "";
}

public sealed class SeatLobDetail
{
    public SeatLobRow Position { get; init; } = new();
    public string LobName { get; init; } = "";
    public string Code { get; init; } = "";
    public Guid PublicId { get; init; }
    public int FundingOwnerId { get; init; }
    public string? OimRoleName { get; init; }
    /// <summary>The business owner named for this line of business, if any.</summary>
    public string? BusinessOwnerName { get; init; }
    public string? BusinessOwnerUpn { get; init; }
    /// <summary>The line of business's active tracking group, to open it on Seat groups.</summary>
    public Guid? TrackingGroupPublicId { get; init; }
    public IReadOnlyList<SeatReservationRow> Reservations { get; init; } = Array.Empty<SeatReservationRow>();
    public IReadOnlyList<SeatHolderRow> Holders { get; init; } = Array.Empty<SeatHolderRow>();
    public IReadOnlyList<SeatReclaimRow> Reclaims { get; init; } = Array.Empty<SeatReclaimRow>();
    public IReadOnlyList<SeatAdminRow> Admins { get; init; } = Array.Empty<SeatAdminRow>();
    public IReadOnlyList<SeatTrendPoint> Trend { get; init; } = Array.Empty<SeatTrendPoint>();
    public IReadOnlyList<(string FindingType, string Title, string Severity, DateTime RaisedUtc)> Findings { get; init; } = Array.Empty<(string, string, string, DateTime)>();
}

public sealed class SeatSnapshotRow
{
    public long SnapshotId { get; init; }
    public int? FundingOwnerId { get; init; }
    public string LobName { get; init; } = "";
    public string? Code { get; init; }
    public int ReservedSeats { get; init; }
    public int AssignedSeats { get; init; }
    public int OverSeats { get; init; }
    public int ChargeSeats { get; init; }
    public decimal RatePerSeat { get; init; }
    public string Currency { get; init; } = "";
    public decimal Amount { get; init; }
    public string Status { get; init; } = "";
    public DateTime TakenUtc { get; init; }
    public string? CertifiedByName { get; init; }
    public DateTime? CertifiedUtc { get; init; }
}

public sealed class SeatGroupRow
{
    public int SeatGroupId { get; init; }
    public Guid PublicId { get; init; }
    public Guid? EntraGroupId { get; init; }
    public string DisplayName { get; init; } = "";
    public string Purpose { get; init; } = "";
    public int? FundingOwnerId { get; init; }
    public string? LobName { get; init; }
    public string? OimRoleName { get; init; }
    public string Source { get; init; } = "";
    public bool PurposeConfirmed { get; init; }
    public string? Notes { get; init; }
    public DateTime EffectiveFrom { get; init; }
    public bool? Found { get; init; }
    public bool? OnPremisesSynced { get; init; }
    public int? UserMembers { get; init; }
    public int? NestedGroups { get; init; }
    public DateTime? ReadUtc { get; init; }
    public byte[]? RowVer { get; init; }
}

public sealed class SeatSkuRow
{
    public Guid SkuId { get; init; }
    public string SkuPartNumber { get; init; } = "";
    public string Name { get; init; } = "";
    public string Kind { get; init; } = "";
    public bool IsActive { get; init; }
    public string? Notes { get; init; }
    public int? EnabledUnits { get; init; }
    public int? ConsumedUnits { get; init; }
}

public sealed record SettingRow(string SettingKey, string SettingValue, string? Description);

/// <summary>
/// Copilot seat pages. Pages read in user mode (RLS) and also filter by the LOBs the person holds seats.view on:
/// fn_SeatPosition reads read-back tables without RLS, so the LOB filter here is what keeps counts private.
/// </summary>
public sealed class SeatQueries(Db db, ICurrentPrincipal principal, IClock clock)
{
    private DateTime Today => clock.UtcNow.Date;

    public async Task<SeatSettings> SettingsAsync()
        => await db.InTransactionAsync(SeatSettings.LoadAsync);

    public async Task<SeatSummary> SummaryAsync()
    {
        var s = await SettingsAsync();
        await using var c = await db.OpenSystemAsync();
        var sku = await c.QueryFirstOrDefaultAsync<(int? Enabled, int? Consumed, DateTime? ReadUtc)>(
            """
            SELECT SUM(r.EnabledUnits), SUM(r.ConsumedUnits), MAX(r.ReadUtc)
            FROM intg.SeatSkuReading r JOIN core.SeatSku k ON k.SkuId = r.SkuId AND k.Kind = 'COPILOT_ADDON' AND k.IsActive = 1
            WHERE r.SyncRunId = (SELECT MAX(SyncRunId) FROM intg.SeatSkuReading)
            """);
        var reserved = await c.ExecuteScalarAsync<int>(
            "SELECT ISNULL(SUM(Seats), 0) FROM core.SeatReservation WHERE EffectiveFrom <= @today AND (EffectiveTo IS NULL OR EffectiveTo >= @today)", new { today = Today });
        var pending = await PendingIncreaseAsync(c, null);
        var run = await c.QueryFirstOrDefaultAsync<(DateTime? FinishedUtc, string? Status)>(
            "SELECT TOP (1) FinishedUtc, Status FROM intg.SyncRun WHERE Integration = 'X13' ORDER BY StartedUtc DESC");
        var tenantFindings = await c.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM ops.Finding WHERE FindingType LIKE 'SEAT[_]%' AND FindingType <> 'SEAT_NO_LOB' AND FundingOwnerId IS NULL AND Status IN ('OPEN','ACKNOWLEDGED')");
        var purchased = sku.Enabled;
        /* Who pays for seats no line of business claims: the active funding owner Finance named, or none. */
        var noLobOwner = s.NoLobChargedTo.Length == 0 ? null
            : await c.ExecuteScalarAsync<string?>("SELECT Name FROM core.FundingOwner WHERE Code = @code AND Status IN ('ACTIVE', 'SUSPENDED')", new { code = s.NoLobChargedTo });
        return new SeatSummary
        {
            NoLobOwnerName = noLobOwner,
            Purchased = purchased, Consumed = sku.Consumed, SkuReadUtc = sku.ReadUtc, ReservedTotal = reserved, BufferSeats = s.BufferSeats,
            PendingIncrease = pending.Values.Sum(),
            Unallocated = purchased is int p ? SeatPolicy.Unallocated(p, reserved, s.BufferSeats, pending.Values.Sum()) : null,
            NextAnniversary = SeatPolicy.NextAnniversary(s, Today), WindowOpens = SeatPolicy.TrueDownWindowOpens(s, Today), WindowOpen = SeatPolicy.IsTrueDownWindowOpen(s, Today),
            LastReadUtc = run.FinishedUtc, LastReadStatus = run.Status,
            Stale = run.FinishedUtc is null || run.FinishedUtc < clock.UtcNow.AddHours(-26),
            Settings = s, TenantFindings = tenantFindings,
        };
    }

    /// <summary>Seats asked for by open J9 requests (new or increase), per LOB.</summary>
    private static async Task<Dictionary<int, int>> PendingIncreaseAsync(Microsoft.Data.SqlClient.SqlConnection c, int? fundingOwnerId)
    {
        var rows = await c.QueryAsync<(int FundingOwnerId, int Seats)>(
            """
            SELECT FundingOwnerId,
                   SUM(CASE WHEN TRY_CAST(JSON_VALUE(PayloadJson, '$.requestedSeats') AS int) > ISNULL(TRY_CAST(JSON_VALUE(PayloadJson, '$.currentSeats') AS int), 0)
                            THEN TRY_CAST(JSON_VALUE(PayloadJson, '$.requestedSeats') AS int) - ISNULL(TRY_CAST(JSON_VALUE(PayloadJson, '$.currentSeats') AS int), 0) ELSE 0 END)
            FROM wf.Request
            WHERE JourneyCode = 'J9' AND State NOT IN ('DRAFT','COMPLETED','CANCELLED','CLOSED','DECLINED')
              AND (@fundingOwnerId IS NULL OR FundingOwnerId = @fundingOwnerId)
            GROUP BY FundingOwnerId
            """, new { fundingOwnerId });
        return rows.ToDictionary(r => r.FundingOwnerId, r => r.Seats);
    }

    public async Task<IReadOnlyList<SeatLobRow>> LobsAsync()
    {
        var s = await SettingsAsync();
        var scope = SeatAccess.Scope(principal);
        if (scope is { Length: 0 }) return Array.Empty<SeatLobRow>();
        await using var c = await db.OpenUserAsync();
        var pending = await PendingIncreaseAsync(c, null);
        var rows = (await c.QueryAsync<SeatLobRow>(
            """
            SELECT p.FundingOwnerId, fo.PublicId, p.Code, p.Name, p.TrackingGroup, p.ReservedSeats, p.TrackingMembers, p.AssignedSeats, p.OverSeats,
                   (SELECT COUNT(*) FROM intg.GroupMember gm
                    JOIN core.SeatGroup g ON gm.GroupId IN (g.EntraGroupId, g.AdObjectGuid) AND g.SeatGroupId = p.SeatGroupId
                    JOIN rpt.fn_SeatHolders() h ON h.MemberObjectId = gm.MemberObjectId
                    LEFT JOIN sec.Person pe ON pe.EntraObjectId = gm.MemberObjectId
                    -- The sign-in from the license read, as the holder list uses: most holders are not recorded in sec.Person,
                    -- and matching on it alone counted their activity as missing, so nearly every holder showed as inactive.
                    OUTER APPLY (SELECT TOP (1) sh.UserPrincipalName FROM intg.SeatHolder sh WHERE sh.MemberObjectId = gm.MemberObjectId AND sh.UserPrincipalName IS NOT NULL) x
                    LEFT JOIN intg.CopilotActivity a ON a.UserPrincipalName = COALESCE(pe.UserPrincipalName, x.UserPrincipalName)
                    WHERE a.LastActivityDate IS NULL OR a.LastActivityDate < DATEADD(DAY, -@inactive, @today)) AS Inactive,
                   (SELECT COUNT(*) FROM ops.Finding f WHERE f.FindingType LIKE 'SEAT[_]%' AND f.Status IN ('OPEN','ACKNOWLEDGED')
                    AND ((p.FundingOwnerId IS NULL AND f.FundingOwnerId IS NULL AND f.FindingType = 'SEAT_NO_LOB') OR f.FundingOwnerId = p.FundingOwnerId)) AS OpenFindings,
                   CAST(ISNULL(fo.IsCentralCost, 0) AS bit) AS IsCentralCost, bo.DisplayName AS BusinessOwnerName
            FROM rpt.fn_SeatPosition(@today) p
            LEFT JOIN core.FundingOwner fo ON fo.FundingOwnerId = p.FundingOwnerId
            LEFT JOIN sec.Person bo ON bo.PersonId = fo.BusinessOwnerPersonId
            ORDER BY CASE WHEN p.FundingOwnerId IS NULL THEN 1 ELSE 0 END, p.Name
            """, new { today = Today, inactive = s.InactiveDays })).ToList();
        return rows
            .Where(r => r.FundingOwnerId is int fo ? scope is null || scope.Contains(fo) : scope is null && r.AssignedSeats > 0)
            .Select(r => r.FundingOwnerId is int fo && pending.TryGetValue(fo, out var n) ? Copy(r, n) : r)
            .ToList();
    }

    private static SeatLobRow Copy(SeatLobRow r, int pending) => new()
    {
        FundingOwnerId = r.FundingOwnerId, PublicId = r.PublicId, Code = r.Code, Name = r.Name, TrackingGroup = r.TrackingGroup, ReservedSeats = r.ReservedSeats,
        TrackingMembers = r.TrackingMembers, AssignedSeats = r.AssignedSeats, OverSeats = r.OverSeats, Inactive = r.Inactive, OpenFindings = r.OpenFindings, PendingSeats = pending, IsCentralCost = r.IsCentralCost, BusinessOwnerName = r.BusinessOwnerName,
    };

    /// <summary>One LOB's seats; null when the LOB does not exist or the person may not see it.</summary>
    public async Task<SeatLobDetail?> LobAsync(Guid fundingOwnerPublicId)
    {
        var s = await SettingsAsync();
        await using var c = await db.OpenUserAsync();
        var fo = await c.QuerySingleOrDefaultAsync<(int FundingOwnerId, string Code, string Name, string? OwnerName, string? OwnerUpn)>(
            "SELECT f.FundingOwnerId, f.Code, f.Name, p.DisplayName, p.UserPrincipalName FROM core.FundingOwner f LEFT JOIN sec.Person p ON p.PersonId = f.BusinessOwnerPersonId WHERE f.PublicId = @fundingOwnerPublicId", new { fundingOwnerPublicId });
        if (fo.FundingOwnerId == 0 || !SeatAccess.CanView(principal, fo.FundingOwnerId)) return null;
        var position = (await LobsAsync()).FirstOrDefault(r => r.FundingOwnerId == fo.FundingOwnerId)
                       ?? new SeatLobRow { FundingOwnerId = fo.FundingOwnerId, PublicId = fundingOwnerPublicId, Code = fo.Code, Name = fo.Name };
        var tg = await c.QueryFirstOrDefaultAsync<(string? Oim, Guid? PublicId)>(
            "SELECT TOP (1) OimRoleName, PublicId FROM core.SeatGroup WHERE FundingOwnerId = @id AND Purpose = 'LOB_TRACKING' AND EffectiveTo IS NULL", new { id = fo.FundingOwnerId });
        var oim = tg.Oim;
        var reservations = (await c.QueryAsync<SeatReservationRow>(
            """
            SELECT r.PublicId, r.Seats, r.PreviousSeats, r.ChangeKind, r.EffectiveFrom, r.EffectiveTo, ap.DisplayName AS ApprovedByName, r.FlexPoolReview, r.Notes,
                   rq.RequestNumber, rq.PublicId AS RequestPublicId, r.CreatedUtc
            FROM core.SeatReservation r
            LEFT JOIN sec.Person ap ON ap.PersonId = r.ApprovedByPersonId
            LEFT JOIN wf.Request rq ON rq.RequestId = r.RequestId
            WHERE r.FundingOwnerId = @id ORDER BY r.EffectiveFrom DESC, r.SeatReservationId DESC
            """, new { id = fo.FundingOwnerId })).ToList();
        var holders = (await c.QueryAsync<SeatHolderRow>(HoldersSql("gm.GroupId IN (SELECT k.GroupKey FROM core.SeatGroup CROSS APPLY (VALUES (EntraGroupId), (AdObjectGuid)) AS k (GroupKey) WHERE FundingOwnerId = @id AND Purpose = 'LOB_TRACKING' AND EffectiveTo IS NULL AND k.GroupKey IS NOT NULL)"),
            new { id = fo.FundingOwnerId })).ToList();
        var reclaims = (await c.QueryAsync<SeatReclaimRow>(
            """
            SELECT r.PublicId, r.PersonId, p.DisplayName, p.UserPrincipalName, r.LastActivityDate, r.InactiveDays, r.Status, r.Reason, d.DisplayName AS DecidedByName, r.DecidedUtc,
                   COALESCE(t.ExternalNumber, r.TicketRef) AS TicketNumber, r.CreatedUtc
            FROM core.SeatReclaim r
            JOIN sec.Person p ON p.PersonId = r.PersonId
            LEFT JOIN sec.Person d ON d.PersonId = r.DecidedByPersonId
            LEFT JOIN wf.ItsmTicket t ON t.ItsmTicketId = TRY_CAST(r.TicketRef AS bigint)
            WHERE r.FundingOwnerId = @id
            ORDER BY CASE r.Status WHEN 'PROPOSED' THEN 0 WHEN 'RECLAIM' THEN 1 ELSE 2 END, r.CreatedUtc DESC
            """, new { id = fo.FundingOwnerId })).ToList();
        var admins = await AdminsAsync(fo.FundingOwnerId);
        var trend = (await c.QueryAsync<SeatTrendPoint>(
            """
            SELECT TOP (12) PeriodMonth, ReservedSeats, AssignedSeats, Status FROM core.SeatChargeSnapshot
            WHERE FundingOwnerId = @id ORDER BY PeriodMonth DESC
            """, new { id = fo.FundingOwnerId })).Reverse().ToList();
        var findings = (await c.QueryAsync<(string, string, string, DateTime)>(
            "SELECT FindingType, Title, Severity, RaisedUtc FROM ops.Finding WHERE FundingOwnerId = @id AND FindingType LIKE 'SEAT[_]%' AND Status IN ('OPEN','ACKNOWLEDGED') ORDER BY RaisedUtc DESC",
            new { id = fo.FundingOwnerId })).ToList();
        return new SeatLobDetail
        {
            Position = position, LobName = fo.Name, Code = fo.Code, PublicId = fundingOwnerPublicId, FundingOwnerId = fo.FundingOwnerId, OimRoleName = oim, BusinessOwnerName = fo.OwnerName, BusinessOwnerUpn = fo.OwnerUpn, TrackingGroupPublicId = tg.PublicId,
            Reservations = reservations, Holders = holders, Reclaims = reclaims, Admins = admins, Trend = trend, Findings = findings,
        };
    }

    /// <summary>Licensed people no LOB tracking group claims (central only).</summary>
    public async Task<IReadOnlyList<SeatHolderRow>> UnattributedAsync()
    {
        if (!SeatAccess.SeesAll(principal)) return Array.Empty<SeatHolderRow>();
        await using var c = await db.OpenUserAsync();
        return (await c.QueryAsync<SeatHolderRow>(
            """
            SELECT h.MemberObjectId, p.PersonId, p.DisplayName, COALESCE(p.UserPrincipalName, x.UserPrincipalName) AS UserPrincipalName, CAST(1 AS bit) AS HasSeat,
                   x.State, x.Error, CAST(CASE WHEN x.AssignedByGroupId = '00000000-0000-0000-0000-000000000000' THEN 1 ELSE 0 END AS bit) AS Direct,
                   a.LastActivityDate, ls.LicensedSinceUtc, ISNULL(p.AccountEnabled, 1) AS AccountEnabled, 0 AS TotalRows
            FROM rpt.fn_SeatHolders() h
            OUTER APPLY (SELECT TOP (1) * FROM intg.SeatHolder s WHERE s.MemberObjectId = h.MemberObjectId ORDER BY s.State) x
            /* Since when they have held a seat, as the reclaim rule reads it (unknown where any seat predates FirstSeenUtc). */
            OUTER APPLY (SELECT CASE WHEN COUNT(CASE WHEN sh.FirstSeenUtc IS NULL AND sh.StateUpdatedUtc IS NULL THEN 1 END) > 0 THEN NULL
                                         ELSE MIN(CASE WHEN sh.StateUpdatedUtc IS NULL OR sh.FirstSeenUtc < sh.StateUpdatedUtc THEN sh.FirstSeenUtc ELSE sh.StateUpdatedUtc END) END AS LicensedSinceUtc
                         FROM intg.SeatHolder sh
                         JOIN core.SeatSku ks ON ks.SkuId = sh.SkuId AND ks.Kind = 'COPILOT_ADDON' AND ks.IsActive = 1
                         WHERE sh.MemberObjectId = h.MemberObjectId AND sh.State IN ('Active','ActiveWithError')) ls
            LEFT JOIN sec.Person p ON p.EntraObjectId = h.MemberObjectId
            LEFT JOIN intg.CopilotActivity a ON a.UserPrincipalName = COALESCE(p.UserPrincipalName, x.UserPrincipalName)
            WHERE NOT EXISTS (SELECT 1 FROM intg.GroupMember gm JOIN core.SeatGroup g ON gm.GroupId IN (g.EntraGroupId, g.AdObjectGuid) AND g.Purpose = 'LOB_TRACKING' AND g.EffectiveTo IS NULL
                              WHERE gm.MemberObjectId = h.MemberObjectId)
            ORDER BY p.DisplayName
            """)).ToList();
    }

    /// <summary>
    /// Since when each of these people has held a Copilot seat, as the reclaim rule and the seat lists read it
    /// (<see cref="SeatHolderRow.LicensedSinceUtc"/>): for a list of people the page has already read, one seek each on
    /// intg.SeatHolder's key. Someone with no seat, or a seat read before that day was kept, has none.
    /// </summary>
    public async Task<IReadOnlyDictionary<Guid, DateTime?>> LicensedSinceAsync(IEnumerable<Guid> memberObjectIds)
    {
        var ids = memberObjectIds.Where(i => i != Guid.Empty).Distinct().ToList();
        if (ids.Count == 0) return new Dictionary<Guid, DateTime?>();
        await using var c = await db.OpenUserAsync();
        var rows = await c.QueryAsync<(Guid Id, DateTime? Since)>(
            """
            SELECT j.Id,
                   CASE WHEN COUNT(CASE WHEN sh.FirstSeenUtc IS NULL AND sh.StateUpdatedUtc IS NULL THEN 1 END) > 0 THEN NULL
                        ELSE MIN(CASE WHEN sh.StateUpdatedUtc IS NULL OR sh.FirstSeenUtc < sh.StateUpdatedUtc THEN sh.FirstSeenUtc ELSE sh.StateUpdatedUtc END) END
            FROM OPENJSON(@ids) WITH (Id uniqueidentifier '$') AS j
            JOIN intg.SeatHolder sh ON sh.MemberObjectId = j.Id AND sh.State IN ('Active','ActiveWithError')
            JOIN core.SeatSku ks ON ks.SkuId = sh.SkuId AND ks.Kind = 'COPILOT_ADDON' AND ks.IsActive = 1
            GROUP BY j.Id
            """, new { ids = System.Text.Json.JsonSerializer.Serialize(ids) });
        return rows.ToDictionary(r => r.Id, r => r.Since);
    }

    private static string HoldersSql(string groupFilter) =>
        $"""
        SELECT gm.MemberObjectId, p.PersonId, p.DisplayName, COALESCE(p.UserPrincipalName, x.UserPrincipalName) AS UserPrincipalName,
               CAST(CASE WHEN h.MemberObjectId IS NULL THEN 0 ELSE 1 END AS bit) AS HasSeat, x.State, x.Error,
               CAST(CASE WHEN x.AssignedByGroupId = '00000000-0000-0000-0000-000000000000' THEN 1 ELSE 0 END AS bit) AS Direct,
               a.LastActivityDate, CASE WHEN h.MemberObjectId IS NULL THEN NULL ELSE ls.LicensedSinceUtc END AS LicensedSinceUtc,
               ISNULL(p.AccountEnabled, 1) AS AccountEnabled, 0 AS TotalRows
        FROM intg.GroupMember gm
        LEFT JOIN rpt.fn_SeatHolders() h ON h.MemberObjectId = gm.MemberObjectId
        OUTER APPLY (SELECT TOP (1) s.* FROM intg.SeatHolder s JOIN core.SeatSku k ON k.SkuId = s.SkuId AND k.Kind = 'COPILOT_ADDON'
                     WHERE s.MemberObjectId = gm.MemberObjectId ORDER BY CASE WHEN s.Error IS NULL THEN 1 ELSE 0 END) x
        /* Since when they have held a seat, as the reclaim rule reads it (unknown where any seat predates FirstSeenUtc). */
        OUTER APPLY (SELECT CASE WHEN COUNT(CASE WHEN sh.FirstSeenUtc IS NULL AND sh.StateUpdatedUtc IS NULL THEN 1 END) > 0 THEN NULL
                             ELSE MIN(CASE WHEN sh.StateUpdatedUtc IS NULL OR sh.FirstSeenUtc < sh.StateUpdatedUtc THEN sh.FirstSeenUtc ELSE sh.StateUpdatedUtc END) END AS LicensedSinceUtc
                 FROM intg.SeatHolder sh
                 JOIN core.SeatSku ks ON ks.SkuId = sh.SkuId AND ks.Kind = 'COPILOT_ADDON' AND ks.IsActive = 1
                 WHERE sh.MemberObjectId = gm.MemberObjectId AND sh.State IN ('Active','ActiveWithError')) ls
        LEFT JOIN sec.Person p ON p.EntraObjectId = gm.MemberObjectId
        LEFT JOIN intg.CopilotActivity a ON a.UserPrincipalName = COALESCE(p.UserPrincipalName, x.UserPrincipalName)
        WHERE {groupFilter}
        ORDER BY CASE WHEN h.MemberObjectId IS NULL THEN 1 ELSE 0 END, p.DisplayName
        """;

    /// <summary>
    /// The Copilot Studio groups (Seat groups, purposes STUDIO_LICENSE and STUDIO_ACCESS): whether each is set, and which
    /// members of a line of business's tracking group are in each. A person in both is a Copilot Studio maker. The caller
    /// has checked the line of business may be seen (<see cref="LobAsync"/>).
    /// </summary>
    public async Task<StudioGroupState> StudioGroupsAsync(int fundingOwnerId)
    {
        await using var c = await db.OpenUserAsync();
        var set = (await c.QueryAsync<string>(
            """
            SELECT DISTINCT Purpose FROM core.SeatGroup
            WHERE Purpose IN ('STUDIO_LICENSE', 'STUDIO_ACCESS') AND EffectiveFrom <= @today AND (EffectiveTo IS NULL OR EffectiveTo >= @today)
            """, new { today = Today })).ToHashSet(StringComparer.Ordinal);
        var state = new StudioGroupState { LicenseGroupSet = set.Contains(SeatGroupPurposes.StudioLicense), AccessGroupSet = set.Contains(SeatGroupPurposes.StudioAccess) };
        if (set.Count == 0) return state;
        var rows = await c.QueryAsync<(Guid MemberObjectId, string Purpose)>(
            """
            SELECT DISTINCT tm.MemberObjectId, sg.Purpose
            FROM intg.GroupMember tm
            JOIN core.SeatGroup tg ON tm.GroupId IN (tg.EntraGroupId, tg.AdObjectGuid) AND tg.FundingOwnerId = @id AND tg.Purpose = 'LOB_TRACKING'
                                  AND tg.EffectiveFrom <= @today AND (tg.EffectiveTo IS NULL OR tg.EffectiveTo >= @today)
            JOIN intg.GroupMember sm ON sm.MemberObjectId = tm.MemberObjectId
            JOIN core.SeatGroup sg ON sm.GroupId IN (sg.EntraGroupId, sg.AdObjectGuid) AND sg.Purpose IN ('STUDIO_LICENSE', 'STUDIO_ACCESS')
                                  AND sg.EffectiveFrom <= @today AND (sg.EffectiveTo IS NULL OR sg.EffectiveTo >= @today)
            """, new { id = fundingOwnerId, today = Today });
        foreach (var r in rows)
            (r.Purpose == SeatGroupPurposes.StudioLicense ? state.InLicense : state.InAccess).Add(r.MemberObjectId);
        return state;
    }

    public async Task<IReadOnlyList<SeatAdminRow>> AdminsAsync(int fundingOwnerId)
    {
        await using var c = await db.OpenSystemAsync();
        return (await c.QueryAsync<SeatAdminRow>(
            """
            SELECT ra.PublicId, ra.PersonId, p.DisplayName, p.UserPrincipalName, ra.EffectiveFrom, g.DisplayName AS GrantedByName
            FROM sec.RoleAssignment ra JOIN sec.Person p ON p.PersonId = ra.PersonId
            LEFT JOIN sec.Person g ON g.PersonId = ra.GrantedByPersonId
            WHERE ra.RoleCode = 'LOB_SEAT_ADMIN' AND ra.ScopeType = 'FUNDING_OWNER' AND ra.ScopeId = @fundingOwnerId
              AND ra.EffectiveFrom <= @today AND (ra.EffectiveTo IS NULL OR ra.EffectiveTo >= @today)
            ORDER BY p.DisplayName
            """, new { fundingOwnerId, today = Today })).ToList();
    }

    /// <summary>People offered when naming a seat admin: enabled people with a sign-in name.</summary>
    public async Task<IReadOnlyList<Option>> PeopleAsync()
    {
        await using var c = await db.OpenSystemAsync();
        return (await c.QueryAsync<Option>(
            "SELECT UserPrincipalName AS Value, DisplayName AS Text FROM sec.Person WHERE AccountEnabled = 1 AND UserPrincipalName IS NOT NULL ORDER BY DisplayName")).ToList();
    }

    // ---------------------------------------------------------------- chargeback

    public async Task<IReadOnlyList<DateTime>> SnapshotMonthsAsync()
    {
        await using var c = await db.OpenUserAsync();
        return (await c.QueryAsync<DateTime>("SELECT DISTINCT PeriodMonth FROM core.SeatChargeSnapshot ORDER BY PeriodMonth DESC")).ToList();
    }

    public async Task<IReadOnlyList<SeatSnapshotRow>> SnapshotAsync(DateTime month)
    {
        var scope = SeatAccess.Scope(principal);
        await using var c = await db.OpenUserAsync();
        var rows = (await c.QueryAsync<SeatSnapshotRow>(
            """
            SELECT s.SnapshotId, s.FundingOwnerId, COALESCE(fo.Name, N'No LOB') AS LobName, fo.Code, s.ReservedSeats, s.AssignedSeats, s.OverSeats, s.ChargeSeats,
                   s.RatePerSeat, s.Currency, s.Amount, s.Status, s.TakenUtc, cp.DisplayName AS CertifiedByName, s.CertifiedUtc
            FROM core.SeatChargeSnapshot s
            LEFT JOIN core.FundingOwner fo ON fo.FundingOwnerId = s.FundingOwnerId
            LEFT JOIN sec.Person cp ON cp.PersonId = s.CertifiedByPersonId
            WHERE s.PeriodMonth = @month
            ORDER BY CASE WHEN s.FundingOwnerId IS NULL THEN 1 ELSE 0 END, fo.Name
            """, new { month = new DateTime(month.Year, month.Month, 1) })).ToList();
        return rows.Where(r => r.FundingOwnerId is int fo ? scope is null || scope.Contains(fo) : scope is null).ToList();
    }

    // ---------------------------------------------------------------- admin

    public async Task<IReadOnlyList<SeatGroupRow>> GroupsAsync()
    {
        await using var c = await db.OpenSystemAsync();
        return (await c.QueryAsync<SeatGroupRow>(
            """
            SELECT g.SeatGroupId, g.PublicId, g.EntraGroupId, g.DisplayName, g.Purpose, g.FundingOwnerId, fo.Name AS LobName, g.OimRoleName, g.Source, g.PurposeConfirmed,
                   g.Notes, g.EffectiveFrom, r.Found, r.OnPremisesSynced, r.UserMembers, r.NestedGroups, r.ReadUtc, g.RowVer
            FROM core.SeatGroup g
            LEFT JOIN core.FundingOwner fo ON fo.FundingOwnerId = g.FundingOwnerId
            OUTER APPLY (SELECT TOP (1) * FROM intg.SeatGroupReading x WHERE x.SeatGroupId = g.SeatGroupId ORDER BY x.SeatGroupReadingId DESC) r
            WHERE g.EffectiveTo IS NULL
            ORDER BY CASE g.Purpose WHEN 'LICENSE' THEN 0 WHEN 'LOB_TRACKING' THEN 1 ELSE 2 END, g.DisplayName
            """)).ToList();
    }

    public async Task<IReadOnlyList<SeatSkuRow>> SkusAsync()
    {
        await using var c = await db.OpenSystemAsync();
        return (await c.QueryAsync<SeatSkuRow>(
            """
            SELECT k.SkuId, k.SkuPartNumber, k.Name, k.Kind, k.IsActive, k.Notes, r.EnabledUnits, r.ConsumedUnits
            FROM core.SeatSku k
            LEFT JOIN intg.SeatSkuReading r ON r.SkuId = k.SkuId AND r.SyncRunId = (SELECT MAX(SyncRunId) FROM intg.SeatSkuReading)
            ORDER BY k.Kind, k.Name
            """)).ToList();
    }

    public async Task<IReadOnlyList<SettingRow>> SeatSettingRowsAsync()
    {
        await using var c = await db.OpenSystemAsync();
        return (await c.QueryAsync<SettingRow>("SELECT SettingKey, SettingValue, Description FROM ref.Setting WHERE SettingKey LIKE 'Seats.%' ORDER BY SettingKey")).ToList();
    }

    /// <summary>The hierarchy audit's mapping: each active tracking group, its line of business, its expected leader and level.</summary>
    public async Task<IReadOnlyList<SeatMappingRow>> MappingAsync()
    {
        await using var c = await db.OpenSystemAsync();
        return (await c.QueryAsync<SeatMappingRow>(
            """
            SELECT g.PublicId, g.DisplayName AS GroupName, fo.Name AS LobName, g.FundingOwnerId, g.ExpectedLeaderUpn, g.ExpectedLevel,
                   (SELECT COUNT(*) FROM intg.GroupMember gm JOIN rpt.fn_SeatHolders() h ON h.MemberObjectId = gm.MemberObjectId
                    WHERE gm.GroupId IN (g.EntraGroupId, g.AdObjectGuid)) AS SeatHolders
            FROM core.SeatGroup g
            LEFT JOIN core.FundingOwner fo ON fo.FundingOwnerId = g.FundingOwnerId
            WHERE g.Purpose = 'LOB_TRACKING' AND g.EffectiveFrom <= @today AND (g.EffectiveTo IS NULL OR g.EffectiveTo >= @today)
            ORDER BY g.DisplayName
            """, new { today = Today })).ToList();
    }

    /// <summary>A line of business's active tracking group, to open it on Seat groups; null when it has none.</summary>
    public async Task<Guid?> TrackingGroupOfAsync(int fundingOwnerId)
    {
        await using var c = await db.OpenSystemAsync();
        return await c.ExecuteScalarAsync<Guid?>("SELECT TOP (1) PublicId FROM core.SeatGroup WHERE FundingOwnerId = @fundingOwnerId AND Purpose = 'LOB_TRACKING' AND EffectiveTo IS NULL", new { fundingOwnerId });
    }

    /// <summary>Certified months with the hierarchy audit and Duplicate review frozen at certification, newest first.</summary>
    public async Task<IReadOnlyList<(DateTime Month, string? AuditJson, string? DuplicatesJson)>> FrozenReportsAsync()
    {
        await using var c = await db.OpenSystemAsync();
        return (await c.QueryAsync<(DateTime, string?, string?)>(
            "SELECT PeriodMonth, AuditJson, DuplicatesJson FROM core.SeatMonthCertification ORDER BY PeriodMonth DESC")).ToList();
    }

    /// <summary>
    /// The hierarchy audit's population: every seat holder in an active tracking group, once per group they are in, with
    /// the group's mapping. The sign-in from the license read, else the Workbench's own record of the person.
    /// </summary>
    public async Task<IReadOnlyList<SeatAuditMember>> AuditPopulationAsync()
    {
        await using var c = await db.OpenSystemAsync();
        return (await c.QueryAsync<SeatAuditMember>(
            """
            SELECT gm.MemberObjectId, COALESCE(x.UserPrincipalName, p.UserPrincipalName) AS UserPrincipalName, p.DisplayName,
                   g.PublicId AS GroupPublicId, g.DisplayName AS GroupName, fo.Name AS LobName, g.FundingOwnerId, g.ExpectedLeaderUpn, g.ExpectedLevel
            FROM core.SeatGroup g
            JOIN intg.GroupMember gm ON gm.GroupId IN (g.EntraGroupId, g.AdObjectGuid)
            JOIN rpt.fn_SeatHolders() h ON h.MemberObjectId = gm.MemberObjectId
            LEFT JOIN core.FundingOwner fo ON fo.FundingOwnerId = g.FundingOwnerId
            OUTER APPLY (SELECT TOP (1) s.UserPrincipalName FROM intg.SeatHolder s WHERE s.MemberObjectId = gm.MemberObjectId AND s.UserPrincipalName IS NOT NULL) x
            LEFT JOIN sec.Person p ON p.EntraObjectId = gm.MemberObjectId
            WHERE g.Purpose = 'LOB_TRACKING' AND g.EffectiveFrom <= @today AND (g.EffectiveTo IS NULL OR g.EffectiveTo >= @today)
              -- A central-cost line is audited when its group has an expected leader (for example Executive Leadership,
              -- mapped to the top of the organization); without one it is left out rather than shown as unknown.
              AND (ISNULL(fo.IsCentralCost, 0) = 0 OR g.ExpectedLeaderUpn IS NOT NULL)
            """, new { today = Today }, commandTimeout: 300)).ToList();
    }

    /// <summary>The months from the tracking start (Seats.TrackingStart) to this month, newest first.</summary>
    public Task<IReadOnlyList<DateTime>> SeatMonthsAsync() => db.InTransactionAsync(u => SeatMonths.MonthsAsync(u, clock.UtcNow));

    public Task<IReadOnlyList<SeatPeriod>> SeatPeriodsAsync() => db.InTransactionAsync(SeatMonths.PeriodsAsync);

    /// <summary>A whole period, its months so far added up line by line.</summary>
    public async Task<SeatPeriodView> SeatPeriodAsync(SeatPeriod period)
    {
        var s = await SettingsAsync();
        return await db.InTransactionAsync(u => SeatMonths.PeriodAsync(u, period, clock.UtcNow, s));
    }

    /// <summary>The Saturday-to-Friday weeks from the tracking start's week to this week, newest first.</summary>
    public Task<IReadOnlyList<DateTime>> SeatWeeksAsync() => db.InTransactionAsync(u => SeatWeeks.WeeksAsync(u, clock.UtcNow));

    /// <summary>One week: each line certified (frozen) or a draft built from its days.</summary>
    public async Task<SeatWeekView> SeatWeekAsync(DateTime weekEnding)
    {
        var s = await SettingsAsync();
        return await db.InTransactionAsync(u => SeatWeeks.WeekAsync(u, weekEnding, clock.UtcNow, s));
    }

    /// <summary>One line of business's latest weeks, newest first, for its page.</summary>
    public async Task<IReadOnlyList<(SeatWeekView Week, SeatWeekLine? Line)>> LobWeeksAsync(int fundingOwnerId, int count)
    {
        var s = await SettingsAsync();
        return await db.InTransactionAsync(u => SeatWeeks.LobWeeksAsync(u, fundingOwnerId, count, clock.UtcNow, s));
    }

    /// <summary>One month: certified (frozen) or the draft built from its days, with cumulative overage and adjustments.</summary>
    public async Task<SeatMonthView> SeatMonthAsync(DateTime month)
    {
        var s = await SettingsAsync();
        return await db.InTransactionAsync(u => SeatMonths.MonthAsync(u, month, clock.UtcNow, s));
    }

    /// <summary>
    /// Seat holders who may be licensed or counted through more than one AD group: in two or more active tracking groups
    /// (counted by more than one line of business), or given the Copilot license by more than one group (or by a group
    /// and directly).
    /// </summary>
    public async Task<IReadOnlyList<SeatMultiGroupRow>> MultipleGroupsAsync()
    {
        await using var c = await db.OpenSystemAsync();
        return (await c.QueryAsync<SeatMultiGroupRow>(
            """
            WITH tracking AS (
                SELECT gm.MemberObjectId, g.DisplayName, fo.Name AS LobName, g.FundingOwnerId
                FROM core.SeatGroup g
                JOIN intg.GroupMember gm ON gm.GroupId IN (g.EntraGroupId, g.AdObjectGuid)
                LEFT JOIN core.FundingOwner fo ON fo.FundingOwnerId = g.FundingOwnerId
                WHERE g.Purpose = 'LOB_TRACKING' AND g.EffectiveFrom <= @today AND (g.EffectiveTo IS NULL OR g.EffectiveTo >= @today)),
            licensing AS (
                SELECT DISTINCT s.MemberObjectId,
                       CASE WHEN s.AssignedByGroupId = '00000000-0000-0000-0000-000000000000' THEN N'Assigned directly'
                            ELSE COALESCE((SELECT TOP (1) lg.DisplayName FROM core.SeatGroup lg WHERE lg.EntraGroupId = s.AssignedByGroupId), CAST(s.AssignedByGroupId AS nvarchar(40))) END AS Source
                FROM intg.SeatHolder s JOIN core.SeatSku k ON k.SkuId = s.SkuId AND k.Kind = 'COPILOT_ADDON'
                WHERE s.State IN ('Active','ActiveWithError')),
            who AS (
                SELECT MemberObjectId FROM tracking GROUP BY MemberObjectId HAVING COUNT(*) > 1
                UNION SELECT MemberObjectId FROM licensing GROUP BY MemberObjectId HAVING COUNT(*) > 1)
            SELECT w.MemberObjectId,
                   COALESCE((SELECT TOP (1) s.UserPrincipalName FROM intg.SeatHolder s WHERE s.MemberObjectId = w.MemberObjectId AND s.UserPrincipalName IS NOT NULL), p.UserPrincipalName) AS UserPrincipalName,
                   p.DisplayName,
                   (SELECT COUNT(*) FROM tracking t WHERE t.MemberObjectId = w.MemberObjectId) AS TrackingGroupCount,
                   STUFF((SELECT N'; ' + t.DisplayName + COALESCE(N' (' + t.LobName + N')', N'') FROM tracking t WHERE t.MemberObjectId = w.MemberObjectId ORDER BY t.DisplayName FOR XML PATH(''), TYPE).value('.', 'nvarchar(max)'), 1, 2, '') AS TrackingGroups,
                   STUFF((SELECT DISTINCT N',' + CAST(t.FundingOwnerId AS nvarchar(12)) FROM tracking t WHERE t.MemberObjectId = w.MemberObjectId AND t.FundingOwnerId IS NOT NULL FOR XML PATH(''), TYPE).value('.', 'nvarchar(max)'), 1, 1, '') AS FundingOwnerIds,
                   (SELECT COUNT(*) FROM licensing l WHERE l.MemberObjectId = w.MemberObjectId) AS LicenseSourceCount,
                   STUFF((SELECT N'; ' + l.Source FROM licensing l WHERE l.MemberObjectId = w.MemberObjectId ORDER BY l.Source FOR XML PATH(''), TYPE).value('.', 'nvarchar(max)'), 1, 2, '') AS LicenseSources,
                   CAST(CASE WHEN EXISTS (SELECT 1 FROM rpt.fn_SeatHolders() h WHERE h.MemberObjectId = w.MemberObjectId) THEN 1 ELSE 0 END AS bit) AS HasSeat
            FROM who w
            LEFT JOIN sec.Person p ON p.EntraObjectId = w.MemberObjectId
            """, new { today = Today }, commandTimeout: 300)).ToList();
    }
}

/// <summary>One tracking group in the hierarchy audit's mapping.</summary>
public sealed class SeatMappingRow
{
    public Guid PublicId { get; init; }
    public string GroupName { get; init; } = "";
    public string? LobName { get; init; }
    /// <summary>The line of business whose tracking group it is, or null for a group tied to none.</summary>
    public int? FundingOwnerId { get; init; }
    public string? ExpectedLeaderUpn { get; init; }
    public byte? ExpectedLevel { get; init; }
    public int SeatHolders { get; init; }
}

/// <summary>One seat holder in one tracking group, with that group's mapping.</summary>
public sealed class SeatAuditMember
{
    public Guid MemberObjectId { get; init; }
    public string? UserPrincipalName { get; init; }
    public string? DisplayName { get; init; }
    public Guid GroupPublicId { get; init; }
    public string GroupName { get; init; } = "";
    public string? LobName { get; init; }
    /// <summary>The line of business whose tracking group it is.</summary>
    public int? FundingOwnerId { get; init; }
    public string? ExpectedLeaderUpn { get; init; }
    public byte? ExpectedLevel { get; init; }
}

/// <summary>A person in more than one tracking group, or licensed by more than one group.</summary>
public sealed class SeatMultiGroupRow
{
    public Guid MemberObjectId { get; init; }
    public string? UserPrincipalName { get; init; }
    public string? DisplayName { get; init; }
    public int TrackingGroupCount { get; init; }
    public string? TrackingGroups { get; init; }
    /// <summary>
    /// The lines of business whose tracking groups the person is in, comma-separated; null on a list frozen before they
    /// were kept, where <see cref="TrackingGroups"/> names them.
    /// </summary>
    public string? FundingOwnerIds { get; init; }
    public int LicenseSourceCount { get; init; }
    public string? LicenseSources { get; init; }
    public bool HasSeat { get; init; }

    /// <summary>
    /// Whether the person is in a tracking group of one of these lines of business: by <see cref="FundingOwnerIds"/>, or
    /// on a list frozen without them by a line's name in brackets after a group in <see cref="TrackingGroups"/>.
    /// </summary>
    public bool In(IReadOnlySet<int> lobs, IEnumerable<string> lobNames)
    {
        if (FundingOwnerIds is { } ids)
            return ids.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                      .Any(x => int.TryParse(x, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var id) && lobs.Contains(id));
        var groups = TrackingGroups ?? "";
        return lobNames.Any(n => !string.IsNullOrWhiteSpace(n) && groups.Contains("(" + n + ")", StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>The Copilot Studio groups for one line of business: whether each is set, and its tracking group's members in each.</summary>
public sealed class StudioGroupState
{
    public bool LicenseGroupSet { get; init; }
    public bool AccessGroupSet { get; init; }
    public bool BothSet => LicenseGroupSet && AccessGroupSet;
    public HashSet<Guid> InLicense { get; } = new();
    public HashSet<Guid> InAccess { get; } = new();
}
