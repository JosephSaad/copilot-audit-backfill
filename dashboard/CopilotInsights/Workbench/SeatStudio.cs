using Governance.Application.Queries;

namespace Governance.Web.Infrastructure;

/// <summary>
/// Copilot Studio by line of business, in four parts kept apart: makers (provisioned to build: in both the Copilot
/// Studio license group and the Copilot Studio access group, set on Seat groups), active makers (built in Copilot Studio
/// in the period: creating, changing, publishing, sharing or deleting an agent or its parts, from its own audit records,
/// bi.FactAgentEvent), and active consumers (used an agent built in Copilot Studio in the period, from each person's
/// weekly use of each agent, dash.UserItemWeek, where bi.DimAgent says the agent comes from Copilot Studio). The right to
/// use an agent is given by sharing it, not by a group, so it is not counted as an entitlement. Everyone in the line of
/// business's tracking group is counted, seat or not. An administrator's action on an agent is not building.
/// </summary>
public static class SeatStudio
{
    /// <summary>The periods offered, in whole Saturday-to-Friday weeks (about 30, 90 and 180 days).</summary>
    public static readonly int[] PeriodWeeks = [4, 13, 26];
    public const int DefaultWeeks = 13;

    public static int Weeks(int? asked) => asked is int w && PeriodWeeks.Contains(w) ? w : DefaultWeeks;

    /// <summary>Regular: in at least half the weeks of the period (2 of 4, 7 of 13, 13 of 26).</summary>
    public static int RegularWeeks(int weeks) => (weeks + 1) / 2;

    /// <summary>The Friday ending the last whole week before today (a week is whole once its Friday is over).</summary>
    public static DateTime LastWeekEnding(DateTime today)
    {
        var d = today.Date.AddDays(-1);
        while (d.DayOfWeek != DayOfWeek.Friday) d = d.AddDays(-1);
        return d;
    }

    /// <summary>The Friday ending the first week of the period.</summary>
    public static DateTime FirstWeekEnding(DateTime today, int weeks) => LastWeekEnding(today).AddDays(-7 * (weeks - 1));

    public static string PeriodLabel(int weeks, DateTime today) => $"the {weeks} whole weeks to {LastWeekEnding(today):d MMM}";

    /// <summary>One member's building and use, as Copilot Insights holds them.</summary>
    public sealed class Use
    {
        public Guid ObjectId { get; set; }
        public string? Upn { get; set; }
        public int Actions { get; set; }
        public int BuildWeeks { get; set; }
        public int Created { get; set; }
        public int Published { get; set; }
        public DateTime? LastBuildUtc { get; set; }
        public long Uses { get; set; }
        public int UseWeeks { get; set; }
        public int AgentsUsed { get; set; }
        public DateTime? LastUseWeek { get; set; }
        /// <summary>The directory's employee type (bi.DimUser), as the tenant writes it; null when not set.</summary>
        public string? EmployeeType { get; set; }
        /// <summary>On the personal environments list with an environment (dash.StudioEnvironment).</summary>
        public bool HasEnvironment { get; set; }
    }

    /// <summary>How far Copilot Insights' records reach: building records, and the weekly use of agents.</summary>
    public sealed class Coverage
    {
        public bool Building { get; set; }
        public bool Using { get; set; }
        public DateTime? BuildingFrom { get; set; }
        public DateTime? BuildingTo { get; set; }
        public DateTime? UsingTo { get; set; }
        /// <summary>When the personal environments list was last loaded, and how (SharePoint or Upload); null when never.</summary>
        public DateTime? EnvironmentsLoadedUtc { get; set; }
        public string? EnvironmentsSource { get; set; }
        /// <summary>People with an environment on the whole list, every line of business.</summary>
        public int EnvironmentsListed { get; set; }
        public bool Environments => EnvironmentsLoadedUtc is not null;
    }

    /// <summary>
    /// A member of the line of business with their Copilot Studio groups, personal environment, building and use. With
    /// the personal environments list loaded (<paramref name="ByEnvironment"/>), a maker is a person with an environment,
    /// the approved place to build; without it, a person in both Copilot Studio groups.
    /// </summary>
    public sealed record Row(SeatHolderRow Holder, Use? Use, bool InLicense, bool InAccess, int Weeks, bool ByEnvironment = false)
    {
        public string? Upn => Holder.UserPrincipalName ?? Use?.Upn;
        public string EmployeeType => string.IsNullOrWhiteSpace(Use?.EmployeeType) ? SeatStudio.NoType : Use!.EmployeeType!.Trim();
        public bool HasEnvironment => Use?.HasEnvironment ?? false;
        /// <summary>In both Copilot Studio groups: provisioned in AD.</summary>
        public bool InAd => InLicense && InAccess;
        public bool Maker => ByEnvironment ? HasEnvironment : InAd;
        public bool Partly => InLicense != InAccess;
        /// <summary>Both groups, no environment: provisioned in AD, nowhere approved to build yet.</summary>
        public bool AdNoEnvironment => ByEnvironment && InAd && !HasEnvironment;
        /// <summary>An environment, not both groups: likely cannot reach Copilot Studio.</summary>
        public bool EnvironmentNoAd => ByEnvironment && HasEnvironment && !InAd;
        public int Actions => Use?.Actions ?? 0;
        public int BuildWeeks => Use?.BuildWeeks ?? 0;
        public bool ActiveMaker => Actions > 0;
        public bool RegularMaker => BuildWeeks >= SeatStudio.RegularWeeks(Weeks);
        public long Uses => Use?.Uses ?? 0;
        public int UseWeeks => Use?.UseWeeks ?? 0;
        public bool ActiveConsumer => Uses > 0;
        public bool RegularConsumer => UseWeeks >= SeatStudio.RegularWeeks(Weeks);
        public int Created => Use?.Created ?? 0;
        public int Published => Use?.Published ?? 0;
        public int AgentsUsed => Use?.AgentsUsed ?? 0;
        public DateTime? LastBuild => Use?.LastBuildUtc;
        public DateTime? LastUse => Use?.LastUseWeek;
        /// <summary>Provisioned in the groups as one thing, used as another: the person to look at.</summary>
        public bool BuildsWithoutMakerRights(bool makersKnown) => makersKnown && ActiveMaker && !Maker;
        public bool MakerNotBuilding => Maker && !ActiveMaker;
    }

    public sealed record Summary(
        int Weeks, DateTime LastWeek, bool GroupsSet, bool LicenseGroupSet, bool AccessGroupSet,
        int Members, int NoSignIn, int Makers, int Partly, int ActiveMakers, int RegularMakers, int WithoutRights, int MakersIdle,
        int ActiveConsumers, int RegularConsumers, Coverage Coverage)
    {
        public int RegularWeeks => SeatStudio.RegularWeeks(Weeks);
        /// <summary>Makers are counted from the personal environments list.</summary>
        public bool ByEnvironment => Coverage.Environments;
        /// <summary>Whether makers can be counted at all: the list loaded, or both Copilot Studio groups set.</summary>
        public bool MakersKnown => ByEnvironment || GroupsSet;
        public int InAd { get; init; }
        public int AdNoEnvironment { get; init; }
        public int EnvironmentNoAd { get; init; }
        /// <summary>Each figure by employee type (Employee, Contractor, as the directory writes them), most first.</summary>
        public IReadOnlyList<TypeSplit> ByType { get; init; } = [];
    }

    /// <summary>One employee type's share of the figures.</summary>
    public sealed record TypeSplit(string Type, int Members, int Makers, int ActiveMakers, int ActiveConsumers);

    /// <summary>The label for a person whose employee type the directory does not give.</summary>
    public const string NoType = "(not set)";

    /// <summary>Everyone in the tracking group with their groups, building and use; pure, for the tests.</summary>
    public static List<Row> Rows(IEnumerable<SeatHolderRow> members, IEnumerable<Use> uses, StudioGroupState groups, int weeks, bool byEnvironment = false)
    {
        var byId = uses.GroupBy(u => u.ObjectId).ToDictionary(g => g.Key, g => g.First());
        return members.GroupBy(h => h.MemberObjectId).Select(g => g.First())
            .Select(h => new Row(h, byId.GetValueOrDefault(h.MemberObjectId), groups.InLicense.Contains(h.MemberObjectId), groups.InAccess.Contains(h.MemberObjectId), weeks, byEnvironment))
            .ToList();
    }

    public static Summary Summarize(IReadOnlyList<Row> rows, int weeks, DateTime today, StudioGroupState groups, Coverage coverage) => new(
        weeks, LastWeekEnding(today), groups.BothSet, groups.LicenseGroupSet, groups.AccessGroupSet,
        rows.Count, rows.Count(r => r.Upn is null), rows.Count(r => r.Maker), rows.Count(r => r.Partly),
        rows.Count(r => r.ActiveMaker), rows.Count(r => r.RegularMaker), rows.Count(r => r.BuildsWithoutMakerRights(coverage.Environments || groups.BothSet)),
        rows.Count(r => r.MakerNotBuilding), rows.Count(r => r.ActiveConsumer), rows.Count(r => r.RegularConsumer), coverage)
    {
        InAd = rows.Count(r => r.InAd), AdNoEnvironment = rows.Count(r => r.AdNoEnvironment), EnvironmentNoAd = rows.Count(r => r.EnvironmentNoAd),
        ByType = rows.GroupBy(r => r.EmployeeType, StringComparer.OrdinalIgnoreCase)
            .Select(g => new TypeSplit(g.First().EmployeeType, g.Count(), g.Count(r => r.Maker), g.Count(r => r.ActiveMaker), g.Count(r => r.ActiveConsumer)))
            .OrderByDescending(t => t.Members).ThenBy(t => t.Type, StringComparer.OrdinalIgnoreCase).ToList(),
    };

    /// <summary>The rows of one employee type (?type=), or all of them.</summary>
    public static IEnumerable<Row> OfType(IEnumerable<Row> rows, string? type) =>
        string.IsNullOrWhiteSpace(type) ? rows : rows.Where(r => string.Equals(r.EmployeeType, type.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The lists a figure opens (?show=).</summary>
    public static readonly IReadOnlyDictionary<string, string> Lists = new Dictionary<string, string>
    {
        ["building"] = "Active makers", ["regular"] = "Build regularly", ["makers"] = "Makers", ["partly"] = "Partly provisioned",
        ["without"] = "Building without maker rights", ["idle"] = "Makers not building", ["using"] = "Active consumers",
        ["usingregular"] = "Use regularly", ["adnoenv"] = "In both groups, no environment", ["envnoad"] = "Environment, not both groups", ["all"] = "Everyone",
    };

    public static string ListKey(string? show) => show is not null && Lists.ContainsKey(show) ? show : "building";

    public static IEnumerable<Row> Filter(IEnumerable<Row> rows, string? show, bool makersKnown) => ListKey(show) switch
    {
        "adnoenv" => rows.Where(r => r.AdNoEnvironment),
        "envnoad" => rows.Where(r => r.EnvironmentNoAd),
        "regular" => rows.Where(r => r.RegularMaker),
        "makers" => rows.Where(r => r.Maker),
        "partly" => rows.Where(r => r.Partly),
        "without" => rows.Where(r => r.BuildsWithoutMakerRights(makersKnown)),
        "idle" => rows.Where(r => r.MakerNotBuilding),
        "using" => rows.Where(r => r.ActiveConsumer),
        "usingregular" => rows.Where(r => r.RegularConsumer),
        "all" => rows,
        _ => rows.Where(r => r.ActiveMaker),
    };

    /* Each member's sign-in (from the seat read, else Copilot Insights' directory by Entra object ID), then their
       building (whole weeks, by the local day bi.DimDate gives the record) and their use of Copilot Studio agents
       (dash.UserItemWeek, already summed per person, week and agent). Each part only where its tables exist. */
    const string UseSql = """
        SET NOCOUNT ON;
        CREATE TABLE #m (ObjectId uniqueidentifier NOT NULL PRIMARY KEY, Upn nvarchar(512) COLLATE DATABASE_DEFAULT NULL);
        INSERT INTO #m (ObjectId, Upn)
        SELECT TRY_CAST(j.o AS uniqueidentifier), MAX(NULLIF(j.u, N''))
        FROM OPENJSON(@members) WITH (o nvarchar(40) '$.o', u nvarchar(512) '$.u') AS j
        WHERE TRY_CAST(j.o AS uniqueidentifier) IS NOT NULL
        GROUP BY TRY_CAST(j.o AS uniqueidentifier);
        IF COL_LENGTH(N'dash.Person', N'ObjectId') IS NOT NULL
            EXEC (N'UPDATE m SET Upn = p.Upn FROM #m AS m JOIN dash.Person AS p ON p.ObjectId = m.ObjectId WHERE m.Upn IS NULL;');
        CREATE INDEX IX_m_Upn ON #m (Upn);

        CREATE TABLE #e (Upn nvarchar(512) COLLATE DATABASE_DEFAULT NOT NULL PRIMARY KEY);
        DECLARE @eAt datetime2(0), @eSrc nvarchar(20), @eWith int;
        IF OBJECT_ID(N'dash.StudioEnvironmentLoad', N'U') IS NOT NULL AND OBJECT_ID(N'dash.StudioEnvironment', N'U') IS NOT NULL
            EXEC sp_executesql N'
                SELECT TOP (1) @eAt = LoadedUtc, @eSrc = Source, @eWith = WithEnvironment FROM dash.StudioEnvironmentLoad ORDER BY LoadId DESC;
                INSERT INTO #e (Upn) SELECT DISTINCT m.Upn FROM #m AS m JOIN dash.StudioEnvironment AS e ON e.UserPrincipalName = m.Upn WHERE e.EnvironmentId IS NOT NULL;',
                N'@eAt datetime2(0) OUTPUT, @eSrc nvarchar(20) OUTPUT, @eWith int OUTPUT', @eAt = @eAt OUTPUT, @eSrc = @eSrc OUTPUT, @eWith = @eWith OUTPUT;

        CREATE TABLE #b (Upn nvarchar(512) COLLATE DATABASE_DEFAULT NOT NULL, Actions int, BuildWeeks int, Created int, Published int, LastBuildUtc datetime2(0));
        CREATE TABLE #c (Upn nvarchar(512) COLLATE DATABASE_DEFAULT NOT NULL, Uses bigint, UseWeeks int, AgentsUsed int, LastUseWeek date);
        DECLARE @b bit = 0, @bFrom datetime2(0), @bTo datetime2(0), @c bit = 0, @cTo date;

        IF OBJECT_ID(N'bi.FactAgentEvent', N'U') IS NOT NULL
        BEGIN
            EXEC sp_executesql N'
                INSERT INTO #b (Upn, Actions, BuildWeeks, Created, Published, LastBuildUtc)
                SELECT m.Upn,
                       COUNT(CASE WHEN d.WeekEnding BETWEEN @first AND @last THEN 1 END),
                       COUNT(DISTINCT CASE WHEN d.WeekEnding BETWEEN @first AND @last THEN d.WeekEnding END),
                       COUNT(DISTINCT CASE WHEN e.Action = ''Created'' THEN COALESCE(e.BotId, e.BotSchemaName) END),
                       COUNT(DISTINCT CASE WHEN e.Action = ''Published'' THEN COALESCE(e.BotId, e.BotSchemaName) END),
                       MAX(e.EventUtc)
                FROM bi.FactAgentEvent AS e
                JOIN #m AS m ON m.Upn = e.ActorUpn
                JOIN bi.DimDate AS d ON d.DateKey = e.DateKey
                WHERE e.Action IN (''Created'', ''Updated'', ''Component'', ''Published'', ''Shared'', ''Deleted'')
                GROUP BY m.Upn;
                SELECT @bFrom = MIN(EventUtc), @bTo = MAX(EventUtc), @b = CASE WHEN COUNT_BIG(*) > 0 THEN 1 ELSE 0 END
                FROM bi.FactAgentEvent WHERE Action IN (''Created'', ''Updated'', ''Component'', ''Published'', ''Shared'', ''Deleted'');',
                N'@first date, @last date, @bFrom datetime2(0) OUTPUT, @bTo datetime2(0) OUTPUT, @b bit OUTPUT',
                @first = @first, @last = @last, @bFrom = @bFrom OUTPUT, @bTo = @bTo OUTPUT, @b = @b OUTPUT;
        END;

        IF OBJECT_ID(N'dash.UserItemWeek', N'U') IS NOT NULL AND COL_LENGTH(N'bi.DimAgent', N'AgentSource') IS NOT NULL
        BEGIN
            EXEC sp_executesql N'
                INSERT INTO #c (Upn, Uses, UseWeeks, AgentsUsed, LastUseWeek)
                SELECT m.Upn, SUM(CAST(w.Interactions AS bigint)), COUNT(DISTINCT w.WeekEnding), COUNT(DISTINCT w.Item), MAX(w.WeekEnding)
                FROM dash.UserItemWeek AS w
                JOIN bi.DimAgent AS a ON a.AgentKey = w.Item AND a.AgentSource = N''Copilot Studio''
                JOIN bi.DimUser AS u ON u.UserKey = w.UserKey
                JOIN #m AS m ON m.Upn = u.UserPrincipalName
                WHERE w.Kind = ''G'' AND w.WeekEnding BETWEEN @first AND @last
                GROUP BY m.Upn;
                SELECT @cTo = MAX(WeekEnding), @c = CASE WHEN COUNT_BIG(*) > 0 THEN 1 ELSE 0 END FROM dash.UserItemWeek WHERE Kind = ''G'' AND WeekEnding >= @first;',
                N'@first date, @last date, @cTo date OUTPUT, @c bit OUTPUT',
                @first = @first, @last = @last, @cTo = @cTo OUTPUT, @c = @c OUTPUT;
        END;

        SELECT m.ObjectId, m.Upn, ISNULL(b.Actions, 0) AS Actions, ISNULL(b.BuildWeeks, 0) AS BuildWeeks, ISNULL(b.Created, 0) AS Created,
               ISNULL(b.Published, 0) AS Published, b.LastBuildUtc, ISNULL(c.Uses, 0) AS Uses, ISNULL(c.UseWeeks, 0) AS UseWeeks,
               ISNULL(c.AgentsUsed, 0) AS AgentsUsed, CAST(c.LastUseWeek AS datetime2(0)) AS LastUseWeek, NULLIF(du.EmployeeType, N'') AS EmployeeType,
               CAST(CASE WHEN e.Upn IS NULL THEN 0 ELSE 1 END AS bit) AS HasEnvironment
        FROM #m AS m LEFT JOIN #b AS b ON b.Upn = m.Upn LEFT JOIN #c AS c ON c.Upn = m.Upn LEFT JOIN #e AS e ON e.Upn = m.Upn
        LEFT JOIN bi.DimUser AS du ON du.UserPrincipalName = m.Upn
        WHERE b.Upn IS NOT NULL OR c.Upn IS NOT NULL OR m.Upn IS NOT NULL;
        SELECT @b AS Building, @c AS Using, @bFrom AS BuildingFrom, @bTo AS BuildingTo, CAST(@cTo AS datetime2(0)) AS UsingTo,
               @eAt AS EnvironmentsLoadedUtc, @eSrc AS EnvironmentsSource, ISNULL(@eWith, 0) AS EnvironmentsListed;
        """;

    /// <summary>Each member's sign-in, building and use, and how far the records reach.</summary>
    public static async Task<(Coverage Coverage, List<Use> Uses)> ReadAsync(CopilotInsights.Infrastructure.Db insights, IEnumerable<SeatHolderRow> members, int weeks, DateTime today)
    {
        var list = members.Where(h => h.MemberObjectId != Guid.Empty).GroupBy(h => h.MemberObjectId)
            .Select(g => new { o = g.Key.ToString("D"), u = g.Select(h => h.UserPrincipalName).FirstOrDefault(u => !string.IsNullOrWhiteSpace(u))?.ToLowerInvariant() })
            .OrderBy(x => x.o, StringComparer.Ordinal).ToList();
        if (list.Count == 0) return (new Coverage(), []);
        var (uses, cover) = await insights.QueryTwoAsync<Use, Coverage>(UseSql, new
        {
            members = System.Text.Json.JsonSerializer.Serialize(list),
            first = FirstWeekEnding(today, weeks),
            last = LastWeekEnding(today),
        }, timeout: 120);
        return (cover.FirstOrDefault() ?? new Coverage(), uses);
    }
}
