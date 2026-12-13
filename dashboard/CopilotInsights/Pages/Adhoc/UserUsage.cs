using CopilotInsights.Infrastructure;
using Microsoft.AspNetCore.Html;

namespace CopilotInsights.Pages.Adhoc;

/// <summary>
/// Each person in the scope chosen, with their use between the dates: interactions, in Copilot Chat, premium,
/// sessions, sessions of several turns, days active, first and last use. From each person's daily totals the refresh
/// keeps (dash.UserDay), a seek a person on its user index.
/// </summary>
public class UserUsageModel(PageServices s) : AdhocPage(s)
{
    public override string Title => "User usage";
    public override string Intro => "Everyone in a manager's organization, a line of business or an AD group, with their Copilot use between two dates: interactions, those in Copilot Chat, premium interactions, sessions and sessions of several turns, days active, and first and last use. Show those who used Copilot or those who did not, and those who hold a Copilot license today or not.";

    protected override IReadOnlyList<string> OwnKeys => ["usage", "license", "q", "s"];

    string Usage => Request.Query["usage"].FirstOrDefault() is "used" or "none" ? Request.Query["usage"].First()! : "all";
    string License => Request.Query["license"].FirstOrDefault() is "licensed" or "unlicensed" ? Request.Query["license"].First()! : "all";

    protected override string OwnBoxes() =>
        Sel("usage", "Use", Usage, ("all", "Everyone"), ("used", "Used Copilot"), ("none", "No use")) +
        Sel("license", "Copilot license today", License, ("all", "Either"), ("licensed", "Licensed"), ("unlicensed", "Not licensed"));

    static readonly Dictionary<string, string> Sorts = new()
    {
        ["name"] = "Name, Upn", ["dept"] = "Department, Name, Upn", ["n"] = "Interactions DESC, Name, Upn", ["chat"] = "ChatInteractions DESC, Name, Upn",
        ["premium"] = "PremiumInteractions DESC, Name, Upn", ["sessions"] = "Sessions DESC, Name, Upn", ["multi"] = "MultiTurnSessions DESC, Name, Upn",
        ["days"] = "ActiveDays DESC, Name, Upn", ["first"] = "FirstKey, Name, Upn", ["last"] = "LastKey DESC, Name, Upn",
    };

    /// <summary>
    /// A person's name in the list: their Person record, for the list's dates (every record, today's too, where none were given), where
    /// the viewer may open it; a page built on this one may link it elsewhere (a link is plain text in the CSV).
    /// </summary>
    protected new virtual object? PersonCell(string? name, string? upn) =>
        PersonRecordCell(name, upn, null, Scope.From is null && Scope.To is null ? "&dates=" + Compliance.PersonModel.AllDates : Scope.DatesQuery());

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
    }

    sealed class Row
    {
        public string Upn { get; set; } = "";
        public string? Name { get; set; }
        public string? Department { get; set; }
        public string? Manager { get; set; }
        public bool? Enabled { get; set; }
        public bool Licensed { get; set; }
        public long Interactions { get; set; }
        public long ChatInteractions { get; set; }
        public long PremiumInteractions { get; set; }
        public long Sessions { get; set; }
        public long MultiTurnSessions { get; set; }
        public int ActiveDays { get; set; }
        public int? FirstKey { get; set; }
        public int? LastKey { get; set; }
        public int TotalRows { get; set; }
    }

    protected override async Task BuildAsync()
    {
        if (await ScopeAsync() is not { } scope) return;
        var pg = new Paging(Request, Sorts, "n");
        scope.Args.Add("q", pg.Like);
        scope.Args.Add("usage", Usage);
        scope.Args.Add("license", License);
        var (totals, rows) = await Db.QueryTwoAsync<Totals, Row>($@"{scope.Sql}
/* Everyone's days between the dates, summed in one pass over dash.UserDay's columnstore: a seek a person is far slower
   for a whole organization of hundreds of thousands. */
SELECT d.UserKey, SUM(CAST(d.Interactions AS BIGINT)) AS Interactions, SUM(CAST(d.ChatInteractions AS BIGINT)) AS ChatInteractions,
       SUM(CAST(d.PremiumUse AS BIGINT)) AS PremiumInteractions, SUM(CAST(d.Sessions AS BIGINT)) AS Sessions,
       SUM(CAST(d.MultiTurnSessions AS BIGINT)) AS MultiTurnSessions, COUNT(*) AS ActiveDays, MIN(d.DateKey) AS FirstKey, MAX(d.DateKey) AS LastKey
INTO #t
FROM dash.UserDay AS d
WHERE d.DateKey BETWEEN @a0 AND @a1 AND d.Interactions > 0 AND d.UserKey IN (SELECT UserKey FROM #people WHERE UserKey IS NOT NULL)
GROUP BY d.UserKey;
SELECT p.Upn, COALESCE(dp.DisplayName, du.DisplayName, p.Upn) AS Name, COALESCE(dp.Department, du.Department) AS Department,
       COALESCE(m.DisplayName, dp.ManagerUpn) AS Manager, COALESCE(dp.AccountEnabled, du.AccountEnabled) AS Enabled,
       CAST(CASE WHEN ld.UserKey IS NULL THEN 0 ELSE 1 END AS BIT) AS Licensed,
       ISNULL(t.Interactions, 0) AS Interactions, ISNULL(t.ChatInteractions, 0) AS ChatInteractions, ISNULL(t.PremiumInteractions, 0) AS PremiumInteractions,
       ISNULL(t.Sessions, 0) AS Sessions, ISNULL(t.MultiTurnSessions, 0) AS MultiTurnSessions, ISNULL(t.ActiveDays, 0) AS ActiveDays, t.FirstKey, t.LastKey
INTO #x
FROM #people AS p
LEFT JOIN dash.Person AS dp ON dp.Upn = p.Upn
LEFT JOIN dash.Person AS m ON m.Upn = dp.ManagerUpn
LEFT JOIN bi.DimUser AS du ON du.UserKey = p.UserKey
LEFT JOIN bi.FactLicensedDay AS ld ON ld.UserKey = p.UserKey AND ld.DateKey = @endKey
LEFT JOIN #t AS t ON t.UserKey = p.UserKey;
SELECT COUNT(*) AS People, COUNT(CASE WHEN Interactions > 0 THEN 1 END) AS Used, COUNT(CASE WHEN Licensed = 1 THEN 1 END) AS Licensed, COUNT(CASE WHEN Licensed = 1 AND Interactions = 0 THEN 1 END) AS LicensedNoUse,
       ISNULL(SUM(Interactions), 0) AS Interactions, ISNULL(SUM(ChatInteractions), 0) AS ChatInteractions,
       ISNULL(SUM(PremiumInteractions), 0) AS PremiumInteractions, ISNULL(SUM(Sessions), 0) AS Sessions
FROM #x;
SELECT *, COUNT(*) OVER () AS TotalRows
FROM #x
WHERE (@q IS NULL OR Name LIKE @q OR Upn LIKE @q OR Department LIKE @q)
  AND (@usage = 'all' OR (@usage = 'used' AND Interactions > 0) OR (@usage = 'none' AND Interactions = 0))
  AND (@license = 'all' OR (@license = 'licensed' AND Licensed = 1) OR (@license = 'unlicensed' AND Licensed = 0))
{pg.OrderAndPage()};", scope.Args);
        var t0 = totals.Single();
        pg.Total = rows.FirstOrDefault()?.TotalRows ?? 0;
        string Open(string extra) => Link(extra, "usage", "license");
        Kpis.Add(new("People", Num(t0.People), scope.Label, Href: Link(null, "usage", "license", "s")));
        Kpis.Add(new("Used Copilot", Num(t0.Used), $"{Pct(Ratio(t0.Used, t0.People))} of them, {Scope.Dates}", Href: Open("usage=used")));
        Kpis.Add(new("Licensed, no use", Num(t0.LicensedNoUse), $"holding a license today and no use {Scope.Dates}", t0.LicensedNoUse > 0 ? "warn" : null, Open("license=licensed&usage=none")));
        Kpis.Add(new("Licensed today", Num(t0.Licensed), "holding a Microsoft 365 Copilot license on the latest day loaded", Href: Open("license=licensed")));
        Kpis.Add(new("No use", Num(t0.People - t0.Used), Scope.Dates, t0.People > t0.Used ? "warn" : null, Open("usage=none")));
        Kpis.Add(new("Interactions", Num(t0.Interactions), $"{t0.ChatInteractions:#,0} in Copilot Chat and {t0.PremiumInteractions:#,0} premium, which overlap", Href: Link("usage=used&s=n", "usage", "license", "s")));
        Kpis.Add(new("Sessions", Num(t0.Sessions), Scope.Dates, Href: Link("usage=used&s=sessions", "usage", "license", "s")));

        var t = new Table
        {
            Headers = ["Person", "Sign-in", "Department", "Manager", "Account", "Licensed today", "Interactions", "Copilot Chat interactions", "Premium interactions",
                       "Sessions", "Multi-turn sessions", "Active days", "First use", "Last use"],
            Numeric = new HashSet<int> { 6, 7, 8, 9, 10, 11 },
            EmptyText = "Nobody here matches.",
            Server = new(pg, Request, ["name", null, "dept", null, null, null, "n", "chat", "premium", "sessions", "multi", "days", "first", "last"],
                         new HashSet<int> { 6, 7, 8, 9, 10, 11, 13 }),
        };
        foreach (var r in rows)
            t.Rows.Add([PersonCell(r.Name, r.Upn), r.Upn, r.Department, r.Manager, r.Enabled switch { true => "Enabled", false => "Disabled", _ => "Not in the directory" },
                        r.Licensed ? "Yes" : "No", r.Interactions, r.ChatInteractions, r.PremiumInteractions, r.Sessions, r.MultiTurnSessions, r.ActiveDays,
                        Day(r.FirstKey), Day(r.LastKey)]);
        CsvTable = t;
        Panels.Add(new($"Each person: {scope.Label}", new HtmlString(pg.Controls(Request, new Dictionary<string, string> { ["n"] = "Most interactions", ["name"] = "Name", ["last"] = "Last used" }, Paging.PeopleHint).Value + t.Render().Value),
            $"Use {Scope.Dates}, from each person's daily totals (the reporting time zone's days). Copilot Chat interactions are those in Copilot Chat's apps; premium interactions are those made with a Microsoft 365 Copilot license that needed it. " +
            "The two overlap and are not parts of Interactions, so they need not add up to it: Copilot Chat in work mode with a license counts in both, " +
            "and Copilot Studio agents or Copilot in the apps on days without a license in neither. " +
            $"A name opens the person's record for these dates, where you may open Person record. A session of several turns had more than one prompt. Licensed today: holding a Microsoft 365 Copilot license on the latest day loaded. Everyone in {Who} is listed, with no use too, and people who have left are shown as not in the directory.",
            "full", CsvUrl()));
    }
}
