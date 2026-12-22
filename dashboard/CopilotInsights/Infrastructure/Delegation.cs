namespace CopilotInsights.Infrastructure;

/// <summary>
/// One view of a leader's organization given to someone else (dash.OrgDelegation): who it shows (the leader), who may
/// look (the delegate), who gave it and as what (the leader themself, or an administrator with a reason), and until when.
/// </summary>
public sealed class OrgGrant
{
    public int DelegationId { get; set; }
    public string LeaderUpn { get; set; } = "";
    public string? LeaderName { get; set; }
    public string DelegateUpn { get; set; } = "";
    public string? DelegateName { get; set; }
    public string GivenByUpn { get; set; } = "";
    public string? GivenByName { get; set; }
    /// <summary>Leader or Admin (<see cref="Delegation.AsLeader"/>, <see cref="Delegation.AsAdmin"/>).</summary>
    public string GivenAs { get; set; } = "";
    /// <summary>The account the leader gave it from, for the grants made to that account (a grant by sign-in name).</summary>
    public string? LeaderSignIn { get; set; }
    public string? Reason { get; set; }
    public DateTime GivenUtc { get; set; }
    public DateTime EndsUtc { get; set; }
    public DateTime? RenewedUtc { get; set; }
    public DateTime? EndedUtc { get; set; }
    public string? EndedByUpn { get; set; }
    /// <summary>False for a leader's grant whose person is no longer in the leader's organization: it no longer works.</summary>
    public bool StillInOrg { get; set; } = true;
    /// <summary>False where the leader's or the person's account is disabled or gone from the directory: it no longer works.</summary>
    public bool AccountsEnabled { get; set; } = true;
    public int TotalRows { get; set; }

    /// <summary>The leader by name, or their sign-in where the directory has no name.</summary>
    public string Leader => string.IsNullOrWhiteSpace(LeaderName) ? LeaderUpn : LeaderName!;
    public string Delegate => string.IsNullOrWhiteSpace(DelegateName) ? DelegateUpn : DelegateName!;
}

/// <summary>
/// Views of a leader's organization shared with someone else. A leader (anyone with people under them who may open the
/// Leadership section's lists of their own people) lets one of their own people see their organization on My people's
/// usage, My people's agents and Person details, as they see it there; an administrator gives the same view of any
/// leader's organization to anyone, with a reason. Every view ends at most 90 days after it is given or renewed.
/// The view opens those three pages only, and only for the leader's organization: never the leader's other sections or
/// roles, never by email, and never passed on. Which leader a page shows is in its address (<see cref="Key"/>), and is
/// checked against an active grant on every request: the address is never trusted, and a grant that ended or ran out
/// stops working on the very next request, since nothing here is kept in memory.
/// </summary>
public static class Delegation
{
    /// <summary>The address value that names the leader whose organization a page shows: ?for=leader@contoso.com.</summary>
    public const string Key = "for";

    /// <summary>The longest a view lasts from the day it is given or renewed.</summary>
    public const int MaxDays = 90;

    /// <summary>The lengths offered on the forms; any whole number of days from 1 to <see cref="MaxDays"/> is taken.</summary>
    public static readonly int[] DayChoices = [7, 14, 30, 60, 90];

    /// <summary>The length the forms start at.</summary>
    public const int DefaultDays = 30;

    public const string AsLeader = "Leader", AsAdmin = "Admin";

    /// <summary>The longest reason an administrator can give (the column's width).</summary>
    public const int ReasonLength = 400;

    /// <summary>The only pages a view opens: the Leadership section's own-organization lists and Person details.</summary>
    public static readonly IReadOnlySet<string> Paths = new HashSet<string>(["/leadership/my-people", "/leadership/my-agents", "/leadership/person"], StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether a view opens this page.</summary>
    public static bool Opens(string? path) => path is not null && Paths.Contains(path.TrimEnd('/'));

    /// <summary>
    /// What anyone is told whose address names a leader without an active grant to them: the same words whether the
    /// leader exists or not, whether a grant was never given, ran out, was ended, or no longer holds. Nothing in it says
    /// which. The value asked for is shown back, no longer than a sign-in can be.
    /// </summary>
    public static string NotShared(string? asked)
    {
        var a = (asked ?? "").Trim();
        if (a.Length > 256) a = a[..256];
        return $"No view of {(a.Length == 0 ? "that" : a + "'s")} organization is shared with you, so it is not shown. A leader shares their organization from My people's usage; an administrator from Admin › Access.";
    }

    /// <summary>What a view of someone else's organization is told on the way to an email: it is for pages only.</summary>
    public const string NotByEmail = "A view of someone else's organization is for the pages only: it is not sent by email.";

    /// <summary>The same, as a change refused says it ("Not changed: ...").</summary>
    public const string NotByEmailChange = "a view of someone else's organization is for the pages only: it is not sent by email.";

    /// <summary>What a change made while viewing someone else's organization is told: a view is for reading, and is never passed on.</summary>
    public const string NotPassedOn = "You are viewing someone else's organization: nothing can be changed from it, and a view shared with you cannot be passed on.";

    /// <summary>
    /// The length asked for, in whole days, or why it is refused: from 1 to <see cref="MaxDays"/>. Pure, for the tests.
    /// </summary>
    public static string? DaysProblem(int days) =>
        days < 1 ? "choose how long the view lasts: at least 1 day."
        : days > MaxDays ? $"a view lasts at most {MaxDays} days from the day it is given or renewed; renew it nearer the end to keep it."
        : null;

    /// <summary>
    /// The administrator's reason, trimmed, or why it is refused: one is needed, of up to <see cref="ReasonLength"/>
    /// characters. Pure, for the tests.
    /// </summary>
    public static (string? Reason, string? Problem) CheckReason(string? reason)
    {
        var r = reason?.Trim();
        if (string.IsNullOrEmpty(r)) return (null, "give the reason for this view: it is shown to the leader and kept in the audit log.");
        if (r.Length > ReasonLength) return (null, $"the reason is longer than {ReasonLength} characters.");
        return (r, null);
    }

    /// <summary>
    /// Whether a grant is in force at <paramref name="nowUtc"/>: not ended, and not past its end. The database applies the
    /// same rule (<see cref="ActiveSql"/>) with its own clock. Pure, for the tests.
    /// </summary>
    public static bool Active(OrgGrant g, DateTime nowUtc) => g.EndedUtc is null && g.EndsUtc > nowUtc;

    /// <summary>
    /// How a grant stands at <paramref name="nowUtc"/>: Active, Expired (past its end), Ended (ended early), Not in force:
    /// account disabled (the leader's or the person's account is disabled or gone from the directory), or Moved out (a
    /// leader's grant whose person is no longer in their organization). The last two no longer work. Pure, for the tests.
    /// </summary>
    public static string Status(OrgGrant g, DateTime nowUtc) =>
        g.EndedUtc is not null ? "Ended" : g.EndsUtc <= nowUtc ? "Expired" : !g.AccountsEnabled ? AccountDisabled : g.StillInOrg ? "Active" : "Moved out";

    /// <summary>The status of a grant whose leader's or person's account is disabled or gone: kept in the lists, not in force.</summary>
    public const string AccountDisabled = "Not in force: account disabled";

    /// <summary>
    /// The SQL condition of a grant in force, on the alias d: not ended, not run out, the leader's account enabled in the
    /// directory, and the person's too: for a grant a leader gave, the person still in their organization with an enabled
    /// account (the leader gives only to their own people: one who has moved out of it loses the view at once); for an
    /// administrator's, wherever the person is, with an enabled account. A disabled or departed account loses it on the
    /// next request.
    /// </summary>
    public const string ActiveSql = @"d.EndedUtc IS NULL AND d.EndsUtc > SYSUTCDATETIME()
  AND EXISTS (SELECT 1 FROM dash.Person AS dl WHERE dl.Upn = d.LeaderUpn AND dl.AccountEnabled = 1)
  AND (d.GivenAs = 'Admin' AND EXISTS (SELECT 1 FROM dash.Person AS dd WHERE dd.Upn = d.DelegateUpn AND dd.AccountEnabled = 1)
       OR d.GivenAs = 'Leader' AND EXISTS (SELECT 1 FROM dash.OrgClosure AS dc WHERE dc.AncestorUpn = d.LeaderUpn AND dc.DescendantUpn = d.DelegateUpn AND dc.Depth > 0 AND dc.DescendantEnabled = 1))";

    /// <summary>The columns of <see cref="OrgGrant"/>, from dash.OrgDelegation AS d with the leader, the person and the giver named.</summary>
    public const string Columns = @"d.DelegationId, d.LeaderUpn, lp.DisplayName AS LeaderName, d.DelegateUpn, dp.DisplayName AS DelegateName,
       d.GivenByUpn, gp.DisplayName AS GivenByName, d.GivenAs, d.LeaderSignIn, d.Reason, d.GivenUtc, d.EndsUtc, d.RenewedUtc, d.EndedUtc, d.EndedByUpn,
       CAST(CASE WHEN d.GivenAs = 'Admin' OR EXISTS (SELECT 1 FROM dash.OrgClosure AS sc WHERE sc.AncestorUpn = d.LeaderUpn AND sc.DescendantUpn = d.DelegateUpn AND sc.Depth > 0) THEN 1 ELSE 0 END AS BIT) AS StillInOrg,
       CAST(CASE WHEN lp.AccountEnabled = 1 AND dp.AccountEnabled = 1 THEN 1 ELSE 0 END AS BIT) AS AccountsEnabled";

    public const string Joins = @"LEFT JOIN dash.Person AS lp ON lp.Upn = d.LeaderUpn
LEFT JOIN dash.Person AS dp ON dp.Upn = d.DelegateUpn
LEFT JOIN dash.Person AS gp ON gp.Upn = d.GivenByUpn";

    /// <summary>Whether this database has the table (Install-CopilotAudit.ps1 -Dashboard adds it); without it nothing is shared.</summary>
    public static async Task<bool> InstalledAsync(Db db)
    {
        using (QueryCache.Off())
            return await db.ScalarAsync<int>("SELECT CASE WHEN OBJECT_ID(N'dash.OrgDelegation', N'U') IS NULL THEN 0 ELSE 1 END;") == 1;
    }

    /// <summary>
    /// The grant in force that lets <paramref name="viewer"/> see <paramref name="leaderUpn"/>'s organization now, or null:
    /// read from the database on every request, never from memory, so a grant that ends or runs out stops at once. A
    /// grant a leader gave also needs the leader still able to open their own organization's lists
    /// (<see cref="LeaderMayAsync"/>): what they can no longer see, nobody sees through them.
    /// </summary>
    public static async Task<OrgGrant?> ValidAsync(Db db, IServiceProvider services, Viewer viewer, string? leaderUpn)
    {
        if (viewer.Upn is not { } me || string.IsNullOrWhiteSpace(leaderUpn) || leaderUpn.Length > 256) return null;
        if (!await InstalledAsync(db)) return null;
        OrgGrant? g;
        using (QueryCache.Off())
            g = (await db.QueryAsync<OrgGrant>($@"
SELECT TOP (1) {Columns}
FROM dash.OrgDelegation AS d
{Joins}
WHERE d.DelegateUpn = @me AND d.LeaderUpn = @leader AND {ActiveSql}
ORDER BY CASE WHEN d.GivenAs = 'Admin' THEN 0 ELSE 1 END, d.EndsUtc DESC;", new { me, leader = leaderUpn.Trim() })).FirstOrDefault();
        if (g is null || string.Equals(g.LeaderUpn, me, StringComparison.OrdinalIgnoreCase)) return null;
        if (g.GivenAs == AsLeader && !await LeaderMayAsync(db, services, g.LeaderUpn, g.LeaderSignIn)) return null;
        return g;
    }

    /// <summary>
    /// The views shared with this viewer that are in force now, by leader's name: one a leader (the first by end, where
    /// a leader shared twice). A grant a leader gave is listed only while the leader may still open their own lists.
    /// </summary>
    public static async Task<IReadOnlyList<OrgGrant>> SharedWithAsync(Db db, IServiceProvider services, Viewer viewer)
    {
        if (viewer.Upn is not { } me || !await InstalledAsync(db)) return [];
        List<OrgGrant> rows;
        using (QueryCache.Off())
            rows = await db.QueryAsync<OrgGrant>($@"
SELECT {Columns}
FROM dash.OrgDelegation AS d
{Joins}
WHERE d.DelegateUpn = @me AND d.LeaderUpn <> @me AND {ActiveSql}
ORDER BY COALESCE(lp.DisplayName, d.LeaderUpn), d.LeaderUpn, CASE WHEN d.GivenAs = 'Admin' THEN 0 ELSE 1 END, d.EndsUtc DESC;", new { me });
        var kept = new List<OrgGrant>();
        foreach (var g in rows.GroupBy(r => r.LeaderUpn, StringComparer.OrdinalIgnoreCase))
            foreach (var one in g)
                if (one.GivenAs == AsAdmin || await LeaderMayAsync(db, services, one.LeaderUpn, one.LeaderSignIn)) { kept.Add(one); break; }
        return kept;
    }

    /// <summary>
    /// Every view of this leader's organization, whoever gave it: those in force, and those that ended or ran out in the
    /// last <see cref="MaxDays"/> days, newest first. For the leader's own list on My people's usage.
    /// </summary>
    public static async Task<List<OrgGrant>> OnLeaderAsync(Db db, string leaderUpn)
    {
        using (QueryCache.Off())
            return await db.QueryAsync<OrgGrant>($@"
SELECT {Columns}
FROM dash.OrgDelegation AS d
{Joins}
WHERE d.LeaderUpn = @leader
  AND (d.EndedUtc IS NULL AND d.EndsUtc > DATEADD(DAY, -{MaxDays}, SYSUTCDATETIME()) OR d.EndedUtc > DATEADD(DAY, -{MaxDays}, SYSUTCDATETIME()))
ORDER BY CASE WHEN d.EndedUtc IS NULL AND d.EndsUtc > SYSUTCDATETIME() THEN 0 ELSE 1 END, d.EndsUtc DESC, d.DelegationId DESC;", new { leader = leaderUpn });
    }

    /// <summary>
    /// Whether the leader may still open their own organization's lists in the Leadership section, worked out without
    /// their sign-in, as a report subscription is: the grants to their sign-in (UPN), to the account they gave the view
    /// from, to the AD groups the nightly directory load records them in, and to the Entra groups Microsoft Graph says
    /// they are in; the Leadership section with its lists that name people; and the dashboard's level limit. A grant
    /// to a Windows group the directory load does not record gives nothing here.
    /// </summary>
    public static async Task<bool> LeaderMayAsync(Db db, IServiceProvider services, string leaderUpn, string? leaderSignIn)
    {
        using (QueryCache.Off())
        {
            /* A leader whose account is disabled or gone from the directory sees nothing, so nobody sees through them. */
            var level = (await db.QueryAsync<(string Upn, byte? Level, bool? Enabled)>("SELECT Upn, Level, AccountEnabled FROM dash.Person WHERE Upn = @leaderUpn;", new { leaderUpn })).ToList();
            if (level.Count == 0 || level[0].Enabled != true) return false;
            var grants = await ViewerService.GrantsAsync(db);
            var groups = grants.Select(g => g.Principal).Where(p => p.Contains('\\')).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var held = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (groups.Count > 0 && await db.ScalarAsync<int>("SELECT CASE WHEN OBJECT_ID(N'audit.GroupMember', N'U') IS NULL THEN 0 ELSE 1 END;") == 1)
                foreach (var chunk in groups.Chunk(500))
                    held.UnionWith(await db.QueryAsync<string>(
                        "SELECT GroupName FROM audit.GroupMember WHERE UserPrincipalName = @leaderUpn AND GroupName IN @chunk;", new { leaderUpn, chunk }));
            var entra = grants.Select(g => EntraPrincipal.TryParse(g.Principal, out var id) ? id : Guid.Empty).Where(id => id != Guid.Empty).Distinct().ToList();
            if (entra.Count > 0 && services.GetService<EntraGraph>() is { Available: true } graph && services.GetService<ViewerService>() is { } viewers
                && await viewers.ObjectIdOfAsync(leaderUpn) is { } oid)
            {
                try { foreach (var id in await graph.MemberOfAsync(oid, entra)) held.Add(EntraPrincipal.Of(id)); }
                catch (Exception ex) when (ex is not OperationCanceledException) { /* Graph unreachable: the Entra groups give nothing, as for a subscription */ }
            }
            var access = AccessRules.Resolve(grants.Where(g => Same(g.Principal, leaderUpn) || (leaderSignIn is not null && Same(g.Principal, leaderSignIn)) || held.Contains(g.Principal)));
            var settings = services.GetService<Settings>();
            var max = settings is null ? 0 : Math.Clamp(await settings.IntAsync("MaxViewerLevel", 0), 0, 15);
            return LeaderMay(level[0].Level, access, max);
        }
    }

    /// <summary>
    /// The rule <see cref="LeaderMayAsync"/> applies to what reaches the leader: the dashboard's level limit lets them in,
    /// and a grant opens the Leadership section to them with its lists that name people. Pure, for the tests.
    /// </summary>
    public static bool LeaderMay(int? level, GrantedAccess access, int maxLevel) =>
        AccessRules.MayUseDashboard(level, access.Roles, maxLevel)
        && access.Sections.Contains(Sections.Leadership) && access.NamedSections.Contains(Sections.Leadership);

    static bool Same(string a, string? b) => b is not null && string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>Why an administrator cannot give or renew a view for themselves: another administrator can.</summary>
    public const string NotToSelf = "you cannot share a leader's organization with yourself; another administrator can.";

    /* ---- Changes. Each runs inside the page's audited change (its transaction and audit row); what it refuses it
       throws as an ArgumentException, which the page shows and audits as "Not changed". ---------------------------- */

    /// <summary>
    /// Gives a view of <paramref name="leaderUpn"/>'s organization to <paramref name="delegateUpn"/> for <paramref name="days"/>
    /// days. As the leader, only to someone in their organization; as an administrator, to anyone in the directory, with a
    /// reason. Refused where one is already in force (renew it instead). Returns what was done.
    /// </summary>
    public static async Task<string> GiveAsync(Db db, string leaderUpn, string? delegateUpn, int days, string givenAs, string givenBy, string? leaderSignIn, string? reason)
    {
        if (!await InstalledAsync(db)) throw new ArgumentException("sharing a view of an organization needs this release's database step: run Install-CopilotAudit.ps1 -Dashboard.");
        var person = delegateUpn?.Trim();
        if (string.IsNullOrEmpty(person) || person.Length > 256) throw new ArgumentException("choose the person who may see the organization.");
        if (DaysProblem(days) is { } dp) throw new ArgumentException(dp);
        if (string.Equals(person, leaderUpn, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("a leader sees their own organization already.");
        if (givenAs == AsAdmin)
        {
            if (Same(person, givenBy)) throw new ArgumentException(NotToSelf);
            var (r, problem) = CheckReason(reason);
            if (problem is not null) throw new ArgumentException(problem);
            reason = r;
            if (await db.ScalarAsync<int>("SELECT CASE WHEN EXISTS (SELECT 1 FROM dash.OrgClosure WHERE AncestorUpn = @leaderUpn AND Depth > 0) THEN 1 ELSE 0 END;", new { leaderUpn }) == 0)
                throw new ArgumentException($"nobody reports to {leaderUpn} in the directory as it stands today, so there is no organization to show.");
            if (await db.ScalarAsync<int>("SELECT COUNT(*) FROM dash.Person WHERE Upn = @person;", new { person }) == 0)
                throw new ArgumentException($"{person} is not in the directory. Choose the person from the names offered.");
        }
        else
        {
            reason = null;
            /* The leader's own people only, at any depth: never someone outside, and never by a value the leader cannot see. */
            if (await db.ScalarAsync<int>("SELECT COUNT(*) FROM dash.OrgClosure WHERE AncestorUpn = @leaderUpn AND DescendantUpn = @person AND Depth > 0;", new { leaderUpn, person }) == 0)
                throw new ArgumentException($"{person} does not report to you in the directory. You can share your organization only with someone in it; an administrator can share it with anyone, in Admin › Access.");
        }
        /* A view to or of a disabled account would not work: refused rather than given dead. */
        if (await db.ScalarAsync<int>("SELECT COUNT(*) FROM dash.Person WHERE Upn IN (@leaderUpn, @person) AND AccountEnabled = 1;", new { leaderUpn, person }) < 2)
            throw new ArgumentException($"the account of {leaderUpn} or of {person} is disabled or not in the directory, so the view would not work.");
        /* One in force at a time for a leader and a person: held under a lock until the insert, so two at once give one. */
        var id = await db.ScalarAsync<int>($@"
DECLARE @now DATETIME2(0) = SYSUTCDATETIME();
IF EXISTS (SELECT 1 FROM dash.OrgDelegation WITH (UPDLOCK, HOLDLOCK) WHERE LeaderUpn = @leaderUpn AND DelegateUpn = @person AND EndedUtc IS NULL AND EndsUtc > @now)
    SELECT CAST(0 AS INT);
ELSE
BEGIN
    INSERT INTO dash.OrgDelegation (LeaderUpn, DelegateUpn, GivenByUpn, GivenAs, LeaderSignIn, Reason, GivenUtc, EndsUtc)
    VALUES (@leaderUpn, @person, @givenBy, @givenAs, @leaderSignIn, @reason, @now, DATEADD(DAY, @days, @now));
    SELECT CAST(SCOPE_IDENTITY() AS INT);
END", new { leaderUpn, person, givenBy, givenAs, leaderSignIn = givenAs == AsLeader ? leaderSignIn : null, reason, days });
        if (id == 0) throw new ArgumentException($"{person} can already see this organization: renew that view instead.");
        var ends = await db.ScalarAsync<DateTime>("SELECT EndsUtc FROM dash.OrgDelegation WHERE DelegationId = @id;", new { id });
        return $"Shared {leaderUpn}'s organization with {person} until {ends:yyyy-MM-dd HH:mm} UTC ({days} days, view {id}, given as {(givenAs == AsAdmin ? "an administrator" : "the leader")}).";
    }

    /// <summary>
    /// A new end, <paramref name="days"/> days from now, for a view not ended early (one that ran out opens again). A
    /// leader renews only what they gave, and only while the person is still in their organization; an administrator
    /// only what an administrator gave.
    /// </summary>
    public static async Task<string> RenewAsync(Db db, int id, int days, string by, bool asAdmin)
    {
        if (DaysProblem(days) is { } dp) throw new ArgumentException(dp);
        var g = await OneAsync(db, id) ?? throw new ArgumentException("that view is not found.");
        if (g.EndedUtc is not null) throw new ArgumentException("that view was ended; share the organization again instead.");
        if (asAdmin ? g.GivenAs != AsAdmin : g.GivenAs != AsLeader || !string.Equals(g.LeaderUpn, by, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException(asAdmin ? "an administrator renews only the views an administrator gave; the leader renews their own." : "you can renew only the views you gave of your own organization.");
        if (asAdmin && Same(g.DelegateUpn, by)) throw new ArgumentException(NotToSelf);
        if (!asAdmin && await db.ScalarAsync<int>("SELECT COUNT(*) FROM dash.OrgClosure WHERE AncestorUpn = @leader AND DescendantUpn = @person AND Depth > 0;", new { leader = g.LeaderUpn, person = g.DelegateUpn }) == 0)
            throw new ArgumentException($"{g.DelegateUpn} no longer reports to you in the directory, so the view cannot be renewed.");
        /* One in force at a time for a leader and a person, as a give: a view that ran out is not reopened while another
           is in force, checked under the same lock as a give, held until the update. */
        var n = await db.ScalarAsync<int>(@"
DECLARE @now DATETIME2(0) = SYSUTCDATETIME();
IF EXISTS (SELECT 1 FROM dash.OrgDelegation WITH (UPDLOCK, HOLDLOCK)
           WHERE LeaderUpn = @leader AND DelegateUpn = @person AND DelegationId <> @id AND EndedUtc IS NULL AND EndsUtc > @now)
    SELECT CAST(-1 AS INT);
ELSE
BEGIN
    UPDATE dash.OrgDelegation SET EndsUtc = DATEADD(DAY, @days, @now), RenewedUtc = @now, RenewedByUpn = @by
    WHERE DelegationId = @id AND EndedUtc IS NULL AND GivenAs = @givenAs;
    SELECT @@ROWCOUNT;
END", new { id, days, by, givenAs = g.GivenAs, leader = g.LeaderUpn, person = g.DelegateUpn });
        if (n == -1) throw new ArgumentException($"{g.DelegateUpn} has another view of this organization in force: renew or end that one instead.");
        if (n == 0) throw new ArgumentException("that view changed meanwhile; open the page again.");
        var ends = await db.ScalarAsync<DateTime>("SELECT EndsUtc FROM dash.OrgDelegation WHERE DelegationId = @id;", new { id });
        return $"Renewed the view of {g.LeaderUpn}'s organization for {g.DelegateUpn} until {ends:yyyy-MM-dd HH:mm} UTC ({days} days, view {id}; it was to end {g.EndsUtc:yyyy-MM-dd HH:mm} UTC).";
    }

    /// <summary>Ends a view now. A leader ends only what they gave; an administrator any.</summary>
    public static async Task<string> EndAsync(Db db, int id, string by, bool asAdmin)
    {
        var g = await OneAsync(db, id) ?? throw new ArgumentException("that view is not found.");
        if (g.EndedUtc is not null) throw new ArgumentException("that view was ended already.");
        if (!asAdmin && (g.GivenAs != AsLeader || !string.Equals(g.LeaderUpn, by, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("you can end only the views you gave of your own organization; an administrator ends the ones an administrator gave.");
        var n = await db.ExecuteAsync(@"
UPDATE dash.OrgDelegation SET EndedUtc = SYSUTCDATETIME(), EndedByUpn = @by WHERE DelegationId = @id AND EndedUtc IS NULL;", new { id, by });
        if (n == 0) throw new ArgumentException("that view was ended already.");
        return $"Ended the view of {g.LeaderUpn}'s organization for {g.DelegateUpn} (view {id}, given by {g.GivenByUpn} as {(g.GivenAs == AsAdmin ? "an administrator" : "the leader")}).";
    }

    static async Task<OrgGrant?> OneAsync(Db db, int id)
    {
        using (QueryCache.Off())
            return (await db.QueryAsync<OrgGrant>($"SELECT {Columns} FROM dash.OrgDelegation AS d {Joins} WHERE d.DelegationId = @id;", new { id })).FirstOrDefault();
    }

    /// <summary>The scope a page viewed through a grant is audited under: whose organization, and by which grant.</summary>
    public static string AuditScope(OrgGrant g) => $"{g.Leader} ({g.LeaderUpn})'s organization, shared with the viewer (view {g.DelegationId}, given as {(g.GivenAs == AsAdmin ? "an administrator" : "the leader")})";
}
