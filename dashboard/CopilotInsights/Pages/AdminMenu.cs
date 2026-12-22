using CopilotInsights.Infrastructure;
using CopilotInsights.Pages.Admin;

namespace CopilotInsights.Pages;

/// <summary>
/// One link of an Admin entry: a page, or one tab of a page whose tabs are listed beside the entry's other pages.
/// <see cref="Right"/> is the page that must be open to the viewer for the link to be offered: an Admin page's address as
/// a limited Admin grant stores it, or a Workbench page's address as the Workbench's menu lists it.
/// </summary>
public sealed record AdminItem(string Label, string Right, string Path, string? Tab = null)
{
    public string Href => Tab is null ? Path : Path + "?tab=" + Tab;
}

/// <summary>An entry of the Admin menu: a few pages that belong together, listed across the top of each of them.</summary>
public sealed record AdminEntry(string Title, string What, IReadOnlyList<AdminItem> Items);

/// <summary>
/// The Admin section of the menu: six entries in place of a page each. Every Admin page keeps its address and its rule;
/// an entry is offered when one of its pages is open to the viewer, and lists only those. For an administrator the
/// Workbench's admin pages are entries' pages too, each open to whoever the Workbench opens it to. Someone with none of
/// the dashboard's own Admin pages is no administrator and has no Admin section: the setup pages a seat role opens stay
/// in the section the Workbench lists them in. Pure, for the tests.
/// </summary>
public static class AdminMenu
{
    public const string Persona = "Admin";
    const string W = global::Governance.Web.Infrastructure.WorkbenchSetup.PathPrefix + "/Admin";

    static AdminItem Page(string path) => new(Nav.Groups.First(g => g.Persona == Persona).Pages.First(p => p.Path == path).Title, path, path);

    static IEnumerable<AdminItem> Tabs(string path, IReadOnlyList<PageTab> parts, Func<string, string>? right = null) =>
        parts.Select(t => new AdminItem(t.Label, right?.Invoke(t.Key) ?? path, path, t.Key));

    public static readonly IReadOnlyList<AdminEntry> Entries =
    [
        new("Health", "Is the data fresh and complete, and who did what: the pipeline, the directory, certificates and sources, report speed and the audit log.",
            [.. Tabs("/admin/health", HealthModel.Parts), Page("/admin/audit")]),
        new("Access", "Who sees what: people and groups, profiles, the rules for everyone, one person's access worked out, and the seat management roles.",
            [.. Tabs(AccessModel.Address, AccessModel.Parts, AccessModel.RightOf), new("Seat management roles", W + "/Roles", W + "/Roles")]),
        new("Directory and names", "Directory quality, reference data, value names, classifications and events, and training records.",
            [Page("/admin/directory"), Page("/admin/reference"), Page("/admin/values"), Page("/admin/classifications"), Page("/admin/training")]),
        new("Email and alerts", "How email is sent, who hears about what, the digests, and the scheduled extracts.",
            [Page("/admin/email"), Page("/admin/notifications"), Page("/admin/extracts")]),
        new("Settings", "Targets and assumptions, privacy and retention, the reports shown, the agent tracker, glossary feedback, and the seat management settings.",
            [Page("/admin/assumptions"), Page("/admin/privacy"), Page("/admin/reports"), Page("/admin/agent-tracker"), Page("/admin/glossary-feedback"), new("Seat management settings", W + "/Settings", W + "/Settings")]),
        /* Hierarchy mapping stays with the seat reports: the people who read those open it, and they are not administrators. */
        new("Seat management setup", "The seat groups; with the whole Workbench, its RACI, workflows, service levels, notices, connections, intake and wording too.",
            [new("Seat groups", W + "/SeatGroups", W + "/SeatGroups"),
             new("RACI", W + "/Raci", W + "/Raci"), new("Workflows", W + "/Workflows", W + "/Workflows"), new("SLAs and escalation", W + "/Sla", W + "/Sla"),
             new("Notifications", W + "/Notifications", W + "/Notifications"), new("Integrations", W + "/Integrations", W + "/Integrations"),
             new("Intake switch", W + "/Intake", W + "/Intake"), new("Wording", W + "/Text", W + "/Text")]),
    ];

    /// <summary>With the whole Workbench rather than seats only, its pages are named for it.</summary>
    public static string Named(string label, bool seatsOnly) => seatsOnly ? label : label.Replace("Seat management", "Workbench", StringComparison.Ordinal);

    static readonly HashSet<string> Rights = Entries.SelectMany(e => e.Items).Select(i => i.Right).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether a link is to one of the dashboard's own Admin pages, which only an administrator opens, and not to a Workbench page.</summary>
    static bool Own(AdminItem i) => !i.Right.StartsWith(W, StringComparison.OrdinalIgnoreCase);

    /// <summary>The menu as it is shown, and each Admin entry with the links this viewer has.</summary>
    public sealed record Arranged(IReadOnlyList<NavGroup> Groups, IReadOnlyList<(AdminEntry Entry, IReadOnlyList<AdminItem> Items)> Admin, bool SeatsOnly);

    /// <summary>
    /// The menu's sections with Admin as its entries. <paramref name="groups"/> holds what the viewer may open (Nav.For and
    /// the Workbench's sections), so nothing is offered here that was not offered there: a page of an entry leaves the
    /// section it was listed in and is reached through its entry. A viewer with no Admin page of the dashboard's own
    /// keeps the sections as they were given: the heading Admin over a seat role's setup pages read as a right they do not have.
    /// </summary>
    public static Arranged Arrange(IReadOnlyList<NavGroup> groups, bool seatsOnly = true)
    {
        var open = groups.SelectMany(g => g.Pages).Select(p => p.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        /* The entries by name, A to Z, and the links of each by name too. */
        var admin = Entries.OrderBy(e => Named(e.Title, seatsOnly), StringComparer.OrdinalIgnoreCase)
            .Select(e => (Entry: e, Items: (IReadOnlyList<AdminItem>)e.Items.Where(i => open.Contains(i.Right)).OrderBy(i => Named(i.Label, seatsOnly), StringComparer.OrdinalIgnoreCase).ToList()))
            .Where(x => x.Items.Count > 0).ToList();
        if (!admin.Any(x => x.Items.Any(Own))) return new(groups, [], seatsOnly);
        var shown = groups.Where(g => g.Persona != Persona)
            .Select(g => g with { Pages = g.Pages.Where(p => !Rights.Contains(p.Path)).ToList() }).Where(g => g.Pages.Count > 0).ToList();
        if (admin.Count > 0)
            shown.Add(new NavGroup(Persona, "Dashboard administrators", admin.Select(x => new NavPage(Named(x.Entry.Title, seatsOnly), x.Items[0].Href, Admin: true)).ToList()));
        return new(shown, admin, seatsOnly);
    }

    /// <summary>The entry a page belongs to: by its address, a Workbench page with whatever follows it.</summary>
    public static AdminEntry? EntryAt(string? path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        var at = path.TrimEnd('/');
        return Entries.FirstOrDefault(e => e.Items.Any(i => Is(i, at)));
    }

    static bool Is(AdminItem i, string at) =>
        string.Equals(i.Path, at, StringComparison.OrdinalIgnoreCase) || (i.Path.StartsWith(W, StringComparison.OrdinalIgnoreCase) && at.StartsWith(i.Path + "/", StringComparison.OrdinalIgnoreCase));

    /// <summary>Where a page of an entry is, for the line above its title: Admin, then the entry.</summary>
    public static string Crumb(string? path, bool seatsOnly = true) => EntryAt(path) is { } e ? Persona + " \u203a " + Named(e.Title, seatsOnly) : Persona;

    /// <summary>The entry a page belongs to in this viewer's menu: none where their menu has no such entry, as for someone who is no administrator.</summary>
    public static AdminEntry? EntryAt(Arranged menu, string? path) => EntryAt(path) is { } e && menu.Admin.Any(x => x.Entry == e) ? e : null;

    /// <summary>
    /// Where a Workbench page is for this viewer, for the line above its title: Admin and its entry where their menu has
    /// that entry, else the section their menu lists the page in. One answer for every page, read from the menu itself,
    /// so the line never names a section the person does not have.
    /// </summary>
    public static string Crumb(Arranged menu, string? path)
    {
        if (EntryAt(menu, path) is not null) return Crumb(path, menu.SeatsOnly);
        var at = (path ?? "").TrimEnd('/');
        return menu.Groups.FirstOrDefault(g => g.Persona != Persona && g.Pages.Any(p => string.Equals(p.Path, at, StringComparison.OrdinalIgnoreCase) || at.StartsWith(p.Path + "/", StringComparison.OrdinalIgnoreCase)))?.Persona
            /* Not in the menu, as when the Workbench's part of it could not be read: an administrator's setup page is still Admin's. */
            ?? (menu.Admin.Count > 0 && EntryAt(path) is not null ? Crumb(path, menu.SeatsOnly) : Sections.WorkbenchName(menu.SeatsOnly));
    }

    /// <summary>The entry a menu link stands for: a link of the arranged Admin section, not an Admin page of its own.</summary>
    public static AdminEntry? EntryOf(NavPage page) =>
        !page.Admin || Nav.Groups.First(g => g.Persona == Persona).Pages.Any(p => p.Path == page.Path && p.Title == page.Title) ? null
        : Entries.FirstOrDefault(e => e.Title == page.Title || Named(e.Title, false) == page.Title);

    /// <summary>Whether a page's own tabs are among its entry's links, so the page draws no second row of them.</summary>
    public static bool ListsTabsOf(string? path) => EntryAt(path) is { } e && e.Items.Any(i => i.Tab is not null && Is(i, path!.TrimEnd('/')));

    /// <summary>One link of the strip across the top of an entry's pages.</summary>
    public sealed record Link(string Label, string Href, bool On);

    /// <summary>
    /// The strip for the page at <paramref name="path"/> (showing <paramref name="tab"/>, if it has tabs): its entry's
    /// name and the links this viewer has. Null on a page of no entry, and where the viewer has no other link to go to.
    /// </summary>
    public static (string Title, IReadOnlyList<Link> Links)? Strip(Arranged menu, string? path, string? tab)
    {
        if (EntryAt(path) is not { } entry) return null;
        var at = path!.TrimEnd('/');
        var items = menu.Admin.FirstOrDefault(x => x.Entry == entry).Items;
        if (items is null || items.Count < 2) return null;
        return (Named(entry.Title, menu.SeatsOnly), [.. items.Select(i => new Link(Named(i.Label, menu.SeatsOnly), i.Href, Is(i, at) && (i.Tab is null || string.Equals(i.Tab, tab, StringComparison.OrdinalIgnoreCase))))]);
    }

    /// <summary>The link before the one shown and the one after, in the entry's strip, for the foot of the page.</summary>
    public static (NavPage? Before, NavPage? After, string? Entry) Beside(Arranged menu, string? path, string? tab)
    {
        if (Strip(menu, path, tab) is not { } strip) return (null, null, null);
        var at = strip.Links.ToList().FindIndex(l => l.On);
        if (at < 0) return (null, null, null);
        NavPage? Of(int i) => i < 0 || i >= strip.Links.Count ? null : new NavPage(strip.Links[i].Label, strip.Links[i].Href, Admin: true);
        return (Of(at - 1), Of(at + 1), strip.Title);
    }

    /// <summary>
    /// The Admin pages as boxes to tick, under the entry each belongs to: what an Admin grant is limited to. The value of
    /// each box is the page's address, as the grant has always stored it.
    /// </summary>
    public static string PageBoxes(IReadOnlySet<string> ticked)
    {
        static string E(string? s) => System.Net.WebUtility.HtmlEncode(s ?? "");
        var pages = Data.AdminPages.Choices.ToDictionary(p => p.Path, StringComparer.OrdinalIgnoreCase);
        string Box(string path, string label) =>
            $"<label><input type=\"checkbox\" name=\"adminPage\" value=\"{E(path)}\"{(ticked.Contains(Data.AdminPages.Normalize(path)) ? " checked" : "")}/> {E(label)}</label>";
        return "<fieldset class=\"roles adminpages\"><legend>Admin pages (none ticked: every page)</legend>" + string.Concat(Entries.Select(e =>
        {
            var mine = e.Items.Where(i => pages.ContainsKey(i.Right)).GroupBy(i => i.Right, StringComparer.OrdinalIgnoreCase).ToList();
            /* A page whose tabs all go together is named as the page; one whose tabs have rights of their own, by the tabs each right opens. */
            return mine.Count == 0 ? "" : $"<p class=\"grouphead\">{E(e.Title)}</p>" + string.Concat(mine.Select(g =>
                Box(g.Key, g.First().Tab is null || g.Count() == e.Items.Count(i => i.Tab is not null && i.Path == g.First().Path) ? pages[g.Key].Title : string.Join(", ", g.Select(i => i.Label)))));
        })) + "</fieldset>";
    }
}

/// <summary>The menu for a request, worked out once: the layout, the strip across an Admin page and the start page read the same one.</summary>
public static class SiteMenu
{
    const string Key = "site-menu";

    /// <summary>
    /// The menu's parts, in the order they are shown, a rule between two: the report sections, Ad hoc reporting, Agent
    /// onboarding, the Workbench's sections (Copilot Seat Management), and Admin.
    /// </summary>
    public enum Part { Reports, Adhoc, Onboarding, Workbench, Admin }

    /// <summary>
    /// The part a section belongs to: Ad hoc reporting and Agent onboarding each a part of their own, the other
    /// sections a grant opens by its key the reports, then the Workbench's sections, and Admin.
    /// </summary>
    public static Part PartOf(NavGroup g) =>
        g.Persona == AdminMenu.Persona ? Part.Admin
        : g.Key == Sections.Adhoc ? Part.Adhoc
        : g.Key == Sections.AgentOnboarding ? Part.Onboarding
        : g.Key is not null ? Part.Reports : Part.Workbench;

    /// <summary>Whether a part holds report sections of AI Insights: the reports, Ad hoc reporting and Agent onboarding.</summary>
    public static bool IsReports(Part part) => part is Part.Reports or Part.Adhoc or Part.Onboarding;

    /// <summary>
    /// The sections in the order the menu shows them: part by part (<see cref="Part"/>), the sections of each by name, A
    /// to Z, and the pages of each section by title, A to Z, so each is found where its name puts it. Admin is last, its
    /// entries put in order by <see cref="AdminMenu.Arrange"/>. Only the order changes: every section and page given is
    /// kept and none is added. Nav.Groups keeps its own order, which decides the section a page listed in several is
    /// reached through. Pure, for the tests.
    /// </summary>
    public static IReadOnlyList<NavGroup> Order(IReadOnlyList<NavGroup> groups) =>
        [.. groups.OrderBy(PartOf).ThenBy(g => PartOf(g) == Part.Admin ? "" : g.Persona, StringComparer.OrdinalIgnoreCase)
                  .Select(g => PartOf(g) == Part.Admin ? g : g with { Pages = [.. g.Pages.OrderBy(p => p.Title, StringComparer.OrdinalIgnoreCase)] })];

    /// <summary>A part of the menu with its sections, and the name a screen reader gives it. The menu draws a rule between two parts.</summary>
    public sealed record Zone(Part Part, string Name, IReadOnlyList<NavGroup> Groups)
    {
        /// <summary>Whether the part is announced by its name: not where it is one section of the same name, which says it already.</summary>
        public bool Named => !(Groups.Count == 1 && Groups[0].Persona == Name);
    }

    /// <summary>The menu's parts that have a section, in order, each with its sections as <see cref="Order"/> puts them.</summary>
    public static IReadOnlyList<Zone> Zones(IReadOnlyList<NavGroup> groups, bool seatsOnly = true)
    {
        var ordered = Order(groups);
        return [.. new[] { (Part.Reports, "Reports, A to Z"), (Part.Adhoc, Sections.AdhocName), (Part.Onboarding, Sections.AgentOnboardingName),
                           (Part.Workbench, Sections.WorkbenchName(seatsOnly)), (Part.Admin, AdminMenu.Persona) }
            .Select(z => new Zone(z.Item1, z.Item2, [.. ordered.Where(g => PartOf(g) == z.Item1)])).Where(z => z.Groups.Count > 0)];
    }

    public static async Task<AdminMenu.Arranged> ForAsync(HttpContext ctx, InsightsPage? page)
    {
        if (ctx.Items[Key] is AdminMenu.Arranged known) return known;
        var wb = global::Governance.Web.Infrastructure.WorkbenchSetup.IsWorkbenchPath(ctx.Request.Path);
        var viewer = page?.Viewer ?? (wb && ctx.User.Identity?.IsAuthenticated == true ? await ctx.RequestServices.GetRequiredService<ViewerService>().GetAsync() : null);
        var tenants = ctx.RequestServices.GetRequiredService<TenantAccessor>();
        var state = ctx.RequestServices.GetRequiredService<global::Governance.Web.Infrastructure.WorkbenchState>();
        var me = ctx.RequestServices.GetRequiredService<global::Governance.Web.Infrastructure.WebPrincipal>();
        var groups = Nav.For(viewer, page?.PrivacyMode ?? false, tenants.Many, page?.HiddenReports).ToList();
        var workbench = await global::Governance.Web.Infrastructure.WorkbenchNav.ForAsync(ctx, me, state.On);
        /* Without the seat pages turned off in Admin › Reports shown, nor those in beta that are not open to this person:
           read for each page, so a change shows on the next one. */
        if (workbench.Count > 0)
        {
            var settings = ctx.RequestServices.GetRequiredService<Settings>();
            workbench = global::Governance.Web.Infrastructure.SeatPagesShown.Shown(workbench, await HiddenReports.GetAsync(settings), await HiddenReports.BetaAsync(settings), viewer);
        }
        var seats = workbench.Count == 0 || await ctx.RequestServices.GetRequiredService<global::Governance.Web.Infrastructure.WorkbenchMode>().SeatsOnlyAsync();
        /* The report sections by name, then the Workbench's, then Admin, which stays last. */
        var menu = AdminMenu.Arrange(Order([.. groups, .. workbench]), seats);
        ctx.Items[Key] = menu;
        return menu;
    }
}
