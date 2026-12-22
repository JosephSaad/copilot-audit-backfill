using CopilotInsights.Infrastructure;
using Microsoft.AspNetCore.Html;

namespace CopilotInsights.Pages.Adhoc;

/// <summary>
/// Each person in the scope chosen, with their use between the dates: interactions, in Copilot Chat, premium,
/// sessions, sessions of several turns, days active, the whole weeks they were active in, their use of Outlook, Teams,
/// Word, Excel and PowerPoint and of agents, whether their use rose or fell from the first half of the dates to the
/// second, and whether they are a heavy user. From the totals the refresh keeps for each person and period
/// (dash.UserPeriod) where the dates are one, else each person's daily totals (dash.UserDay), read once for everyone;
/// the whole weeks from the weekly totals (dash.UserWeek), the apps from the per-app totals (dash.UserItemPeriod or
/// dash.UserItemDay), never from the interactions themselves.
/// </summary>
public class UserUsageModel(PageServices s) : AdhocPage(s)
{
    public override string Title => "User usage";
    public override string Intro => "Everyone in a manager's organization, a line of business or an AD group, with their Copilot use between two dates: interactions, those in Copilot Chat, premium interactions, sessions, days and weeks active, use in Outlook, Teams, Word, Excel and PowerPoint and with agents, first and last use, whether their use is rising or falling, and who is a heavy user. Show those who used Copilot or those who did not, those licensed at the period's end or not, and those picking Copilot up or dropping off.";

    protected override IReadOnlyList<string> OwnKeys => ["usage", "license", "trend", "q", "s"];

    string Usage => Request.Query["usage"].FirstOrDefault() is "used" or "none" ? Request.Query["usage"].First()! : "all";
    string License => Request.Query["license"].FirstOrDefault() is "licensed" or "unlicensed" ? Request.Query["license"].First()! : "all";
    string TrendKey => TrendChoices.Any(c => c.Key == Request.Query["trend"].FirstOrDefault()) ? Request.Query["trend"].First()! : "all";

    protected override string OwnBoxes() =>
        Sel("usage", "Use", Usage, ("all", "Everyone"), ("used", "Used Copilot"), ("none", "No use")) +
        Sel("license", "Licensed at period end", License, ("all", "Either"), ("licensed", "Licensed"), ("unlicensed", "Not licensed")) +
        Sel("trend", "Trend", TrendKey, [.. TrendChoices.Select(c => (c.Key, c.Text))]);

    /* ---- Trend: active days in the second half of the dates against the first ------------------------------- */

    /// <summary>The trend's names by code, in the order the list sorts them: picking up first, dropping off last, none blank.</summary>
    public const int TrendNew = 1, TrendRising = 2, TrendSteady = 3, TrendFalling = 4, TrendStopped = 5, TrendNone = 9;

    /// <summary>The Trend box's choices, each a range of trend codes: one trend, picking up (new or rising) or dropping off (falling or stopped).</summary>
    public static readonly (string Key, string Text, int From, int To)[] TrendChoices =
    [
        ("all", "Any", 0, 99), ("up", "New or rising", TrendNew, TrendRising), ("down", "Falling or stopped", TrendFalling, TrendStopped),
        ("new", "New", TrendNew, TrendNew), ("rising", "Rising", TrendRising, TrendRising), ("steady", "Steady", TrendSteady, TrendSteady),
        ("falling", "Falling", TrendFalling, TrendFalling), ("stopped", "Stopped", TrendStopped, TrendStopped),
    ];

    /// <summary>
    /// A person's trend from their active days in the first half of the dates and in the second: New (none, then some),
    /// Stopped (some, then none), Rising (up 25% or more), Falling (down 25% or more), Steady (in between), and none with
    /// no use in either half. In whole numbers, as <see cref="TrendSql"/> works it out: up 25% is 4 x second &gt;= 5 x first.
    /// </summary>
    public static int Trend(int first, int second) =>
        first == 0 && second == 0 ? TrendNone : first == 0 ? TrendNew : second == 0 ? TrendStopped
        : second * 4 >= first * 5 ? TrendRising : second * 4 <= first * 3 ? TrendFalling : TrendSteady;

    /// <summary>The same rule in SQL, over two whole-number expressions.</summary>
    public static string TrendSql(string first, string second) =>
        $"CASE WHEN {first} = 0 AND {second} = 0 THEN {TrendNone} WHEN {first} = 0 THEN {TrendNew} WHEN {second} = 0 THEN {TrendStopped} " +
        $"WHEN {second} * 4 >= {first} * 5 THEN {TrendRising} WHEN {second} * 4 <= {first} * 3 THEN {TrendFalling} ELSE {TrendSteady} END";

    /// <summary>A trend code in words; blank for none.</summary>
    public static string? TrendName(int code) => code switch
    {
        TrendNew => "New", TrendRising => "Rising", TrendSteady => "Steady", TrendFalling => "Falling", TrendStopped => "Stopped", _ => null,
    };

    /* ---- The days a person's weeks and halves are counted over -------------------------------------------- */

    /// <summary>
    /// The days the weeks and the trend are counted over: the dates chosen, cut to the days loaded (the first day with
    /// data to the latest complete day), so blank dates or a period longer than the data count the data's own days.
    /// Within them, the whole Saturday-to-Friday weeks (the weekly charts' weeks), and two halves of equal length (an
    /// odd day in the middle left out). Pure, for the tests.
    /// </summary>
    public sealed record Span(DateTime From, DateTime To)
    {
        public bool Any => To >= From;
        public int Days => Any ? (To - From).Days + 1 : 0;

        /// <summary>The first whole week's Saturday.</summary>
        public DateTime FirstSaturday => From.AddDays(((int)DayOfWeek.Saturday - (int)From.DayOfWeek + 7) % 7);

        /// <summary>The last whole week's Friday.</summary>
        public DateTime LastFriday => To.AddDays(-(((int)To.DayOfWeek - (int)DayOfWeek.Friday + 7) % 7));

        /// <summary>The whole Saturday-to-Friday weeks inside the days.</summary>
        public int Weeks => Any && LastFriday >= FirstSaturday ? ((LastFriday - FirstSaturday).Days + 1) / 7 : 0;

        /// <summary>The two halves' first and last days; none where the days are fewer than two.</summary>
        public (DateTime From, DateTime To, DateTime From2, DateTime To2)? Halves =>
            Days / 2 is var h && h > 0 ? (From, From.AddDays(h - 1), To.AddDays(-(h - 1)), To) : null;

        /// <summary>The Fridays ending the last <paramref name="max"/> whole weeks, oldest first.</summary>
        public IReadOnlyList<DateTime> LastWeeks(int max) =>
            [.. Enumerable.Range(0, Math.Min(max, Weeks)).Select(i => LastFriday.AddDays(-7 * i)).Reverse()];
    }

    /// <summary>
    /// The day Licensed at period end is counted on: the last day of the dates, or the latest complete day where they
    /// run past it or are blank. The period's last day, as every other report counts a license holder. Pure, for the tests.
    /// </summary>
    public static DateTime LicenseDay(int lastKey, DateTime end) => lastKey >= ReportContext.Key(end) ? end : ReportContext.Day(lastKey);

    /// <summary>The CSV's column of the whole weeks in the period, beside Weeks active (the page shows the two as "n of N").</summary>
    public const string WholeWeeks = "Whole weeks in the period";

    /// <summary>The most weeks the CSV gives a column each: the last of them.</summary>
    public const int CsvWeeks = 26;

    /* ---- The apps --------------------------------------------------------------------------------------------- */

    /// <summary>
    /// The apps with a column, by their names in the audit data, as Usage by license groups them for its cards (Outlook,
    /// Teams under both its names), with Word, Excel and PowerPoint, which go by one name each. An app counts under a
    /// column by its name in the data or by the name Admin › Value names gives it, as Apps shows it.
    /// </summary>
    public static readonly (string Name, string[] Apps)[] AppColumns =
    [
        .. Adoption.ByLicenseModel.CardApps.Where(c => c.Name is "Outlook" or "Teams"),
        ("Word", ["Word"]), ("Excel", ["Excel"]), ("PowerPoint", ["PowerPoint"]),
    ];

    /// <summary>SQL that fills #app: each app's key with the number of its column (1 to 5), for the apps that have one.</summary>
    public static string AppSql()
    {
        string In(string[] apps) => string.Join(", ", apps.Select(a => "N'" + a.Replace("'", "''") + "'"));
        var cases = string.Join(" ", AppColumns.Select((c, i) => $"WHEN a.App IN ({In(c.Apps)}) OR vn.Name IN ({In([.. c.Apps.Prepend(c.Name).Distinct()])}) THEN {i + 1}"));
        return $@"SELECT a.AppKey, CASE {cases} END AS G
INTO #app
FROM bi.DimApp AS a
LEFT JOIN dash.ValueName AS vn ON vn.ColumnId = 2 AND vn.Value = a.App;
DELETE FROM #app WHERE G IS NULL;";
    }

    /// <summary>
    /// SQL for the rows of per-app use the list sums, between @a0 and @a1 (UserKey, Item, Interactions). Where the
    /// refresh keeps a period that is these days (ending on the latest complete day, @k1), its one row a person and app
    /// (dash.UserItemPeriod), with any day after it still loading from the days; else the whole weeks (@w0 to @w1) from
    /// the weekly totals (dash.UserItemWeek) and the days either side of them from the days (dash.UserItemDay), as the
    /// trend charts read them; before the refresh has built either, the interactions (bi.FactInteraction), as every
    /// page reading the per-app totals falls back.
    /// </summary>
    string AppRowsSql(int a0, int a1, int firstKey, bool weeks)
    {
        if (!Ctx.Rollups)
            return "SELECT f.UserKey, f.AppKey AS Item, 1 AS Interactions FROM bi.FactInteraction AS f WHERE f.DateKey BETWEEN @a0 AND @a1";
        if (Built(Ctx.RolledItemDays, a0, a1, firstKey) is { } c)
            return $@"SELECT ip.UserKey, ip.Item, ip.Interactions FROM dash.UserItemPeriod AS ip WHERE ip.EndKey = @k1 AND ip.Days = {c} AND ip.Kind = 'A'
      UNION ALL
      SELECT ui.UserKey, ui.Item, ui.Interactions FROM dash.UserItemDay AS ui WHERE ui.Kind = 'A' AND ui.DateKey > @k1 AND ui.DateKey <= @a1";
        if (!weeks)
            return "SELECT ui.UserKey, ui.Item, ui.Interactions FROM dash.UserItemDay AS ui WHERE ui.Kind = 'A' AND ui.DateKey BETWEEN @a0 AND @a1";
        return @"SELECT uw.UserKey, uw.Item, uw.Interactions FROM dash.UserItemWeek AS uw
      WHERE uw.Kind = 'A' AND uw.WeekEnding BETWEEN DATEADD(DAY, 6, DATEFROMPARTS(@w0 / 10000, @w0 / 100 % 100, @w0 % 100)) AND DATEFROMPARTS(@w1 / 10000, @w1 / 100 % 100, @w1 % 100)
      UNION ALL
      SELECT ui.UserKey, ui.Item, ui.Interactions FROM dash.UserItemDay AS ui WHERE ui.Kind = 'A' AND ui.DateKey >= @a0 AND ui.DateKey < @w0
      UNION ALL
      SELECT ui.UserKey, ui.Item, ui.Interactions FROM dash.UserItemDay AS ui WHERE ui.Kind = 'A' AND ui.DateKey > @w1 AND ui.DateKey <= @a1";
    }

    /// <summary>
    /// The period of <paramref name="built"/> (the periods the refresh keeps, ending on the latest complete day) that is
    /// the dates @a0 to @a1, any day after the latest complete one aside; none for dates of one's own that are not one.
    /// </summary>
    int? Built(IReadOnlySet<int> built, int a0, int a1, int firstKey) =>
        a1 < Ctx.EndKey ? null
        : built.OrderBy(c => c).Cast<int?>().FirstOrDefault(c => c == ReportContext.AllData ? a0 <= firstKey : a0 == ReportContext.Key(Ctx.End.AddDays(-(c!.Value - 1))));

    const string InScope = "(SELECT UserKey FROM #people WHERE UserKey IS NOT NULL)";

    /// <summary>
    /// SQL that fills #t: each person's sums between @a0 and @a1 over their active days (days with an interaction), their
    /// first and last active day, and their active days in the second half (@u0 to @u1); and #o: their active days outside
    /// both halves (the odd day in the middle, and any day after the last one counted), so the first half is the rest.
    /// <para>
    /// For a period the refresh keeps (<paramref name="period"/>), the sums are its one row a person (dash.UserPeriod),
    /// with any day after it still loading from the days, and the sessions it counts on days without an interaction (#o)
    /// taken back out, as the list counts sessions on active days only; the days are read once more for what the row does
    /// not keep, the first active day and the second half: two figures to sum where there are nine, at 210,000 people
    /// over two years most of the page's time. A period from the first day loaded on (<paramref name="fromStart"/>: All
    /// data, or a period as long as the data) needs only the second half's days: everyone's first active day in it is
    /// their first ever, which the refresh keeps (dash.UserActivity). For dates of one's own, one pass over the days
    /// (the weeks' totals and the days either side took longer).
    /// </para>
    /// </summary>
    public static string DaysSql(int? period, bool fromStart = false)
    {
        var other = $@"SELECT x.UserKey, SUM(x.O) AS Other, SUM(x.S) AS IdleSessions, SUM(x.M) AS IdleMultiTurn
INTO #o
FROM (SELECT d.UserKey, 1 AS O, 0 AS S, 0 AS M FROM dash.UserDay AS d WHERE d.DateKey >= @a0 AND d.DateKey < @t0 AND d.Interactions > 0
      UNION ALL SELECT d.UserKey, 1, 0, 0 FROM dash.UserDay AS d WHERE d.DateKey > @t1 AND d.DateKey < @u0 AND d.Interactions > 0
      UNION ALL SELECT d.UserKey, 1, 0, 0 FROM dash.UserDay AS d WHERE d.DateKey > @u1 AND d.DateKey <= @a1 AND d.Interactions > 0{(period is null ? "" : @"
      UNION ALL SELECT d.UserKey, 0, d.Sessions, d.MultiTurnSessions FROM dash.UserDay AS d WHERE d.DateKey BETWEEN @a0 AND @k1 AND d.Interactions = 0")}) AS x
WHERE x.UserKey IN {InScope}
GROUP BY x.UserKey;";
        if (period is not { } c)
            return other + $@"
SELECT d.UserKey, SUM(d.Interactions) AS Interactions, SUM(d.ChatInteractions) AS ChatInteractions, SUM(d.PremiumUse) AS PremiumInteractions,
       SUM(d.Sessions) AS Sessions, SUM(d.MultiTurnSessions) AS MultiTurnSessions, COUNT(*) AS ActiveDays, MIN(d.DateKey) AS FirstKey, MAX(d.DateKey) AS LastKey,
       SUM(d.AgentInteractions) AS AgentInteractions, COUNT(CASE WHEN d.DateKey BETWEEN @u0 AND @u1 THEN 1 END) AS SecondHalf
INTO #t
FROM dash.UserDay AS d
WHERE d.DateKey BETWEEN @a0 AND @a1 AND d.Interactions > 0 AND d.UserKey IN {InScope}
GROUP BY d.UserKey;";
        var halves = fromStart
            ? $@"SELECT d.UserKey, CAST(NULL AS INT) AS FirstKey, COUNT(*) AS SecondHalf
INTO #h
FROM dash.UserDay AS d
WHERE d.DateKey BETWEEN @u0 AND @u1 AND d.Interactions > 0 AND d.UserKey IN {InScope}
GROUP BY d.UserKey;"
            : $@"SELECT d.UserKey, MIN(d.DateKey) AS FirstKey, COUNT(CASE WHEN d.DateKey BETWEEN @u0 AND @u1 THEN 1 END) AS SecondHalf
INTO #h
FROM dash.UserDay AS d
WHERE d.DateKey BETWEEN @a0 AND @a1 AND d.Interactions > 0 AND d.UserKey IN {InScope}
GROUP BY d.UserKey;";
        var first = !fromStart ? "" : @"
      UNION ALL
      SELECT ua.UserKey, 0, 0, 0, 0, 0, 0, ua.FirstActiveKey, NULL, 0, 0 FROM dash.UserActivity AS ua WHERE ua.FirstActiveKey BETWEEN @a0 AND @a1";
        return other + $@"
{halves}
SELECT x.UserKey, SUM(x.Interactions) AS Interactions, SUM(x.ChatInteractions) AS ChatInteractions, SUM(x.PremiumInteractions) AS PremiumInteractions,
       SUM(x.Sessions) AS Sessions, SUM(x.MultiTurnSessions) AS MultiTurnSessions, SUM(x.ActiveDays) AS ActiveDays, MIN(x.FirstKey) AS FirstKey,
       MAX(x.LastKey) AS LastKey, SUM(x.AgentInteractions) AS AgentInteractions, SUM(x.SecondHalf) AS SecondHalf
INTO #t
FROM (SELECT up.UserKey, up.Interactions, up.ChatInteractions, up.PremiumUse AS PremiumInteractions, up.Sessions, up.MultiTurnSessions,
             CAST(up.ActiveDays AS INT) AS ActiveDays, CAST(NULL AS INT) AS FirstKey, up.LastActiveKey AS LastKey, up.AgentInteractions, 0 AS SecondHalf
      FROM dash.UserPeriod AS up WHERE up.EndKey = @k1 AND up.Days = {c}
      UNION ALL
      SELECT d.UserKey, d.Interactions, d.ChatInteractions, d.PremiumUse, d.Sessions, d.MultiTurnSessions, 1, d.DateKey, d.DateKey, d.AgentInteractions, 0
      FROM dash.UserDay AS d WHERE d.DateKey > @k1 AND d.DateKey <= @a1 AND d.Interactions > 0{first}
      UNION ALL
      SELECT h.UserKey, 0, 0, 0, 0, 0, 0, h.FirstKey, NULL, 0, h.SecondHalf FROM #h AS h
      UNION ALL
      SELECT o.UserKey, 0, 0, 0, -o.IdleSessions, -o.IdleMultiTurn, 0, NULL, NULL, 0, 0 FROM #o AS o) AS x
WHERE x.UserKey IN {InScope}
GROUP BY x.UserKey;";
    }

    /// <summary>
    /// SQL that fills #w: each person's whole weeks with an active day, from the week starting @w0 to the one ending @w1
    /// (date keys: the weeks are named by their Friday, worked out once from the keys), with their active days and
    /// interactions in those weeks. From the weekly totals the refresh keeps (one row a person and week, under half as
    /// many rows as the days), or before them from the days.
    /// </summary>
    string WeeksSql(bool any) => !any
        ? "CREATE TABLE #w (UserKey INT NOT NULL PRIMARY KEY, WeeksActive INT NOT NULL, WeekDays INT NOT NULL, WeekInteractions BIGINT NOT NULL);"
        : Ctx.Rollups
        ? @"SELECT uw.UserKey, COUNT(*) AS WeeksActive, SUM(CAST(uw.ActiveDays AS INT)) AS WeekDays, SUM(CAST(uw.Interactions AS BIGINT)) AS WeekInteractions
INTO #w
FROM dash.UserWeek AS uw
WHERE uw.WeekEnding BETWEEN DATEADD(DAY, 6, DATEFROMPARTS(@w0 / 10000, @w0 / 100 % 100, @w0 % 100)) AND DATEFROMPARTS(@w1 / 10000, @w1 / 100 % 100, @w1 % 100)
  AND uw.ActiveDays > 0 AND uw.UserKey IN (SELECT UserKey FROM #people WHERE UserKey IS NOT NULL)
GROUP BY uw.UserKey;"
        : @"SELECT x.UserKey, COUNT(*) AS WeeksActive, SUM(x.Days) AS WeekDays, SUM(x.Interactions) AS WeekInteractions
INTO #w
FROM (SELECT d.UserKey, dd.WeekEnding, COUNT(*) AS Days, SUM(CAST(d.Interactions AS BIGINT)) AS Interactions FROM dash.UserDay AS d JOIN bi.DimDate AS dd ON dd.DateKey = d.DateKey
      WHERE d.DateKey BETWEEN @w0 AND @w1 AND d.Interactions > 0 AND d.UserKey IN (SELECT UserKey FROM #people WHERE UserKey IS NOT NULL)
      GROUP BY d.UserKey, dd.WeekEnding) AS x
GROUP BY x.UserKey;";

    /// <summary>
    /// SQL for the CSV's weeks: one row a person the list shows (<paramref name="matches"/>), with their active days in
    /// each of the last whole weeks (the week starting @c0 to the one ending @w1), the week counted from 0 for the first;
    /// a row a person rather than one a person and week, which for a whole organization is millions of rows. A week's
    /// days (0 to 7) take three bits of a whole number, <see cref="WeeksPerNumber"/> weeks to each of two (Lo and Hi):
    /// two sums a person, where text joined a person (STRING_AGG) ran on one thread, three seconds at 210,000 people
    /// against one. From the weekly totals, or before them the days.
    /// </summary>
    string CsvWeeksSql(string matches)
    {
        const string start = "DATEFROMPARTS(@c0 / 10000, @c0 / 100 % 100, @c0 % 100)";
        var rows = Ctx.Rollups
            ? $@"SELECT uw.UserKey, DATEDIFF(DAY, {start}, uw.WeekEnding) / 7 AS K, CAST(uw.ActiveDays AS BIGINT) AS D
      FROM dash.UserWeek AS uw
      WHERE uw.WeekEnding BETWEEN DATEADD(DAY, 6, {start}) AND DATEFROMPARTS(@w1 / 10000, @w1 / 100 % 100, @w1 % 100) AND uw.ActiveDays > 0"
            : $@"SELECT d.UserKey, DATEDIFF(DAY, {start}, dd.WeekEnding) / 7 AS K, COUNT_BIG(*) AS D
      FROM dash.UserDay AS d JOIN bi.DimDate AS dd ON dd.DateKey = d.DateKey
      WHERE d.DateKey BETWEEN @c0 AND @w1 AND d.Interactions > 0
      GROUP BY d.UserKey, dd.WeekEnding";
        return $@"SELECT p.Upn, w.Lo, w.Hi
FROM (SELECT x.UserKey, SUM(CASE WHEN x.K < {WeeksPerNumber} THEN x.D * POWER(CAST(8 AS BIGINT), x.K) ELSE 0 END) AS Lo,
             SUM(CASE WHEN x.K >= {WeeksPerNumber} THEN x.D * POWER(CAST(8 AS BIGINT), x.K - {WeeksPerNumber}) ELSE 0 END) AS Hi
      FROM ({rows}) AS x
      WHERE x.UserKey IN {InScope}
      GROUP BY x.UserKey) AS w
JOIN #people AS p ON p.UserKey = w.UserKey
WHERE p.Upn IN (SELECT Upn FROM #x WHERE {matches});";
    }

    /// <summary>The weeks each of the CSV's two numbers carries: three bits a week in 64.</summary>
    public const int WeeksPerNumber = 13;

    /// <summary>Each week's active days from the CSV's two numbers (<see cref="CsvWeeksSql"/>), in <paramref name="n"/> columns, oldest first.</summary>
    public static int[] WeekDaysOf(long lo, long hi, int n)
    {
        var days = new int[n];
        for (var k = 0; k < n && k < 2 * WeeksPerNumber; k++)
            days[k] = (int)(((k < WeeksPerNumber ? lo : hi) >> (3 * (k % WeeksPerNumber))) & 7);
        return days;
    }

    static readonly Dictionary<string, string> Sorts = BuildSorts();

    static Dictionary<string, string> BuildSorts()
    {
        var sorts = new Dictionary<string, string>
        {
            ["name"] = "Name, Upn", ["dept"] = "Department, Name, Upn", ["n"] = "Interactions DESC, Name, Upn", ["chat"] = "ChatInteractions DESC, Name, Upn",
            ["premium"] = "PremiumInteractions DESC, Name, Upn", ["sessions"] = "Sessions DESC, Name, Upn", ["multi"] = "MultiTurnSessions DESC, Name, Upn",
            ["days"] = "ActiveDays DESC, Name, Upn", ["first"] = "FirstKey, Name, Upn", ["last"] = "LastKey DESC, Name, Upn",
            ["since"] = SinceOrder("LicensedSince", "Name, Upn"), ["weeks"] = "WeeksActive DESC, WeekDays DESC, Name, Upn",
            ["perweek"] = "WeekDays DESC, Name, Upn", ["perday"] = "PerDay DESC, Name, Upn", ["ipw"] = "WeekInteractions DESC, Name, Upn",
            ["agents"] = "AgentInteractions DESC, Name, Upn", ["trend"] = "TrendCode, SecondHalf DESC, Name, Upn", ["heavy"] = "Heavy DESC, Interactions DESC, Name, Upn",
        };
        for (var i = 0; i < AppColumns.Length; i++) sorts[AppColumns[i].Name.ToLowerInvariant()] = $"App{i + 1} DESC, Name, Upn";
        return sorts;
    }

    /// <summary>
    /// A person's name in the list: their Person record, for the list's dates (every record, today's too, where none were given), where
    /// the viewer may open it; a page built on this one may link it elsewhere (a link is plain text in the CSV).
    /// </summary>
    protected new virtual object? PersonCell(string? name, string? upn) =>
        PersonRecordCell(name, upn, null, Scope.From is null && Scope.To is null ? "&dates=" + Compliance.PersonModel.AllDates : Scope.DatesQuery());

    /// <summary>What the name in a row opens, for its column's help.</summary>
    protected virtual string PersonOpens => "their Person record for these dates, where you may open it";

    sealed class Totals
    {
        public int People { get; set; }
        public int Used { get; set; }
        public int Licensed { get; set; }
        public int LicensedNoUse { get; set; }
        public long Interactions { get; set; }
        public long ChatInteractions { get; set; }
        public long PremiumInteractions { get; set; }
        public long Sessions { get; set; }
        public int Matching { get; set; }
    }

    sealed class Row
    {
        public string Upn { get; set; } = "";
        public string? Name { get; set; }
        public string? Department { get; set; }
        public string? Manager { get; set; }
        public bool? Enabled { get; set; }
        public bool Licensed { get; set; }
        public DateTime? LicensedSince { get; set; }
        public long Interactions { get; set; }
        public long ChatInteractions { get; set; }
        public long PremiumInteractions { get; set; }
        public long Sessions { get; set; }
        public long MultiTurnSessions { get; set; }
        public int ActiveDays { get; set; }
        public int WeeksActive { get; set; }
        public int WeekDays { get; set; }
        public long WeekInteractions { get; set; }
        public double? PerDay { get; set; }
        public long App1 { get; set; }
        public long App2 { get; set; }
        public long App3 { get; set; }
        public long App4 { get; set; }
        public long App5 { get; set; }
        public long AgentInteractions { get; set; }
        public int TrendCode { get; set; }
        public bool Heavy { get; set; }
        public int? FirstKey { get; set; }
        public int? LastKey { get; set; }

        public long App(int i) => i switch { 0 => App1, 1 => App2, 2 => App3, 3 => App4, _ => App5 };
    }

    sealed class WeekRow
    {
        public string Upn { get; set; } = "";
        public long Lo { get; set; }
        public long Hi { get; set; }
    }

    protected override async Task BuildAsync()
    {
        if (await ScopeAsync() is not { } scope) return;
        var pg = new Paging(Request, Sorts, "n");
        var (a0, a1) = Scope.Keys();
        /* The days the weeks and the halves are counted over: the dates, cut to the days loaded. */
        var firstKey = await Db.ScalarAsync<int?>("SELECT MIN(DateKey) FROM dash.UserDay;") ?? Ctx.EndKey;
        var licenseDay = LicenseDay(a1, Ctx.End);
        var span = new Span(ReportContext.Day(Math.Max(a0, firstKey)), licenseDay);
        var weeks = span.Weeks;
        /* The sums from a period the refresh keeps, where the dates are one. */
        var period = Ctx.Rollups ? Built(Ctx.RolledDays, a0, a1, firstKey) : null;
        var halves = span.Halves;
        var csvWeeks = pg.ForExport ? span.LastWeeks(CsvWeeks) : [];
        var trend = TrendChoices.First(c => c.Key == TrendKey);
        scope.Args.Add("q", pg.Like);
        scope.Args.Add("usage", Usage);
        scope.Args.Add("license", License);
        scope.Args.Add("tlo", trend.From);
        scope.Args.Add("thi", trend.To);
        scope.Args.Add("k1", Ctx.EndKey);
        scope.Args.Add("lk", ReportContext.Key(licenseDay));
        scope.Args.Add("h0", ReportContext.Key(Ctx.End.AddDays(-29)));
        scope.Args.Add("heavy", Ctx.HeavyDays);
        /* A half or the weeks that do not exist count nothing: a range no day falls in. */
        scope.Args.Add("t0", halves is { } hf ? ReportContext.Key(hf.From) : 0);
        scope.Args.Add("t1", halves is { } ht ? ReportContext.Key(ht.To) : 0);
        scope.Args.Add("u0", halves is { } hs ? ReportContext.Key(hs.From2) : 0);
        scope.Args.Add("u1", halves is { } hu ? ReportContext.Key(hu.To2) : 0);
        scope.Args.Add("w0", weeks > 0 ? ReportContext.Key(span.FirstSaturday) : 0);
        scope.Args.Add("w1", weeks > 0 ? ReportContext.Key(span.LastFriday) : 0);
        scope.Args.Add("c0", csvWeeks.Count > 0 ? ReportContext.Key(csvWeeks[0].AddDays(-6)) : 0);
        var apps = string.Join(", ", AppColumns.Select((_, i) => $"SUM(CASE WHEN a.G = {i + 1} THEN CAST(x.Interactions AS BIGINT) ELSE 0 END) AS App{i + 1}"));
        var appCols = string.Join(", ", AppColumns.Select((_, i) => $"ISNULL(ap.App{i + 1}, 0) AS App{i + 1}"));
        /* The filters, once for the count of the people they leave and once for the page of them shown. */
        const string matches = @"(@q IS NULL OR Name LIKE @q OR Upn LIKE @q OR Department LIKE @q)
  AND (@usage = 'all' OR (@usage = 'used' AND Interactions > 0) OR (@usage = 'none' AND Interactions = 0))
  AND (@license = 'all' OR (@license = 'licensed' AND Licensed = 1) OR (@license = 'unlicensed' AND Licensed = 0))
  AND TrendCode BETWEEN @tlo AND @thi";
        var (totals, rows, weekRows) = await Db.ReadAsync($@"{scope.Sql}
{AppSql()}
/* Everyone's days between the dates, over dash.UserDay's columnstore (a seek a person is far slower for a whole
   organization of hundreds of thousands), or the period's totals where the refresh keeps them. */
{DaysSql(period, a0 <= firstKey)}
{WeeksSql(weeks > 0)}
/* Each person's use of the five apps: one row a person and app, summed into a column each. */
SELECT x.UserKey, {apps}
INTO #ap
FROM ({AppRowsSql(a0, a1, firstKey, weeks > 0)}) AS x
JOIN #app AS a ON a.AppKey = x.Item
WHERE x.UserKey IN (SELECT UserKey FROM #people WHERE UserKey IS NOT NULL)
GROUP BY x.UserKey;
SELECT p.Upn, COALESCE(dp.DisplayName, du.DisplayName, p.Upn) AS Name, COALESCE(dp.Department, du.Department) AS Department,
       COALESCE(m.DisplayName, dp.ManagerUpn) AS Manager, COALESCE(dp.AccountEnabled, du.AccountEnabled) AS Enabled,
       CAST(CASE WHEN ld.UserKey IS NOT NULL AND du.AccountEnabled = 1 THEN 1 ELSE 0 END AS BIT) AS Licensed,
       /* The day today's license began, only when it began by the period's end: a license taken away after the period
          and given again later began after it, and the period's own start is not known, so the cell stays blank. */
       CASE WHEN ld.UserKey IS NOT NULL AND du.AccountEnabled = 1
             AND du.LicensedSinceUtc < DATEADD(DAY, 1, CAST((SELECT dd.[Date] FROM bi.DimDate AS dd WHERE dd.DateKey = @lk) AS DATETIME2))
            THEN du.LicensedSinceUtc END AS LicensedSince,
       CAST(ISNULL(t.Interactions, 0) AS BIGINT) AS Interactions, CAST(ISNULL(t.ChatInteractions, 0) AS BIGINT) AS ChatInteractions,
       CAST(ISNULL(t.PremiumInteractions, 0) AS BIGINT) AS PremiumInteractions,
       CAST(ISNULL(t.Sessions, 0) AS BIGINT) AS Sessions, CAST(ISNULL(t.MultiTurnSessions, 0) AS BIGINT) AS MultiTurnSessions, ISNULL(t.ActiveDays, 0) AS ActiveDays, t.FirstKey, t.LastKey,
       ISNULL(w.WeeksActive, 0) AS WeeksActive, ISNULL(w.WeekDays, 0) AS WeekDays, ISNULL(w.WeekInteractions, 0) AS WeekInteractions,
       CAST(t.Interactions AS FLOAT) / NULLIF(t.ActiveDays, 0) AS PerDay, {appCols}, CAST(ISNULL(t.AgentInteractions, 0) AS BIGINT) AS AgentInteractions,
       ISNULL(t.SecondHalf, 0) AS SecondHalf, {TrendSql("(ISNULL(t.ActiveDays, 0) - ISNULL(t.SecondHalf, 0) - ISNULL(o.Other, 0))", "ISNULL(t.SecondHalf, 0)")} AS TrendCode,
       CAST(CASE WHEN hv.ActiveDays >= @heavy THEN 1 ELSE 0 END AS BIT) AS Heavy
INTO #x
FROM #people AS p
LEFT JOIN dash.Person AS dp ON dp.Upn = p.Upn
LEFT JOIN dash.Person AS m ON m.Upn = dp.ManagerUpn
LEFT JOIN bi.DimUser AS du ON du.UserKey = p.UserKey
/* Licensed at the period's end: a license on the dates' last day (@lk), with the account enabled, as every report counts it. */
LEFT JOIN bi.FactLicensedDay AS ld ON ld.UserKey = p.UserKey AND ld.DateKey = @lk
LEFT JOIN #t AS t ON t.UserKey = p.UserKey
LEFT JOIN #o AS o ON o.UserKey = p.UserKey
LEFT JOIN #w AS w ON w.UserKey = p.UserKey
LEFT JOIN #ap AS ap ON ap.UserKey = p.UserKey
/* A heavy user by the one rule, whatever the dates: active on HeavyDays or more of the last 30 days loaded. */
LEFT JOIN {Ctx.PerPerson(30, "@h0")} AS hv ON hv.UserKey = p.UserKey;
SELECT COUNT(*) AS People, COUNT(CASE WHEN Interactions > 0 THEN 1 END) AS Used, COUNT(CASE WHEN Licensed = 1 THEN 1 END) AS Licensed, COUNT(CASE WHEN Licensed = 1 AND Interactions = 0 THEN 1 END) AS LicensedNoUse,
       ISNULL(SUM(Interactions), 0) AS Interactions, ISNULL(SUM(ChatInteractions), 0) AS ChatInteractions,
       ISNULL(SUM(PremiumInteractions), 0) AS PremiumInteractions, ISNULL(SUM(Sessions), 0) AS Sessions,
       COUNT(CASE WHEN {matches} THEN 1 END) AS Matching
FROM #x;
/* The page of people: the count comes with the totals above, so the rows are not held to count them. */
SELECT Upn, Name, Department, Manager, Enabled, Licensed, LicensedSince, Interactions, ChatInteractions, PremiumInteractions, Sessions, MultiTurnSessions,
       ActiveDays, FirstKey, LastKey, WeeksActive, WeekDays, WeekInteractions, PerDay, {string.Join(", ", AppColumns.Select((_, i) => $"App{i + 1}"))},
       AgentInteractions, SecondHalf, TrendCode, Heavy
FROM #x
WHERE {matches}
{pg.OrderAndPage()};
{(csvWeeks.Count > 0 ? CsvWeeksSql(matches) : "")}", scope.Args, async r =>
        {
            var tt = (await r.ReadAsync<Totals>()).ToList();
            var rr = (await r.ReadAsync<Row>()).ToList();
            var ww = csvWeeks.Count == 0 ? new Dictionary<string, int[]>(StringComparer.OrdinalIgnoreCase)
                : (await r.ReadAsync<WeekRow>()).ToDictionary(w => w.Upn, w => WeekDaysOf(w.Lo, w.Hi, csvWeeks.Count), StringComparer.OrdinalIgnoreCase);
            return (tt, rr, ww);
        });
        var t0 = totals.Single();
        pg.Total = t0.Matching;
        string Open(string extra) => Link(extra, "usage", "license", "trend");
        Kpis.Add(new("People", Num(t0.People), scope.Label, Href: Link(null, "usage", "license", "trend", "s"), Metric: "adhoc-people"));
        Kpis.Add(new("Used Copilot", Num(t0.Used), $"{Pct(Ratio(t0.Used, t0.People))} of them, {Scope.Dates}", Href: Open("usage=used"), Metric: "adhoc-used-copilot"));
        Kpis.Add(new("Licensed, no use", Num(t0.LicensedNoUse), $"licensed on {licenseDay:d MMM yyyy}, no use {Scope.Dates}", t0.LicensedNoUse > 0 ? "warn" : null, Open("license=licensed&usage=none"), Term: "no-use-in-period", Metric: "adhoc-licensed-no-use"));
        Kpis.Add(new("Licensed at period end", Num(t0.Licensed), $"on {licenseDay:d MMM yyyy}", Href: Open("license=licensed"), Metric: "adhoc-licensed"));
        Kpis.Add(new("No use", Num(t0.People - t0.Used), Scope.Dates, t0.People > t0.Used ? "warn" : null, Open("usage=none"), Term: "inactive-person", Metric: "adhoc-no-use"));
        Kpis.Add(new("Interactions", Num(t0.Interactions), $"{t0.ChatInteractions:#,0} in Copilot Chat and {t0.PremiumInteractions:#,0} Premium interactions, which overlap", Href: Link("usage=used&s=n", "usage", "license", "trend", "s"), Metric: "adhoc-interactions"));
        Kpis.Add(new("Sessions", Num(t0.Sessions), Scope.Dates, Href: Link("usage=used&s=sessions", "usage", "license", "trend", "s"), Metric: "adhoc-sessions"));

        string[] headers = ["Person", "Sign-in", "Department", "Manager", "Account", "Licensed at period end", "Licensed since", "Interactions", "Copilot Chat interactions", "Premium interactions",
            "Sessions", "Multi-turn sessions", "Active days", "Weeks active", "Active days per week", "Interactions per active day", "Interactions per week",
            .. AppColumns.Select(a => a.Name), "Agent interactions", "Trend", "Heavy user", "First use", "Last use"];
        string?[] keys = ["name", null, "dept", null, null, null, "since", "n", "chat", "premium", "sessions", "multi", "days", "weeks", "perweek", "perday", "ipw",
            .. AppColumns.Select(a => a.Name.ToLowerInvariant()), "agents", "trend", "heavy", "first", "last"];
        var numeric = Enumerable.Range(7, 16).ToHashSet();
        var tips = ColumnTips(span, weeks);
        var t = new Table
        {
            Headers = headers,
            Numeric = numeric,
            EmptyText = "Nobody here matches.",
            Tips = tips,
            Terms = ColumnTerms,
            KeepFirstColumn = true,
            Server = new(pg, Request, keys, new HashSet<int>([.. Enumerable.Range(7, 16), 24, 26])),
        };
        /* The CSV: weeks active and the whole weeks in the period as two numbers (the page shows "n of N"), and a column
           for each of the last whole weeks, headed by the day the week starts. */
        const int weeksAt = 13;
        var csv = new Table
        {
            Headers = [.. headers[..(weeksAt + 1)], WholeWeeks, .. headers[(weeksAt + 1)..],
                .. csvWeeks.Select(f => "Week from " + f.AddDays(-6).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))],
            Numeric = new HashSet<int>([.. numeric.Select(i => i > weeksAt ? i + 1 : i), weeksAt + 1]),
        };
        foreach (var r in rows)
        {
            object?[] cells = [PersonCell(r.Name, r.Upn), r.Upn, r.Department, r.Manager, r.Enabled switch { true => "Enabled", false => "Disabled", _ => "Not in the directory" },
                        r.Licensed ? "Yes" : "No", r.LicensedSince?.Date, r.Interactions, r.ChatInteractions, r.PremiumInteractions, r.Sessions, r.MultiTurnSessions, r.ActiveDays,
                        weeks > 0 ? $"{r.WeeksActive} of {weeks}" : null, weeks > 0 ? Math.Round(r.WeekDays / (double)weeks, 1) : null,
                        r.PerDay is { } pd ? Math.Round(pd, 1) : null, weeks > 0 ? Math.Round(r.WeekInteractions / (double)weeks, 1) : null,
                        .. AppColumns.Select((_, i) => (object?)r.App(i)), r.AgentInteractions, TrendName(r.TrendCode), r.Heavy ? "Yes" : "No",
                        Day(r.FirstKey), Day(r.LastKey)];
            /* The download has every row: the page's table, not sent with it, is left empty rather than drawn for all of them. */
            if (!pg.ForExport) t.Rows.Add(cells);
            var mine = weekRows.GetValueOrDefault(r.Upn);
            csv.Rows.Add([.. cells[..weeksAt], weeks > 0 ? r.WeeksActive : null, weeks > 0 ? weeks : null, .. cells[(weeksAt + 1)..],
                .. csvWeeks.Select((_, i) => (object?)(mine?[i] ?? 0))]);
        }
        CsvTable = csv;
        var choices = new Dictionary<string, string> { ["n"] = "Most interactions", ["name"] = "Name", ["last"] = "Last used", ["trend"] = "Trend: new and rising first" };
        Panels.Add(new($"Each person: {scope.Label}", new HtmlString(pg.Controls(Request, choices, Paging.PeopleHint).Value + t.Render().Value),
            $"Use {Scope.Dates}, from each person's daily totals (the reporting time zone's days). Copilot Chat interactions are those in Copilot Chat's apps; Premium interactions are those that needed a Copilot license. " +
            "The two overlap and are not parts of Interactions, so they need not add up to it: Copilot Chat at work with a license counts in both, " +
            "and Copilot Studio agents or Copilot in the apps on days without a license in neither. " +
            $"Weeks are whole Saturday-to-Friday weeks inside the dates ({(weeks == 0 ? "none here" : $"{weeks:#,0} here")}); the trend compares the active days in the second half of the dates with the first{(halves is { } hh ? $" ({hh.From:d MMM yyyy} to {hh.To:d MMM yyyy} against {hh.From2:d MMM yyyy} to {hh.To2:d MMM yyyy})" : "")}. " +
            $"The download (CSV) gives weeks active and the whole weeks in the period as two numbers, and also has a column for each whole week, the last {CsvWeeks} at most, with the person's active days that week, headed by the day the week starts. " +
            $"A name opens {PersonOpens}. Licensed at period end is counted on {licenseDay:d MMM yyyy}, the last day of the dates. Everyone in {Who} is listed, with no use too, and people who have left are shown as not in the directory.",
            "full", CsvUrl()));
    }

    /// <summary>The glossary term of each column whose heading has more words than the term's own.</summary>
    static readonly Dictionary<string, string> ColumnTerms = new()
    {
        ["Active days per week"] = "active-day", ["Interactions per active day"] = "interaction", ["Interactions per week"] = "interaction",
    };

    /// <summary>What each column counts, behind its information icon, after its term's meaning.</summary>
    Dictionary<string, string> ColumnTips(Span span, int weeks)
    {
        var dataDays = span.Any ? $"{span.From:d MMM yyyy} to {span.To:d MMM yyyy}" : "no day loaded";
        var tips = new Dictionary<string, string>
        {
            ["Person"] = $"The person's name in the directory. It opens {PersonOpens}.",
            ["Account"] = "Whether the account is enabled or disabled in the directory today; Not in the directory for someone who has left.",
            ["Licensed at period end"] = $"Yes: held a Copilot license on {span.To:d MMM yyyy}, the last day of the dates, and the account is enabled today, as every license list counts holders (whether an account was enabled on a past day is not kept).",
            ["Licensed since"] = "As the license lists (Unused licenses; train or revoke) show it. Blank for someone not licensed at the period's end, where the license data does not give the day, or where today's license began after the period (taken away and given again).",
            ["Interactions"] = "Between the dates, in any app or agent.",
            ["Copilot Chat interactions"] = "Interactions in Copilot Chat's apps (those Apps puts in the Copilot Chat category).",
            ["Sessions"] = "Sessions that started between the dates.",
            ["Multi-turn sessions"] = "Between the dates.",
            ["Active days"] = "Between the dates.",
            ["Weeks active"] = $"Whole Saturday-to-Friday weeks with at least one active day, out of the whole weeks between the dates ({weeks:#,0}). Days outside a whole week are not counted. Blank when the dates hold no whole week. The CSV gives the two numbers in two columns, Weeks active and Whole weeks in the period.",
            ["Active days per week"] = "Active days in the whole weeks, divided by the number of whole weeks, to one decimal: 5 is every working day. Blank when the dates hold no whole week.",
            ["Interactions per active day"] = "Interactions divided by active days, to one decimal. Blank with no active day.",
            ["Interactions per week"] = "Interactions in the whole weeks, divided by the number of whole weeks, to one decimal. Blank when the dates hold no whole week.",
            ["Agent interactions"] = "Copilot Studio, SharePoint and Microsoft's own agents, as Agents counts them.",
            ["Trend"] = $"Active days in the second half of the dates against the first half (the days loaded between the dates: {dataDays}; an odd day in the middle is left out). " +
                        "New: none in the first half, some in the second. Stopped: some in the first, none in the second. Rising: up 25% or more. Falling: down 25% or more. Steady: in between. Blank: no use in either half.",
            ["Heavy user"] = $"Yes: {Ctx.HeavyDays} or more active days in the last 30 days loaded, whatever the dates chosen. The same rule as Demand for licenses and Give a Copilot license (Admin › Targets and assumptions, Heavy user).",
            ["First use"] = "Between the dates.",
            ["Last use"] = "Between the dates.",
        };
        foreach (var (name, apps) in AppColumns)
            tips[name] = $"Interactions with Copilot in {name} between the dates: the app{(apps.Length > 1 ? "s" : "")} {string.Join(" and ", apps)} in the audit data, or one Admin › Value names calls {name}, as Apps counts {(apps.Length > 1 ? "them" : "it")}.";
        return tips;
    }
}
