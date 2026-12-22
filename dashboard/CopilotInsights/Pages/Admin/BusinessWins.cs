using CopilotInsights.Data;
using CopilotInsights.Infrastructure;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc;

namespace CopilotInsights.Pages.Admin;

/// <summary>
/// Admin › Business wins: how the nightly read reads the business wins list. Which list column each field is read from
/// (by its display name), and which of the list's statuses mean validated, under review and rejected. The last load,
/// with what it could not read, is at the top. The list itself is the business's: nothing here changes a win.
/// </summary>
public sealed class BusinessWinsAdminModel(PageServices s) : AdminPage(s)
{
    public override string Title => "Business wins list";
    public override string Intro => "How the nightly read reads the business wins list (a SharePoint list the business keeps): which list column each field is read from, " +
        "and which statuses mean validated, under review and rejected. The settings file names the list itself (BusinessWinsList; BusinessWinsSiteUrl, else the agent onboarding tracker's site).";

    /// <summary>The status settings, in the page's order, with their labels.</summary>
    static readonly (string Name, string Label)[] StatusRules =
    [
        (BusinessWins.ValidatedWords, "Statuses that mean validated"),
        (BusinessWins.ReviewWords, "Statuses that mean under review"),
        (BusinessWins.RejectedWords, "Statuses that mean rejected"),
    ];

    string By => Viewer.Upn ?? Viewer.WindowsName;

    protected override async Task BuildAsync()
    {
        ShowDone();
        if (await Db.ScalarAsync<int>(BusinessWins.HasSql) != 1)
        {
            Notice ??= await NotSetUpAsync("The business wins list cannot be set up yet", "4.1.0", "dash.BusinessWin", "dash.BusinessWinLoad", "dash.BusinessWinColumn");
            return;
        }
        var load = (await Db.QueryAsync<BusinessWinLoad>(BusinessWins.LastLoadSql)).FirstOrDefault();
        var columns = (await Db.QueryAsync<BusinessWinColumn>("SELECT Field, SortOrder, ColumnName, UpdatedBy, UpdatedUtc FROM dash.BusinessWinColumn ORDER BY SortOrder, Field;")).ToList();
        var settings = await S.Settings.AllAsync();
        var missing = new HashSet<string>(load?.MissingColumns() ?? [], StringComparer.OrdinalIgnoreCase);

        Kpis.Add(new("Last load", load is null ? "Never" : When(load.LoadedUtc), load is null ? "the nightly read has not loaded the list" : load.Source == "File" ? "from the list's file" : "read from SharePoint",
            Term: "nightly-load", Metric: Glossary.None));
        if (load is not null)
        {
            Kpis.Add(new("Wins read", Num(load.RowsRead), load.RowsSkipped > 0 ? $"{load.RowsSkipped:#,0} rows left out" : null, Term: "business-win", Metric: Glossary.None));
            Kpis.Add(new("Called validated with no date", Num(load.ValidatedNoDate), "counted as claimed until the list gives the date", load.ValidatedNoDate > 0 ? "warn" : null, Term: "claimed-win", Metric: Glossary.None));
            Kpis.Add(new("Agent IDs not in the inventory", Num(load.AgentsUnmatched), $"{load.AgentsMatched:#,0} found", load.AgentsUnmatched > 0 ? "warn" : null, Term: Glossary.None, Metric: Glossary.None));
            Kpis.Add(new("Columns not found", Num(missing.Count), missing.Count == 0 ? "the list has every column mapped" : "marked below", missing.Count > 0 ? "warn" : null, Term: Glossary.None, Metric: Glossary.None));
        }
        Panels.Add(new("Last load", new HtmlString($"<p>{E(load is null ? BusinessWins.NeverLoaded : BusinessWins.LoadSentence(load, When(load.LoadedUtc), false))}</p>" +
            $"<p><a href=\"{E(Open(BusinessWins.Address) ?? BusinessWins.Address)}\">Leadership › Business wins</a> shows the wins.</p>"),
            "The nightly read replaces the wins whole at each load and keeps a line for every load. Import-BusinessWins.ps1 -Path loads the list's CSV export by hand; " +
            "Add-BusinessWinColumns.ps1 adds the columns the read looks for to the list, run by the list's owner."));

        var rows = string.Concat(columns.Select(c =>
        {
            var label = BusinessWins.FieldLabel(c.Field);
            var notFound = c.ColumnName is { } n && missing.Contains(n.Trim());
            var whole = label + " is read from the list column" + (notFound ? " (not found on the list at the last load)" : c.ColumnName is null ? " (not read)" : "");
            return $"<label>{E(whole)}<input type=\"text\" name=\"{E(c.Field)}\" value=\"{E(c.ColumnName)}\" size=\"30\" maxlength=\"{BusinessWins.MaxColumn}\"" +
                   $"{(notFound ? " aria-invalid=\"true\"" : "")}/>{FieldTip(c.Field, whole)}</label>";
        }));
        Panels.Add(new("Columns", new HtmlString(Form("columns", rows + Button("Save the columns"))),
            "Each field and the list column it is read from, by the column's display name as the list shows it. Empty: the field is not read. " +
            $"A column marked not found was named here but the list did not have it at the last load ({(missing.Count == 0 ? "none" : string.Join(", ", missing))}). " +
            "The win's title is needed; every other field may be left empty. The next nightly read uses the names saved here.", "full"));

        var inputs = string.Concat(StatusRules.Select(r => Input(r.Name, r.Label, settings.GetValueOrDefault(r.Name), 50)));
        Panels.Add(new("Statuses", new HtmlString(Form("statuses", inputs + Button("Save the statuses"))),
            "The list's own status words, separated by semicolons and compared without regard to case. A win is validated only when its status is one of the validated words and the list gives the date it was validated. " +
            "Any status not listed here counts as claimed. Each list needs at least one word. The next nightly read uses them.", "full"));
    }

    /// <summary>Saves the columns: every box checked first, then only the fields that changed written, with who and when.</summary>
    public Task<IActionResult> OnPostColumnsAsync() => AdminChangeAsync(async () =>
    {
        if (await Db.ScalarAsync<int>(BusinessWins.HasSql) != 1) throw new ArgumentException("the business wins tables are not in this database yet.");
        var columns = (await Db.QueryAsync<BusinessWinColumn>("SELECT Field, SortOrder, ColumnName, UpdatedBy, UpdatedUtc FROM dash.BusinessWinColumn;")).ToList();
        var wanted = new List<(string Field, string? Old, string? New)>();
        foreach (var c in columns)
        {
            if (!Request.Form.ContainsKey(c.Field)) continue;
            var label = BusinessWins.FieldLabel(c.Field);
            var v = TrackerSettings.Column(label, Request.Form[c.Field].ToString());
            if (c.Field == "Title" && v is null) throw new ArgumentException("the win's title is needed: give the list column it is read from (Title, on most lists).");
            if (!string.Equals(v, c.ColumnName?.Trim(), StringComparison.Ordinal)) wanted.Add((c.Field, c.ColumnName, v));
        }
        foreach (var w in wanted)
            await Db.ExecuteAsync("UPDATE dash.BusinessWinColumn SET ColumnName = @v, UpdatedBy = @by, UpdatedUtc = SYSUTCDATETIME() WHERE Field = @f;", new { v = w.New, by = By, f = w.Field });
        return wanted.Count == 0 ? "Nothing changed."
            : "Saved the columns: " + string.Join(", ", wanted.Select(w => $"{BusinessWins.FieldLabel(w.Field)} {w.Old ?? "(not read)"} -> {w.New ?? "(not read)"}")) + ". The next nightly read uses them.";
    });

    /// <summary>Saves the status words, each list trimmed and each word once; a word may mean one status only.</summary>
    public Task<IActionResult> OnPostStatusesAsync() => AdminChangeAsync(async () =>
    {
        var values = new Dictionary<string, string?>();
        var seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, label) in StatusRules)
        {
            if (!Request.Form.ContainsKey(name)) continue;
            var words = Request.Form[name].ToString().Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var w in words)
            {
                if (w.Any(char.IsControl)) throw new ArgumentException($"{label}: a status cannot hold a line break.");
                if (seen.TryGetValue(w, out var other)) throw new ArgumentException($"\"{w}\" is in both \"{other}\" and \"{label}\": a status means one thing.");
                seen[w] = label;
            }
            var v = words.Count == 0 ? null : string.Join(";", words);
            if (v is { Length: > TrackerSettings.MaxValue }) throw new ArgumentException($"{label}: keep it to {TrackerSettings.MaxValue} characters.");
            /* Each list keeps at least one word: an empty setting would read as its default words at the next load. */
            if (v is null) throw new ArgumentException($"{label}: give at least one status. A list left empty would be read with its starting words.");
            values[name] = v;
        }
        return SettingWriter.Saved(await SettingWriter.SaveAsync(Db, S.Settings, By, values, showValues: true));
    });
}
