using CopilotInsights.Infrastructure;

namespace CopilotInsights.Data;

/// <summary>One business win as the nightly read keeps it (dash.BusinessWin), with its agent's name where the inventory has the agent.</summary>
public sealed record BusinessWin(
    int ItemId, string Title, string? UseCase, string? Team, string? AgentIdText, string? CopilotApp, string? Outcome, string? ValueType,
    decimal? Amount, string? UnitText, string? Unit, DateTime? AchievedDate, string? ListStatus, string Status, string? ValidatedBy,
    DateTime? ValidatedDate, string? Evidence, string? MetricRefs, string? SubmittedBy, string? InventoryAgentId, int? AgentKey, string? AgentName);

/// <summary>One load of the business wins list (dash.BusinessWinLoad).</summary>
public sealed record BusinessWinLoad(
    int LoadId, DateTime LoadedUtc, string Source, string? LoadedBy, string? FileName, int RowsRead, int RowsSkipped, int Validated, int Claimed,
    int Rejected, int ValidatedNoDate, int AgentsMatched, int AgentsUnmatched, int UnitsNotRead, string? UnknownMetrics, string? ColumnsMissing)
{
    /// <summary>The mapped columns the list did not have at this load.</summary>
    public IReadOnlyList<string> MissingColumns() => Split(ColumnsMissing);

    /// <summary>The metric numbers the wins named that the metric directory does not have.</summary>
    public IReadOnlyList<string> Unknown() => Split(UnknownMetrics);

    static IReadOnlyList<string> Split(string? text) =>
        (text ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
}

/// <summary>One field of the list and the column it is read from (dash.BusinessWinColumn).</summary>
public sealed record BusinessWinColumn(string Field, int SortOrder, string? ColumnName, string? UpdatedBy, DateTime UpdatedUtc);

/// <summary>
/// The business wins: the business's own account of what Copilot changed for a team, claimed by the team and validated
/// by the center of excellence. Read from the copy of the list the nightly run keeps; nothing here writes a win. No usage,
/// adoption or license figure reads them, and no money amount is read.
/// </summary>
public static class BusinessWins
{
    public const string Address = "/leadership/wins";
    public const string AdminAddress = "/admin/business-wins";

    public const string Claimed = "Claimed", UnderReview = "UnderReview", Validated = "Validated", Rejected = "Rejected";

    /// <summary>The settings that read the list's statuses.</summary>
    public const string ValidatedWords = "BusinessWinValidatedWords", ReviewWords = "BusinessWinReviewWords", RejectedWords = "BusinessWinRejectedWords";

    /// <summary>The longest list column name Admin takes.</summary>
    public const int MaxColumn = 200;

    /// <summary>1 when every table the wins need is in the database.</summary>
    public const string HasSql = @"SELECT CASE WHEN OBJECT_ID(N'dash.BusinessWin', N'U') IS NULL OR OBJECT_ID(N'dash.BusinessWinLoad', N'U') IS NULL
    OR OBJECT_ID(N'dash.BusinessWinColumn', N'U') IS NULL THEN 0 ELSE 1 END;";

    public const string LastLoadSql = @"SELECT TOP (1) LoadId, LoadedUtc, Source, LoadedBy, FileName, RowsRead, RowsSkipped, Validated, Claimed, Rejected,
       ValidatedNoDate, AgentsMatched, AgentsUnmatched, UnitsNotRead, UnknownMetrics, ColumnsMissing FROM dash.BusinessWinLoad ORDER BY LoadId DESC;";

    /// <summary>The wins, with their agent from the inventory where it is installed.</summary>
    public static string WinsSql(bool inventory) => $@"SELECT w.ItemId, w.Title, w.UseCase, w.Team, w.AgentIdText, w.CopilotApp, w.Outcome, w.ValueType, w.Amount, w.UnitText, w.Unit,
       w.AchievedDate, w.ListStatus, w.Status, w.ValidatedBy, w.ValidatedDate, w.Evidence, w.MetricRefs, w.SubmittedBy, w.InventoryAgentId,
       {(inventory ? "i.AgentKey, COALESCE(NULLIF(i.AgentName, N''), i.InventoryAgentId)" : "CAST(NULL AS INT), CAST(NULL AS NVARCHAR(400))")} AS AgentName
FROM dash.BusinessWin AS w
{(inventory ? "LEFT JOIN dash.AgentInventory AS i ON i.InventoryAgentId = w.InventoryAgentId" : "")};";

    /// <summary>A status in the reader's words.</summary>
    public static string StatusLabel(string status) => status switch
    {
        Validated => "Validated",
        UnderReview => "Under review",
        Rejected => "Rejected",
        _ => "Claimed",
    };

    /// <summary>Why a win is claimed when the list calls it validated: it has no validation date.</summary>
    public static bool ValidatedWithoutDate(BusinessWin w, IReadOnlyCollection<string> validatedWords) =>
        w.Status == Claimed && w.ValidatedDate is null && w.ListStatus is { } s && validatedWords.Contains(s.Trim(), StringComparer.OrdinalIgnoreCase);

    /// <summary>A unit in the reader's words.</summary>
    public static string UnitLabel(string? unit) => unit switch
    {
        "HoursYear" => "hours a year",
        "HoursOnce" => "hours once",
        "Count" => "count",
        "Percent" => "percent",
        _ => "",
    };

    /// <summary>A win's amount with its unit ("120 hours a year", "15 percent"); empty when it has none the read kept.</summary>
    public static string AmountText(BusinessWin w) => w.Amount is { } a && w.Unit is not null
        ? (w.Unit == "Percent" ? $"{a:#,0.##}%" : $"{a:#,0.##} {UnitLabel(w.Unit)}") : "";

    /// <summary>The validated wins' hours a year, added up: hours given once, counts and percents are not added in.</summary>
    public static decimal ValidatedHoursAYear(IEnumerable<BusinessWin> wins) =>
        wins.Where(w => w.Status == Validated && w.Unit == "HoursYear" && w.Amount is > 0).Sum(w => w.Amount!.Value);

    /// <summary>Waiting: claimed or under review, neither validated nor rejected.</summary>
    public static bool Awaiting(BusinessWin w) => w.Status is Claimed or UnderReview;

    /// <summary>The words of a status setting, or its default where the setting is empty.</summary>
    public static IReadOnlyList<string> Words(string? setting, string fallback) =>
        (string.IsNullOrWhiteSpace(setting) ? fallback : setting).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public const string DefaultValidatedWords = "Validated;Approved;Confirmed";

    /// <summary>The metric numbers a win names (M-210; M-001), as the directory spells them.</summary>
    public static IReadOnlyList<string> MetricRefs(string? text) =>
        (text ?? "").Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>An evidence address a page may link to: http or https only; anything else is shown as text.</summary>
    public static string? EvidenceHref(string? evidence) =>
        Uri.TryCreate(evidence?.Trim(), UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp) ? u.AbsoluteUri : null;

    /// <summary>The fields of the list in the reader's words, for Admin › Business wins list.</summary>
    public static string FieldLabel(string field) => field switch
    {
        "Title" => "The win, in a line",
        "UseCase" => "Use case",
        "Team" => "Team",
        "AgentId" => "Agent ID",
        "CopilotApp" => "Copilot app",
        "Outcome" => "Outcome",
        "ValueType" => "Kind of value",
        "Amount" => "Amount",
        "Unit" => "Unit",
        "AchievedDate" => "Date achieved",
        "Status" => "Status",
        "ValidatedBy" => "Validated by",
        "ValidatedDate" => "Date validated",
        "Evidence" => "Evidence",
        "MetricRefs" => "Metrics it bears on",
        "SubmittedBy" => "Submitted by",
        _ => field,
    };

    /// <summary>The last load in a sentence.</summary>
    public static string LoadSentence(BusinessWinLoad l, string when, bool privacy)
    {
        var how = l.Source == "File" ? $"from the list's file{(string.IsNullOrWhiteSpace(l.FileName) ? "" : " " + l.FileName.Trim())}" : "read from SharePoint";
        var by = privacy || string.IsNullOrWhiteSpace(l.LoadedBy) ? "" : " by " + l.LoadedBy.Trim();
        var missing = l.MissingColumns();
        var unknown = l.Unknown();
        return $"Last load of the business wins list: {when}, {how}{by}. {l.RowsRead:#,0} wins read" + (l.RowsSkipped > 0 ? $" ({l.RowsSkipped:#,0} rows without a title or an ID left out)" : "") +
               $": {l.Validated:#,0} validated, {l.Claimed:#,0} claimed or under review, {l.Rejected:#,0} rejected" +
               (l.ValidatedNoDate > 0 ? $"; {l.ValidatedNoDate:#,0} called validated with no validation date, counted as claimed" : "") + "." +
               (l.AgentsMatched + l.AgentsUnmatched > 0 ? $" {l.AgentsMatched:#,0} name an agent the inventory has, {l.AgentsUnmatched:#,0} an agent it does not." : "") +
               (l.UnitsNotRead > 0 ? $" {l.UnitsNotRead:#,0} gave an amount in a unit that is not hours, a count or a percent: the amount was not read." : "") +
               (unknown.Count > 0 ? $" Metric numbers the directory does not have: {string.Join(", ", unknown)}." : "") +
               (missing.Count == 0 ? " The list has every column mapped." : $" Columns the list does not have: {string.Join(", ", missing)}.");
    }

    public const string NeverLoaded = "The business wins list has not been loaded yet. The nightly run reads it once the settings file names the list (BusinessWinsList, on the agent onboarding tracker's site unless BusinessWinsSiteUrl names another); " +
        "Admin › Business wins list sets which list column each field is read from, and which statuses mean validated, under review and rejected.";
}
