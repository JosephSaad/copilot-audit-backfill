using System.Globalization;
using Dapper;
using Governance.Application.Queries;
using Governance.Domain;

namespace Governance.Web.Infrastructure;

/// <summary>
/// Seat holder details (<see cref="PagePath"/>): who may open it, whom they may open, and where a holder's name on the
/// seat pages leads. A line of business's business owner and seat admins (and a shared service's owner) manage its seats,
/// so they may open the people who hold a seat in it, or held one there on a day of the period shown; a central seat
/// role (the Platform Owner, FinOps, auditors: <see cref="SeatAccess.SeesAll"/>) covers every line of business. A name
/// opens Person record where the viewer may open it, else Seat holder details where they manage the holder's line, else
/// stays text.
/// </summary>
public static class SeatPersonLinks
{
    public const string PagePath = "/workbench/Registry/Seats/Person";

    /// <summary>The roles that manage one line of business's seats: its seat admins, its business owner, a shared service's owner.</summary>
    public static readonly IReadOnlyList<string> LineRoles = [SeatAccess.LobSeatAdmin, Roles.LobBusinessOwner, Roles.SharedServiceOwner];

    static readonly IReadOnlySet<int> NoLines = new HashSet<int>();

    /// <summary>A central seat role: every line of business. Pure, for the tests.</summary>
    public static bool Central(WebPrincipal p) => p.IsAuthenticated && SeatAccess.SeesAll(p);

    /// <summary>The lines of business whose seats this person manages, by a role held there today. Pure, for the tests.</summary>
    public static IReadOnlySet<int> Lines(WebPrincipal p) => !p.IsAuthenticated ? NoLines
        : p.Roles.Where(r => r.ScopeType == ScopeTypes.FundingOwner && r.ScopeId is not null && LineRoles.Contains(r.RoleCode)).Select(r => r.ScopeId!.Value).ToHashSet();

    /// <summary>Whether the person holds a seat role at all: without one, Seat holder details is refused.</summary>
    public static bool HasSeatRole(WebPrincipal p) => Central(p) || Lines(p).Count > 0;

    /// <summary>One person's details between two days, both included, as Person record's link carries them. Pure.</summary>
    public static string Href(string upn, DateTime from, DateTime to) =>
        PagePath + "?upn=" + Uri.EscapeDataString(upn) +
        "&from=" + from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "&to=" + to.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>
    /// What a seat page may link a name to: Person record (<see cref="Record"/>), or Seat holder details for the lines
    /// managed (<see cref="Central"/> for every one). Privacy mode closes Seat holder details, so it gives no line.
    /// </summary>
    public sealed record Choice(bool Record, bool Central, IReadOnlySet<int> Lines)
    {
        public static readonly Choice None = new(false, false, NoLines);

        /// <summary>Whether the viewer manages this line of business's seats (none given: the seats no line claims, central roles only).</summary>
        public bool Manages(int? fundingOwnerId) => Central || fundingOwnerId is int id && Lines.Contains(id);

        /// <summary>
        /// The name's link: Person record where the viewer may open it, else Seat holder details where they manage the
        /// line the person holds a seat in, else null and the name stays text. Only for a sign-in. Pure.
        /// </summary>
        public string? Href(string? upn, bool managesHolder, DateTime from, DateTime to) =>
            upn is not { } u || !u.Contains('@') ? null
            : Record ? CopilotInsights.Pages.PersonRecordLinks.Href(u, from, to)
            : managesHolder ? SeatPersonLinks.Href(u, from, to)
            : null;
    }

    /// <summary>
    /// The choice for the signed-in person on a seat page. A setting that cannot be read leaves out the link it decides
    /// (privacy mode taken as on): the list still shows.
    /// </summary>
    public static async Task<Choice> ForAsync(HttpContext http, WebPrincipal p, ILogger log)
    {
        var record = await CopilotInsights.Pages.PersonRecordLinks.OpensAsync(http, log);
        bool privacy;
        try { privacy = await http.RequestServices.GetRequiredService<CopilotInsights.Infrastructure.Settings>().PrivacyModeAsync(); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Privacy mode could not be read; names are not linked to Seat holder details.");
            privacy = true;
        }
        return privacy ? new Choice(record, false, NoLines) : new Choice(record, Central(p), Lines(p));
    }

    /// <summary>
    /// Whether the person behind this sign-in holds a Copilot seat today in one of the lines given, or held one there on
    /// a day from @from to @to (@all: any line, and for today any seat). One round trip of seeks: the seat read's sign-in
    /// (IX_SeatHolder_Upn) and the Workbench's own person (IX_Person_Upn) to the directory object ID, then each given
    /// line's tracking group by its member key (PK_GroupMember), and the kept spans by sign-in (IX_SeatHolderSpan_Upn).
    /// No list of holders is read. The spans are left out where the Workbench database has not been upgraded yet.
    /// </summary>
    public const string MaySql = """
        SET NOCOUNT ON;
        DECLARE @lines TABLE (FundingOwnerId int NOT NULL PRIMARY KEY);
        INSERT INTO @lines (FundingOwnerId)
        SELECT DISTINCT TRY_CAST(j.value AS int) FROM OPENJSON(@ids) AS j WHERE TRY_CAST(j.value AS int) IS NOT NULL;
        DECLARE @who TABLE (MemberObjectId uniqueidentifier NOT NULL PRIMARY KEY);
        INSERT INTO @who (MemberObjectId)
        SELECT s.MemberObjectId FROM intg.SeatHolder AS s
        JOIN core.SeatSku AS k ON k.SkuId = s.SkuId AND k.Kind = 'COPILOT_ADDON' AND k.IsActive = 1
        WHERE s.UserPrincipalName = @upn AND s.State IN ('Active','ActiveWithError')
        UNION
        SELECT s.MemberObjectId FROM sec.Person AS p
        JOIN intg.SeatHolder AS s ON s.MemberObjectId = p.EntraObjectId
        JOIN core.SeatSku AS k ON k.SkuId = s.SkuId AND k.Kind = 'COPILOT_ADDON' AND k.IsActive = 1
        WHERE p.UserPrincipalName = @upn AND s.State IN ('Active','ActiveWithError');
        DECLARE @may bit = 0;
        IF @all = 1 AND EXISTS (SELECT 1 FROM @who) SET @may = 1;
        ELSE IF EXISTS (SELECT 1 FROM @who AS w
                        CROSS JOIN core.SeatGroup AS g
                        CROSS APPLY (VALUES (g.EntraGroupId), (g.AdObjectGuid)) AS gk (GroupKey)
                        JOIN intg.GroupMember AS gm ON gm.GroupId = gk.GroupKey AND gm.MemberObjectId = w.MemberObjectId
                        WHERE g.Purpose = 'LOB_TRACKING' AND g.EffectiveTo IS NULL AND gk.GroupKey IS NOT NULL
                          AND g.FundingOwnerId IN (SELECT l.FundingOwnerId FROM @lines AS l)) SET @may = 1;
        IF @may = 0 AND OBJECT_ID(N'intg.SeatHolderSpan', N'U') IS NOT NULL
            SELECT @may = 1 WHERE EXISTS (SELECT 1 FROM intg.SeatHolderSpan AS sp
                                          WHERE sp.UserPrincipalName = @upn AND sp.FirstDay <= @to AND sp.LastDay >= @from
                                            AND (@all = 1 OR sp.FundingOwnerId IN (SELECT l.FundingOwnerId FROM @lines AS l)));
        SELECT @may;
        """;

    /// <summary>
    /// The days the person behind this sign-in held a Copilot seat in the lines given (@ids), for a line's own roles: the
    /// kept spans by sign-in (IX_SeatHolderSpan_Upn), and, for someone who holds one there today, a row with no last day
    /// (to today) from the first day of their current span, the one the latest seat read carried on, or with no first day
    /// (today only) where no span records them yet. Then the Workbench's time zone, for today. Keyed seeks only, as
    /// <see cref="MaySql"/>; the spans are left out where the Workbench database has not been upgraded yet.
    /// </summary>
    public const string HeldSql = """
        SET NOCOUNT ON;
        DECLARE @lines TABLE (FundingOwnerId int NOT NULL PRIMARY KEY);
        INSERT INTO @lines (FundingOwnerId)
        SELECT DISTINCT TRY_CAST(j.value AS int) FROM OPENJSON(@ids) AS j WHERE TRY_CAST(j.value AS int) IS NOT NULL;
        DECLARE @who TABLE (MemberObjectId uniqueidentifier NOT NULL PRIMARY KEY);
        INSERT INTO @who (MemberObjectId)
        SELECT s.MemberObjectId FROM intg.SeatHolder AS s
        JOIN core.SeatSku AS k ON k.SkuId = s.SkuId AND k.Kind = 'COPILOT_ADDON' AND k.IsActive = 1
        WHERE s.UserPrincipalName = @upn AND s.State IN ('Active','ActiveWithError')
        UNION
        SELECT s.MemberObjectId FROM sec.Person AS p
        JOIN intg.SeatHolder AS s ON s.MemberObjectId = p.EntraObjectId
        JOIN core.SeatSku AS k ON k.SkuId = s.SkuId AND k.Kind = 'COPILOT_ADDON' AND k.IsActive = 1
        WHERE p.UserPrincipalName = @upn AND s.State IN ('Active','ActiveWithError');
        DECLARE @now TABLE (FundingOwnerId int NOT NULL, MemberObjectId uniqueidentifier NOT NULL, PRIMARY KEY (FundingOwnerId, MemberObjectId));
        INSERT INTO @now (FundingOwnerId, MemberObjectId)
        SELECT DISTINCT g.FundingOwnerId, w.MemberObjectId
        FROM @who AS w
        CROSS JOIN core.SeatGroup AS g
        CROSS APPLY (VALUES (g.EntraGroupId), (g.AdObjectGuid)) AS gk (GroupKey)
        JOIN intg.GroupMember AS gm ON gm.GroupId = gk.GroupKey AND gm.MemberObjectId = w.MemberObjectId
        WHERE g.Purpose = 'LOB_TRACKING' AND g.EffectiveTo IS NULL AND gk.GroupKey IS NOT NULL
          AND g.FundingOwnerId IN (SELECT l.FundingOwnerId FROM @lines AS l);
        DECLARE @held TABLE (FirstDay date NULL, LastDay date NULL);
        IF OBJECT_ID(N'intg.SeatHolderSpan', N'U') IS NOT NULL AND OBJECT_ID(N'intg.SeatHolderSpanDay', N'U') IS NOT NULL
        BEGIN
            DECLARE @read date = (SELECT MAX(d.Day) FROM intg.SeatHolderSpanDay AS d);
            INSERT INTO @held (FirstDay, LastDay)
            SELECT sp.FirstDay, sp.LastDay FROM intg.SeatHolderSpan AS sp
            WHERE sp.UserPrincipalName = @upn AND sp.FundingOwnerId IN (SELECT l.FundingOwnerId FROM @lines AS l);
            INSERT INTO @held (FirstDay, LastDay)
            SELECT cur.FirstDay, NULL
            FROM @now AS n
            OUTER APPLY (SELECT TOP (1) sp.FirstDay FROM intg.SeatHolderSpan AS sp
                         WHERE sp.FundingOwnerId = n.FundingOwnerId AND sp.MemberObjectId = n.MemberObjectId AND sp.LastDay >= @read
                         ORDER BY sp.FirstDay DESC) AS cur;
        END
        ELSE
            INSERT INTO @held (FirstDay, LastDay) SELECT NULL, NULL FROM @now;
        SELECT h.FirstDay, h.LastDay FROM @held AS h;
        SELECT s.SettingValue FROM ref.Setting AS s WHERE s.SettingKey = 'Calendar.TimeZone';
        """;

    /// <summary>
    /// The days, merged and in order, this person held a Copilot seat in the lines of business this viewer manages (see
    /// <see cref="HeldSql"/>), today counted for a holder today. Empty for a viewer who manages no line.
    /// </summary>
    public static async Task<IReadOnlyList<(DateTime From, DateTime To)>> HeldAsync(Governance.Application.Data.Db workbench, WebPrincipal p, string upn, DateTime utcNow)
    {
        var lines = Lines(p);
        if (lines.Count == 0) return [];
        await using var c = await workbench.OpenUserAsync();
        await using var read = await c.QueryMultipleAsync(HeldSql, new { upn, ids = System.Text.Json.JsonSerializer.Serialize(lines.Order().ToArray()) });
        var rows = (await read.ReadAsync<(DateTime? First, DateTime? Last)>()).ToList();
        var zone = (await read.ReadAsync<string?>()).FirstOrDefault();
        var today = Governance.Application.Seats.SeatMonths.ToLocal(utcNow, zone).Date;
        return Merge(rows.Select(r => ((r.First ?? today).Date, (r.Last ?? today).Date)));
    }

    /// <summary>Days ranges, both ends included, as one ordered list with no overlap: ranges that meet or touch join. Pure.</summary>
    public static IReadOnlyList<(DateTime From, DateTime To)> Merge(IEnumerable<(DateTime From, DateTime To)> ranges)
    {
        var merged = new List<(DateTime From, DateTime To)>();
        foreach (var (from, to) in ranges.Where(r => r.To >= r.From).OrderBy(r => r.From))
        {
            if (merged.Count > 0 && from <= merged[^1].To.AddDays(1))
            {
                if (to > merged[^1].To) merged[^1] = (merged[^1].From, to);
            }
            else merged.Add((from, to));
        }
        return merged;
    }

    /// <summary>The part of each range from <paramref name="from"/> to <paramref name="to"/>, both included; ranges outside are dropped. Pure.</summary>
    public static IReadOnlyList<(DateTime From, DateTime To)> Clip(IReadOnlyList<(DateTime From, DateTime To)> ranges, DateTime from, DateTime to) =>
        ranges.Select(r => (From: r.From < from ? from.Date : r.From, To: r.To > to ? to.Date : r.To)).Where(r => r.To >= r.From).ToList();

    /// <summary>Whether this viewer may open this person's details over these days (see <see cref="MaySql"/>).</summary>
    public static async Task<bool> MayOpenAsync(Governance.Application.Data.Db workbench, WebPrincipal p, string upn, DateTime from, DateTime to)
    {
        var central = Central(p);
        var lines = Lines(p);
        if (!central && lines.Count == 0) return false;
        await using var c = await workbench.OpenUserAsync();
        return await c.ExecuteScalarAsync<bool>(MaySql, new
        {
            upn,
            all = central,
            ids = System.Text.Json.JsonSerializer.Serialize(lines.Order().ToArray()),
            from = from.Date,
            to = to.Date,
        });
    }
}
