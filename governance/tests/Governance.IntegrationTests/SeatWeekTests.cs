using Dapper;
using Governance.Application;
using Governance.Application.Commands;
using Governance.Application.Data;
using Governance.Application.Outbox;
using Governance.Application.Queries;
using Governance.Application.Seats;
using Governance.Domain;

namespace Governance.IntegrationTests;

/// <summary>
/// Seats week by week, Saturday to Friday: a week's peak and charge at the weekly rate, certified line by line by the
/// line of business's seat admin (not by someone without a role on it, not before the Monday), frozen, and reopened by
/// the Platform Owner.
/// </summary>
public sealed class SeatWeekTests(SeededFixture fx) : IClassFixture<SeededFixture>
{
    private sealed class FixedClock(DateTime now) : IClock { public DateTime UtcNow { get; } = now; }

    private sealed class Someone(int personId, params RoleGrant[] roles) : ICurrentPrincipal
    {
        public bool IsAuthenticated => true;
        public int PersonId { get; } = personId;
        public int? RealPersonId => null;
        public string DisplayName => "someone";
        public bool IsCentral => roles.Any(r => r.ScopeType == "TENANT");
        public IReadOnlyList<RoleGrant> Roles { get; } = roles;
        public IReadOnlySet<string> AppRoles { get; } = new HashSet<string>();
        public IReadOnlySet<string> Permissions { get; } = new HashSet<string>();
        public IReadOnlyDictionary<int, IReadOnlySet<string>> ScopedPermissions { get; } = new Dictionary<int, IReadOnlySet<string>>();
    }

    [Fact]
    public async Task A_week_charges_its_peak_is_certified_by_its_seat_admin_frozen_and_reopened()
    {
        // Saturday 5 to Friday 11 December 2026; Monday 14 December, 10:00 in the Workbench time zone.
        var monday = new FixedClock(new DateTime(2026, 12, 14, 15, 0, 0, DateTimeKind.Utc));
        var saturday = new FixedClock(new DateTime(2026, 12, 12, 15, 0, 0, DateTimeKind.Utc));
        var friday = new DateTime(2026, 12, 11);
        var po = fx.Seed.As("platformOwner");
        var admin = fx.Seed.As("WEALTH.owner");
        SeatCommands As(ICurrentPrincipal p, IClock clock, int personId)
            => new(new CommandRunner(fx.Host.DbFor(personId == po.PersonId ? po : admin), p, new AuditWriter(clock)), clock, new OutboxWriter());
        var poCmd = As(new Someone(po.PersonId, new RoleGrant(Roles.PlatformOwner, "TENANT", null)), monday, po.PersonId);
        var db = fx.Host.DbFor(po);
        using var c = fx.Admin();
        var keep = c.Query<(string Key, string Value)>("SELECT SettingKey, SettingValue FROM ref.Setting WHERE SettingKey IN ('Seats.TrackingStart','Seats.RatePerSeatMonth')").ToList();
        var fo = c.ExecuteScalar<int>(
            "INSERT core.FundingOwner (Code, Name, OwnerType, Status, EffectiveFrom) OUTPUT inserted.FundingOwnerId VALUES ('TSTWEEK', 'Week test line', 'LOB', 'ACTIVE', '2026-01-01');");
        var key = SeatMonths.LobKey(fo);
        try
        {
            c.Execute("""
                UPDATE ref.Setting SET SettingValue = '2026-12-01' WHERE SettingKey = 'Seats.TrackingStart';
                UPDATE ref.Setting SET SettingValue = '30.00' WHERE SettingKey = 'Seats.RatePerSeatMonth';
                DELETE intg.SeatDay WHERE Day BETWEEN '2026-12-05' AND '2026-12-14';
                DELETE core.SeatWeek WHERE WeekEnding = '2026-12-11';
                """);
            c.Execute("INSERT core.SeatReservation (FundingOwnerId, Seats, ChangeKind, EffectiveFrom) VALUES (@fo, 50, 'INITIAL', '2026-10-01')", new { fo });
            // 40 seats a day, 60 on Wednesday the 9th; every day measured.
            for (var d = new DateTime(2026, 12, 5); d <= friday; d = d.AddDays(1))
            {
                var seats = d.Day == 9 ? 60 : 40;
                c.Execute("INSERT intg.SeatDay (Day, RowKey, FundingOwnerId, Members, Seats, Reserved) VALUES (@d, @key, @fo, @seats, @seats, 50)", new { d, key, fo, seats });
                c.Execute("INSERT intg.SeatDay (Day, RowKey, Members, Seats, Purchased) VALUES (@d, 'TENANT', 0, 1000, 1200)", new { d });
            }
            var settings = await db.InTransactionAsync(SeatSettings.LoadAsync);

            var week = await db.InTransactionAsync(u => SeatWeeks.WeekAsync(u, new DateTime(2026, 12, 9), monday.UtcNow, settings));
            Assert.Equal((friday, new DateTime(2026, 12, 5), 7, 7, true, true), (week.WeekEnding, week.WeekStart, week.DaysMeasured, week.DaysExpected, week.Ended, week.CertifyOpen));
            Assert.Equal(6.9231m, week.Rate);   // 30.00 a month times 12, over 52
            var line = week.Lines.Single(l => l.RowKey == key);
            Assert.Equal((50, 60, 40, 40, 7), (line.Reserved, line.PeakSeats, line.LowSeats, line.WeekEndSeats, line.DaysMeasured));
            Assert.Equal((60, 415.39m, 69.23m, "DRAFT"), (line.ChargeSeats, line.Charge, line.Overage, line.Status));   // the peak above the reservation of 50

            // Someone with no role on the line of business is refused; so is everyone before the Monday.
            var adminCmd = As(new Someone(admin.PersonId), monday, admin.PersonId);
            var refused = await Assert.ThrowsAsync<DomainException>(() => adminCmd.CertifySeatWeekAsync(Guid.NewGuid(), friday, key, null));
            Assert.Contains("seat admin or business owner", refused.Message);
            await Assert.ThrowsAsync<DomainException>(() => adminCmd.CertifySeatWeekAsync(Guid.NewGuid(), friday, null, null));   // every line: the Platform Owner only
            await Assert.ThrowsAsync<DomainException>(() => adminCmd.CertifySeatWeekAsync(Guid.NewGuid(), friday, SeatMonths.NoLobKey, null));

            // Its seat admin certifies its line from the Monday.
            c.Execute("INSERT sec.RoleAssignment (PersonId, RoleCode, ScopeType, ScopeId, EffectiveFrom, Source) VALUES (@p, 'LOB_SEAT_ADMIN', 'FUNDING_OWNER', @fo, '2026-01-01', 'WORKBENCH')",
                new { p = admin.PersonId, fo });
            var early = As(new Someone(admin.PersonId, new RoleGrant(SeatAccess.LobSeatAdmin, "FUNDING_OWNER", fo)), saturday, admin.PersonId);
            Assert.Contains("can be certified from Monday 14 December",
                (await Assert.ThrowsAsync<DomainException>(() => early.CertifySeatWeekAsync(Guid.NewGuid(), friday, key, null))).Message);
            var seatAdmin = As(new Someone(admin.PersonId, new RoleGrant(SeatAccess.LobSeatAdmin, "FUNDING_OWNER", fo)), monday, admin.PersonId);
            Assert.Equal("1", await seatAdmin.CertifySeatWeekAsync(Guid.NewGuid(), friday, key, null));
            Assert.Equal(1, c.ExecuteScalar<int>("SELECT COUNT(*) FROM core.SeatWeek WHERE WeekEnding = '2026-12-11' AND RowKey = @key AND CertifiedByPersonId = @p", new { key, p = admin.PersonId }));

            // Frozen: a later read of a higher peak in the week does not change it, nor certifies it twice.
            c.Execute("UPDATE intg.SeatDay SET Seats = 90 WHERE Day = '2026-12-10' AND RowKey = @key", new { key });
            week = await db.InTransactionAsync(u => SeatWeeks.WeekAsync(u, friday, monday.UtcNow, settings));
            Assert.Equal((60, 415.39m, "CERTIFIED"), (week.Lines.Single(l => l.RowKey == key).PeakSeats, week.Lines.Single(l => l.RowKey == key).Charge, week.Lines.Single(l => l.RowKey == key).Status));
            await Assert.ThrowsAsync<DomainException>(() => seatAdmin.CertifySeatWeekAsync(Guid.NewGuid(), friday, key, null));

            // A rate changed later leaves the certified line at the rate it was certified at.
            c.Execute("UPDATE ref.Setting SET SettingValue = '60.00' WHERE SettingKey = 'Seats.RatePerSeatMonth'");
            var later = await db.InTransactionAsync(SeatSettings.LoadAsync);
            week = await db.InTransactionAsync(u => SeatWeeks.WeekAsync(u, friday, monday.UtcNow, later));
            Assert.Equal(13.8462m, week.Rate);
            Assert.Equal((6.9231m, 415.39m), (week.Lines.Single(l => l.RowKey == key).Rate, week.Lines.Single(l => l.RowKey == key).Charge));
            c.Execute("UPDATE ref.Setting SET SettingValue = '30.00' WHERE SettingKey = 'Seats.RatePerSeatMonth'");
            Assert.Equal(1, c.ExecuteScalar<int>("SELECT COUNT(*) FROM aud.AuditLog WHERE Action = 'seat.week.certify' AND EntityId = '2026-12-11'"));

            // Only the Platform Owner reopens it, with a reason; the line is then built from its days again.
            await Assert.ThrowsAsync<DomainException>(() => seatAdmin.ReopenSeatWeekAsync(Guid.NewGuid(), friday, key, "The read was late."));
            await Assert.ThrowsAsync<DomainException>(() => poCmd.ReopenSeatWeekAsync(Guid.NewGuid(), friday, key, null));
            Assert.Equal("1", await poCmd.ReopenSeatWeekAsync(Guid.NewGuid(), friday, key, "The read was late."));
            week = await db.InTransactionAsync(u => SeatWeeks.WeekAsync(u, friday, monday.UtcNow, settings));
            Assert.Equal((90, "DRAFT"), (week.Lines.Single(l => l.RowKey == key).PeakSeats, week.Lines.Single(l => l.RowKey == key).Status));
        }
        finally
        {
            c.Execute("DELETE core.SeatWeek WHERE WeekEnding = '2026-12-11'");
            c.Execute("DELETE intg.SeatDay WHERE Day BETWEEN '2026-12-05' AND '2026-12-14'");
            c.Execute("DELETE sec.RoleAssignment WHERE ScopeType = 'FUNDING_OWNER' AND ScopeId = @fo", new { fo });
            c.Execute("DELETE core.SeatReservation WHERE FundingOwnerId = @fo", new { fo });
            c.Execute("DELETE core.FundingOwner WHERE FundingOwnerId = @fo", new { fo });
            foreach (var (k, v) in keep) c.Execute("UPDATE ref.Setting SET SettingValue = @v WHERE SettingKey = @k", new { k, v });
        }
    }
}
