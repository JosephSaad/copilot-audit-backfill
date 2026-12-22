using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CopilotInsights.Data;

/// <summary>The week a weekly report is for: bi.usp_WeeklyCopilotReport's first result set.</summary>
public sealed class WeeklyMeta
{
    public DateTime WeekStart { get; set; }
    public DateTime WeekEnding { get; set; }
    public string WeekLabel { get; set; } = "";
    public DateTime? DataThrough { get; set; }
    public bool DataComplete { get; set; }
    public DateTime? GroupsCounted { get; set; }
    public string? GroupCount { get; set; }
    public string? M365Group { get; set; }
    public bool? M365Estimated { get; set; }
    public DateTime? GroupsFirstCounted { get; set; }
    public string? ChatGroup { get; set; }
    public string? ReportingTimeZone { get; set; }
    public long? M365OutsideGroup { get; set; }
    public long? ChatOutsideGroup { get; set; }
}

/// <summary>One row of the weekly report's table: its second result set.</summary>
public sealed class WeeklyMetric
{
    public int SortOrder { get; set; }
    public string Metric { get; set; } = "";
    public long? WeekM365 { get; set; }
    public long? WeekChat { get; set; }
}

/// <summary>One week of the charts and the Weekly sheet: its third result set.</summary>
public sealed class WeeklyPoint
{
    public DateTime WeekStart { get; set; }
    public DateTime WeekEnding { get; set; }
    public string WeekLabel { get; set; } = "";
    public string? WeekRange { get; set; }
    public long? M365Enabled { get; set; }
    public long? M365Active { get; set; }
    public long? M365Actions { get; set; }
    public long? M365Signals { get; set; }
    public long? ChatEnabled { get; set; }
    public long? ChatActive { get; set; }
    public long? ChatActions { get; set; }
    public long? ChatSignals { get; set; }
    public bool M365Estimated { get; set; }
}

/// <summary>A success story as the email quoted it: its words, who said it, and the detail after them (app, use, minutes saved).</summary>
public sealed record WeeklyStory(string Quote, string Who, string Detail);

/// <summary>
/// What the email said in words when it was sent, kept with its figures (audit.WeeklyReportSnapshot's LineText,
/// NotesJson, WarningsJson, StoriesJson and Source): each null when the copy does not have it, and the page then writes
/// it from the figures, as the email did. Stories null: not known.
/// </summary>
public sealed record WeeklyWords(string? Line, IReadOnlyList<(string Label, string Text)>? Notes, IReadOnlyList<string>? Warnings,
                                 IReadOnlyList<WeeklyStory>? Stories, string? Source);

/// <summary>
/// One week of the weekly report, from one source only: the copy stored when it was emailed
/// (audit.WeeklyReportSnapshot, <paramref name="StoredUtc"/> set, with the email's words in <paramref name="Words"/>), or
/// worked out again from today's data by the procedure the email runs (<paramref name="StoredUtc"/> null). The two are
/// never mixed.
/// </summary>
public sealed record WeeklyFigures(WeeklyMeta Meta, IReadOnlyList<WeeklyMetric> Table, IReadOnlyList<WeeklyPoint> Weeks, int WeeksShown, DateTime? StoredUtc,
                                   WeeklyWords? Words = null)
{
    public bool Stored => StoredUtc is not null;
}

/// <summary>
/// The weekly Copilot email's words and sheets, for the dashboard's Weekly report: the same table, the same line under it,
/// the same notes and the same workbook columns as tools\Send-CopilotWeeklyReport.ps1 writes (New-ReportHtml,
/// Get-ReportLine, Get-ReportNote, New-ReportWorkbook). A change to the email's wording is made in both; a test holds them
/// together. Pure, for the tests.
/// </summary>
public static class WeeklyEmail
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>The weeks in the charts when no send has said otherwise: the script's own default (Weeks = 13).</summary>
    public const int DefaultWeeks = 13;

    public const string Title = "Copilot Chat and M365 Copilot: Adoption and Security";
    public const string M365 = "M365 Copilot", Chat = "Copilot Chat";
    public const string ChatChartTitle = "Copilot Chat Enabled vs. Active vs. Actions Taken";
    public const string M365ChartTitle = "M365 Copilot Users Enabled vs. Active vs. Actions Taken";
    public const string WeekAxis = "Week of (Saturday)", UsersAxis = "Users", ActionsAxis = "Actions taken";

    /// <summary>The line said above a week shown from today's data that was emailed before the report kept a copy of what it sent.</summary>
    public const string WorkedOutSent = "Worked out from today's data, so it may differ from the email sent for this week.";

    /// <summary>The information beside <see cref="WorkedOutSent"/>.</summary>
    public const string WorkedOutSentTip = "This week was emailed before the report kept a copy of what it sent, so the page works the week out again, " +
        "and records that arrived late or accounts that changed since can move its figures. Send-CopilotWeeklyReport.ps1 -ImportKept, run on the job server, " +
        "keeps the copy from the workbook and the email the send left in its reports folder, and the week is then shown as it was emailed.";

    /// <summary>The same for a week that was never emailed (not sent, or every try failed).</summary>
    public const string WorkedOutNotSent = "Worked out from today's data: this week was not emailed.";

    /// <summary>The information beside <see cref="WorkedOutNotSent"/>.</summary>
    public const string WorkedOutNotSentTip = "No send of this week is recorded, so these are the figures, line and notes the email would have if it went today.";

    /// <summary>The line said above a week whose kept copy could not be read: it is worked out again instead.</summary>
    public const string WorkedOutUnreadable = "Worked out from today's data, so it may differ from the email: the copy kept when this week was emailed could not be read.";

    /// <summary>The information beside a week shown from its kept copy.</summary>
    public const string KeptTip = "The figures, the line, the notices and the notes the report kept when it sent this week, shown as the email showed them, whatever has changed in the data since.";

    /// <summary>The same, for a copy taken afterwards from the workbook the send kept (Source Workbook).</summary>
    public const string KeptFromWorkbookTip = "The figures, the line and the notes of the workbook this week's send kept, taken into the report afterwards " +
        "(Send-CopilotWeeklyReport.ps1 -ImportKept), shown as the email showed them, whatever has changed in the data since.";

    /// <summary>The same, for a week kept as its email alone (audit.WeeklyReportEmail): shown as it went, in a frame.</summary>
    public const string KeptEmailTip = "The email itself, as the scheduled send sent it this week, taken afterwards from the files that send left on the job " +
        "server or from the email saved from a mailbox (Send-CopilotWeeklyReport.ps1 -ImportKept). Its figures are not read back " +
        "from it: the email is shown as it is, and there is no download of its figures here.";

    /// <summary>Said where a kept email went without its charts (they could not be drawn), which the page leaves out too.</summary>
    public const string NoCharts = "This email went without its charts, which could not be drawn when it was sent, so they are not shown here either.";

    /// <summary>Said where a kept email went without its workbook, which the page leaves out too.</summary>
    public const string NoWorkbook = "This email went without its workbook, which could not be written when it was sent, so its weeks, notes and download are not shown here either.";

    /// <summary>
    /// The policy a kept email is served under, in a frame of the page or on its own: nothing runs, nothing loads from
    /// anywhere (its images are in it as data: addresses), no form, no link out of the frame, and only this site may
    /// frame it.
    /// </summary>
    public const string EmailPolicy = "default-src 'none'; img-src data:; style-src 'unsafe-inline'; frame-ancestors 'self'; base-uri 'none'; form-action 'none'; sandbox";

    /// <summary>
    /// A kept email with no one named, for privacy mode: each story's attribution (the line under its quote, after the
    /// em dash) reads "a colleague", as the email writes it for anyone who did not agree to be named. Pure, for the tests.
    /// </summary>
    public static string WithoutNames(string html) => Regex.Replace(html,
        "(<div style=\"[^\"]*font-size:12px;[^\"]*padding:4px 0 0 0;[^\"]*\">)\u2014 [^<]*(</div></div>)", "$1\u2014 a colleague$2");

    /// <summary>
    /// The week the script reports when none is named: the Friday before yesterday's date in the reporting time zone,
    /// or yesterday when it is a Friday ($nowLocal.Date.AddDays(-1), back to a Friday).
    /// </summary>
    public static DateTime ScriptWeek(DateTime todayLocal)
    {
        var week = todayLocal.Date.AddDays(-1);
        while (week.DayOfWeek != DayOfWeek.Friday) week = week.AddDays(-1);
        return week;
    }

    /// <summary>A count as the email writes it: 1,234, or an en dash for none (Format-Count).</summary>
    public static string Count(long? v) => v is null ? "\u2013" : v.Value.ToString("#,##0", Inv);

    static string Day(DateTime d) => d.ToString("M/d/yyyy", Inv);

    /// <summary>Whether Users Enabled and Active Users count everyone, disabled accounts included (Test-GroupCountAll).</summary>
    public static bool CountsAll(WeeklyMeta m) => string.Equals(m.GroupCount?.Trim(), "All", StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether this week's M365 Copilot Users Enabled is the license holders (Test-M365Estimated).</summary>
    public static bool Estimated(WeeklyMeta m) => m.M365Estimated == true;

    /// <summary>The note above the table when the data had not reached the Monday after the week ($warnings).</summary>
    public static string? Warning(WeeklyMeta m) =>
        m.DataComplete ? null : $"The data reaches {(m.DataThrough is { } d ? Day(d) : "")} so far, so the last days of the week may be low.";

    /// <summary>The one line under the table (Get-ReportLine).</summary>
    public static string Line(WeeklyMeta m, IReadOnlyList<WeeklyMetric> table)
    {
        var line = CountsAll(m) ? "Users include disabled accounts and people who have left." : "Users leave out disabled accounts.";
        line += " Actions and alerts count all use in the week.";
        var first = table.OrderBy(r => r.SortOrder).FirstOrDefault();
        var noM365 = first?.WeekM365 is null;
        var noChat = first?.WeekChat is null;
        if (Estimated(m)) line += $" M365 Copilot users enabled is an estimate this week{(noChat ? ", and Copilot Chat's was not counted" : "")}.";
        else if (noM365 && noChat) line += " Users enabled was not counted this week.";
        else if (noM365 || noChat) line += $" {(noChat ? "Copilot Chat" : "M365 Copilot")} users enabled was not counted this week.";
        return line;
    }

    /// <summary>What is estimated or not counted this week, and who is active but not in their column's group (Get-ReportNote).</summary>
    public static IReadOnlyList<string> WeekNotes(WeeklyMeta m, IReadOnlyList<WeeklyPoint> weeks)
    {
        var notes = new List<string>();
        var est = weeks.Count(w => w.M365Estimated);
        if (est > 0)
        {
            var since = m.GroupsFirstCounted is { } f ? $" (the AD groups were first counted on {Day(f)})" : "";
            notes.Add($"M365 Copilot Users Enabled is estimated for {est} of the weeks shown{since}, from the people holding a Microsoft 365 Copilot license on each week's last day. Copilot Chat Users Enabled has no such history and is blank for those weeks.");
        }
        if (m.GroupsCounted is null && !Estimated(m))
            notes.Add("Users Enabled was not counted this week: the nightly AD load counts the two groups named on the dashboard (Admin > Directory quality) or in copilot-audit.settings.psd1, from the night they are set.");
        foreach (var (n, group, column, isM365) in new[] { (m.M365OutsideGroup, "the Copilot license group", M365, true), (m.ChatOutsideGroup, "the Copilot Chat group", Chat, false) })
        {
            if (n is not > 0) continue;
            if (isM365 && Estimated(m)) continue;
            var one = n == 1;
            notes.Add($"{Count(n)} {(one ? "person" : "people")} in {column}'s Active Users {(one ? "was" : "were")} not found among the members of {group}, so {(one ? "is" : "are")} not in its Users Enabled.");
        }
        return notes;
    }

    /// <summary>The workbook's Notes sheet, row by row: what each figure counts, then this week's notes (Get-ReportNoteRow).</summary>
    public static IReadOnlyList<(string Label, string Text)> Notes(WeeklyMeta m, IReadOnlyList<WeeklyPoint> weeks)
    {
        var all = CountsAll(m);
        var groupsDay = m.GroupsCounted is { } g ? "counted on " + Day(g) : "not counted this week";
        var members = all ? "Every member, disabled accounts included," : "The members whose AD account is enabled";
        var who = all
            ? "This report counts everyone: Users Enabled every member of the groups, and Active Users everyone who used Copilot, including accounts since disabled and people who have left (the dashboard setting, or -IncludeDisabled). Actions taken and Security Alerts count all use."
            : "Users Enabled and Active Users count only accounts enabled today: accounts since disabled and people who have left are not among them. Actions taken and Security Alerts count all use, theirs included. To count everyone, set the dashboard (Admin > Alerts and digests) or run with -IncludeDisabled.";
        var active = all ? "Everyone who used Copilot in the week" : "People whose AD account is enabled today who used Copilot in the week";
        var m365Group = string.IsNullOrWhiteSpace(m.M365Group) ? "CopilotLicenseGroup" : m.M365Group.Trim();
        var chatGroup = string.IsNullOrWhiteSpace(m.ChatGroup) ? "CopilotChatGroup" : m.ChatGroup.Trim();
        var through = m.DataThrough is { } d ? Day(d) : "";
        var rows = new List<(string, string)>
        {
            ("Week", $"Saturday 00:00 to Friday 23:59:59.9999 in the reporting time zone ({m.ReportingTimeZone}): the weeks the dashboard and Power BI model use."),
            ("M365 Copilot", "Use made with a Microsoft 365 Copilot license at the time of use."),
            ("Copilot Chat", "Use made without a Copilot license (including use the license history could not place)."),
            ("Who is counted", who),
            ("Users Enabled", $"{members} of each column's AD group (M365 Copilot: {m365Group}; Copilot Chat: {chatGroup}; named on the dashboard, Admin > Directory quality, or in copilot-audit.settings.psd1), nested groups included, as the nightly AD load counted them on the last day it ran in the week ({groupsDay}). Blank for a week before the groups were counted."),
            ("Active Users", $"{active}, with a license (M365 Copilot) or without one (Copilot Chat). Someone licensed part-way through a week can be in both."),
            ("Actions taken", "Interactions: one for each Copilot audit record, a prompt and its answer. Not sessions."),
            ("Security Alerts", "One per flag: jailbreak attempts, plus prompt injections in content Copilot read, plus resources a Purview policy blocked (an outcome other than None). An interaction with two flags counts two; a resource that only failed to load is not counted."),
            ("Data through", $"{through}. Data is complete when it reaches the Monday after the week: {(m.DataComplete ? "True" : "False")}."),
            ("Source", "bi.usp_WeeklyCopilotReport in the Copilot database."),
        };
        rows.AddRange(WeekNotes(m, weeks).Select(n => ("This week", n)));
        return rows;
    }

    /// <summary>The Weekly sheet's headers, as the workbook writes them.</summary>
    public static readonly IReadOnlyList<string> WeeklyHeaders =
    [
        "Week of", "Week start", "Week ending",
        "M365 Copilot users enabled", "M365 Copilot active users", "M365 Copilot actions taken", "M365 Copilot security alerts",
        "Copilot Chat users enabled", "Copilot Chat active users", "Copilot Chat actions taken", "Copilot Chat security alerts",
        "M365 Copilot users enabled from",
    ];

    /// <summary>Where a week's M365 Copilot users enabled comes from, as the Weekly sheet's last column says.</summary>
    public static string? EnabledFrom(WeeklyPoint w) => w.M365Enabled is null ? null : w.M365Estimated ? "Estimated from licenses" : "AD group";

    /* ---- The email's words for a week: kept with its copy, else written from its figures as the email writes them -- */

    /// <summary>The line under the table: as the email said it, else <see cref="Line"/>.</summary>
    public static string LineOf(WeeklyFigures f) => f.Words?.Line is { Length: > 0 } l ? l : Line(f.Meta, f.Table);

    /// <summary>The Notes sheet's rows: as the email's workbook had them, else <see cref="Notes"/>.</summary>
    public static IReadOnlyList<(string Label, string Text)> NotesOf(WeeklyFigures f) => f.Words?.Notes ?? Notes(f.Meta, f.Weeks);

    /// <summary>The notices above the table: as the email had them, else <see cref="Warning"/>'s.</summary>
    public static IReadOnlyList<string> WarningsOf(WeeklyFigures f) => f.Words?.Warnings ?? (Warning(f.Meta) is { } w ? [w] : []);

    /// <summary>The success stories the email quoted (In their words): as kept; none for a week worked out again, or when not known.</summary>
    public static IReadOnlyList<WeeklyStory> StoriesOf(WeeklyFigures f) => f.Words?.Stories ?? [];

    /// <summary>A round axis top at or above a value, as the email's Get-NiceMax: 1, 2, 2.5, 5 or 10 times a power of ten; 10 for none.</summary>
    public static double NiceMax(double value)
    {
        if (value <= 0) return 10;
        var p = Math.Pow(10, Math.Floor(Math.Log10(value)));
        foreach (var m in new[] { 1, 2, 2.5, 5, 10 }) if (m * p >= value) return m * p;
        return 10 * p;
    }

    /// <summary>
    /// The email chart's two axes (New-WeeklyChartPng): the users axis's top is the round value at or above 1.12 times the
    /// larger of the two lines' highest, the actions axis's at or above 1.55 times the area's highest, each in five steps.
    /// </summary>
    public static (double Top, double Step, double Top2, double Step2) Scale(IEnumerable<double?> enabled, IEnumerable<double?> active, IEnumerable<double?> actions)
    {
        static double Max(IEnumerable<double?> v) => v.Where(x => x.HasValue).Select(x => x!.Value).DefaultIfEmpty(0).Max();
        var top = NiceMax(Math.Max(Max(enabled), Max(active)) * 1.12);
        var top2 = NiceMax(Max(actions) * 1.55);
        return (top, top / 5, top2, top2 / 5);
    }

    /* ---- The copy stored when the week was emailed ---------------------------------------------------------------- */

    /// <summary>
    /// The figures stored when the week was emailed (audit.WeeklyReportSnapshot), read back into the result sets'
    /// shapes. Each JSON array holds objects named by the result set's columns, as Send-CopilotWeeklyReport.ps1 writes
    /// them (ConvertTo-ReportJson). Throws on a copy that is not a week.
    /// </summary>
    public static WeeklyFigures FromSnapshot(string weekJson, string tableJson, string weeksJson, int weeksShown, DateTime storedUtc, WeeklyWords? words = null)
    {
        using var w = JsonDocument.Parse(weekJson);
        using var t = JsonDocument.Parse(tableJson);
        using var k = JsonDocument.Parse(weeksJson);
        var first = w.RootElement.ValueKind == JsonValueKind.Array ? w.RootElement.EnumerateArray().FirstOrDefault() : w.RootElement;
        if (first.ValueKind != JsonValueKind.Object) throw new FormatException("The stored week has no row.");
        var meta = new WeeklyMeta
        {
            WeekStart = Date(first, "WeekStart") ?? throw new FormatException("The stored week has no WeekStart."),
            WeekEnding = Date(first, "WeekEnding") ?? throw new FormatException("The stored week has no WeekEnding."),
            WeekLabel = Text(first, "WeekLabel") ?? "",
            DataThrough = Date(first, "DataThrough"),
            DataComplete = Bool(first, "DataComplete") ?? false,
            GroupsCounted = Date(first, "GroupsCounted"),
            GroupCount = Text(first, "GroupCount"),
            M365Group = Text(first, "M365Group"),
            M365Estimated = Bool(first, "M365Estimated"),
            GroupsFirstCounted = Date(first, "GroupsFirstCounted"),
            ChatGroup = Text(first, "ChatGroup"),
            ReportingTimeZone = Text(first, "ReportingTimeZone"),
            M365OutsideGroup = Long(first, "M365OutsideGroup"),
            ChatOutsideGroup = Long(first, "ChatOutsideGroup"),
        };
        var table = t.RootElement.EnumerateArray().Select(r => new WeeklyMetric
        {
            SortOrder = (int)(Long(r, "SortOrder") ?? 0),
            Metric = Text(r, "Metric") ?? "",
            WeekM365 = Long(r, "WeekM365"),
            WeekChat = Long(r, "WeekChat"),
        }).OrderBy(r => r.SortOrder).ToList();
        var weeks = k.RootElement.EnumerateArray().Select(r => new WeeklyPoint
        {
            WeekStart = Date(r, "WeekStart") ?? default,
            WeekEnding = Date(r, "WeekEnding") ?? default,
            WeekLabel = Text(r, "WeekLabel") ?? "",
            WeekRange = Text(r, "WeekRange"),
            M365Enabled = Long(r, "M365Enabled"), M365Active = Long(r, "M365Active"), M365Actions = Long(r, "M365Actions"), M365Signals = Long(r, "M365Signals"),
            ChatEnabled = Long(r, "ChatEnabled"), ChatActive = Long(r, "ChatActive"), ChatActions = Long(r, "ChatActions"), ChatSignals = Long(r, "ChatSignals"),
            M365Estimated = Bool(r, "M365Estimated") ?? false,
        }).OrderBy(r => r.WeekEnding).ToList();
        return new(meta, table, weeks, weeksShown, storedUtc, words);
    }

    /// <summary>
    /// The email's words kept with a copy (LineText, NotesJson, WarningsJson, StoriesJson, Source), as
    /// Send-CopilotWeeklyReport.ps1 writes them (Save-ReportSnapshot); null when the copy has none of them. Throws on JSON
    /// that is not what the script writes.
    /// </summary>
    public static WeeklyWords? WordsFrom(string? line, string? notesJson, string? warningsJson, string? storiesJson, string? source)
    {
        if (line is null && notesJson is null && warningsJson is null && storiesJson is null && source is null) return null;
        List<(string, string)>? notes = null;
        if (notesJson is not null)
        {
            using var d = JsonDocument.Parse(notesJson);
            notes = [.. d.RootElement.EnumerateArray().Select(n => (Text(n, "Label") ?? "", Text(n, "Text") ?? ""))];
        }
        List<string>? warnings = null;
        if (warningsJson is not null)
        {
            using var d = JsonDocument.Parse(warningsJson);
            warnings = [.. d.RootElement.EnumerateArray().Where(w => w.ValueKind == JsonValueKind.String).Select(w => w.GetString()!)];
        }
        List<WeeklyStory>? stories = null;
        if (storiesJson is not null)
        {
            using var d = JsonDocument.Parse(storiesJson);
            stories = [.. d.RootElement.EnumerateArray().Select(s => new WeeklyStory(Text(s, "Quote") ?? "", Text(s, "Who") ?? "", Text(s, "Detail") ?? ""))];
        }
        return new(line, notes, warnings, stories, source);
    }

    static JsonElement? Get(JsonElement o, string name)
    {
        foreach (var p in o.EnumerateObject())
            if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) return p.Value.ValueKind == JsonValueKind.Null ? null : p.Value;
        return null;
    }

    static string? Text(JsonElement o, string name) => Get(o, name) is { } v ? v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText() : null;

    static long? Long(JsonElement o, string name) => Get(o, name) is { } v
        ? v.ValueKind == JsonValueKind.Number ? (v.TryGetInt64(out var n) ? n : (long)v.GetDouble())
        : v.ValueKind == JsonValueKind.String && long.TryParse(v.GetString(), NumberStyles.Integer, Inv, out var s) ? s : null
        : null;

    static bool? Bool(JsonElement o, string name) => Get(o, name) is { } v
        ? v.ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, JsonValueKind.Number => v.GetDouble() != 0, JsonValueKind.String => v.GetString() is "1" or "true" or "True", _ => null }
        : null;

    static DateTime? Date(JsonElement o, string name) =>
        Text(o, name) is { Length: >= 10 } s && DateTime.TryParse(s, Inv, DateTimeStyles.AssumeLocal | DateTimeStyles.AllowWhiteSpaces, out var d) ? d.Date : null;
}
