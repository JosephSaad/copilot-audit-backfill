using System.Text;
using CopilotInsights.Charts;
using CopilotInsights.Data;
using CopilotInsights.Infrastructure;
using Microsoft.AspNetCore.Html;

namespace CopilotInsights.Pages.Leadership;

/// <summary>
/// Leadership › Business wins: what teams report Copilot changed for them, from the business wins list the nightly run
/// reads, claimed by the team and validated by the center of excellence. The business's own account of value, kept
/// apart: no usage, adoption or license figure reads it, and this page adds no usage figure to it. The whole
/// organization's list, so it is offered to organization-level access alone; who submitted and who validated a win are
/// shown to those who may see names in Leadership, and never in privacy mode.
/// </summary>
public sealed class BusinessWinsModel(PageServices s) : InsightsPage(s)
{
    public override string Title => "Business wins";
    public override string Persona => "Leadership";
    public override bool UsesFilters => false;
    public override bool NeedsWholeOrganization => true;
    public override string Intro => "What teams report Copilot changed for them, from the business wins list: each win is claimed by the team and validated by the center of excellence. " +
        "Wins are the business's own account of value. They are not counted in any adoption, usage or license figure, and no money amount is read.";

    /// <summary>The longest filter value the page reads.</summary>
    const int MaxFilter = 200;

    protected override async Task BuildAsync()
    {
        Stale = null;   // the list's own load says how fresh it is
        if (Warming || ForEmail) return;
        List<BusinessWin> wins;
        BusinessWinLoad? load;
        IReadOnlyList<string> validatedWords;
        using (QueryCache.Off())
        {
            if (await Db.ScalarAsync<int>(BusinessWins.HasSql) != 1)
            {
                Notice ??= await NotSetUpAsync("The business wins cannot be shown yet", "4.1.0", "dash.BusinessWin", "dash.BusinessWinLoad", "dash.BusinessWinColumn");
                return;
            }
            var inventory = await Db.ScalarAsync<int?>("SELECT OBJECT_ID(N'dash.AgentInventory', N'U');") is not null;
            load = (await Db.QueryAsync<BusinessWinLoad>(BusinessWins.LastLoadSql)).FirstOrDefault();
            wins = (await Db.QueryAsync<BusinessWin>(BusinessWins.WinsSql(inventory))).ToList();
            validatedWords = BusinessWins.Words(await S.Settings.StringAsync(BusinessWins.ValidatedWords), BusinessWins.DefaultValidatedWords);
        }
        if (load is null)
        {
            Panels.Add(new("Not loaded yet", new HtmlString($"<p>{E(BusinessWins.NeverLoaded)}</p>"), null));
            return;
        }

        var names = !PrivacyMode && Viewer.NamesIn(Sections.Leadership);
        var validated = wins.Where(w => w.Status == BusinessWins.Validated).ToList();
        var awaiting = wins.Count(BusinessWins.Awaiting);
        var hours = BusinessWins.ValidatedHoursAYear(wins);
        var teams = validated.Where(w => !string.IsNullOrWhiteSpace(w.Team)).Select(w => w.Team!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        Kpis.Add(new("Validated business wins", Num(validated.Count), $"of {wins.Count:#,0} on the list", Href: List("status", BusinessWins.Validated), Term: "validated-win", Metric: "validated-business-wins"));
        Kpis.Add(new("Validated hours a year", Num((double)hours), "from validated wins given in hours a year", Href: List("status", BusinessWins.Validated), Term: "validated-win", Metric: "validated-hours-a-year"));
        Kpis.Add(new("Teams with a validated win", Num(teams), "as the list names them", Href: List("status", BusinessWins.Validated), Term: "validated-win", Metric: "teams-with-a-validated-win"));
        Kpis.Add(new("Wins awaiting validation", Num(awaiting), "claimed or under review: not counted above", awaiting > 0 ? "warn" : null, Href: List("status", "awaiting"), Term: "claimed-win", Metric: "wins-awaiting-validation"));

        /* One win, opened from the list. */
        if (int.TryParse(Request.Query["win"], out var id) && wins.FirstOrDefault(w => w.ItemId == id) is { } one)
            Panels.Add(new(one.Title, new HtmlString(Detail(one, names, validatedWords)), "As the business wins list gives it, at its last nightly read.") { Id = "win" });

        /* Where the validated hours come from, by team. */
        var byTeam = validated.Where(w => w.Unit == "HoursYear" && w.Amount is > 0)
            .GroupBy(w => string.IsNullOrWhiteSpace(w.Team) ? "No team given" : w.Team.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => (Team: g.Key, Hours: g.Sum(w => w.Amount!.Value), Wins: g.Count())).OrderByDescending(x => x.Hours).ToList();
        if (byTeam.Count > 0)
            Panels.Add(new("Validated hours a year by team", Chart.Bars(byTeam.Take(12).Select(x => new Bar(x.Team, (double)x.Hours, List("team", x.Team), $"{x.Wins:#,0} validated {(x.Wins == 1 ? "win" : "wins")}")).ToList(), Fmt.Count, "Validated hours a year by team"),
                "The hours a year each team's validated wins give back, as the teams report them.", "half", Term: "validated-win"));
        var byStatus = new Table
        {
            Headers = ["Status", "Wins"], Numeric = new HashSet<int> { 1 }, Sortable = false,
            Tips = new Dictionary<string, string>
            {
                ["Status"] = "Validated: the center of excellence checked it and gave the date. Under review: it is being checked. Claimed: reported, not checked yet. Rejected: not accepted.",
                ["Wins"] = "Wins on the list with that status.",
            },
            Terms = new Dictionary<string, string> { ["Status"] = Glossary.None, ["Wins"] = "business-win" },
        };
        foreach (var st in new[] { BusinessWins.Validated, BusinessWins.UnderReview, BusinessWins.Claimed, BusinessWins.Rejected })
            byStatus.Rows.Add([new Link(BusinessWins.StatusLabel(st), List("status", st)), wins.Count(w => w.Status == st)]);
        Panels.Add(new("Wins by status", byStatus.Render(), "Only validated wins count in the figures above.", "half", Term: "business-win"));

        /* The list, filtered. */
        var status = Filter("status");
        var team = Filter("team");
        var agentId = Filter("agent");
        var shown = wins.Where(w => status is null || (status == "awaiting" ? BusinessWins.Awaiting(w) : string.Equals(w.Status, status, StringComparison.OrdinalIgnoreCase)))
            .Where(w => team is null || string.Equals(w.Team?.Trim(), team, StringComparison.OrdinalIgnoreCase))
            .Where(w => agentId is null || string.Equals(w.InventoryAgentId, agentId, StringComparison.OrdinalIgnoreCase))
            .OrderBy(w => w.Status == BusinessWins.Validated ? 0 : BusinessWins.Awaiting(w) ? 1 : 2).ThenByDescending(w => w.ValidatedDate ?? w.AchievedDate).ThenBy(w => w.Title, StringComparer.OrdinalIgnoreCase).ToList();
        string[] headers = names
            ? ["Win", "Team", "Use case", "Status", "Kind of value", "Amount", "Achieved", "Validated on", "Agent", "Submitted by", "Validated by"]
            : ["Win", "Team", "Use case", "Status", "Kind of value", "Amount", "Achieved", "Validated on", "Agent"];
        var t = new Table
        {
            Headers = headers, KeepFirstColumn = true, EmptyText = wins.Count == 0 ? "The list has no wins yet." : "No win matches the filters.",
            Tips = new Dictionary<string, string>
            {
                ["Win"] = "The win in a line, as the team wrote it. Opens everything the list says about it.",
                ["Team"] = "The team that had the win, as the list names it.",
                ["Use case"] = "What Copilot was used for, as the list names it.",
                ["Status"] = "Validated only when the list says so and gives the date it was validated; a win called validated with no date is claimed.",
                ["Kind of value"] = "Time, quality, risk, revenue or cost, as the list says. A kind of value, never an amount of money.",
                ["Amount"] = "The hours, count or percent the team gives. An amount in any other unit is not read.",
                ["Achieved"] = "When the team says the win happened.",
                ["Validated on"] = "When the center of excellence validated it.",
                ["Agent"] = "The agent the win names, where the agent inventory has it. Opens the agent.",
                ["Submitted by"] = "Who added the win to the list.",
                ["Validated by"] = "Who validated it, as the list says.",
            },
            Terms = headers.ToDictionary(h => h, h => h == "Status" ? Glossary.None : h == "Win" ? "business-win" : Glossary.None),
        };
        foreach (var w in shown)
        {
            object?[] row = [new Link(w.Title, List("win", w.ItemId.ToString(System.Globalization.CultureInfo.InvariantCulture)) + "#win"), w.Team, w.UseCase,
                StatusText(w, validatedWords), w.ValueType, BusinessWins.AmountText(w), w.AchievedDate, w.ValidatedDate,
                AgentCell(w.AgentName, w.AgentKey, w.InventoryAgentId) ?? w.AgentIdText];
            if (names) row = [.. row, w.SubmittedBy, w.ValidatedBy];
            t.Rows.Add(row);
        }
        CsvTable = t;
        var teamsListed = wins.Select(w => w.Team?.Trim()).Where(x => !string.IsNullOrEmpty(x)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
        Panels.Add(new("Business wins", new HtmlString(FilterForm(status, team, teamsListed!) + t.Render().Value),
            $"{shown.Count:#,0} of {wins.Count:#,0} wins. Validated first, then those awaiting validation, then rejected.", Csv: CsvUrl(), Term: "business-win") { Id = "wins" });

        Panels.Add(new("The list", new HtmlString($"<p>{E(BusinessWins.LoadSentence(load, When(load.LoadedUtc), PrivacyMode))}</p>" +
            (Viewer.IsAdmin ? $"<p><a href=\"{E(Open(BusinessWins.AdminAddress, null) ?? BusinessWins.AdminAddress)}\">Admin › Business wins list</a> sets which list column each field is read from and which statuses mean validated.</p>" : "")),
            "The business keeps the list; the nightly run reads it whole and keeps a copy. A change on the list shows here the morning after."));
    }

    /// <summary>A filter from the address, trimmed and kept short; null when absent.</summary>
    string? Filter(string name)
    {
        var v = Request.Query[name].ToString().Trim();
        return v.Length == 0 ? null : v.Length > MaxFilter ? v[..MaxFilter] : v;
    }

    /// <summary>This page with one filter set (the list's status, a team, a win), the other filters dropped.</summary>
    string List(string name, string value) => $"{BusinessWins.Address}?{name}={Uri.EscapeDataString(value)}{TenantQuery}";

    /// <summary>The status as the list shows it, saying why a win the list calls validated is counted as claimed.</summary>
    static string StatusText(BusinessWin w, IReadOnlyList<string> validatedWords) =>
        BusinessWins.ValidatedWithoutDate(w, validatedWords.ToList()) ? "Claimed (no validation date yet)" : BusinessWins.StatusLabel(w.Status);

    /// <summary>The filters: a status and a team, as a form that asks this page, so it works without script.</summary>
    string FilterForm(string? status, string? team, IReadOnlyList<string> teams)
    {
        var sb = new StringBuilder($"<form method=\"get\" action=\"{E(BusinessWins.Address)}\" class=\"filters inline\">");
        if (TenantQuery.Length > 0) sb.Append(Hidden("tenant", Request.Query["tenant"].ToString()));
        sb.Append($"<label>{LabelWithTip("status", "Status")}<select name=\"status\"><option value=\"\">Every status</option>");
        foreach (var (v, l) in new[] { (BusinessWins.Validated, "Validated"), ("awaiting", "Awaiting validation"), (BusinessWins.UnderReview, "Under review"), (BusinessWins.Claimed, "Claimed"), (BusinessWins.Rejected, "Rejected") })
            sb.Append($"<option value=\"{v}\"{(string.Equals(status, v, StringComparison.OrdinalIgnoreCase) ? " selected" : "")}>{E(l)}</option>");
        sb.Append("</select></label>");
        sb.Append($"<label>{LabelWithTip("team", "Team")}<select name=\"team\"><option value=\"\">Every team</option>");
        foreach (var x in teams)
            sb.Append($"<option{(string.Equals(team, x, StringComparison.OrdinalIgnoreCase) ? " selected" : "")}>{E(x)}</option>");
        sb.Append("</select></label><button type=\"submit\" class=\"btn\">Show</button></form>");
        return sb.ToString();
    }

    /// <summary>Everything the list says about one win.</summary>
    string Detail(BusinessWin w, bool names, IReadOnlyList<string> validatedWords)
    {
        var g = Glossary.Current;
        var sb = new StringBuilder("<dl class=\"wfacts\">");
        void Row(string label, string? html) { if (!string.IsNullOrWhiteSpace(html)) sb.Append($"<dt>{E(label)}</dt><dd>{html}</dd>"); }
        Row("Status", E(StatusText(w, validatedWords)) + (w.ListStatus is { } ls && !string.Equals(ls.Trim(), BusinessWins.StatusLabel(w.Status), StringComparison.OrdinalIgnoreCase) ? $" <span class=\"muted\">(the list says {E(ls)})</span>" : ""));
        Row("Team", E(w.Team));
        Row("Use case", E(w.UseCase));
        Row("Outcome", E(w.Outcome));
        Row("Kind of value", E(w.ValueType));
        Row("Amount", E(BusinessWins.AmountText(w)) +
                      (w.Unit is null && !string.IsNullOrWhiteSpace(w.UnitText) ? E($"Not read: the list gives the unit \"{w.UnitText}\", which is not hours, a count or a percent.") : ""));
        Row("Achieved", w.AchievedDate is { } a ? E(a.ToString("d MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture)) : null);
        Row("Validated on", w.ValidatedDate is { } v ? E(v.ToString("d MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture)) : null);
        if (names) { Row("Validated by", E(w.ValidatedBy)); Row("Submitted by", E(w.SubmittedBy)); }
        Row("Copilot app", E(w.CopilotApp));
        var agent = AgentCell(w.AgentName, w.AgentKey, w.InventoryAgentId);
        Row("Agent", agent is Link l ? $"<a href=\"{E(l.Href)}\">{E(l.Text)}</a>" : !string.IsNullOrWhiteSpace(w.AgentIdText) ? E(w.AgentIdText) + " <span class=\"muted\">(not in the agent inventory)</span>" : null);
        var metrics = BusinessWins.MetricRefs(w.MetricRefs).Select(r => g.ByRef(r).FirstOrDefault() is { Kind: "metric" } hit && g.Metric(hit.Key) is { } m
            ? $"<a href=\"{E(GlossaryFeedback.MetricHref(m))}\">{E(m.Ref)} {E(m.Name)}</a>" : E(r) + " <span class=\"muted\">(not in the metric directory)</span>").ToList();
        Row("Metrics it bears on", metrics.Count == 0 ? null : string.Join(", ", metrics));
        Row("Evidence", BusinessWins.EvidenceHref(w.Evidence) is { } href ? $"<a href=\"{E(href)}\" rel=\"noopener noreferrer\" target=\"_blank\">{E(w.Evidence)}</a>" : E(w.Evidence));
        return sb.Append("</dl>").ToString();
    }
}
