using System.Globalization;
using CopilotInsights.Data;
using CopilotInsights.Pages.Agents;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc;

namespace CopilotInsights.Pages.Admin;

/// <summary>
/// Admin › Agent tracker: how the nightly read reads the center of excellence's onboarding tracker. Which list column
/// each field is read from (by its display name), the list's review columns and which are required, and the rules the
/// COE Measures and the checks follow. The last load is at the top.
/// </summary>
public sealed class AgentTrackerModel(PageServices s) : AdminPage(s)
{
    public override string Title => "Agent tracker";
    public override string Intro => "How the nightly read reads the center of excellence's agent onboarding tracker (a SharePoint list): which list column each field is read from, " +
        "the review columns and which are required, and the rules COE Measures and Onboarding tracker check follow. The settings file names the list itself.";

    const string Has = "SELECT CASE WHEN OBJECT_ID(N'dash.AgentTrackerColumn', N'U') IS NULL OR OBJECT_ID(N'dash.AgentTrackerControlColumn', N'U') IS NULL OR OBJECT_ID(N'dash.AgentTrackerLoad', N'U') IS NULL THEN 0 ELSE 1 END;";

    string By => Viewer.Upn ?? Viewer.WindowsName;

    protected override async Task BuildAsync()
    {
        ShowDone();
        if (await Db.ScalarAsync<int>(Has) != 1) { Notice ??= TrackerText.NotInstalled; return; }
        var load = (await Db.QueryAsync<TrackerLoad>(@"SELECT TOP (1) LoadId, LoadedUtc, Source, LoadedBy, FileName, RowsRead, RowsSkipped, MatchedById, MatchedByName,
       Ambiguous, Unmatched, Copies, Assets, ColumnsMissing FROM dash.AgentTrackerLoad ORDER BY LoadId DESC;")).FirstOrDefault();
        var columns = (await Db.QueryAsync<TrackerColumn>("SELECT Field, SortOrder, ColumnName, UpdatedBy, UpdatedUtc FROM dash.AgentTrackerColumn ORDER BY SortOrder, Field;")).ToList();
        var controls = (await Db.QueryAsync<(string ColumnName, bool Required, string? UpdatedBy, DateTime UpdatedUtc)>(
            "SELECT ColumnName, Required, UpdatedBy, UpdatedUtc FROM dash.AgentTrackerControlColumn ORDER BY ColumnName;")).ToList();
        var settings = await S.Settings.AllAsync();
        var missing = new HashSet<string>(load?.MissingColumns() ?? [], StringComparer.OrdinalIgnoreCase);

        Kpis.Add(new("Last load", load is null ? "Never" : When(load.LoadedUtc), load is null ? "the nightly read has not loaded the tracker" : load.Source == "File" ? "from the list's file" : "read from SharePoint",
            Term: "nightly-load", Metric: CopilotInsights.Infrastructure.Glossary.None));
        if (load is not null)
        {
            Kpis.Add(new("Rows read", Num(load.RowsRead), load.RowsSkipped > 0 ? $"{load.RowsSkipped:#,0} skipped" : null));
            Kpis.Add(new("Matched to an agent", Num(load.MatchedById + load.MatchedByName), $"{load.MatchedById:#,0} by agent ID, {load.MatchedByName:#,0} by name", Term: "agent-registry"));
            Kpis.Add(new("No agent found", Num(load.Unmatched + load.Ambiguous), $"{load.Ambiguous:#,0} with a name several agents share", load.Unmatched + load.Ambiguous > 0 ? "warn" : null, Term: "agent-registry"));
            Kpis.Add(new("Columns not found", Num(missing.Count), missing.Count == 0 ? "the list has every column mapped" : "marked below", missing.Count > 0 ? "warn" : null));
        }
        Panels.Add(new("Last load", new HtmlString($"<p>{E(load is null ? TrackerText.NeverLoaded : TrackerText.LoadSentence(load, When(load.LoadedUtc), false))}</p>"),
            "The nightly read replaces the tracker whole at each load and keeps a line for every load. It reads the list named in the settings file (AgentTrackerSiteUrl, AgentTrackerList, and AgentTrackerAssetList for the reuse catalog); " +
            "Import-AgentTracker.ps1 -Path loads the list's CSV export by hand. Onboarding tracker check and COE Measures show what it found."));

        /* The columns: a box for each field, holding the list column's display name. */
        var rows = string.Concat(columns.Select(c =>
        {
            var label = TrackerFields.Label(c.Field);
            var notFound = c.ColumnName is { } n && missing.Contains(n.Trim());
            var whole = label + " is read from the list column" + (notFound ? " (not found on the list at the last load)" : c.ColumnName is null ? " (not read)" : "");
            return $"<label>{E(whole)}<input type=\"text\" name=\"{E(c.Field)}\" value=\"{E(c.ColumnName)}\" size=\"30\" maxlength=\"{TrackerSettings.MaxColumn}\"" +
                   $"{(notFound ? " aria-invalid=\"true\"" : "")}/>{FieldTip(c.Field, whole)}</label>";
        }));
        Panels.Add(new("Columns", new HtmlString(Form("columns", rows + Button("Save the columns"))),
            "Each field of the tracker and the list column it is read from, by the column's display name as the list shows it. Empty: the field is not read, and the measures that need it say Not recorded yet. " +
            $"A column marked not found was named here but the list did not have it at the last load ({(missing.Count == 0 ? "none" : string.Join(", ", missing))}). " +
            "The agent name is needed; every other field may be left empty. The next nightly read uses the names saved here.", "full"));

        /* The review columns: each is a control; the required ones are what governance compliance asks for. */
        var t = new Table { Headers = ["Review column on the list", "Required for governance compliance", "Changed by", "Changed", ""], EmptyText = "No review columns yet: add the list's own below.", Sortable = false };
        foreach (var c in controls)
            t.Rows.Add([c.ColumnName, c.Required ? "Yes" : "No", c.UpdatedBy, When(c.UpdatedUtc),
                        new HtmlString(InlineForm("removecontrol", Hidden("control", c.ColumnName) + RemoveBox("Remove the review column " + c.ColumnName)))]);
        var add = Form("control",
            Input("control", "Review column (its display name on the list)", null, 30) +
            $"<label><input type=\"checkbox\" name=\"required\" value=\"1\" checked/> Required for governance compliance{FieldTip("required", "Required for governance compliance")}</label>" +
            Button("Add or change"));
        Panels.Add(new("Review columns", new HtmlString(t.Render().Value + "<h3>Add a review column, or change whether it is required</h3>" + add),
            "The list's review columns (security review, data protection review, sign-off), by display name: the nightly read keeps each row's answer to each. " +
            "An answer counts as met when it is one of the answers the rules below set as passing. Governance compliance counts the production rows that meet every required one and have no lifecycle review overdue. " +
            "Giving a column already here again changes whether it is required.", "full"));

        /* The rules. */
        var inputs = string.Concat(TrackerSettings.Rules.Select(r => r.Name switch
        {
            TrackerRules.GroupSharesSetting => Select(r.Name, r.Label, ["Yes", "No"],
                (string.IsNullOrWhiteSpace(settings.GetValueOrDefault(r.Name)) ? TrackerRules.DefaultGroupShares : TrackerRules.Yes(settings.GetValueOrDefault(r.Name))) ? "Yes" : "No"),
            TrackerRules.MinSharedSetting => Input(r.Name, r.Label, settings.GetValueOrDefault(r.Name) is { Length: > 0 } v ? v : TrackerRules.DefaultMinShared.ToString(System.Globalization.CultureInfo.InvariantCulture), 6, "number"),
            TrackerRules.ReviewMonthsSetting => Input(r.Name, r.Label, settings.GetValueOrDefault(r.Name), 4, "number"),
            _ => Input(r.Name, r.Label, settings.GetValueOrDefault(r.Name), 50),
        }));
        Panels.Add(new("Rules", new HtmlString(Form("rules", inputs + Button("Save the rules"))),
            "Lists are separated by semicolons and compared without regard to case. Each value holds 400 characters at most. The review column that makes a row qualified must be one of the review columns above. " +
            "The production environments decide which copy of an agent counts, at the next nightly read; with none, the copies the agent workbook lists as in production. " +
            $"The Agent registry lists an agent no tracker row links to only when it is in a production environment or shared with at least the people set here ({TrackerRules.DefaultMinShared} unless changed); " +
            "a share with a group counts as enough people unless the rules say No, since the agent workbook does not say how many people a group holds.", "full"));
    }

    /// <summary>Saves the columns: every box checked first, then only the fields that changed written, with who and when.</summary>
    public Task<IActionResult> OnPostColumnsAsync() => AdminChangeAsync(async () =>
    {
        if (await Db.ScalarAsync<int>(Has) != 1) throw new ArgumentException("the agent tracker's tables are not in this database yet.");
        var columns = (await Db.QueryAsync<TrackerColumn>("SELECT Field, SortOrder, ColumnName, UpdatedBy, UpdatedUtc FROM dash.AgentTrackerColumn;")).ToList();
        var wanted = new List<(string Field, string? Old, string? New)>();
        foreach (var c in columns)
        {
            if (!Request.Form.ContainsKey(c.Field)) continue;
            var label = TrackerFields.Label(c.Field);
            var v = TrackerSettings.Column(label, Request.Form[c.Field].ToString());
            if (c.Field == "AgentName" && v is null) throw new ArgumentException("the agent name is needed: give the list column the agent's name is read from (Title, on most lists).");
            if (!string.Equals(v, c.ColumnName?.Trim(), StringComparison.Ordinal)) wanted.Add((c.Field, c.ColumnName, v));
        }
        foreach (var w in wanted)
            await Db.ExecuteAsync("UPDATE dash.AgentTrackerColumn SET ColumnName = @v, UpdatedBy = @by, UpdatedUtc = SYSUTCDATETIME() WHERE Field = @f;", new { v = w.New, by = By, f = w.Field });
        return wanted.Count == 0 ? "Nothing changed."
            : "Saved the columns: " + string.Join(", ", wanted.Select(w => $"{TrackerFields.Label(w.Field)} {w.Old ?? "(not read)"} -> {w.New ?? "(not read)"}")) + ". The next nightly read uses them.";
    });

    /// <summary>Adds a review column, or changes whether one is required.</summary>
    public Task<IActionResult> OnPostControlAsync(string? control, string? required) => AdminChangeAsync(async () =>
    {
        if (await Db.ScalarAsync<int>(Has) != 1) throw new ArgumentException("the agent tracker's tables are not in this database yet.");
        var name = TrackerSettings.Column("The review column", control) ?? throw new ArgumentException("give the review column's display name, as the list shows it.");
        var req = required == "1";
        var had = await Db.QueryAsync<(string ColumnName, bool Required)>("SELECT ColumnName, Required FROM dash.AgentTrackerControlColumn WHERE ColumnName = @name;", new { name });
        if (had.FirstOrDefault() is { ColumnName: not null } h)
        {
            if (h.Required == req) return $"Nothing changed: {h.ColumnName} is already {(req ? "required" : "not required")}.";
            await Db.ExecuteAsync("UPDATE dash.AgentTrackerControlColumn SET Required = @req, UpdatedBy = @by, UpdatedUtc = SYSUTCDATETIME() WHERE ColumnName = @name;", new { req, by = By, name });
            return $"The review column {h.ColumnName} is {(req ? "now required" : "no longer required")} for governance compliance.";
        }
        await Db.ExecuteAsync("INSERT INTO dash.AgentTrackerControlColumn (ColumnName, Required, UpdatedBy) VALUES (@name, @req, @by);", new { name, req, by = By });
        return $"Added the review column {name}{(req ? ", required for governance compliance" : "")}. The next nightly read reads it.";
    });

    /// <summary>Removes a review column; not the one the rules count a row as qualified by.</summary>
    public Task<IActionResult> OnPostRemoveControlAsync(string? control) => AdminChangeAsync(async () =>
    {
        if (string.IsNullOrWhiteSpace(control)) throw new ArgumentException("choose a review column to remove.");
        var qualified = (await S.Settings.AllAsync()).GetValueOrDefault(TrackerRules.QualifiedControlSetting);
        if (string.Equals(qualified?.Trim(), control.Trim(), StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"{control.Trim()} is the review column that makes a row qualified (Rules). Clear that rule first.");
        var n = await Db.ExecuteAsync("DELETE FROM dash.AgentTrackerControlColumn WHERE ColumnName = @c;", new { c = control.Trim() });
        if (n == 0) throw new ArgumentException($"{control.Trim()} is not one of the review columns.");
        return $"Removed the review column {control.Trim()}. The answers the last load kept stay until the next nightly read.";
    });

    /// <summary>Saves the rules, each checked (<see cref="TrackerSettings.Clean"/>), with the old and new values for the audit log.</summary>
    public Task<IActionResult> OnPostRulesAsync() => AdminChangeAsync(async () =>
    {
        var reviewColumns = await Db.ScalarAsync<int>(Has) == 1
            ? (await Db.QueryAsync<string>("SELECT ColumnName FROM dash.AgentTrackerControlColumn;")).ToList() : [];
        var now = await S.Settings.AllAsync();
        var values = new Dictionary<string, string?>();
        foreach (var (name, _) in TrackerSettings.Rules)
        {
            if (!Request.Form.ContainsKey(name)) continue;
            var v = TrackerSettings.Clean(name, Request.Form[name].ToString(), reviewColumns);
            /* An empty setting left empty is no change, whether the install stored it as empty text or as nothing. */
            if (v is null && string.IsNullOrWhiteSpace(now.GetValueOrDefault(name))) continue;
            values[name] = v;
        }
        return SettingWriter.Saved(await SettingWriter.SaveAsync(Db, S.Settings, By, values, showValues: true));
    });
}
