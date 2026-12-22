using CopilotInsights.Infrastructure;

namespace CopilotInsights.Pages;

/// <summary>
/// A view inside a page: the same page with a choice made on it (Agent inventory's agents not shared, say), reached by
/// adding <paramref name="Query"/> to the page's address. <paramref name="OffKey"/> is the address the view had as a
/// page of its own, by which Admin › Reports shown still turns it off (<see cref="HiddenReports.Parts"/>).
/// </summary>
public sealed record NavView(string Title, string Query, string What, string? OffKey = null);

/// <summary>
/// The views inside pages that Find a report offers by name. The menu lists pages, so a view was found only by someone
/// who already knew which page held it. Each is written here once, with the address that opens it; a test checks that
/// its page is in the menu and that the page still reads the choice the address makes.
/// </summary>
public static class NavViews
{
    public static readonly IReadOnlyDictionary<string, NavView[]> Views = new Dictionary<string, NavView[]>(StringComparer.OrdinalIgnoreCase)
    {
        ["/agents/inventory"] =
        [
            new("Shared agents", "show=shared", "The agents at least one person or group can view or edit, the most used first.", "/agents/shared"),
            new("Agents not shared", "show=unshared", "The agents nobody is recorded as able to view or edit, the most used first.", "/agents/unshared"),
            new("Agents in production", "show=production", "The agents the workbook lists as in production, with their channels.", "/agents/production"),
            new("Agents not used", "only=unused", "The current agents nobody used in the period, autonomous ones left out."),
        ],
        ["/agents/registry"] =
        [
            new("Onboarded agents, most used first", "on=tracker&s=most", "The onboarding tracker's agents ranked by their interactions in the period."),
        ],
        ["/agents/sharing"] =
        [
            new("Agents now shared", "change=now", "Agents not shared in the first month and shared in the second."),
            new("Agents no longer shared", "change=stopped", "Agents shared in the first month and not in the second."),
            new("Agents shared with more", "change=more", "Agents whose viewers or editors rose between the two months."),
            new("Agents shared with fewer", "change=fewer", "Agents whose viewers or editors fell between the two months."),
        ],
        ["/platforms/foundry/deployments"] =
        [
            new("Idle deployments", "show=" + CopilotInsights.Data.PlatformRules.Idle, "Model deployments no request has reached in the unused-after days (28 unless changed)."),
            new("Deployments retiring soon", "show=" + CopilotInsights.Data.PlatformRules.Retiring, "Deployments whose model retires within the warning period."),
            new("Provisioned capacity under-used", "show=" + CopilotInsights.Data.PlatformRules.PtuLow, "Provisioned deployments using little of the capacity paid for."),
        ],
        ["/platforms/github/seats"] =
        [
            new("Idle GitHub Copilot seats", "show=idle", "Seats with no activity in the unused-after days (28 unless changed), counted from the data's last day."),
            new("GitHub Copilot seats never used", "show=never", "Seats assigned and never used."),
            new("GitHub Copilot seats held by people who have left", "show=left", "Seats on accounts that are disabled or gone from the directory."),
            new("GitHub Copilot seats with no person matched", "show=unmatched", "Seats whose GitHub account matches nobody in the directory."),
        ],
        ["/forecasting/actions"] =
        [
            new("People ready for a license", "kind=upgrade", "People with no license who already rely on Copilot Chat."),
            new("License holders to train", "kind=train", "People who hold a license and barely use it."),
            new("Licenses to revoke", "kind=revoke", "People who hold a license and have not used it in the unused-after days (28 unless changed)."),
        ],
    };

    /// <summary>The views of a page that are not turned off, in the order written.</summary>
    public static IEnumerable<NavView> Of(string? path, IReadOnlySet<string>? hidden = null) =>
        path is not null && Views.TryGetValue(path.Length > 1 ? path.TrimEnd('/') : path, out var views)
            ? views.Where(v => v.OffKey is null || !HiddenReports.Is(hidden, v.OffKey)) : [];

    /// <summary>Every key a view sets in an address: show, only, change, kind and the rest.</summary>
    static readonly HashSet<string> Keys = Views.Values.SelectMany(v => v).SelectMany(v => v.Query.Split('&')).Select(kv => kv.Split('=')[0])
        .ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// A view's address from its page's, which may already carry the filters kept from the page before. A choice kept
    /// there that a view makes (the page is already on another of its views) is dropped first: a page reads the first
    /// value of a key, so the view asked for would open the one already shown.
    /// </summary>
    public static string Href(string pageHref, NavView view)
    {
        var at = pageHref.IndexOf('?');
        var kept = at < 0 ? [] : pageHref[(at + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries).Where(kv => !Keys.Contains(kv.Split('=')[0])).ToList();
        return (at < 0 ? pageHref : pageHref[..at]) + "?" + string.Join("&", kept.Append(view.Query));
    }
}

/// <summary>
/// What's new, on the start page: the few reports and views added lately, each a link, shown to whoever may open them.
/// Rewritten at each release that adds a report or a view (tools\dev\README.md has it on the checklist); what was new
/// before then is in Help.
/// </summary>
public static class WhatsNew
{
    /// <param name="Path">The page, as the menu lists it.</param>
    /// <param name="Query">The view inside it, as <see cref="NavView.Query"/>; null for the page itself.</param>
    public sealed record Item(string Title, string Path, string? Query, string What);

    public static readonly IReadOnlyList<Item> Items =
    [
        new("Business wins from your SharePoint list", "/leadership/wins", null, "The wins teams report Copilot gave them, read each night from the list the business keeps: validated wins and their hours a year by team, with claimed ones shown apart and never added into usage."),
        new("Find a person by last name or email", "/compliance/person", null, "Type three letters of a first name, a last name or an email address in any box that takes a person; the list shows each person's department and address. Their record says plainly whether they hold a Copilot license today."),
        new("Every figure says how it is calculated", "/adoption", null, "Choose How it's calculated under a figure, or Terms on this page: each figure names its metric, with its number, its calculation and where its data comes from."),
        new("One meaning for every word", "/leadership", null, "Each word on the reports, the weekly email and Power BI has one definition, behind the (i) icons and on the Glossary page at the top; renamed labels are in the release notes."),
        new("Ask about a definition", "/licensing/unused", null, "Under every entry in Terms on this page: was it Useful, Not useful or Vague, and a question or a better wording for the Center of Excellence to review."),
        new("Find a report finds views", "/agents/inventory", "show=unshared", "Type \"not shared\", \"idle\" or \"revoke\" in Find a report: views inside a page are now listed under it, such as Agents not shared."),
    ];

    /// <summary>
    /// The items a person may open: the page is in their menu (<paramref name="groups"/>, which has their sections, the
    /// reports turned off and the beta ones already taken out), and the view is not turned off.
    /// </summary>
    public static IReadOnlyList<(Item Item, string Href)> For(IReadOnlyList<NavGroup> groups, IReadOnlySet<string>? hidden)
    {
        var open = groups.SelectMany(g => g.Pages).Select(p => p.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var list = new List<(Item, string)>();
        foreach (var i in Items.Where(i => open.Contains(i.Path)))
        {
            if (i.Query is null) { list.Add((i, i.Path)); continue; }
            var view = NavViews.Of(i.Path, hidden).FirstOrDefault(v => v.Query == i.Query);
            if (view is not null) list.Add((i, NavViews.Href(i.Path, view)));
        }
        return list;
    }
}
