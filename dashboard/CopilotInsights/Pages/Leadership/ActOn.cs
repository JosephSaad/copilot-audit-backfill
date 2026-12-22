using CopilotInsights.Data;
using CopilotInsights.Infrastructure;
using Microsoft.AspNetCore.Html;

namespace CopilotInsights.Pages.Leadership;

/// <summary>
/// What the other reports say to do, on one page: each finding with how many it covers, why it matters, and the report
/// that has the detail. Counts only; the names behind a count stay on the report it links to, with that report's role.
/// A finding of none is left out, so an empty page is good news.
/// </summary>
public sealed class ActOnModel(PageServices s, Metrics metrics, OpsReports reports, CostData costs) : InsightsPage(s)
{
    public override string Title => "What to act on";
    public override string Persona => "Leadership";
    public override string Intro => "What the other reports say to do, in one list: each finding with how many it covers, why it matters and where the detail is. Counts only: no one is named.";

    protected override async Task BuildAsync()
    {
        var offered = Nav.For(Viewer, PrivacyMode, hidden: HiddenReports).SelectMany(g => g.Pages.Select(p => (Group: g, Page: p))).ToList();
        /* Where the detail is: a link when this viewer may open the report, else its name and the role it needs. */
        object Where(string path)
        {
            if (offered.FirstOrDefault(x => x.Page.Path == path) is { Page: not null } hit)
                return new Link($"{hit.Group.Persona} › {hit.Page.Title}", Ctx.Url(path));
            var g = Nav.Groups.FirstOrDefault(x => x.Pages.Any(p => p.Path == path));
            var page = g?.Pages.First(p => p.Path == path);
            var role = page?.Role ?? g?.Role;
            return g is null ? "" : $"{g.Persona} › {page!.Title}" + (role is null ? "" : $" (needs the {role} role)");
        }

        var t = new Table { Headers = ["Finding", "How many", "Why it matters", "Where the detail is"], Numeric = new HashSet<int> { 1 }, Sortable = false,
            EmptyText = "Nothing to act on in this part of the organization: no idle licenses, nobody waiting for one, no target behind." };
        void Add(string finding, int count, string why, string path) { if (count > 0) t.Rows.Add([finding, count, why, Where(path)]); }

        /* The sources read at once, as Usage by license does: each is a report's own figures, on its own connection,
           and one after another the page took 8 seconds uncached at the demo's size, the Costs and savings build alone half. */
        var wholeCosts = Ctx.Root is null && (Viewer.OrgWide || Viewer.Has(Roles.Licensing));
        var countsTask = reports.ActionCountsAsync(Ctx);
        var nonHumanTask = NonHuman.AllAsync(Db, S.Settings, Ctx.Scope("ld.UserKey"), Ctx.Args());
        var unitsTask = metrics.UnitsAsync(Ctx);
        var targetsTask = reports.TargetsAsync(Ctx);
        var costsTask = wholeCosts ? costs.BuildAsync(Ctx) : null;
        /* One period total: the trend's points add up to it, without reading the license days for each point. */
        var signalsTask = Viewer.Has(Roles.Security) ? metrics.PeriodSumsAsync(Ctx) : null;
        await Task.WhenAll(new Task?[] { countsTask, nonHumanTask, unitsTask, targetsTask, costsTask, signalsTask }.OfType<Task>());

        var counts = await countsTask;
        int revoke = counts.GetValueOrDefault("revoke"), train = counts.GetValueOrDefault("train"), upgrade = counts.GetValueOrDefault("upgrade");
        /* Each list's own days, whatever the period: revoke the unused-after days, train and upgrade the last 30. */
        Kpis.Add(new("Licenses to revoke", Num(revoke), $"the last {Ctx.InactiveDays} days", Href: Open("/forecasting/actions", extra: "kind=revoke"), Term: "revoke", Metric: "licenses-to-revoke"));
        Kpis.Add(new("License holders to train", Num(train), "the last 30 days", Href: Open("/forecasting/actions", extra: "kind=train"), Term: "train", Metric: "license-holders-to-train"));
        Kpis.Add(new("People ready for a license", Num(upgrade), "heavy users of Copilot Chat, the last 30 days", Href: Open("/forecasting/actions", extra: "kind=upgrade"), Term: "give-a-copilot-license", Metric: "people-ready-for-a-license"));

        Add("Licenses to revoke", revoke,
            "Each is a license paid for and not used: revoke it, or find out what is in the way.", "/forecasting/actions");
        Add("License holders to train", train,
            "A short training session or a champion usually turns light use into a habit.", "/forecasting/actions");
        Add("People ready for a license: heavy users of Copilot Chat without a license", upgrade,
            "They have shown they will use it: the first people to give a freed license to.", "/forecasting/actions");

        var nonHuman = (await nonHumanTask).Count;
        Add("Licenses on non-person accounts", nonHuman,
            "A policy breach, and a license nobody can use: service, shared, test and guest accounts.", "/licensing/non-person");

        /* The units one level below with the lowest adoption, among those large enough to show. */
        var units = SmallGroups.Shown(await unitsTask, u => u.People, Ctx.MinGroupSize).Where(u => u.Licensed >= Ctx.MinGroupSize).ToList();
        if (units.Count > 1)
        {
            var overall = units.Sum(u => u.Licensed) is var l and > 0 ? units.Sum(u => u.ActiveLicensed) / (double)l : 0;
            var behind = units.Where(u => u.ActiveLicensed / (double)u.Licensed < overall - 0.10).OrderBy(u => u.ActiveLicensed / (double)u.Licensed).ToList();
            if (behind.Count > 0)
                t.Rows.Add([$"Parts of the organization more than 10 points under the adoption of {Here} ({Pct(overall)})", behind.Count,
                    "Lowest first: " + string.Join("; ", behind.Take(3).Select(u => $"{u.Name} {Pct(u.ActiveLicensed / (double)u.Licensed)}")) + (behind.Count > 3 ? "; and others." : "."),
                    Where("/leadership/org")]);
        }

        var targets = await targetsTask;
        Add("Adoption targets behind their line or missed", targets.Count(x => x.Status is "Behind" or "Missed"),
            "A target behind its line needs its push now, not at the deadline.", "/adoption/targets");

        /* What could be saved: Costs and savings is the organization's, so its findings show to those who see the
           whole of it, or hold the Licensing role, and only when the page shows the whole organization. */
        if (costsTask is not null)
        {
            var v = await costsTask;
            var save = v.Opportunities.Where(o => o.Kind == OpportunityKind.Save).ToList();
            if (save.Count > 0)
                t.Rows.Add([$"Savings found in AI and automation: {CostRules.Money(Math.Round(v.Saving), v.Currency)} a month", save.Count,
                    $"{v.Saving / Math.Max(1, v.Spend):P0} of the spend. The largest: {save[0].Title} ({CostRules.Money(Math.Round(save[0].Saving), v.Currency)} a month).", Where("/leadership/costs")]);
            /* No suite moves (E7 to E5, E5 to E3) here: the client said they are not a fit for this project. */
        }

        /* The security signals are the Security section's: counted here for its holders only, as on the board pack. */
        if (signalsTask is not null)
        {
            var sums = await signalsTask;
            Add("Jailbreak attempts and prompt injections in the period", (int)Math.Min(int.MaxValue, sums.Jailbreak + sums.Injection),
                "Each is flagged by Microsoft in the audit record, and waits for triage.", "/security/flags");
        }

        CsvTable = t;
        Panels.Add(new("Findings", t.Render(),
            $"For {Here}. The three license findings look at fixed days whatever the period chosen, as Forecasting › Upgrade, train or revoke does: the last 30 for train and upgrade, the last {Ctx.InactiveDays} for revoke. The rest follow the period, {Ctx.PeriodLabel}. " +
            "A finding with nothing to report is left out. A report you cannot open is named with the role it needs.", "full", CsvUrl()));
    }
}
