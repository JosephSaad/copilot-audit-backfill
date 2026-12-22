using System.Net;
using CopilotInsights.Infrastructure;
using Microsoft.AspNetCore.Html;

namespace CopilotInsights.Pages.Licensing;

/// <summary>
/// What changed in the directory, from the day its history began: who joined, left, was disabled or enabled again,
/// and whose manager, department or job title changed, each on the day the nightly comparison first saw it
/// (dash.DirectoryChange, over dash.PersonHistory), and the comparison's own count of each day (dash.DirectoryDay).
/// History shown as history: nothing here counts people a second way, and no other page's figure is worked out
/// from it. Every other count in the product is still of the accounts enabled in the directory today.
/// </summary>
public sealed class DirectoryChangesModel(PageServices s) : InsightsPage(s)
{
    public override string Title => "Directory changes";
    public override string Persona => "Licensing";
    public override string? RequiredRole => Roles.Licensing;
    public override string Intro => "Who joined the directory, left it, was disabled or enabled again, and whose manager, department or job title changed, on the day the nightly comparison first saw it. History begins on the first day the dashboard kept the directory and cannot be read back before it. Every other page still counts the accounts enabled in the directory today; this page only shows what changed and when.";

    /// <summary>The kinds of change dash.DirectoryChange gives, as it names them, in the order the page shows them.</summary>
    public static readonly IReadOnlyList<string> Kinds = ["Joined", "Left", "Disabled", "Enabled", "Manager", "Department", "JobTitle"];

    /// <summary>A kind of change as the list names it: the view's "JobTitle" is "Job title", its "Enabled" is "Enabled again".</summary>
    public static string KindLabel(string kind) => kind switch
    {
        "Enabled" => "Enabled again",
        "JobTitle" => "Job title",
        _ => kind,
    };

    /// <summary>A kind's headline figure: "Changed manager" for "Manager".</summary>
    public static string KindHeadline(string kind) => kind switch
    {
        "Manager" => "Changed manager",
        "Department" => "Changed department",
        "JobTitle" => "Changed job title",
        _ => KindLabel(kind),
    };

    /// <summary>The kind the address asks for (?kind=), as the view names it; null for every kind, and for anything that is not one.</summary>
    public static string? KindAsked(string? asked) =>
        Kinds.FirstOrDefault(k => string.Equals(k, asked?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The days the page covers: from the period's first day, or the first day kept where that is later, to the
    /// period's last day, or the last day the directory was compared where that is later. The directory is compared
    /// on the day of each refresh, and the period ends on the last complete day of Copilot records, a day or more
    /// before: without the later end the newest changes would not be shown until the day after.
    /// </summary>
    public static (DateTime From, DateTime To) Window(DateTime periodStart, DateTime periodEnd, DateTime firstKept, DateTime lastCompared) =>
        (periodStart.Date > firstKept.Date ? periodStart.Date : firstKept.Date, periodEnd.Date > lastCompared.Date ? periodEnd.Date : lastCompared.Date);

    /// <summary>One day of the day-by-day table: the comparison's counts, or none for a day that was not compared.</summary>
    public sealed record DayLine(DateTime Day, int? People, int? Enabled, int? Added, int? Changed, int? Left, string? Note);

    public const string BaselineNote = "First day kept: everyone counted as added";
    public const string NotComparedNote = "Not compared";

    /// <summary>
    /// Every day from <paramref name="from"/> to <paramref name="to"/>, newest first: the day's counts where the
    /// directory was compared, the first day kept marked as the baseline, and a day with no row said to be not compared.
    /// </summary>
    public static List<DayLine> DayLines(DateTime from, DateTime to, DateTime firstKept,
        IEnumerable<(DateTime Day, int People, int Enabled, int Added, int Changed, int Left)> compared)
    {
        var byDay = compared.ToDictionary(r => r.Day.Date);
        var lines = new List<DayLine>();
        for (var d = to.Date; d >= from.Date; d = d.AddDays(-1))
            lines.Add(byDay.TryGetValue(d, out var r)
                ? new(d, r.People, r.Enabled, r.Added, r.Changed, r.Left, d == firstKept.Date ? BaselineNote : null)
                : new(d, null, null, null, null, null, NotComparedNote));
        return lines;
    }

    /// <summary>
    /// True where the only day covered is the first day kept: everyone is new on it, so there is nothing to compare
    /// it with and no change can be shown yet.
    /// </summary>
    public static bool NothingToCompare(DateTime to, DateTime firstKept) => to.Date <= firstKept.Date;

    /// <summary>Under each figure while there is nothing to compare: a 0 then means "not yet", not "none".</summary>
    public const string NothingYetNote = "no day to compare yet";

    /// <summary>
    /// The days counted, in words that agree with the period shown above them. Where history starts after the
    /// period's first day the first day kept is named as that, and where it is the only day covered no range is
    /// given at all; a last day later than the period's is said to be the latest day compared.
    /// </summary>
    public static string DaysSaid(DateTime periodStart, DateTime periodEnd, DateTime from, DateTime to, DateTime firstKept)
    {
        if (NothingToCompare(to, firstKept)) return $"since {firstKept:d MMM yyyy}, the first day kept";
        var first = firstKept.Date > periodStart.Date ? $"{from:d MMM yyyy}, the first day kept," : $"{from:d MMM yyyy}";
        var last = to.Date > periodEnd.Date ? $"{to:d MMM yyyy}, the latest day compared" : $"{to:d MMM yyyy}";
        return $"from {first} to {last}";
    }

    static readonly Dictionary<string, string> Sorts = new()
    {
        ["day"] = "x.[Day] DESC, x.DisplayName, x.Upn, x.Kind", ["name"] = "x.DisplayName, x.Upn, x.[Day] DESC",
        ["upn"] = "x.Upn, x.[Day] DESC, x.Kind", ["dept"] = "x.Department, x.DisplayName, x.[Day] DESC",
        ["kind"] = "x.Kind, x.[Day] DESC, x.DisplayName", ["from"] = "x.FromValue, x.[Day] DESC, x.DisplayName",
        ["to"] = "x.ToValue, x.[Day] DESC, x.DisplayName", ["license"] = "x.Licensed DESC, x.[Day] DESC, x.DisplayName",
    };
    static readonly Dictionary<string, string> SortLabels = new() { ["day"] = "Newest", ["name"] = "Name", ["dept"] = "Department", ["kind"] = "What changed" };

    sealed class Row
    {
        public DateTime Day { get; set; }
        public string? DisplayName { get; set; }
        public string Upn { get; set; } = "";
        public string? Department { get; set; }
        public string Kind { get; set; } = "";
        public string? FromValue { get; set; }
        public string? ToValue { get; set; }
        public int Licensed { get; set; }
        public int TotalRows { get; set; }
    }

    /// <summary>
    /// The changes of the days covered, for the part of the organization shown: by each person's place in the
    /// organization today, as every page scopes, so someone gone from the directory is in the whole organization's
    /// list only.
    /// </summary>
    string Changes() => $@"
c AS (SELECT dc.Upn, dc.[Day], dc.Kind, dc.FromValue, dc.ToValue
      FROM dash.DirectoryChange AS dc {Ctx.PersonScope("dc.Upn")}
      WHERE dc.[Day] BETWEEN @from AND @to)";

    /* Holds a Copilot license on the latest day of license data (@lk; null when there is none: nobody then): a row
       of ld where they do. One row at most for each person, as a sign-in is one bi.DimUser row and a day's license one row. */
    const string License = @"JOIN bi.DimUser AS du ON du.UserPrincipalName = c.Upn
      {0}JOIN bi.FactLicensedDay AS ld ON ld.UserKey = du.UserKey AND ld.DateKey = @lk";

    protected override async Task BuildAsync()
    {
        const string howTo = "An administrator runs Install-CopilotAudit.ps1 -Dashboard, and the nightly refresh then keeps the directory each day. " +
                             "History starts on the first day kept and cannot be read back before it.";
        var there = await Db.ScalarAsync<int>(@"
SELECT CASE WHEN OBJECT_ID(N'dash.PersonHistory', N'U') IS NULL OR OBJECT_ID(N'dash.DirectoryDay', N'U') IS NULL
              OR OBJECT_ID(N'dash.DirectoryChange', N'V') IS NULL THEN 0 ELSE 1 END;") == 1;
        if (!there) { Notice = "The directory's history is not set up in this database yet. " + howTo; return; }
        var (first, last) = (await Db.QueryAsync<(DateTime? First, DateTime? Last)>("SELECT MIN([Day]), MAX([Day]) FROM dash.DirectoryDay;")).Single();
        if (first is not { } firstKept || last is not { } lastCompared)
        {
            Notice = "No day of the directory has been kept yet: the nightly refresh keeps the first one. " + howTo;
            return;
        }

        var (from, to) = Window(Ctx.Start, Ctx.End, firstKept, lastCompared);
        var licKey = await Db.ScalarAsync<int?>("SELECT MAX(DateKey) FROM bi.FactLicensedDay;");
        var kind = KindAsked(Request.Query["kind"].FirstOrDefault());
        var pg = new Paging(Request, Sorts, "day");
        /* No change is on the first day kept (everyone is new on it, and the view leaves that out), so its rows, one
           for each person in the directory, are not read. */
        var args = Ctx.Args(new { from = from > firstKept.Date ? from : firstKept.Date.AddDays(1), to, dayFrom = from, lk = licKey, kind, q = pg.Like });

        var counts = (await Db.QueryAsync<(string Kind, int Changes)>($"WITH {Changes()} SELECT c.Kind, COUNT(*) FROM c GROUP BY c.Kind;", args))
            .ToDictionary(r => r.Kind, r => r.Changes, StringComparer.OrdinalIgnoreCase);
        var gone = await Db.ScalarAsync<int>($"WITH {Changes()} SELECT COUNT(DISTINCT c.Upn) FROM c {string.Format(License, "")} WHERE c.Kind IN (N'Left', N'Disabled');", args);
        var rows = await Db.QueryAsync<Row>($@"WITH {Changes()},
x AS (SELECT c.[Day], h.DisplayName, c.Upn, h.Department, c.Kind, c.FromValue, c.ToValue, CASE WHEN ld.UserKey IS NULL THEN 0 ELSE 1 END AS Licensed
      FROM c JOIN dash.PersonHistory AS h ON h.Upn = c.Upn AND h.ValidFrom = c.[Day]
      LEFT {string.Format(License, "LEFT ")}
      WHERE (@kind IS NULL OR c.Kind = @kind)
        AND (@q IS NULL OR h.DisplayName LIKE @q OR c.Upn LIKE @q OR h.Department LIKE @q))
SELECT x.[Day], x.DisplayName, x.Upn, x.Department, x.Kind, x.FromValue, x.ToValue, x.Licensed, COUNT(*) OVER () AS TotalRows
FROM x
{pg.OrderAndPage()};", args);
        pg.Total = rows.FirstOrDefault()?.TotalRows ?? 0;

        var began = $"History begins on {firstKept:d MMM yyyy}, the first day the dashboard kept the directory; nothing before it can be read back.";
        /* The days said as they are counted, so the words never contradict the period above them: where history starts
           inside the period, or after it, they say so; where the directory was compared after the period's last day, they say that too. */
        var nothingYet = NothingToCompare(lastCompared, firstKept);
        var days = DaysSaid(Ctx.Start, Ctx.End, from, to, firstKept);
        if (nothingYet)
            Notice = $"History starts on {firstKept:d MMM yyyy}, the first day the dashboard kept the directory. There is no earlier day to compare it with yet, so no change can be shown: the first can appear after the next nightly comparison.";
        else if (firstKept.Date > Ctx.End.Date)
            Notice = $"History starts on {firstKept:d MMM yyyy}, the first day the dashboard kept the directory, which is after the period chosen: no day of the period is covered.";
        else if (firstKept.Date > Ctx.Start.Date)
            Notice = $"History starts on {firstKept:d MMM yyyy}, the first day the dashboard kept the directory, so only the days from then are covered, not the whole period chosen.";
        var seen = "A change is counted on the day the nightly comparison first saw it: after days that were not compared, it happened somewhere in them.";
        var part = Ctx.Root is null ? "Counted across the whole directory."
            : "Only people who are in this part of the organization today are counted, by their place in it today. Someone who has left the directory has no place in it today, so they are counted only when the whole organization is shown.";
        var licDay = licKey is { } k ? $"{ReportContext.Day(k):d MMM yyyy}, the latest day of license data" : null;
        string Tip(string what) => $"{what} Days counted: {days}. {seen} {part} {began}";
        var tips = new Dictionary<string, string>
        {
            ["Joined"] = Tip("Times someone was first seen in the directory, or was back in it after having left. The first day kept is left out, since everyone was new on it. Someone who joined twice counts twice."),
            ["Left"] = Tip("Times someone who was in the directory at the comparison before was no longer in it. Someone who left twice counts twice."),
            ["Disabled"] = Tip("Times an account that was enabled at the comparison before was found disabled, the person still in the directory. An account disabled twice counts twice."),
            ["Enabled"] = Tip("Times an account that was disabled at the comparison before was found enabled, the person still in the directory."),
            ["Manager"] = Tip("Times a person's manager was different from the comparison before, the person in the directory both times. A person who changed manager twice counts twice."),
            ["Department"] = Tip("Times a person's department was different from the comparison before, the person in the directory both times."),
            ["JobTitle"] = Tip("Times a person's job title was different from the comparison before, the person in the directory both times."),
        };
        foreach (var kd in Kinds)
        {
            var n = counts.GetValueOrDefault(kd);
            /* The figure opens the list below with that kind chosen: its count of rows is this number. */
            Kpis.Add(new(KindHeadline(kd), Num(n), nothingYet ? NothingYetNote : null, null, n > 0 ? Ctx.Url(Request.Path, extra: "kind=" + kd) + "#p-changes" : null, Tip: tips[kd], Metric: "directory-changes-of-a-kind"));
        }
        /* No link: Licenses on disabled accounts lists every license on a disabled or departed account, whenever it was disabled, which is another number. */
        Kpis.Add(new("Left or disabled, and hold a Copilot license", licDay is null ? "—" : Num(gone), null, licDay is not null && gone > 0 ? "warn" : null, Term: "copilot-license",
            Tip: licDay is null ? "No license data has been loaded yet, so nobody can be said to hold a license. " + began
                : $"People who hold a Copilot license on {licDay} and have a Left or a Disabled change {days}. Each person counts once, and someone since enabled again or back in the directory still counts. " +
                  $"Licenses on disabled accounts lists every license on a disabled or departed account today, whenever that happened, so its number is not this one. {part} {began}", Metric: "left-holding-license"));

        if (Ctx.Root is null)
        {
            var compared = await Db.QueryAsync<(DateTime Day, int People, int Enabled, int Added, int Changed, int Left)>(
                "SELECT [Day], People, Enabled, Added, Changed, [Left] FROM dash.DirectoryDay WHERE [Day] BETWEEN @dayFrom AND @to;", args);
            var dt = new Table
            {
                Headers = ["Day", "People in the directory", "Accounts enabled", "Added", "Changed", "Left", "Note"], Numeric = new HashSet<int> { 1, 2, 3, 4, 5 },
                /* As the directory stood each day, every account in it: the directory's, not the people counted today. */
                Terms = new Dictionary<string, string> { ["People in the directory"] = "directory", ["Added"] = "joined", ["Changed"] = "directory-change", ["Left"] = "left-directory" },
            };
            foreach (var l in DayLines(from, to, firstKept, compared))
                dt.Rows.Add([l.Day, l.People, l.Enabled, l.Added, l.Changed, l.Left, l.Note]);
            Panels.Add(new("The directory day by day", dt.Render(),
                $"What each nightly comparison found, {days}, across the whole directory. People in the directory and Accounts enabled: as the directory stood that day. " +
                "Added: new to the directory, or back in it. Changed: people with a manager, department, title, status or other kept value changed. Left: no longer in the directory. " +
                $"{BaselineNote}, on {firstKept:d MMM yyyy}. {NotComparedNote}: no refresh ran that day, or the directory was empty, so a change first seen after it happened somewhere in those days. " +
                "These are the directory's own counts on each day, shown as history: no other page's figure is worked out from them. " + began, "full", Term: "directory-change"));
        }
        else
            Panels.Add(new("The directory day by day", new HtmlString("<p class=\"muted\">The day-by-day counts are of the whole directory, so they are shown when the whole organization is.</p>"),
                "What each nightly comparison found across the whole directory: it is not kept for a part of the organization. " + began, "full"));

        var names = await NamesAsync(rows.Where(r => r.Kind == "Manager").SelectMany(r => new[] { r.FromValue, r.ToValue }));
        var t = new Table
        {
            Headers = ["Day first seen", "Name", "Sign-in", "Department", "What changed", "From", "To", "Holds a Copilot license"],
            EmptyText = nothingYet ? $"History starts on {firstKept:d MMM yyyy}, so there is no day to compare yet and no change to list."
                : kind is null ? $"No change in the directory was seen {days}." : $"No change of this kind was seen {days}.",
            Server = new(pg, Request, ["day", "name", "upn", "dept", "kind", "from", "to", "license"], new HashSet<int> { 0, 7 }),
        };
        foreach (var r in rows)
        {
            var manager = r.Kind == "Manager";
            t.Rows.Add([r.Day, PersonCell(r.DisplayName, r.Upn), r.Upn, r.Department, KindLabel(r.Kind),
                        manager ? PersonCell(names(r.FromValue), r.FromValue) : r.FromValue, manager ? PersonCell(names(r.ToValue), r.ToValue) : r.ToValue,
                        licDay is null ? null : r.Licensed == 1 ? "Yes" : "No"]);
        }
        CsvTable = t;
        var kindTip = "Show one kind of change, or all of them. Joined: first seen in the directory, or back in it. Left: no longer in it. Disabled and Enabled again: the account's status changed. " +
                      $"Manager, Department and Job title: the value changed. Each is counted on the day the nightly comparison first saw it, {days}. {began}";
        var choices = string.Join(" · ", new[] { (Key: (string?)null, Label: "All") }.Concat(Kinds.Select(kd => (Key: (string?)kd, Label: KindLabel(kd)))).Select(o =>
            $"<a href=\"{WebUtility.HtmlEncode(Ctx.Url(Request.Path, extra: o.Key is null ? null : "kind=" + o.Key))}\"{(o.Key == kind ? " class=\"on\"" : "")}>{E(o.Label)}</a>"));
        Panels.Add(new("Changes", new HtmlString($"<p class=\"sub\">{Beside("Kind of change", kindTip)}: {choices}</p>" + pg.Controls(Request, SortLabels).Value + t.Render().Value),
            $"One row for each change, {days}; a person whose manager and department changed on the same day has two rows. " +
            "Day first seen: the day the nightly comparison first saw the change. Name and Department: as the directory had them that day. " +
            "What changed: Joined, Left, Disabled, Enabled again, Manager, Department or Job title. From and To: the value before and after; for a manager, their name. " +
            (licDay is null ? "Holds a Copilot license: blank, as no license data has been loaded. " : $"Holds a Copilot license: whether the person holds one on {licDay}, not on the day of the change. ") +
            $"{seen} {part} {began}", "full", CsvUrl(), Term: "directory-change") { Id = "p-changes" });
    }
}
