using System.Globalization;

namespace CopilotInsights.Data;

/* ---- The agent onboarding tracker, as the nightly read leaves it -----------------------------------------------
   The center of excellence keeps a list of the agents it onboards (tools\Import-AgentTracker.ps1 reads it into
   dash.AgentTracker each night). The pages read it with the agent inventory in one batch, and everything they show is
   worked out here, in memory, with no database: the tracker is hundreds to a few thousand rows. */

/// <summary>One row of the tracker (dash.AgentTracker), with what the page's query works out beside it.</summary>
public sealed class TrackerItem
{
    public int ItemId { get; set; }
    public string? AgentName { get; set; }
    public string? TrackerAgentId { get; set; }
    public string? Environment { get; set; }
    public string? TechnicalOwner { get; set; }
    public string? BusinessOwner { get; set; }
    public string? BusinessArea { get; set; }
    public string? UseCase { get; set; }
    public string? Category { get; set; }
    public string? LifecycleStage { get; set; }
    public string? Wave { get; set; }
    public string? AssignedTo { get; set; }
    public int? SharedUsers { get; set; }
    public DateTime? QualifiedIntakeDate { get; set; }
    public DateTime? ProductionDate { get; set; }
    public decimal? ExpectedHours { get; set; }
    public string? ValueMeasure { get; set; }
    public decimal? ValidatedHours { get; set; }
    public decimal? ValidatedAmount { get; set; }
    public string? BenefitType { get; set; }
    public string? ValidatedBy { get; set; }
    public DateTime? ValidatedDate { get; set; }
    public string? ReusedAsset { get; set; }
    public decimal? EstimatedBuildHours { get; set; }
    public decimal? ActualBuildHours { get; set; }
    public DateTime? LastReviewDate { get; set; }
    public DateTime? NextReviewDate { get; set; }
    public string? NextAction { get; set; }
    public string? ActionOwner { get; set; }
    public DateTime? DueDate { get; set; }
    public string? GovernanceStatus { get; set; }
    public bool? ExceptionApproved { get; set; }
    public string? ExceptionApprover { get; set; }
    public string? ExceptionReason { get; set; }
    public DateTime? ExceptionExpires { get; set; }
    public string? InventoryAgentId { get; set; }
    public string MatchKind { get; set; } = "None";
    /// <summary>The business owner is in the directory with an enabled account; null with no owner, or no directory.</summary>
    public bool? BusinessOwnerActive { get; set; }
    /// <summary>The same for the technical owner.</summary>
    public bool? TechnicalOwnerActive { get; set; }
    /// <summary>In the viewer's part of the organization (always, for the whole organization).</summary>
    public bool InScope { get; set; } = true;
}

/// <summary>A copy of a row's agent the nightly read linked (dash.AgentTrackerAgent).</summary>
public sealed class TrackerLink
{
    public int ItemId { get; set; }
    public string InventoryAgentId { get; set; } = "";
    public string? Environment { get; set; }
    public bool IsProduction { get; set; }
    public string MatchKind { get; set; } = "";
}

/// <summary>A row's answer to one of the list's review columns (dash.AgentTrackerControl).</summary>
public sealed class TrackerAnswer
{
    public int ItemId { get; set; }
    public string ControlName { get; set; } = "";
    public string? Value { get; set; }
}

/// <summary>A review column of the list (dash.AgentTrackerControlColumn): required ones decide governance compliance.</summary>
public sealed class TrackerControlColumn
{
    public string ColumnName { get; set; } = "";
    public bool Required { get; set; }
}

/// <summary>Which list column a field is read from (dash.AgentTrackerColumn).</summary>
public sealed class TrackerColumn
{
    public string Field { get; set; } = "";
    public int SortOrder { get; set; }
    public string? ColumnName { get; set; }
    public string? UpdatedBy { get; set; }
    public DateTime UpdatedUtc { get; set; }
}

/// <summary>A load of the tracker (dash.AgentTrackerLoad).</summary>
public sealed class TrackerLoad
{
    public int LoadId { get; set; }
    public DateTime LoadedUtc { get; set; }
    public string Source { get; set; } = "";
    public string? LoadedBy { get; set; }
    public string? FileName { get; set; }
    public int RowsRead { get; set; }
    public int RowsSkipped { get; set; }
    public int MatchedById { get; set; }
    public int MatchedByName { get; set; }
    public int Ambiguous { get; set; }
    public int Unmatched { get; set; }
    public int Copies { get; set; }
    public int? Assets { get; set; }
    public string? ColumnsMissing { get; set; }

    /// <summary>The list columns the load did not find, by display name.</summary>
    public IReadOnlyList<string> MissingColumns() => TrackerRules.List(ColumnsMissing).ToList();
}

/// <summary>An agent of the inventory (dash.AgentInventory), as the tracker's pages need it.</summary>
public sealed class TrackerAgent
{
    public string InventoryAgentId { get; set; } = "";
    public int? AgentKey { get; set; }
    public string AgentName { get; set; } = "";
    public string? Owner { get; set; }
    /// <summary>The owner's name in the directory, for comparing with the tracker's technical owner.</summary>
    public string? OwnerName { get; set; }
    /// <summary>None (no owner), Left (not in the directory), Disabled, Active; Unknown without a directory.</summary>
    public string OwnerState { get; set; } = "Unknown";
    public string? Environment { get; set; }
    public int ViewerUsers { get; set; }
    /// <summary>The groups it is shared with; how many people each holds, the workbook does not say.</summary>
    public int ViewerGroups { get; set; }
    public bool IsShared { get; set; }
    public bool InProduction { get; set; }
    public bool IsQuarantined { get; set; }
    /// <summary>People who used it in the period (enabled accounts), where the page reads use.</summary>
    public int People { get; set; }
    /// <summary>Its interactions in the period (everyone's), where the page reads use.</summary>
    public long Interactions { get; set; }
    public int? EditorUsers { get; set; }
    public int? EditorGroups { get; set; }
    /// <summary>Whether it is shared with anyone, to view or to edit; null where the workbook does not record it.</summary>
    public bool? Shared { get; set; }
    public bool InScope { get; set; } = true;

    public bool OwnerGone => OwnerState is "Left" or "Disabled";
}

/// <summary>Everything the tracker's pages read, in one batch.</summary>
public sealed class TrackerData
{
    public TrackerLoad? Load { get; set; }
    public List<TrackerItem> Items { get; set; } = [];
    public List<TrackerLink> Links { get; set; } = [];
    public List<TrackerAnswer> Answers { get; set; } = [];
    public List<TrackerControlColumn> ControlColumns { get; set; } = [];
    public List<TrackerColumn> Columns { get; set; } = [];
    public List<string?> AssetStatuses { get; set; } = [];
    public List<TrackerAgent> Inventory { get; set; } = [];
    /// <summary>Whether the directory is loaded, so owners can be checked.</summary>
    public bool Directory { get; set; }
}

/// <summary>The tracker's 34 fields, as dash.AgentTrackerColumn names them, with the label a page shows for each.</summary>
public static class TrackerFields
{
    public static readonly IReadOnlyList<(string Field, string Label)> All =
    [
        ("AgentName", "Agent name"), ("AgentId", "Agent ID"), ("Environment", "Platform or environment"),
        ("TechnicalOwner", "Technical owner"), ("BusinessOwner", "Business owner"), ("BusinessArea", "Business area"),
        ("UseCase", "Use case"), ("Category", "Category"), ("LifecycleStage", "Lifecycle stage"), ("Wave", "Onboarding wave"),
        ("AssignedTo", "Assigned to"), ("SharedUsers", "Number of people it is shared with"),
        ("QualifiedIntakeDate", "Qualified intake date"), ("ProductionDate", "Production date"),
        ("ExpectedHours", "Expected value, hours a year"), ("ValueMeasure", "How the value is measured"),
        ("ValidatedHours", "Validated value, hours a year"), ("ValidatedAmount", "Validated financial value"),
        ("BenefitType", "Benefit type"), ("ValidatedBy", "Validated by"), ("ValidatedDate", "Validated date"),
        ("ReusedAsset", "Asset reused"), ("EstimatedBuildHours", "Estimated build hours"), ("ActualBuildHours", "Actual build hours"),
        ("LastReviewDate", "Last review date"), ("NextReviewDate", "Next review date"), ("NextAction", "Next action"),
        ("ActionOwner", "Action owner"), ("DueDate", "Due date"), ("GovernanceStatus", "Governance status"),
        ("ExceptionApproved", "Exception approved"), ("ExceptionApprover", "Exception approver"),
        ("ExceptionReason", "Exception reason"), ("ExceptionExpires", "Exception expires"),
    ];

    public static string Label(string field) =>
        All.FirstOrDefault(f => string.Equals(f.Field, field, StringComparison.OrdinalIgnoreCase)).Label ?? field;

    public static bool Known(string field) => All.Any(f => string.Equals(f.Field, field, StringComparison.OrdinalIgnoreCase));

    /// <summary>A row's value of a field; null where the row has none.</summary>
    public static object? Value(TrackerItem i, string field) => field switch
    {
        "AgentName" => i.AgentName, "AgentId" => i.TrackerAgentId, "Environment" => i.Environment, "TechnicalOwner" => i.TechnicalOwner,
        "BusinessOwner" => i.BusinessOwner, "BusinessArea" => i.BusinessArea, "UseCase" => i.UseCase, "Category" => i.Category,
        "LifecycleStage" => i.LifecycleStage, "Wave" => i.Wave, "AssignedTo" => i.AssignedTo, "SharedUsers" => i.SharedUsers,
        "QualifiedIntakeDate" => i.QualifiedIntakeDate, "ProductionDate" => i.ProductionDate, "ExpectedHours" => i.ExpectedHours,
        "ValueMeasure" => i.ValueMeasure, "ValidatedHours" => i.ValidatedHours, "ValidatedAmount" => i.ValidatedAmount,
        "BenefitType" => i.BenefitType, "ValidatedBy" => i.ValidatedBy, "ValidatedDate" => i.ValidatedDate, "ReusedAsset" => i.ReusedAsset,
        "EstimatedBuildHours" => i.EstimatedBuildHours, "ActualBuildHours" => i.ActualBuildHours, "LastReviewDate" => i.LastReviewDate,
        "NextReviewDate" => i.NextReviewDate, "NextAction" => i.NextAction, "ActionOwner" => i.ActionOwner, "DueDate" => i.DueDate,
        "GovernanceStatus" => i.GovernanceStatus, "ExceptionApproved" => i.ExceptionApproved, "ExceptionApprover" => i.ExceptionApprover,
        "ExceptionReason" => i.ExceptionReason, "ExceptionExpires" => i.ExceptionExpires,
        _ => null,
    };

    public static bool Blank(object? v) => v is null || v is string s && string.IsNullOrWhiteSpace(s);
}

/// <summary>
/// The rules the measures and checks follow (dash.Setting, set on Admin › Agent tracker). Lists are separated by
/// semicolons, trimmed, and compared without regard to case.
/// </summary>
public sealed record TrackerRules(
    IReadOnlySet<string> PassValues, string? QualifiedControl, IReadOnlySet<string> ProductionStages, IReadOnlySet<string> ClosedStages,
    IReadOnlySet<string> ExemptCategories, int ReviewMonths, IReadOnlySet<string> ProductionEnvironments, IReadOnlySet<string> ReuseApprovedStatuses,
    int MinShared = TrackerRules.DefaultMinShared, bool GroupShares = TrackerRules.DefaultGroupShares)
{
    public const string PassValuesSetting = "AgentTrackerPassValues", QualifiedControlSetting = "AgentTrackerQualifiedControl",
        ProductionStagesSetting = "AgentTrackerProductionStages", ClosedStagesSetting = "AgentTrackerClosedStages",
        ExemptCategoriesSetting = "AgentTrackerExemptCategories", ReviewMonthsSetting = "AgentTrackerReviewMonths",
        ProductionEnvironmentsSetting = "AgentTrackerProductionEnvironments", ReuseApprovedSetting = "AgentReuseApprovedStatuses",
        ReuseColumnsSetting = "AgentReuseAssetColumns", MinSharedSetting = "AgentTrackerMinShared", GroupSharesSetting = "AgentTrackerGroupShares";

    /// <summary>The months between reviews where the setting is missing or out of range.</summary>
    public const int DefaultReviewMonths = 12;

    /// <summary>The people an agent no tracker row links to is shared with before the registry lists it, where the setting is missing or out of range.</summary>
    public const int DefaultMinShared = 5;

    /// <summary>The most people the setting takes.</summary>
    public const int MaxMinShared = 100000;

    /// <summary>
    /// Whether a share with a group counts as enough people where the setting is missing: yes, since the agent workbook
    /// says how many groups an agent is shared with but not how many people they hold.
    /// </summary>
    public const bool DefaultGroupShares = true;

    /// <summary>Whether a yes-or-no setting says yes: Yes, True or 1, whatever the case.</summary>
    public static bool Yes(string? value) => value?.Trim().ToLowerInvariant() is "yes" or "true" or "1";

    /// <summary>A list setting's values: split on semicolons, trimmed, blanks dropped, each once whatever its case.</summary>
    public static HashSet<string> List(string? value) =>
        new((value ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(v => v.Length > 0), StringComparer.OrdinalIgnoreCase);

    public static TrackerRules From(IReadOnlyDictionary<string, string?> settings)
    {
        string? V(string k) => settings.TryGetValue(k, out var v) ? v : settings.FirstOrDefault(kv => string.Equals(kv.Key, k, StringComparison.OrdinalIgnoreCase)).Value;
        var months = int.TryParse(V(ReviewMonthsSetting), NumberStyles.Integer, CultureInfo.InvariantCulture, out var m) && m is >= 1 and <= 60 ? m : DefaultReviewMonths;
        var shared = int.TryParse(V(MinSharedSetting), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n is >= 1 and <= MaxMinShared ? n : DefaultMinShared;
        return new(List(V(PassValuesSetting)), string.IsNullOrWhiteSpace(V(QualifiedControlSetting)) ? null : V(QualifiedControlSetting)!.Trim(),
                   List(V(ProductionStagesSetting)), List(V(ClosedStagesSetting)), List(V(ExemptCategoriesSetting)), months,
                   List(V(ProductionEnvironmentsSetting)), List(V(ReuseApprovedSetting)), shared,
                   string.IsNullOrWhiteSpace(V(GroupSharesSetting)) ? DefaultGroupShares : Yes(V(GroupSharesSetting)));
    }

    /// <summary>
    /// Whether the registry lists an agent no tracker row links to: a production copy (<see cref="IsProductionCopy"/>), or
    /// shared with at least <see cref="MinShared"/> people, or, unless the rules say a group share does not count, shared with a group.
    /// An agent shared with fewer people, a group alone, or no one is someone's own, not one to onboard. Pure, for the tests.
    /// </summary>
    public bool Matters(TrackerAgent a) => IsProductionCopy(a) || a.ViewerUsers >= MinShared || GroupShares && a.ViewerGroups > 0;

    /// <summary>The production environments the rules name that no agent of the inventory is in, as the rules spell them.</summary>
    public IReadOnlyList<string> EnvironmentsNotFound(IEnumerable<TrackerAgent> inventory)
    {
        var seen = new HashSet<string>(inventory.Select(a => a.Environment?.Trim()).Where(e => !string.IsNullOrEmpty(e))!, StringComparer.OrdinalIgnoreCase);
        return [.. ProductionEnvironments.Where(e => !seen.Contains(e)).Order(StringComparer.OrdinalIgnoreCase)];
    }

    static bool In(IReadOnlySet<string> set, string? v) => !string.IsNullOrWhiteSpace(v) && set.Contains(v.Trim());
    public bool IsClosed(string? stage) => In(ClosedStages, stage);
    public bool IsProductionStage(string? stage) => In(ProductionStages, stage);
    public bool IsExempt(string? category) => In(ExemptCategories, category);
    public bool Passes(string? answer) => In(PassValues, answer);

    /// <summary>
    /// Whether an agent of the inventory is a production copy: in an environment the settings name, or, with none named,
    /// one the agent workbook lists as in production. The nightly read decides the copy that counts the same way.
    /// </summary>
    public bool IsProductionCopy(TrackerAgent a) =>
        ProductionEnvironments.Count > 0 ? In(ProductionEnvironments, a.Environment) : a.InProduction;
}

/// <summary>
/// The rules as Admin › Agent tracker saves them: each value checked, with a refusal in plain words
/// (<see cref="ArgumentException"/>) for anything that cannot be saved. Pure, for the tests.
/// </summary>
public static class TrackerSettings
{
    /// <summary>The most a setting holds (dash.Setting.Value is NVARCHAR(400)).</summary>
    public const int MaxValue = 400;

    /// <summary>The most a list column's display name holds (dash.AgentTrackerColumn.ColumnName, NVARCHAR(200)).</summary>
    public const int MaxColumn = 200;

    /// <summary>The rules, in the page's order, with their labels.</summary>
    public static readonly IReadOnlyList<(string Name, string Label)> Rules =
    [
        (TrackerRules.PassValuesSetting, "Answers that count a review as met"),
        (TrackerRules.QualifiedControlSetting, "Review column that makes a row qualified"),
        (TrackerRules.ProductionStagesSetting, "Lifecycle stages that mean in production"),
        (TrackerRules.ClosedStagesSetting, "Lifecycle stages that close a row"),
        (TrackerRules.ExemptCategoriesSetting, "Categories the value and reuse measures leave out"),
        (TrackerRules.ReviewMonthsSetting, "Months between lifecycle reviews (1 to 60)"),
        (TrackerRules.ProductionEnvironmentsSetting, "Production environments"),
        (TrackerRules.MinSharedSetting, "People an agent not on the tracker is shared with before it is listed"),
        (TrackerRules.GroupSharesSetting, "A share with a group counts as enough people"),
        (TrackerRules.ReuseApprovedSetting, "Reuse catalog statuses that count as approved"),
        (TrackerRules.ReuseColumnsSetting, "Reuse catalog columns"),
    ];

    public static string Label(string name) => Rules.FirstOrDefault(r => r.Name == name).Label ?? name;

    /// <summary>The fields the reuse catalog's column setting maps (Field=Column name).</summary>
    public static readonly IReadOnlyList<string> AssetFields = ["Name", "Category", "Status"];

    /// <summary>
    /// A rule's value as it is saved: a list trimmed and each value once, separated by semicolons; null for empty. Refuses
    /// a value longer than a setting holds, a review interval out of 1 to 60 months, a qualifying review column that is
    /// not one of the list's review columns, and a reuse catalog mapping it cannot read.
    /// </summary>
    public static string? Clean(string name, string? raw, IEnumerable<string>? reviewColumns = null)
    {
        var label = Label(name);
        var text = raw?.Trim() ?? "";
        string? Fit(string v)
        {
            if (v.Length > MaxValue) throw new ArgumentException($"{label} is {v.Length:#,0} characters long; a setting holds {MaxValue} at most. Shorten it.");
            return v.Length == 0 ? null : v;
        }
        if (text.Any(char.IsControl)) throw new ArgumentException($"{label} holds a line break or another control character: give the values on one line, separated by semicolons.");
        switch (name)
        {
            case TrackerRules.ReviewMonthsSetting:
                if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var months) || months is < 1 or > 60)
                    throw new ArgumentException($"{label}: give a whole number from 1 to 60.");
                return months.ToString(CultureInfo.InvariantCulture);
            case TrackerRules.MinSharedSetting:
                if (text.Length == 0) return null;
                if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var people) || people is < 1 or > TrackerRules.MaxMinShared)
                    throw new ArgumentException($"{label}: give a whole number from 1 to {TrackerRules.MaxMinShared:#,0}.");
                return people.ToString(CultureInfo.InvariantCulture);
            case TrackerRules.GroupSharesSetting:
                if (text.Length == 0) return null;
                if (text.ToLowerInvariant() is not ("yes" or "no" or "true" or "false" or "1" or "0")) throw new ArgumentException($"{label}: choose Yes or No.");
                return TrackerRules.Yes(text) ? "Yes" : "No";
            case TrackerRules.QualifiedControlSetting:
                if (text.Length == 0) return null;
                if (text.Contains(';')) throw new ArgumentException($"{label} is one review column; it cannot hold a semicolon.");
                var known = (reviewColumns ?? []).ToList();
                var match = known.FirstOrDefault(c => string.Equals(c.Trim(), text, StringComparison.OrdinalIgnoreCase));
                if (match is null)
                    throw new ArgumentException($"{label}: '{text}' is not one of the review columns. Add it under Review columns first, so the nightly read reads it.");
                return Fit(match.Trim());
            case TrackerRules.ReuseColumnsSetting:
                if (text.Length == 0) return null;
                var pairs = new List<(string Field, string Column)>();
                foreach (var part in text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    var eq = part.IndexOf('=');
                    var field = eq < 0 ? "" : part[..eq].Trim();
                    var column = eq < 0 ? "" : part[(eq + 1)..].Trim();
                    var known2 = AssetFields.FirstOrDefault(f => string.Equals(f, field, StringComparison.OrdinalIgnoreCase));
                    if (known2 is null || column.Length == 0)
                        throw new ArgumentException($"{label}: '{part}' is not Field=Column name. The fields are {string.Join(", ", AssetFields)}, as in Name=Title;Category=Category;Status=Status.");
                    if (pairs.Any(p => p.Field == known2)) throw new ArgumentException($"{label}: {known2} is given twice.");
                    pairs.Add((known2, column));
                }
                if (pairs.Count > 0 && !pairs.Any(p => p.Field == "Name")) throw new ArgumentException($"{label}: give the column the asset's name is read from (Name=...).");
                return Fit(string.Join(";", pairs.Select(p => p.Field + "=" + p.Column)));
            default:
                if (!Rules.Any(r => r.Name == name)) throw new ArgumentException($"{name} is not a rule of the agent tracker.");
                return Fit(string.Join(";", TrackerRules.List(text)));
        }
    }

    /// <summary>A list column's display name as it is saved: trimmed, null for empty (the field is then not read).</summary>
    public static string? Column(string label, string? raw)
    {
        var text = raw?.Trim() ?? "";
        if (text.Length == 0) return null;
        if (text.Length > MaxColumn) throw new ArgumentException($"{label}: a column's name holds {MaxColumn} characters at most.");
        if (text.Contains(';')) throw new ArgumentException($"{label}: a column's name cannot hold a semicolon.");
        if (text.Any(char.IsControl)) throw new ArgumentException($"{label}: a column's name cannot hold a line break.");
        return text;
    }
}

/// <summary>A copy of a row's agent: its link, the inventory's agent where it still has it, and whether it is a production copy.</summary>
public sealed record TrackerCopy(TrackerLink Link, TrackerAgent? Agent, bool Production);

/// <summary>A line of the Agent registry: a tracker row with the copy that counts, or an agent of the inventory no row links to.</summary>
public sealed class TrackerLine
{
    public TrackerItem? Item { get; init; }
    /// <summary>The copy that counts: the row's agent in the inventory, or the agent itself for a line not on the tracker.</summary>
    public TrackerAgent? Agent { get; init; }
    public IReadOnlyList<TrackerCopy> Copies { get; init; } = [];
    public string Status { get; init; } = "";
    public bool HasProductionCopy { get; init; }
    public bool Closed { get; init; }
    public bool Qualified { get; init; }
    public bool Production { get; init; }
    public bool Applicable { get; init; }
    public DateTime? ReviewDue { get; init; }
    public bool Overdue { get; init; }
    public bool MeetsControls { get; init; }
    public bool ExceptionOpen { get; init; }
    /// <summary>The registry filters (?measure=) this line is behind.</summary>
    public IReadOnlySet<string> Measures { get; init; } = new HashSet<string>();

    public bool OnTracker => Item is not null;

    /// <summary>
    /// The interactions of every copy of the agent together, the copy that counts among them: each audit agent once,
    /// where two copies stand for the same one. Null where no agent was found.
    /// </summary>
    public long? InteractionsAllCopies
    {
        get
        {
            var agents = Copies.Select(c => c.Agent).Append(Agent).OfType<TrackerAgent>()
                .DistinctBy(a => a.AgentKey is { } k ? "k" + k : "i" + a.InventoryAgentId.ToUpperInvariant()).ToList();
            return agents.Count == 0 ? null : agents.Sum(a => a.Interactions);
        }
    }
    public string Name => Item?.AgentName is { Length: > 0 } n ? n : Agent?.AgentName ?? "";
    public string MatchKind => Item?.MatchKind ?? TrackerBook.NotOnTracker;
}

/// <summary>A finding of the tracker check: which check, the line it is about (or, for an agent on several rows, the agent), and what disagrees.</summary>
public sealed record TrackerFinding(string Check, TrackerLine? Line, TrackerAgent? Agent, string AgentId, string Detail);

public enum MeasureKind { Count, Percent, Hours, Amount, Days }

/// <summary>
/// One of the center of excellence's measures. <see cref="Value"/> is null when it cannot be worked out
/// (<see cref="NotRecorded"/> says why), or when a share has nothing to divide by.
/// </summary>
public sealed record TrackerMeasure(int Number, string Key, string Label, string Definition, MeasureKind Kind)
{
    public double? Value { get; init; }
    public double Numerator { get; init; }
    public string NumeratorText { get; init; } = "";
    public int? Denominator { get; init; }
    public string? DenominatorText { get; init; }
    /// <summary>The registry rows behind it (?measure=Key); for the reuse catalog, its assets.</summary>
    public int Rows { get; init; }
    /// <summary>Whether the rows behind it are the registry's (the reuse catalog's are not).</summary>
    public bool Linked { get; init; } = true;
    public string? NotRecorded { get; init; }
    public string? Beside { get; init; }
    public string? BesideKey { get; init; }
    public int BesideRows { get; init; }
    public bool Estimate { get; init; }
    public string? Note { get; init; }
}

/// <summary>
/// The tracker joined to the inventory, worked out once for a page: the registry's lines, the check's findings and the
/// measures. Pure: the page reads the rows and the settings, and passes today's date.
/// </summary>
public sealed class TrackerBook
{
    public const string NotOnTracker = "Not on the tracker";

    /// <summary>The statuses a line can have, in the order they are tried.</summary>
    public static readonly IReadOnlyList<string> Statuses = ["Not found", "Quarantined", "No owner", "In production", "In build"];

    /// <summary>How a row was linked to its agent, as the registry shows it.</summary>
    public static readonly IReadOnlyList<(string Key, string Label)> MatchKinds =
    [
        ("Id", "By agent ID"), ("NameOwner", "By name and owner"), ("Name", "By name"), ("Ambiguous", "Name shared by several agents"), ("None", "No agent found"),
    ];

    public static string MatchLabel(string? kind) =>
        kind == NotOnTracker ? NotOnTracker : MatchKinds.FirstOrDefault(m => m.Key == kind).Label ?? kind ?? "";

    /// <summary>The checks of the tracker against the inventory, in the page's order.</summary>
    public static readonly IReadOnlyList<(string Key, string Label, string Help)> Checks =
    [
        ("not-found", "No agent found", "Tracker rows the nightly read matched to no agent of the inventory, by ID or by name. Closed rows are left out."),
        ("ambiguous", "Name shared by several agents", "Tracker rows whose agent name several agents share in one environment, so none was linked: put the agent's ID on the list."),
        ("name-only", "Linked by name only", "Rows linked to their agent by its name, with no agent ID on the list yet: put the IDs from the list below in the list's agent ID column."),
        ("prod-untracked", "In production, not on the tracker", "Agents that are a production copy (in a production environment) that no tracker row links to."),
        ("stage-no-copy", "Production stage, no production copy", "Rows at a production stage on the tracker with no copy of the agent found in production."),
        ("copy-not-stage", "Production copy, stage not production", "A copy of the row's agent is in production, but the tracker's lifecycle stage is not a production one (closed rows included)."),
        ("owner", "Technical owner differs or left", "The tracker's technical owner is not the owner of the copy that counts, or that owner has left the directory or is disabled."),
        ("shared", "Shared with more than the list says", "The copy that counts is shared with more people than the tracker's shared-with count."),
        ("several-rows", "One agent on several rows", "An agent of the inventory linked to more than one tracker row."),
    ];

    /// <summary>The registry filters a measure can open (?measure=), with what each lists.</summary>
    public static readonly IReadOnlyList<(string Key, string Label)> MeasureFilters =
    [
        ("qualified", "Qualified demand"), ("production", "Production solutions"), ("production-found", "Production solutions with a production copy found"),
        ("time-to-production", "Rows with a qualified intake date and a production date"), ("applicable", "Applicable rows"),
        ("value-defined", "Value defined"), ("validated-hours", "Rows with validated hours"), ("validated-amount", "Rows with a validated financial value"),
        ("reuse", "Built from a reused asset"), ("delivery-hours", "Rows with a reused asset and both build figures"),
        ("compliant", "Compliant production solutions"), ("exceptions", "Open governance exceptions"),
        ("overdue-reviews", "Overdue lifecycle reviews"), ("owners", "Both owners named"), ("owners-active", "Both owners named and still in the directory"),
    ];

    public TrackerData Data { get; }
    public TrackerRules Rules { get; }
    public DateTime Today { get; }
    public IReadOnlyList<TrackerLine> Lines { get; }
    public IReadOnlyList<TrackerFinding> Findings { get; }
    public IReadOnlyList<TrackerMeasure> Measures { get; }
    /// <summary>How a row counts as qualified: "date", "control", "date or control", or "every row" when neither is there.</summary>
    public string QualifiedBy { get; }
    public IReadOnlyList<string> RequiredControls { get; }

    readonly Dictionary<string, TrackerAgent> _agents;
    readonly Dictionary<string, string?> _answers;
    readonly HashSet<string> _missing;

    public TrackerBook(TrackerData data, TrackerRules rules, DateTime today)
    {
        Data = data;
        Rules = rules;
        Today = today.Date;
        _agents = data.Inventory.GroupBy(a => a.InventoryAgentId, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        _answers = new(StringComparer.OrdinalIgnoreCase);
        foreach (var a in data.Answers) _answers[Key(a.ItemId, a.ControlName)] = a.Value;
        _missing = new(data.Load?.MissingColumns() ?? [], StringComparer.OrdinalIgnoreCase);
        RequiredControls = [.. data.ControlColumns.Where(c => c.Required && !string.IsNullOrWhiteSpace(c.ColumnName)).Select(c => c.ColumnName.Trim())];

        var byDate = Recorded("QualifiedIntakeDate");
        var byControl = rules.QualifiedControl is not null;
        QualifiedBy = byDate && byControl ? "date or control" : byDate ? "date" : byControl ? "control" : "every row";

        Lines = BuildLines();
        Findings = BuildFindings();
        Measures = BuildMeasures();
    }

    static string Key(int item, string control) => item.ToString(CultureInfo.InvariantCulture) + "|" + control.Trim();

    /// <summary>Whether a row's answer to a review column counts it as met.</summary>
    public bool Met(int itemId, string control) => _answers.TryGetValue(Key(itemId, control), out var v) && Rules.Passes(v);

    public TrackerAgent? AgentOf(string? id) => id is not null && _agents.TryGetValue(id, out var a) ? a : null;

    /// <summary>The list column a field is read from; null when none is set (the field is not read).</summary>
    public string? ColumnOf(string field)
    {
        if (Data.Columns.Count == 0) return field;   // no map read: take the field as read
        var c = Data.Columns.FirstOrDefault(x => string.Equals(x.Field, field, StringComparison.OrdinalIgnoreCase));
        return string.IsNullOrWhiteSpace(c?.ColumnName) ? null : c.ColumnName.Trim();
    }

    /// <summary>Whether the last load found the list column a field is read from.</summary>
    public bool FoundOnList(string field) => ColumnOf(field) is { } col && !_missing.Contains(col);

    /// <summary>
    /// Why a field cannot be counted, or null when it can: no list column is set for it, the list has no such column, or
    /// every row's value is empty. A field with no value on any row is not recorded, not zero.
    /// </summary>
    public string? Unrecorded(string field)
    {
        var label = TrackerFields.Label(field);
        if (ColumnOf(field) is not { } col) return $"no list column is set for {Lower(label)} (Admin › Agent tracker)";
        if (_missing.Contains(col)) return $"the list has no column '{col}' for {Lower(label)}";
        if (Data.Items.Count > 0 && Data.Items.All(i => TrackerFields.Blank(TrackerFields.Value(i, field))))
            return $"every row's {Lower(label)} is empty";
        return null;
    }

    public bool Recorded(string field) => Unrecorded(field) is null;

    /// <summary>The first of the fields that cannot be counted, and why; null when all can.</summary>
    public string? Unrecorded(params string[] fields) => fields.Select(f => Unrecorded(f)).FirstOrDefault(r => r is not null);

    static string Lower(string label) => label.Length > 1 && char.IsUpper(label[0]) && !char.IsUpper(label[1]) ? char.ToLowerInvariant(label[0]) + label[1..] : label;

    /// <summary>When a row's next lifecycle review is due: its next review date, else the review interval after its last review, else after its production date.</summary>
    public DateTime? ReviewDue(TrackerItem i) =>
        i.NextReviewDate?.Date ?? i.LastReviewDate?.Date.AddMonths(Rules.ReviewMonths) ?? i.ProductionDate?.Date.AddMonths(Rules.ReviewMonths);

    /// <summary>
    /// A line's status: Not found (no agent matched), Quarantined (the inventory says so), No owner (the inventory names none, or the one it names has left or is disabled),
    /// In production (a copy is a production copy), else In build.
    /// </summary>
    public static string StatusOf(bool onTracker, TrackerAgent? agent, bool hasProductionCopy) =>
        onTracker && agent is null ? "Not found"
        : agent is not null && agent.IsQuarantined ? "Quarantined"
        : agent is not null && (string.IsNullOrWhiteSpace(agent.Owner) || agent.OwnerGone) ? "No owner"
        : hasProductionCopy ? "In production"
        : "In build";

    static bool Filled(string? s) => !string.IsNullOrWhiteSpace(s);

    List<TrackerLine> BuildLines()
    {
        var lines = new List<TrackerLine>();
        var linksOf = Data.Links.GroupBy(l => l.ItemId).ToDictionary(g => g.Key, g => g.ToList());
        var stageKnown = Recorded("LifecycleStage");
        foreach (var item in Data.Items.Where(i => i.InScope).OrderBy(i => i.AgentName, StringComparer.OrdinalIgnoreCase).ThenBy(i => i.ItemId))
        {
            var agent = AgentOf(item.InventoryAgentId);
            var copies = (linksOf.GetValueOrDefault(item.ItemId) ?? [])
                .Select(l => AgentOf(l.InventoryAgentId) is { } a ? new TrackerCopy(l, a, Rules.IsProductionCopy(a)) : new TrackerCopy(l, null, l.IsProduction))
                .OrderByDescending(c => c.Production).ThenBy(c => c.Link.Environment, StringComparer.OrdinalIgnoreCase).ToList();
            var prodCopy = copies.Any(c => c.Production) || agent is not null && Rules.IsProductionCopy(agent);
            var closed = stageKnown && Rules.IsClosed(item.LifecycleStage);
            var qualified = !closed && QualifiedBy switch
            {
                "date or control" => item.QualifiedIntakeDate is not null || Met(item.ItemId, Rules.QualifiedControl!),
                "date" => item.QualifiedIntakeDate is not null,
                "control" => Met(item.ItemId, Rules.QualifiedControl!),
                _ => true,
            };
            var production = !closed && Rules.IsProductionStage(item.LifecycleStage);
            var applicable = qualified && !Rules.IsExempt(item.Category);
            var due = ReviewDue(item);
            var overdue = production && due is { } d && d < Today && (item.LastReviewDate is null || item.LastReviewDate.Value.Date < d);
            var meets = RequiredControls.All(c => Met(item.ItemId, c));
            var exception = !closed && item.ExceptionApproved == true && (item.ExceptionExpires is null || item.ExceptionExpires.Value.Date >= Today);

            var m = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (qualified) m.Add("qualified");
            if (production) m.Add("production");
            if (production && prodCopy) m.Add("production-found");
            if (!closed && item.QualifiedIntakeDate is not null && item.ProductionDate is not null) m.Add("time-to-production");
            if (applicable) m.Add("applicable");
            if (applicable && item.ExpectedHours is not null && Filled(item.ValueMeasure)) m.Add("value-defined");
            if (!closed && item.ValidatedHours is not null) m.Add("validated-hours");
            if (!closed && item.ValidatedAmount is not null) m.Add("validated-amount");
            if (applicable && Filled(item.ReusedAsset)) m.Add("reuse");
            if (!closed && Filled(item.ReusedAsset) && item.EstimatedBuildHours is not null && item.ActualBuildHours is not null) m.Add("delivery-hours");
            if (production && meets && !overdue) m.Add("compliant");
            if (exception) m.Add("exceptions");
            if (overdue) m.Add("overdue-reviews");
            if (applicable && Filled(item.BusinessOwner) && Filled(item.TechnicalOwner))
            {
                m.Add("owners");
                if (item.BusinessOwnerActive == true && item.TechnicalOwnerActive == true) m.Add("owners-active");
            }
            lines.Add(new TrackerLine
            {
                Item = item, Agent = agent, Copies = copies, HasProductionCopy = prodCopy, Status = StatusOf(true, agent, prodCopy),
                Closed = closed, Qualified = qualified, Production = production, Applicable = applicable, ReviewDue = due, Overdue = overdue,
                MeetsControls = meets, ExceptionOpen = exception, Measures = m,
            });
        }
        /* The inventory's agents no row links to, that matter: a production copy, or shared widely enough (Rules.Matters). */
        var linked = Linked();
        foreach (var a in Data.Inventory.Where(a => a.InScope && !linked.Contains(a.InventoryAgentId) && Rules.Matters(a))
                                       .OrderBy(a => a.AgentName, StringComparer.OrdinalIgnoreCase).ThenBy(a => a.InventoryAgentId, StringComparer.OrdinalIgnoreCase))
        {
            var prod = Rules.IsProductionCopy(a);
            lines.Add(new TrackerLine { Agent = a, HasProductionCopy = prod, Status = StatusOf(false, a, prod) });
        }
        return lines;
    }

    /// <summary>Every agent some tracker row links to (any row, in the viewer's part or not).</summary>
    HashSet<string> Linked()
    {
        var linked = new HashSet<string>(Data.Links.Select(l => l.InventoryAgentId), StringComparer.OrdinalIgnoreCase);
        foreach (var i in Data.Items) if (Filled(i.InventoryAgentId)) linked.Add(i.InventoryAgentId!);
        return linked;
    }

    /// <summary>Whether a tracker owner is the inventory's owner: the same sign-in or the same name, whatever the case.</summary>
    public static bool SameOwner(string? tracker, TrackerAgent agent)
    {
        var t = tracker?.Trim();
        if (string.IsNullOrEmpty(t)) return true;
        return string.Equals(t, agent.Owner?.Trim(), StringComparison.OrdinalIgnoreCase) || string.Equals(t, agent.OwnerName?.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    List<TrackerFinding> BuildFindings()
    {
        var f = new List<TrackerFinding>();
        var stageKnown = Recorded("LifecycleStage");
        foreach (var l in Lines.Where(l => l.OnTracker))
        {
            var i = l.Item!;
            var id = l.Agent?.InventoryAgentId ?? "";
            if (!l.Closed && i.MatchKind == "None") f.Add(new("not-found", l, null, "", $"No agent named '{i.AgentName}'" + (Filled(i.TrackerAgentId) ? $" and no agent with the ID the list gives ({i.TrackerAgentId!.Trim()})" : "") + " is in the inventory."));
            if (!l.Closed && i.MatchKind == "Ambiguous") f.Add(new("ambiguous", l, null, "", $"Several agents are named '{i.AgentName}' in one environment, so none was linked. Put the agent's ID on the list."));
            if (!l.Closed && i.MatchKind is "NameOwner" or "Name")
                f.Add(new("name-only", l, l.Agent, id, $"Linked {(i.MatchKind == "NameOwner" ? "by its name and owner" : "by its name")}; the list has no agent ID for it yet: {string.Join("; ", l.Copies.Select(c => c.Link.InventoryAgentId))}."));
            if (stageKnown && Rules.IsProductionStage(i.LifecycleStage) && !l.HasProductionCopy)
                f.Add(new("stage-no-copy", l, l.Agent, id, $"At {i.LifecycleStage!.Trim()} on the tracker; " + (l.Copies.Count == 0 ? "no copy of the agent was found." : $"its copies are in {string.Join(", ", l.Copies.Select(c => c.Link.Environment ?? c.Agent?.Environment ?? "an unnamed environment").Distinct(StringComparer.OrdinalIgnoreCase))}, none a production one.")));
            if (stageKnown && l.HasProductionCopy && !Rules.IsProductionStage(i.LifecycleStage))
                f.Add(new("copy-not-stage", l, l.Agent, id, $"A production copy is in {string.Join(", ", l.Copies.Where(c => c.Production).Select(c => c.Link.Environment ?? c.Agent?.Environment ?? "an unnamed environment").Distinct(StringComparer.OrdinalIgnoreCase).DefaultIfEmpty(l.Agent?.Environment ?? "production"))}; the tracker says {(Filled(i.LifecycleStage) ? i.LifecycleStage!.Trim() : "no stage")}."));
            if (!l.Closed && l.Agent is { } a && Filled(a.Owner))
            {
                var differs = Filled(i.TechnicalOwner) && !SameOwner(i.TechnicalOwner, a);
                if (differs || a.OwnerGone)
                    f.Add(new("owner", l, a, id, string.Join(" ", new[]
                    {
                        differs ? "The tracker's technical owner is not the agent's owner." : null,
                        a.OwnerState == "Left" ? "The agent's owner is not in the directory (left?)." : a.OwnerState == "Disabled" ? "The agent's owner's account is disabled." : null,
                    }.Where(x => x is not null))));
            }
            if (!l.Closed && l.Agent is { } s && i.SharedUsers is { } said && s.ViewerUsers > said)
                f.Add(new("shared", l, s, id, $"Shared with {s.ViewerUsers:#,0} {(s.ViewerUsers == 1 ? "person" : "people")}; the tracker says {said:#,0}."));
        }
        /* The inventory's production copies no row links to. */
        var linked = Linked();
        foreach (var a in Data.Inventory.Where(a => a.InScope && !linked.Contains(a.InventoryAgentId) && Rules.IsProductionCopy(a))
                                       .OrderBy(a => a.AgentName, StringComparer.OrdinalIgnoreCase))
            f.Add(new("prod-untracked", Lines.FirstOrDefault(l => !l.OnTracker && l.Agent == a), a, a.InventoryAgentId,
                      $"In {(Filled(a.Environment) ? a.Environment!.Trim() : "production")}, and no tracker row links to it."));
        /* One agent on several rows: by every row's links and its copy that counts, counted once per agent. */
        var rowsOf = new Dictionary<string, HashSet<int>>(StringComparer.OrdinalIgnoreCase);
        void Add(string? agentId, int item)
        {
            if (!Filled(agentId)) return;
            if (!rowsOf.TryGetValue(agentId!.Trim(), out var set)) rowsOf[agentId.Trim()] = set = [];
            set.Add(item);
        }
        foreach (var l in Data.Links) Add(l.InventoryAgentId, l.ItemId);
        foreach (var i in Data.Items) Add(i.InventoryAgentId, i.ItemId);
        var items = Data.Items.ToDictionary(i => i.ItemId);
        foreach (var (agentId, rows) in rowsOf.Where(kv => kv.Value.Count > 1).OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
        {
            /* Only the rows of the viewer's part are named: a row whose owners are all elsewhere is counted, and no more. */
            var mine = rows.Order().Where(r => items.TryGetValue(r, out var it) && it.InScope).ToList();
            if (mine.Count == 0) continue;
            var a = AgentOf(agentId);
            var named = mine.Select(r => { var it = items[r]; return $"item {r} ({it.AgentName}{(Filled(it.LifecycleStage) ? ", " + it.LifecycleStage!.Trim() : "")})"; });
            var others = rows.Count - mine.Count;
            f.Add(new("several-rows", null, a, agentId, $"Linked to {rows.Count} tracker rows: {string.Join("; ", named)}" +
                (others == 0 ? "." : $"; and {others} outside your part of the organization.")));
        }
        return f;
    }

    static double? Median(IReadOnlyList<double> values)
    {
        if (values.Count == 0) return null;
        var sorted = values.Order().ToList();
        var mid = sorted.Count / 2;
        return sorted.Count % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2;
    }

    List<TrackerMeasure> BuildMeasures()
    {
        var rows = Lines.Where(l => l.OnTracker).ToList();
        int Count(string key) => rows.Count(l => l.Measures.Contains(key));
        IEnumerable<TrackerItem> In(string key) => rows.Where(l => l.Measures.Contains(key)).Select(l => l.Item!);
        var stage = Unrecorded("LifecycleStage");
        var applicable = Count("applicable");
        var production = Count("production");
        var list = new List<TrackerMeasure>();

        var qualified = Count("qualified");
        list.Add(new(1, "qualified", "Qualified demand", "Tracker rows that are qualified requests: with a qualified intake date, or with the qualifying review column met where one is set. Closed rows are left out.", MeasureKind.Count)
        {
            Value = qualified, Numerator = qualified, NumeratorText = "qualified rows", Rows = qualified,
            Note = QualifiedBy switch
            {
                "every row" => "No qualified intake date or qualifying review column is set, so every row not closed counts",
                "control" => $"qualified by the review column {Rules.QualifiedControl}",
                "date or control" => $"a qualified intake date, or {Rules.QualifiedControl} met",
                _ => "rows with a qualified intake date",
            },
        });

        var found = Count("production-found");
        list.Add(new(2, "production", "Production solutions", "Tracker rows at a production lifecycle stage. Beside it, how many of them have a copy found in a production environment of the tenant.", MeasureKind.Count)
        {
            Value = stage is null ? production : null, Numerator = production, NumeratorText = "rows at a production stage", Rows = production, NotRecorded = stage,
            Beside = $"{found:#,0} with a production copy found", BesideKey = "production-found", BesideRows = found,
        });

        var days = In("time-to-production").Select(i => (i.ProductionDate!.Value.Date - i.QualifiedIntakeDate!.Value.Date).TotalDays).ToList();
        var ttp = Unrecorded("QualifiedIntakeDate", "ProductionDate");
        list.Add(new(3, "time-to-production", "Time to production", "The median number of days from the qualified intake date to the production date, over the rows not closed that have both.", MeasureKind.Days)
        {
            Value = ttp is null ? Median(days) : null, Numerator = days.Count, NumeratorText = "rows with both dates", Rows = days.Count, NotRecorded = ttp,
            Note = $"over {days.Count:#,0} {(days.Count == 1 ? "row" : "rows")} with both dates",
        });

        var valueDefined = Count("value-defined");
        list.Add(Share(4, "value-defined", "Value defined", "Applicable rows with both an expected value (hours a year) and how it will be measured, out of applicable rows. Applicable: qualified, not closed, and not in an exempt category.",
            valueDefined, "with an expected value and how it is measured", applicable, Unrecorded("ExpectedHours", "ValueMeasure")));

        var vh = In("validated-hours").ToList();
        list.Add(new(5, "validated-hours", "Validated hours returned", "The validated value, in hours a year, the business confirmed, added up over the rows not closed.", MeasureKind.Hours)
        {
            Value = Unrecorded("ValidatedHours") is null ? (double)vh.Sum(i => i.ValidatedHours!.Value) : null, Numerator = (double)vh.Sum(i => i.ValidatedHours!.Value),
            NumeratorText = "hours a year", Rows = vh.Count, NotRecorded = Unrecorded("ValidatedHours"), Note = $"from {vh.Count:#,0} {(vh.Count == 1 ? "row" : "rows")}",
        });

        var va = In("validated-amount").ToList();
        list.Add(new(6, "validated-amount", "Validated financial value", "The financial benefit the business confirmed, added up over the rows not closed, in the currency the list keeps it in.", MeasureKind.Amount)
        {
            Value = Unrecorded("ValidatedAmount") is null ? (double)va.Sum(i => i.ValidatedAmount!.Value) : null, Numerator = (double)va.Sum(i => i.ValidatedAmount!.Value),
            NumeratorText = "validated financial value", Rows = va.Count, NotRecorded = Unrecorded("ValidatedAmount"), Note = $"from {va.Count:#,0} {(va.Count == 1 ? "row" : "rows")}",
        });

        list.Add(Share(7, "reuse", "Reuse rate", "Applicable rows built from a reused asset (the list names the asset), out of applicable rows.",
            Count("reuse"), "built from a reused asset", applicable, Unrecorded("ReusedAsset")));

        var assets = Data.Load?.Assets is null ? (int?)null
            : Rules.ReuseApprovedStatuses.Count == 0 ? Data.AssetStatuses.Count
            : Data.AssetStatuses.Count(s => !string.IsNullOrWhiteSpace(s) && Rules.ReuseApprovedStatuses.Contains(s.Trim()));
        list.Add(new(8, "", "Reusable assets", "Assets in the reuse catalog whose status counts as approved (every asset when no approved status is set).", MeasureKind.Count)
        {
            Value = assets, Numerator = assets ?? 0, NumeratorText = "approved assets", Rows = assets ?? 0, Linked = false,
            NotRecorded = assets is null ? "the reuse catalog has not been read (the nightly read reads it where the settings file names its list)" : null,
            Note = assets is null ? null : $"of {Data.AssetStatuses.Count:#,0} in the catalog",
        });

        var dh = In("delivery-hours").ToList();
        var avoided = (double)dh.Sum(i => i.EstimatedBuildHours!.Value - i.ActualBuildHours!.Value);
        var dhMissing = Unrecorded("ReusedAsset", "EstimatedBuildHours", "ActualBuildHours");
        list.Add(new(9, "delivery-hours", "Delivery hours avoided (estimate)", "For rows built from a reused asset with both figures: the estimated build hours less the actual build hours, added up. An estimate: what a new build would have taken is itself estimated.", MeasureKind.Hours)
        {
            Value = dhMissing is null ? avoided : null, Numerator = avoided, NumeratorText = "hours avoided", Rows = dh.Count, NotRecorded = dhMissing, Estimate = true,
            Note = $"from {dh.Count:#,0} {(dh.Count == 1 ? "row" : "rows")}",
        });

        list.Add(Share(10, "compliant", "Governance compliance", "Production rows that meet every required review column and have no lifecycle review overdue, out of production rows.",
            Count("compliant"), "meet every required review and none overdue", production,
            stage ?? (RequiredControls.Count == 0 ? "no review column is set up as required for compliance (Admin › Agent tracker)" : null), denominatorText: "production rows", denominatorKey: "production"));

        var exceptions = Count("exceptions");
        var exMissing = Unrecorded("ExceptionApproved");
        list.Add(new(11, "exceptions", "Governance exceptions", "Rows not closed with an approved exception that has not expired: no expiry date, or one today or later.", MeasureKind.Count)
        {
            Value = exMissing is null ? exceptions : null, Numerator = exceptions, NumeratorText = "open exceptions", Rows = exceptions, NotRecorded = exMissing,
        });

        var overdue = Count("overdue-reviews");
        var reviewMissing = stage ?? (new[] { "NextReviewDate", "LastReviewDate", "ProductionDate" }.Any(Recorded) ? null : Unrecorded("NextReviewDate"));
        list.Add(new(12, "overdue-reviews", "Overdue lifecycle reviews", $"Production rows whose next review was due before today and was not held: the next review date, else {Rules.ReviewMonths} months after the last review, else after the production date.", MeasureKind.Count)
        {
            Value = reviewMissing is null ? overdue : null, Numerator = overdue, NumeratorText = "rows overdue", Denominator = production, DenominatorText = "production rows",
            Rows = overdue, NotRecorded = reviewMissing, Note = $"of {production:#,0} production {(production == 1 ? "row" : "rows")}",
        });

        var owners = Count("owners");
        var active = Count("owners-active");
        list.Add(Share(13, "owners", "Ownership coverage", "Applicable rows with both a business owner and a technical owner named, out of applicable rows. Beside it, how many of them have both owners still in the directory.",
            owners, "with both owners named", applicable, Unrecorded("BusinessOwner", "TechnicalOwner")) with
        {
            Beside = Data.Directory ? $"{active:#,0} with both owners still in the directory" : "the directory is not loaded, so owners are not checked",
            BesideKey = Data.Directory ? "owners-active" : null, BesideRows = active,
        });
        return list;
    }

    static TrackerMeasure Share(int n, string key, string label, string definition, int numerator, string what, int denominator, string? notRecorded,
                                string denominatorText = "applicable rows", string denominatorKey = "applicable") =>
        new(n, key, label, definition, MeasureKind.Percent)
        {
            Value = notRecorded is null && denominator > 0 ? numerator / (double)denominator : null, Numerator = numerator, NumeratorText = what,
            Denominator = denominator, DenominatorText = denominatorText, Rows = numerator, NotRecorded = notRecorded,
            Note = $"{numerator:#,0} of {denominator:#,0} {denominatorText}",
            Beside = $"{denominator:#,0} {denominatorText}", BesideKey = denominatorKey, BesideRows = denominator,
        };
}
