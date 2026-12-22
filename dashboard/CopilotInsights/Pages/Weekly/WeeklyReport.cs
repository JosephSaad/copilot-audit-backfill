using System.Globalization;
using System.Text;
using CopilotInsights.Charts;
using CopilotInsights.Data;
using CopilotInsights.Infrastructure;
using Dapper;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc;

namespace CopilotInsights.Pages.Weekly;

/// <summary>
/// The weekly Copilot email for any week, in the Weekly report section: its table, the line under it, its two charts and
/// the workbook's notes, in the email's own words (<see cref="WeeklyEmail"/>), with every week's send and a download for
/// Excel. A week the report kept when it was emailed (audit.WeeklyReportSnapshot) is shown as it was emailed; a week kept
/// as its email alone (audit.WeeklyReportEmail: an email laid out before the workbook's current layout) is shown as that
/// email, as it went, in a frame that runs nothing; any other week is worked out again from today's data by the procedure
/// the email runs, counting people the way the emails were last sent, and the page says so beside the week. They are
/// never mixed. Company-wide totals, no names.
/// </summary>
public sealed class WeeklyReportModel(PageServices s) : InsightsPage(s)
{
    public override string Title => "Weekly report";
    public override string Persona => Sections.WeeklyReportName;
    public override string Intro => "The weekly Copilot email for any week: the same table, the line under it, the two charts and the notes the email's workbook carries, " +
        "in its words. A week kept when it was emailed is shown as it was sent; any other week is worked out again from today's data, and the page says which. " +
        "Company-wide totals, with no names, and every count shown as the email shows it, whatever its size: the minimum group size other pages apply holds none back here. " +
        "The weeks below say whether each week's email went, and when.";
    public override bool UsesFilters => false;
    public override bool UsesPeriod => false;
    public override bool UsesTeam => false;
    public override string? OwnWindow => "the week chosen";
    public override bool CountsWholeOrganization => true;
    /* Administrators see the section, so a full administrator outside the levels opens it too: the section check that
       follows still refuses an Admin grant limited to some Admin pages, which is not given the section. */
    public override bool OpenToAdmins => true;

    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>One send of the weekly email, as audit.WeeklyReportSend records it.</summary>
    public sealed class SendRow
    {
        public DateTime WeekEnding { get; set; }
        public string Status { get; set; } = "";
        public int Attempts { get; set; }
        public DateTime? SentUtc { get; set; }
        public DateTime LastTryUtc { get; set; }
        /// <summary>How the send counted the people rows (Enabled or All); NULL before sends recorded it.</summary>
        public string? GroupCount { get; set; }
    }

    /// <summary>A week's kept copy, without its figures: for the list of weeks.</summary>
    public sealed class KeptRow
    {
        public DateTime WeekEnding { get; set; }
        public int Weeks { get; set; }
        public DateTime StoredUtc { get; set; }
        public string GroupCount { get; set; } = "";
    }

    sealed class KeptFigures
    {
        public string WeekJson { get; set; } = "";
        public string TableJson { get; set; } = "";
        public string WeeksJson { get; set; } = "";
        public int Weeks { get; set; }
        public DateTime StoredUtc { get; set; }
        public string? LineText { get; set; }
        public string? NotesJson { get; set; }
        public string? WarningsJson { get; set; }
        public string? StoriesJson { get; set; }
        public string? Source { get; set; }
        public bool? HasCharts { get; set; }
        public bool? HasWorkbook { get; set; }
    }

    /// <summary>
    /// What the page and its files show: the week chosen and its figures (none for a week kept as its email alone), every
    /// week offered, the weeks whose email itself is kept, why it shows these figures, and whether the email carried its
    /// charts and its workbook (the page leaves out what it went without).
    /// </summary>
    sealed record Loaded(DateTime Week, WeeklyFigures? Figures, (string Text, string Tip) Source, IReadOnlyList<DateTime> Weeks,
                         IReadOnlyDictionary<DateTime, SendRow> Sends, IReadOnlyDictionary<DateTime, KeptRow> Kept, IReadOnlySet<DateTime> Emails,
                         string? Asked, bool Charts = true, bool Workbook = true);

    Loaded? _loaded;

    /// <summary>
    /// The one line above the week that says where its figures come from, and the information beside it. Pure, for the
    /// tests: a kept copy is the email's, as sent (or as its kept workbook had it); without one the week is worked out
    /// from today's data, and for a week that was emailed the line says it may differ from that email.
    /// </summary>
    public static (string Text, string Tip) SourceNote(bool kept, string? sendStatus, string? sentWhen, string? keptSource = null) =>
        kept ? ($"As emailed{(sentWhen is null ? "" : " " + sentWhen)}.",
                string.Equals(keptSource, "Workbook", StringComparison.OrdinalIgnoreCase) ? WeeklyEmail.KeptFromWorkbookTip
                : string.Equals(keptSource, "Email", StringComparison.OrdinalIgnoreCase) ? WeeklyEmail.KeptEmailTip : WeeklyEmail.KeptTip)
        : string.Equals(sendStatus, "Sent", StringComparison.OrdinalIgnoreCase) ? (WeeklyEmail.WorkedOutSent, WeeklyEmail.WorkedOutSentTip)
        : (WeeklyEmail.WorkedOutNotSent, WeeklyEmail.WorkedOutNotSentTip);

    /// <summary>
    /// The weeks offered, newest first: every Friday from the week of the first day of data to the week the email would
    /// report today, and every week sent or kept. Pure, for the tests.
    /// </summary>
    public static IReadOnlyList<DateTime> Offered(DateTime? firstDay, DateTime? lastDay, DateTime scriptWeek, IEnumerable<DateTime> recorded)
    {
        var all = new SortedSet<DateTime>(recorded.Select(d => d.Date).Where(d => d.DayOfWeek == DayOfWeek.Friday && d <= scriptWeek));
        if (firstDay is { } f && lastDay is { } l && f <= l)
        {
            static DateTime FridayOnOrAfter(DateTime d) => d.Date.AddDays(((int)DayOfWeek.Friday - (int)d.DayOfWeek + 7) % 7);
            for (var w = FridayOnOrAfter(f); w <= scriptWeek; w = w.AddDays(7)) all.Add(w);
        }
        return [.. all.Reverse()];
    }

    /// <summary>
    /// The week shown when none is asked for: the week the last email covered (the latest week recorded as sent), else
    /// the week the email would report today. Pure, for the tests.
    /// </summary>
    public static DateTime DefaultWeek(IReadOnlyList<DateTime> offered, IEnumerable<(DateTime Week, string Status)> sends, DateTime scriptWeek)
    {
        var sent = sends.Where(s => string.Equals(s.Status, "Sent", StringComparison.OrdinalIgnoreCase) && offered.Contains(s.Week.Date))
                        .Select(s => s.Week.Date).DefaultIfEmpty().Max();
        if (sent != default) return sent;
        return offered.Contains(scriptWeek) ? scriptWeek : offered.FirstOrDefault(w => w <= scriptWeek, offered[0]);
    }

    /// <summary>
    /// How a week worked out from today's data counts the people rows: the way the emails were last sent, from the
    /// latest emailed week that says (its send, as recorded, or its kept copy); NULL when none says, and the procedure
    /// then reads the dashboard's setting, as a scheduled send without -IncludeDisabled does. Pure, for the tests.
    /// </summary>
    public static string? CountedAs(IEnumerable<(DateTime Week, string? Status, string? GroupCount)> sends, IEnumerable<(DateTime Week, string GroupCount)> kept)
    {
        static string? Valid(string? g) => g is "Enabled" or "All" ? g : null;
        return sends.Where(s => string.Equals(s.Status, "Sent", StringComparison.OrdinalIgnoreCase) && Valid(s.GroupCount) is not null).Select(s => (Date: s.Week.Date, Counted: s.GroupCount))
            .Concat(kept.Where(k => Valid(k.GroupCount) is not null).Select(k => (Date: k.Week.Date, Counted: (string?)k.GroupCount)))
            .OrderByDescending(x => x.Date).Select(x => x.Counted).FirstOrDefault();
    }

    /// <summary>The week's own label, as the procedure writes it: 11/21, an en dash, 11/27/2026.</summary>
    public static string Label(DateTime weekEnding) => $"{weekEnding.AddDays(-6).ToString("M/d", Inv)} \u2013 {weekEnding.ToString("M/d/yyyy", Inv)}";

    async Task<Loaded?> LoadAsync()
    {
        if (_loaded is not null) return _loaded;
        var (proc, sendTable, keptTable, words, flags, emailTable, sendCounted) = (await Db.QueryAsync<(int? Proc, int? Send, int? Kept, int? Words, int? Flags, int? Email, int? Counted)>(
            "SELECT OBJECT_ID(N'bi.usp_WeeklyCopilotReport', N'P'), OBJECT_ID(N'audit.WeeklyReportSend', N'U'), OBJECT_ID(N'audit.WeeklyReportSnapshot', N'U'), " +
            "COL_LENGTH(N'audit.WeeklyReportSnapshot', N'Source'), COL_LENGTH(N'audit.WeeklyReportSnapshot', N'HasCharts'), OBJECT_ID(N'audit.WeeklyReportEmail', N'U'), " +
            "COL_LENGTH(N'audit.WeeklyReportSend', N'GroupCount');")).Single();
        if (proc is null)
        {
            Notice = await NotSetUpAsync("The weekly report cannot be shown here yet", "3.9.19", "bi.usp_WeeklyCopilotReport", "audit.WeeklyReportSnapshot");
            return null;
        }
        /* Who was sent what, and which weeks were kept, read from the database every time: the weekly job writes both
           between the dashboard's loads, and a week kept a minute ago is shown as emailed at once. Small tables. */
        List<SendRow> sends;
        List<KeptRow> kept;
        List<DateTime> emailed;
        using (QueryCache.Off())
        {
            sends = sendTable is null ? [] : await Db.QueryAsync<SendRow>(
                $"SELECT WeekEnding, Status, Attempts, SentUtc, LastTryUtc{(sendCounted is null ? "" : ", GroupCount")} FROM audit.WeeklyReportSend;");
            kept = keptTable is null ? [] : await Db.QueryAsync<KeptRow>("SELECT WeekEnding, Weeks, StoredUtc, GroupCount FROM audit.WeeklyReportSnapshot;");
            /* Which weeks' email itself is kept; not the email, which only its own address reads. */
            emailed = emailTable is null ? [] : await Db.QueryAsync<DateTime>("SELECT WeekEnding FROM audit.WeeklyReportEmail;");
        }
        var sendBy = sends.GroupBy(r => r.WeekEnding.Date).ToDictionary(g => g.Key, g => g.First());
        var keptBy = kept.GroupBy(r => r.WeekEnding.Date).ToDictionary(g => g.Key, g => g.First());
        var emails = emailed.Select(d => d.Date).ToHashSet();

        /* The data's first and last days, from the refresh's person-days: two seeks on its key. */
        var range = (await Db.QueryAsync<(int? First, int? Last)>("SELECT MIN(DateKey), MAX(DateKey) FROM dash.UserDay;")).Single();
        static DateTime? Day(int? key) => key is { } k ? DateTime.ParseExact(k.ToString(Inv), "yyyyMMdd", Inv) : null;
        var reporting = Zones.Resolve(null, await S.Settings.ReportingTimeZoneAsync());
        var scriptWeek = WeeklyEmail.ScriptWeek(Zones.FromUtc(DateTime.UtcNow, reporting).Date);
        var weeks = Offered(Day(range.First), Day(range.Last), scriptWeek, sendBy.Keys.Concat(keptBy.Keys).Concat(emails));
        if (weeks.Count == 0)
        {
            Notice = "No week has Copilot use loaded yet, and no weekly email has been sent. The first week shows here once the nightly run has loaded one.";
            return null;
        }

        /* The week asked for, if it is one offered; else the week the last email covered, or, before any, the week the
           email would report today, as the script chooses it. */
        var askedText = Request.Query["week"].FirstOrDefault();
        string? asked = null;
        DateTime week;
        if (DateTime.TryParseExact(askedText, "yyyy-MM-dd", Inv, DateTimeStyles.None, out var a) && weeks.Contains(a.Date)) week = a.Date;
        else
        {
            week = DefaultWeek(weeks, sends.Select(s => (s.WeekEnding, s.Status)), scriptWeek);
            if (!string.IsNullOrWhiteSpace(askedText)) asked = $"The week asked for is not one of those this report covers, so the week of the last email is shown: the week of {Label(week)}.";
        }

        sendBy.TryGetValue(week, out var send);
        WeeklyFigures? figures = null;
        (string Text, string Tip) source;
        bool charts = true, workbook = true;
        var sentOn = send?.SentUtc is { } sentUtc ? "on " + When(sentUtc) : null;
        if (keptBy.ContainsKey(week))
        {
            KeptFigures? row;
            /* The email's words, then whether it carried its charts and workbook, were added to the copy later: a table
               without them gives the figures alone. */
            var columns = words is null ? "WeekJson, TableJson, WeeksJson, Weeks, StoredUtc"
                : "WeekJson, TableJson, WeeksJson, Weeks, StoredUtc, LineText, NotesJson, WarningsJson, StoriesJson, Source";
            if (words is not null && flags is not null) columns += ", HasCharts, HasWorkbook";
            using (QueryCache.Off())
                row = (await Db.QueryAsync<KeptFigures>($"SELECT {columns} FROM audit.WeeklyReportSnapshot WHERE WeekEnding = @week;", new { week })).FirstOrDefault();
            try
            {
                if (row is not null)
                    figures = WeeklyEmail.FromSnapshot(row.WeekJson, row.TableJson, row.WeeksJson, row.Weeks, row.StoredUtc,
                        WeeklyEmail.WordsFrom(row.LineText, row.NotesJson, row.WarningsJson, row.StoriesJson, row.Source));
            }
            catch (Exception ex) when (ex is System.Text.Json.JsonException or FormatException or InvalidOperationException)
            {
                /* A copy that cannot be read is not mixed with anything: the week is worked out again, and the page says why. */
                Failure(ex, "The copy kept when this week was emailed could not be read");
            }
            source = figures is not null ? SourceNote(true, send?.Status, sentOn, row?.Source)
                : (WeeklyEmail.WorkedOutUnreadable, WeeklyEmail.WorkedOutSentTip);
            if (figures is not null) { charts = row?.HasCharts != false; workbook = row?.HasWorkbook != false; }
        }
        else if (emails.Contains(week))
        {
            /* Kept as its email alone: shown as it went, and nothing is worked out beside it. */
            return _loaded = new(week, null, SourceNote(true, send?.Status, sentOn, "Email"), weeks, sendBy, keptBy, emails, asked);
        }
        else source = SourceNote(false, send?.Status, null);

        if (figures is null)
        {
            /* As the email would count it now: the weeks of the last copy kept (the job's setting then), else the
               script's own 13; and the people rows the way the emails were last sent (CountedAs: a send with
               -IncludeDisabled counts everyone), else, when no send says, as the procedure reads the dashboard's setting,
               which a scheduled send without the switch follows. The setting is in the arguments only so a change to it
               is not served from the cache; the procedure reads it itself. */
            var shown = kept.OrderByDescending(k => k.StoredUtc).Select(k => k.Weeks).FirstOrDefault(n => n is >= 1 and <= 104);
            if (shown == 0) shown = WeeklyEmail.DefaultWeeks;
            var counted = CountedAs(sends.Select(s => (s.WeekEnding, (string?)s.Status, s.GroupCount)), kept.Select(k => (k.WeekEnding, k.GroupCount)));
            var setting = (await S.Settings.StringAsync("WeeklyReportGroupCount"))?.Trim() ?? "";
            figures = await Db.ReadAsync("EXEC bi.usp_WeeklyCopilotReport @WeekEnding = @week, @Weeks = @shown, @GroupCount = @counted;",
                new { week, shown, counted, setting }, async r =>
                {
                    var meta = (await r.ReadAsync<WeeklyMeta>()).Single();
                    /* Named in the email's words now, as a send today names them, whatever the procedure calls them. */
                    var table = WeeklyEmail.Named((await r.ReadAsync<WeeklyMetric>()).OrderBy(x => x.SortOrder)).ToList();
                    var points = (await r.ReadAsync<WeeklyPoint>()).OrderBy(x => x.WeekEnding).ToList();
                    return new WeeklyFigures(meta, table, points, shown, null);
                }, timeout: 300);
        }
        return _loaded = new(week, figures, source, weeks, sendBy, keptBy, emails, asked, charts, workbook);
    }

    protected override async Task BuildAsync()
    {
        if (await LoadAsync() is not { } l) return;

        /* ---- the week: the picker, where its figures come from, the email's table and its line ---------------- */
        var picker = $"<form class=\"pager\" method=\"get\"><label>{LabelWithTip("week", "Week")} <select name=\"week\" data-autosubmit>" +
            string.Concat(l.Weeks.Select(w => $"<option value=\"{w:yyyy-MM-dd}\"{(w == l.Week ? " selected" : "")}>Week of {E(Label(w))}{E(Status(l, w) is var st && st != "Not sent" ? " (" + st.ToLowerInvariant() + ")" : "")}</option>")) +
            $"</select></label><button class=\"btn quiet\" type=\"submit\">Show</button></form>";
        if (l.Figures is not { } f)
        {
            /* Kept as its email alone: the email, as it went, in a frame that runs nothing and loads nothing. */
            var only = new StringBuilder(picker);
            only.Append($"<p class=\"sub weekly-source\" role=\"status\">{Beside(l.Source.Text, l.Source.Tip)}</p>");
            if (l.Asked is not null) only.Append($"<p class=\"notice\" role=\"status\">{E(l.Asked)}</p>");
            only.Append($"<p><a class=\"csv\" href=\"{E(FileUrl("email"))}\">Open the email on its own</a></p>");
            only.Append($"<iframe class=\"weekly-frame\" sandbox src=\"{E(FileUrl("email"))}\" title=\"{E("The email for the week of " + Label(l.Week) + ", as it went")}\"></iframe>");
            Panels.Add(new("The email, as it went", new HtmlString(only.ToString()),
                "The email for the week chosen, as it went, with its charts: kept from the copy its send left on the job server. Its workbook is laid out as it was then, " +
                "so its figures are not read back, and there are no downloads of them here. Nothing in the email runs or loads from anywhere.", "full"));
            AddWeeks(l);
            return;
        }
        var m = f.Meta;
        var sb = new StringBuilder(picker);
        /* Where the week's figures come from, in one line with its information beside it. */
        sb.Append($"<p class=\"{(f.Stored ? "sub" : "notice")} weekly-source\" role=\"status\">{Beside(l.Source.Text, l.Source.Tip)}</p>");
        if (l.Asked is not null) sb.Append($"<p class=\"notice\" role=\"status\">{E(l.Asked)}</p>");
        /* The email itself, in its order: the week, its notices, its table and the line under it. */
        sb.Append("<div class=\"weekly-mail\">");
        sb.Append($"<p class=\"sub weekly-of\">Week of {E(m.WeekLabel)}</p>");
        foreach (var warn in WeeklyEmail.WarningsOf(f)) sb.Append($"<p class=\"notice weekly-warning\" role=\"status\">{E(warn)}</p>");
        sb.Append(EmailTable(f));
        sb.Append($"<p class=\"sub weekly-line\">{E(WeeklyEmail.LineOf(f))}</p>");
        sb.Append("</div>");
        /* What the email went without, it lacks here too. */
        if (!l.Charts) sb.Append($"<p class=\"sub\" role=\"status\">{E(WeeklyEmail.NoCharts)}</p>");
        if (!l.Workbook) sb.Append($"<p class=\"sub\" role=\"status\">{E(WeeklyEmail.NoWorkbook)}</p>");
        var links = new List<string>();
        if (l.Workbook) links.Add($"<a class=\"csv\" href=\"{E(FileUrl("xlsx"))}\">Download for Excel</a> <a class=\"csv\" href=\"{E(FileUrl("csv", "of=weeks"))}\">Download CSV of the weeks</a>");
        if (l.Emails.Contains(l.Week)) links.Add($"<a class=\"csv\" href=\"{E(FileUrl("email"))}\">Open the email as it went</a>");
        if (links.Count > 0) sb.Append($"<p>{string.Join(" ", links)}</p>");
        /* A week kept when it was emailed is shown in the words it went in; any other in the email's words now. */
        var words = WeeklyEmail.WordingOf(f);
        Panels.Add(new(words.Title, new HtmlString(sb.ToString()),
            "The email for the week chosen: its table and the line under it, in its words and with its numbers. " +
            "The download for Excel has the email workbook's three sheets, Summary, Weekly and Notes, with the same cells; it has no charts, which the email's workbook draws in Excel. " +
            "As emailed: the copy kept when the week was sent, in the words it went in. Worked out from today's data: a week without a copy, which can differ from what was sent as late records arrive and people's accounts change.",
            Term: Glossary.None));

        /* ---- the two charts, as the email draws them: people on the left, interactions on the right ---------- */
        var x = f.Weeks.Select(w => w.WeekLabel).ToList();
        static double? D(long? v) => v is { } n ? n : null;
        HtmlString Combo(string title, Func<WeeklyPoint, long?> enabled, Func<WeeklyPoint, long?> active, Func<WeeklyPoint, long?> actions, IReadOnlyList<string> names) =>
            Chart.EmailCombo(x, new(names[0], f.Weeks.Select(w => D(enabled(w))).ToList(), 1), new(names[1], f.Weeks.Select(w => D(active(w))).ToList(), 2),
                new(names[2], f.Weeks.Select(w => D(actions(w))).ToList(), 3), title, words.UsersAxis, words.ActionsAxis, WeeklyEmail.WeekAxis);
        var weeksNote = $"The {f.Weeks.Count:#,0} {(f.Weeks.Count == 1 ? "week" : "weeks")} up to the week chosen, each labeled by its Saturday, as the email draws them. People given Copilot and active users on the left axis, interactions on the right; each point carries its value, the week chosen in bold.";
        if (l.Charts)
        {
            Panels.Add(new(words.ChatChartTitle, Combo(words.ChatChartTitle, w => w.ChatEnabled, w => w.ChatActive, w => w.ChatActions, words.ChatSeries),
                weeksNote + " People given Copilot without a license is blank for a week before its group was counted.", "full", Term: WeeklyEmail.ChatTerm));
            Panels.Add(new(words.M365ChartTitle, Combo(words.M365ChartTitle, w => w.M365Enabled, w => w.M365Active, w => w.M365Actions, words.M365Series),
                weeksNote + " People given Copilot with a license is the license holders for a week before the directory groups were counted.", "full", Term: WeeklyEmail.M365Term));
        }

        /* ---- the success stories the email quoted, as it quoted them ------------------------------------------- */
        if (WeeklyEmail.StoriesOf(f) is { Count: > 0 } stories)
        {
            var qs = new StringBuilder();
            /* Privacy mode names no one: each story is "a colleague's", as the email puts it for anyone not named. */
            foreach (var s in stories)
                qs.Append(PrivacyMode ? $"<blockquote class=\"weekly-story\"><p>\u201C{E(s.Quote)}\u201D</p><p class=\"who\">\u2014 a colleague</p></blockquote>"
                    : $"<blockquote class=\"weekly-story\"><p>\u201C{E(s.Quote)}\u201D</p><p class=\"who\">\u2014 {E(s.Who)}{(s.Detail.Length > 0 ? " \u00B7 " + E(s.Detail) : "")}</p></blockquote>");
            Panels.Add(new("In their words", new HtmlString(qs.ToString()), "The success stories the email quoted this week, in the words and with the names it used then; in privacy mode, with no names."));
        }

        if (l.Workbook)
        {
            /* ---- the weeks behind the charts: the workbook's Weekly sheet ------------------------------------- */
            var wt = WeeklyTable(f);
            if (Request.Query["of"] != "sends") CsvTable = wt;
            Panels.Add(new("The weeks in the charts", wt.Render(),
                "The email workbook's Weekly sheet: one row a week, oldest first, each figure with a license and without one; the last column says whether people given Copilot " +
                "with a license came from the directory group or was estimated from licenses.",
                "full", FileUrl("csv", "of=weeks")));

            /* ---- how the figures are counted: the workbook's Notes sheet --------------------------------------- */
            var notes = new StringBuilder("<dl class=\"habout\">");
            foreach (var (label, text) in WeeklyEmail.NotesOf(f)) notes.Append($"<dt>{E(label)}</dt><dd>{E(text)}</dd>");
            notes.Append("</dl>");
            Panels.Add(new("How the figures are counted", new HtmlString(notes.ToString()), "The email workbook's Notes sheet for this week, in its words."));
        }
        AddWeeks(l);
    }

    /// <summary>Previous weeks: every week offered, whether its email went, when, and where its figures come from.</summary>
    void AddWeeks(Loaded l)
    {
        /* ---- every week, and whether its email went ----------------------------------------------------------- */
        var pg = new Paging(Request, WeekSorts, "week");
        IEnumerable<DateTime> listed = l.Weeks;
        if (pg.Search is { } q)
            listed = listed.Where(w => Label(w).Contains(q, StringComparison.OrdinalIgnoreCase) || w.ToString("yyyy-MM-dd", Inv).Contains(q, StringComparison.OrdinalIgnoreCase)
                                       || Status(l, w).Contains(q, StringComparison.OrdinalIgnoreCase) || Figures(l, w).Contains(q, StringComparison.OrdinalIgnoreCase));
        var ordered = (pg.SortKey switch
        {
            "status" => listed.OrderBy(w => Status(l, w)).ThenByDescending(w => w),
            "figures" => listed.OrderBy(w => Figures(l, w)).ThenByDescending(w => w),
            _ => listed.OrderByDescending(w => w),
        }).ToList();
        if (pg.Reversed) ordered.Reverse();
        pg.Total = ordered.Count;
        var st = new Table
        {
            Zone = Zone,
            Headers = ["Week of", "Week ending", "Email", "When (UTC)", "Tries", "Figures"],
            Numeric = new HashSet<int> { 4 },
            EmptyText = "No week matches the search.",
            Server = new(pg, Request, ["week", "week", "status", null, null, "figures"], new HashSet<int> { 0, 1 }),
        };
        foreach (var w in pg.ForExport ? ordered : ordered.Skip((pg.Page - 1) * Paging.PageSize).Take(Paging.PageSize))
        {
            l.Sends.TryGetValue(w, out var sr);
            st.Rows.Add([new Link("Week of " + Label(w), Request.Path + "?week=" + w.ToString("yyyy-MM-dd", Inv) + TenantQuery), w, Status(l, w),
                         sr is null ? null : sr.SentUtc ?? sr.LastTryUtc, sr?.Attempts, Figures(l, w)]);
        }
        if (Request.Query["of"] == "sends") CsvTable = st;
        Panels.Add(new("Previous weeks", new HtmlString(pg.Controls(Request, WeekSortLabels, "Search the weeks").Value + st.Render().Value),
            "Every week the report covers, newest first, each opening that week above. Email: Sent when the weekly email went, Failed when every try so far failed, Not sent when none was made " +
            "(a test send to other addresses and a preview are not recorded). When: the send, or the last try of one that failed, in the dashboard's time zone. Tries: how many times the job tried. " +
            "Figures: As emailed when the report kept a copy of what it sent; Worked out again when the week is worked out from today's data.",
            "full", FileUrl("csv", "of=sends")));
    }

    static readonly Dictionary<string, string> WeekSorts = new() { ["week"] = "week", ["status"] = "status", ["figures"] = "figures" };
    static readonly Dictionary<string, string> WeekSortLabels = new() { ["week"] = "Newest week first", ["status"] = "Email", ["figures"] = "Figures" };

    static string Status(Loaded l, DateTime w) =>
        l.Sends.TryGetValue(w, out var s) ? (string.Equals(s.Status, "Sent", StringComparison.OrdinalIgnoreCase) ? "Sent" : string.Equals(s.Status, "Failed", StringComparison.OrdinalIgnoreCase) ? "Failed" : s.Status) : "Not sent";

    static string Figures(Loaded l, DateTime w) => l.Kept.ContainsKey(w) || l.Emails.Contains(w) ? "As emailed" : "Worked out again";

    /// <summary>The address of one of the page's files for the week shown.</summary>
    string FileUrl(string handler, string? extra = null) =>
        Request.Path + "?handler=" + handler + (_loaded is { } l ? "&week=" + l.Week.ToString("yyyy-MM-dd", Inv) : "") + (extra is null ? "" : "&" + extra) + TenantQuery;

    /// <summary>
    /// The email's table: an empty corner, the week over its two columns, with a license and without one, and a row for
    /// each figure with the email's numbers (Format-Count), in the words the week went in. The information beside each
    /// heading is the Notes sheet's, and each row and column carries its glossary term. Pure, for the tests.
    /// </summary>
    public static string EmailTable(WeeklyFigures f)
    {
        var words = WeeklyEmail.WordingOf(f);
        var notes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (label, text) in WeeklyEmail.NotesOf(f)) notes.TryAdd(label, text);
        /* The heading, its icon with the Notes sheet's text (else the term's meaning), and the term it is. */
        string Head(string label, string noteKey, string termKey)
        {
            var term = Glossary.For(termKey, label);
            var tip = notes.TryGetValue(noteKey, out var t) ? t : term?.Short;
            return $"<span class=\"lt\">{((HtmlString)InfoTip.After(label, tip, null, term?.Key)).Value}</span>";
        }
        var sb = new StringBuilder("<div class=\"table-wrap\"><table class=\"weekly-email\"><thead>");
        sb.Append($"<tr><th scope=\"col\" rowspan=\"2\" aria-label=\"Figure\">{InfoTip.Column("The four figures the email reports for the week, for each kind of use.", "the figures")}</th>" +
                  $"<th scope=\"colgroup\" colspan=\"2\" class=\"num\">{Head("Week of " + f.Meta.WeekLabel, "Week", "week")}</th></tr>");
        sb.Append($"<tr><th scope=\"col\" class=\"num\">{Head(words.M365, words.M365, WeeklyEmail.M365Term)}</th><th scope=\"col\" class=\"num\">{Head(words.Chat, words.Chat, WeeklyEmail.ChatTerm)}</th></tr></thead><tbody>");
        foreach (var r in f.Table.OrderBy(r => r.SortOrder))
        {
            var i = Math.Clamp(r.SortOrder, 1, 4) - 1;
            sb.Append($"<tr><th scope=\"row\">{Head(r.Metric, words.NoteLabels[i], WeeklyEmail.RowTerms[i])}</th><td class=\"num\">{E(WeeklyEmail.Count(r.WeekM365))}</td><td class=\"num\">{E(WeeklyEmail.Count(r.WeekChat))}</td></tr>");
        }
        sb.Append("</tbody></table></div>");
        return sb.ToString();
    }

    /// <summary>The Weekly sheet's headings and the glossary term each figure's column is: a row's term, with or without a license.</summary>
    static Dictionary<string, string> WeeklyTerms(WeeklyEmail.Wording words)
    {
        var terms = new Dictionary<string, string>();
        for (var c = 3; c <= 10; c++) terms[words.WeeklyHeaders[c]] = WeeklyEmail.RowTerms[(c - 3) % 4];
        terms[words.WeeklyHeaders[11]] = WeeklyEmail.RowTerms[0];
        return terms;
    }

    /// <summary>The Weekly sheet as a table: the workbook's columns and values, oldest week first.</summary>
    static Table WeeklyTable(WeeklyFigures f)
    {
        var words = WeeklyEmail.WordingOf(f);
        var t = new Table { Headers = words.WeeklyHeaders, Terms = WeeklyTerms(words), Numeric = new HashSet<int>(Enumerable.Range(3, 8)), Sortable = false, EmptyText = "No weeks to show." };
        foreach (var w in f.Weeks)
            t.Rows.Add([w.WeekLabel, w.WeekStart, w.WeekEnding, w.M365Enabled, w.M365Active, w.M365Actions, w.M365Signals,
                        w.ChatEnabled, w.ChatActive, w.ChatActions, w.ChatSignals, WeeklyEmail.EnabledFrom(w)]);
        return t;
    }

    /// <summary>
    /// The week as a workbook for Excel: the email workbook's Summary, Weekly and Notes sheets, with its columns, headers
    /// and formats, and no charts. Written by the dashboard itself (<see cref="Xlsx"/>), and in the audit log as an export.
    /// </summary>
    public async Task<IActionResult> OnGetXlsxAsync()
    {
        if (!await PrepareAsync()) return Page();
        /* None for a week kept as its email alone, or whose email went without its workbook. */
        if (await LoadAsync() is not { Figures: { } f, Workbook: true } l) return NotFound();
        var bytes = Workbook(f, DateTime.UtcNow);
        await S.Audit.WriteAsync(Viewer, "Export", Request.Path, Ctx.ScopeLabel, $"xlsx week={l.Week:yyyy-MM-dd} {(f.Stored ? "as emailed" : "worked out again")}");
        return File(bytes, Xlsx.ContentType, $"Copilot weekly report {l.Week:yyyy-MM-dd}.xlsx");
    }

    /// <summary>
    /// A week's email itself, as it went (audit.WeeklyReportEmail), for the frame on the page or on its own: served under
    /// <see cref="WeeklyEmail.EmailPolicy"/>, so nothing in it runs or loads, and only this site may frame it. In privacy
    /// mode its stories name no one (<see cref="WeeklyEmail.WithoutNames"/>). In the audit log as a view.
    /// </summary>
    public async Task<IActionResult> OnGetEmailAsync()
    {
        if (!await PrepareAsync()) return Page();
        if (!DateTime.TryParseExact(Request.Query["week"].FirstOrDefault(), "yyyy-MM-dd", Inv, DateTimeStyles.None, out var week)) return NotFound();
        string? html = null;
        using (QueryCache.Off())
        {
            if ((await Db.QueryAsync<int?>("SELECT OBJECT_ID(N'audit.WeeklyReportEmail', N'U');")).Single() is not null)
                html = (await Db.QueryAsync<string>("SELECT EmailHtml FROM audit.WeeklyReportEmail WHERE WeekEnding = @week;", new { week })).FirstOrDefault();
        }
        if (html is null) return NotFound();
        if (PrivacyMode) html = WeeklyEmail.WithoutNames(html);
        await S.Audit.WriteAsync(Viewer, "View", Request.Path, Ctx.ScopeLabel, $"email week={week:yyyy-MM-dd}");
        Response.Headers.ContentSecurityPolicy = WeeklyEmail.EmailPolicy;
        Response.Headers.XFrameOptions = "SAMEORIGIN";
        return Content(html, "text/html; charset=utf-8");
    }

    /// <summary>The workbook's bytes, with the email workbook's cells, in the words the week went in. Pure, for the tests.</summary>
    public static byte[] Workbook(WeeklyFigures f, DateTime createdUtc)
    {
        var m = f.Meta;
        var words = WeeklyEmail.WordingOf(f);
        /* Summary: the table, as in the email, and its line. */
        var summary = new XlsxSheet("Summary") { GridLines = false };
        summary.Widths[1] = 2; summary.Widths[2] = 30; summary.Widths[3] = 34; summary.Widths[4] = 34;
        summary.Set(2, 2, words.Title, XlsxStyle.Title);
        summary.Set(3, 2, $"Week of {m.WeekLabel}", XlsxStyle.Muted);
        summary.Set(5, 2, null, XlsxStyle.HeadDark).Set(6, 2, null, XlsxStyle.HeadDark);
        summary.Set(5, 3, $"Week of {m.WeekLabel}", XlsxStyle.HeadDark).Set(5, 4, null, XlsxStyle.HeadDark);
        summary.Set(6, 3, words.M365, XlsxStyle.SubHead).Set(6, 4, words.Chat, XlsxStyle.SubHead);
        summary.Merges.Add("C5:D5"); summary.Merges.Add("B5:B6");
        var row = 7;
        foreach (var r in f.Table.OrderBy(r => r.SortOrder))
        {
            var band = (row - 7) % 2 == 0 ? XlsxStyle.RowA : XlsxStyle.RowB;
            summary.Set(row, 2, r.Metric, XlsxStyle.Label);
            summary.Set(row, 3, r.WeekM365, band).Set(row, 4, r.WeekChat, band);
            row++;
        }
        for (var rr = 5; rr <= Math.Max(10, row - 1); rr++) summary.Heights[rr] = 24;
        var line = WeeklyEmail.LineOf(f) + " The Notes sheet says how each figure is counted.";
        summary.Set(12, 2, line, XlsxStyle.MutedWrap).Set(12, 3, null, XlsxStyle.MutedWrap).Set(12, 4, null, XlsxStyle.MutedWrap);
        summary.Merges.Add("B12:D12");
        summary.Heights[12] = 30;

        /* Weekly: one row a week. */
        var weekly = new XlsxSheet("Weekly") { Freeze = (2, 2) };
        for (var c = 0; c < words.WeeklyHeaders.Count; c++) weekly.Set(1, c + 1, words.WeeklyHeaders[c], XlsxStyle.Header);
        weekly.Heights[1] = 32;
        weekly.Widths[1] = 14; weekly.Widths[2] = 12; weekly.Widths[3] = 12;
        for (var c = 4; c <= 11; c++) weekly.Widths[c] = 17;
        weekly.Widths[12] = 22;
        var wr = 2;
        foreach (var w in f.Weeks)
        {
            weekly.Set(wr, 1, w.WeekLabel).Set(wr, 2, w.WeekStart, XlsxStyle.Date).Set(wr, 3, w.WeekEnding, XlsxStyle.Date);
            long?[] values = [w.M365Enabled, w.M365Active, w.M365Actions, w.M365Signals, w.ChatEnabled, w.ChatActive, w.ChatActions, w.ChatSignals];
            for (var c = 0; c < values.Length; c++) weekly.Set(wr, c + 4, values[c], XlsxStyle.Count);
            weekly.Set(wr, 12, WeeklyEmail.EnabledFrom(w));
            wr++;
        }

        /* Notes: how the figures are counted, then this week's notes. */
        var notes = new XlsxSheet("Notes");
        notes.Widths[1] = 18; notes.Widths[2] = 110;
        notes.Set(1, 1, "How the figures are counted", XlsxStyle.Bold);
        var nr = 3;
        foreach (var (label, text) in WeeklyEmail.NotesOf(f)) notes.Set(nr, 1, label, XlsxStyle.BoldWrap).Set(nr++, 2, text, XlsxStyle.Wrap);
        return Xlsx.Write([summary, weekly, notes], $"{words.Title}: week of {m.WeekLabel}", createdUtc);
    }
}
