using CopilotInsights.Pages;
using Governance.Domain;
using Microsoft.Extensions.Caching.Memory;

namespace Governance.Web.Infrastructure;

/// <summary>
/// The Workbench's sections in the site's menu, after the Insights ones: what this person may open, by their Workbench
/// page roles (from their Insights grants) and their Workbench roles. Each page says what it is for in <see cref="What"/>.
/// </summary>
public static class WorkbenchNav
{
    const string P = WorkbenchSetup.PathPrefix;

    static readonly Dictionary<string, string> Text = new(StringComparer.OrdinalIgnoreCase)
    {
        [$"{P}/Start"] = "Where to begin: the journeys you can start, and the setup steps left before intake opens.",
        [$"{P}/MyWork"] = "The tasks waiting for you or your queues, oldest first, with what each needs.",
        [$"{P}/Requests"] = "Every request you started or can see, with its stage and who acts next.",
        [$"{P}/Events/Report"] = "Report a consumption problem: an agent or workload using more than it should.",
        [$"{P}/Recertification"] = "Confirm or change each workload you own: need, audience, funding and outcome.",
        [$"{P}/Exceptions"] = "Approved exceptions to a control, each with its expiry.",
        [$"{P}/Retirement"] = "Workloads being retired and what is left to do for each.",
        [$"{P}/Me"] = "Your Workbench roles, the lines of business they cover, and your delegations.",
        [$"{P}/Queues/Intake"] = "New requests for the intake team to check for completeness.",
        [$"{P}/Queues/Classification"] = "Complete requests waiting to be classified by risk and route.",
        [$"{P}/Queues/Reviews"] = "Specialist reviews (architecture, risk, licensing) waiting for an answer.",
        [$"{P}/Queues/Decisions"] = "Requests ready for the accountable role's decision.",
        [$"{P}/Queues/Fulfillment"] = "Approved changes being carried out through ITSM, and their verification.",
        [$"{P}/Registry/FundingOwners"] = "The lines of business and Enterprise Shared that own and fund Copilot workloads.",
        [$"{P}/Registry/Workloads"] = "Each approved Copilot workload, its owner, funding and approved setting.",
        [$"{P}/Registry/Envelopes"] = "Each funding owner's approved consumption envelope and what it has committed.",
        [$"{P}/Registry/Seats"] = "Paid Microsoft 365 Copilot seats per line of business: reserved, assigned, over and unused.",
        [$"{P}/Registry/Seats/Weekly"] = "Each line of business's seats Saturday to Friday against its reservation, certified each week by its seat admin or owner.",
        [$"{P}/Registry/Services"] = "The approved service catalog workloads are built from.",
        [$"{P}/Registry/Templates"] = "The control template each approved service must meet.",
        [$"{P}/Registry/CostCenters"] = "Cost centers chargeback lands on, by funding owner.",
        [$"{P}/Registry/Commercial"] = "Licenses, packs, P3 plans and pay-as-you-go scopes, with renewal dates.",
        [$"{P}/Registry/Discovery"] = "What exists in the tenant but is not registered yet: register it or claim it.",
        [$"{P}/Operations/Events"] = "Consumption events: spikes, budget alerts and reported problems, with their acknowledgement.",
        [$"{P}/Operations/Findings"] = "Drift from the approved setting, unregistered agents and seat findings to follow up.",
        [$"{P}/Operations/Sync"] = "When each read from Microsoft and ITSM last ran, and running one now.",
        [$"{P}/Operations/Attestations"] = "Settings no API can read back, attested by a second operator.",
        [$"{P}/Reports/Kpis"] = "The Workbench's own measures: cycle times, SLAs met, findings closed.",
        [$"{P}/Reports/Audit"] = "Who did what in the Workbench, from the tamper-evident ledger, with export.",
        [$"{P}/Reports/SeatChargeback"] = "Monthly Copilot seat chargeback per line of business, drafted by the worker and certified by FinOps.",
        [$"{P}/Reports/ReservationSummary"] = "Each line of business's reservation against the seats it holds, and the reserved, actual and overage cost.",
        [$"{P}/Reports/SeatAudit"] = "Executive summary of the tracking group and manager hierarchy audit: pass rate, reviews and hotspots.",
        [$"{P}/Reports/SeatAudit/Exceptions"] = "Seat holders whose tracking group does not match their manager chain, with the likely right group.",
        [$"{P}/Reports/SeatAudit/NewHires"] = "Recently hired seat holders, whose hierarchy check is deferred.",
        [$"{P}/Reports/SeatAudit/Detail"] = "Every seat holder with the result of the hierarchy check.",
        [$"{P}/Reports/SeatMultipleGroups"] = "People in more than one tracking group, or licensed through more than one group.",
        [$"{P}/Admin/SeatMapping"] = "Each tracking group's expected leader and level, which the hierarchy audit checks against.",
        [$"{P}/Admin/Raci"] = "Who is responsible, accountable, consulted and informed for each activity.",
        [$"{P}/Admin/Workflows"] = "The stages of each journey and who acts at each.",
        [$"{P}/Admin/Sla"] = "How long each stage may take, the reminders and the escalation ladder.",
        [$"{P}/Admin/Notifications"] = "Which notices go to whom, by email and Teams.",
        [$"{P}/Admin/Roles"] = "Who holds each Workbench role (RACI positions, delegations, LOB seat admins).",
        [$"{P}/Admin/SeatGroups"] = "The Copilot license group, each line of business's tracking group, and the seat settings.",
        [$"{P}/Admin/Integrations"] = "The Microsoft, ITSM, mail and Teams connections and their health.",
        [$"{P}/Admin/Intake"] = "Open or close intake, with the setup steps it needs first.",
        [$"{P}/Admin/Text"] = "Change the wording of help and notices.",
        [$"{P}/Admin/Settings"] = "The time zone, notice days, evidence files, record keeping and the address in notices.",
    };

    public static string? What(string path) => Text.TryGetValue(path, out var t) ? t : null;

    /// <summary>
    /// The sections for the menu of any page. On an Insights page the Workbench person is not loaded for the request, so
    /// it is loaded here and the sections kept two minutes per person; a Workbench database that does not answer leaves
    /// them out rather than fail the page.
    /// </summary>
    public static async Task<IReadOnlyList<NavGroup>> ForAsync(HttpContext ctx, WebPrincipal me, bool on)
    {
        if (!on || ctx.User.Identity?.IsAuthenticated != true) return [];
        var seats = await ctx.RequestServices.GetRequiredService<WorkbenchMode>().SeatsOnlyAsync();
        if (me.IsAuthenticated) return For(me, on, seats, await FirstOwnerAsync(ctx, me, seats));
        /* Only in the Workbench's own tenant: its roles are that tenant's grants. */
        var tenants = ctx.RequestServices.GetRequiredService<CopilotInsights.Infrastructure.TenantAccessor>();
        if (!ctx.RequestServices.GetRequiredService<WorkbenchState>().OnFor(tenants)) return [];
        var cache = ctx.RequestServices.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>();
        /* Per person, tenant, test persona and Workbench scope: whatever changes the answer. */
        var key = string.Join("|", "workbench-nav", tenants.Current.Name, ctx.User.Identity?.Name ?? CopilotInsights.Infrastructure.EntraClaims.SignInName(ctx.User),
            ctx.Request.Cookies[PrincipalLoader.ActAsCookie] ?? "", seats ? "seats" : "full");
        if (cache.TryGetValue(key, out IReadOnlyList<NavGroup>? known) && known is not null) return known;
        try
        {
            /* Read only: a visit to an Insights page records no one in the Workbench. */
            await ctx.RequestServices.GetRequiredService<PrincipalLoader>().LoadAsync(ctx, me, create: false);
            /* Someone the Workbench has not met yet: the sections their Insights roles open. */
            var who = me.IsAuthenticated ? me : new WebPrincipal
            {
                IsAuthenticated = true,
                AppRoles = await PageRolesAsync(ctx),
            };
            var groups = For(who, on, seats, await FirstOwnerAsync(ctx, who, seats));
            cache.Set(key, groups, TimeSpan.FromMinutes(2));
            return groups;
        }
        catch (Exception ex)
        {
            /* Not kept: the next page tries again. */
            ctx.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(WorkbenchNav)).LogWarning(ex, "The Workbench menu could not be loaded; the page is shown without it.");
            return [];
        }
    }

    /// <summary>
    /// With Workbench.Scope SEATS: one section, Copilot seats per line of business, its pages A to Z. The seat reports
    /// open to a line of business's seat admins and owner for their own line (<see cref="SeatReportAccess"/>); Hierarchy
    /// audit, Hierarchy mapping, Seat management roles and Sync and freshness to the Platform Owner alone.
    /// </summary>
    static IReadOnlyList<NavGroup> SeatsOnly(WebPrincipal me, bool operations, bool settings, bool auditor, bool firstOwner)
    {
        var pages = new List<NavPage>();
        if (Governance.Web.Pages.Registry.SeatsModel.CanOpen(me))
        {
            pages.Add(new("Copilot seats", $"{P}/Registry/Seats"));
            pages.Add(new("Weekly reservation", $"{P}/Registry/Seats/Weekly"));
        }
        if (me.SeesRegistry) pages.Add(new("Lines of business", $"{P}/Registry/FundingOwners"));
        // The money page with seats only is Reservation summary (monthly, peak-based); Seat chargeback stays for the whole Workbench.
        if (SeatReportAccess.CanOpen(me))
        {
            pages.Add(new("Reservation summary", $"{P}/Reports/ReservationSummary"));
            pages.Add(new("Exception report", $"{P}/Reports/SeatAudit/Exceptions"));
            pages.Add(new("New hire report", $"{P}/Reports/SeatAudit/NewHires"));
            pages.Add(new("Detailed audit", $"{P}/Reports/SeatAudit/Detail"));
            pages.Add(new("Duplicate review", $"{P}/Reports/SeatMultipleGroups"));
        }
        var owner = SeatReportAccess.IsPlatformOwner(me);
        if (owner)
        {
            pages.Add(new("Hierarchy audit", $"{P}/Reports/SeatAudit"));
            pages.Add(new("Hierarchy mapping", $"{P}/Admin/SeatMapping"));
        }
        if (settings)
        {
            pages.Add(new("Seat groups", $"{P}/Admin/SeatGroups"));
            pages.Add(new("Seat management settings", $"{P}/Admin/Settings"));
        }
        /* Named as the Admin menu names it for an administrator: one name for a page, whoever opens it. Until a Platform
           Owner is named, an administrator has it too, to name the first one. */
        if (owner || firstOwner && me.AppRoles.Contains(AppRoles.Admin)) pages.Add(new("Seat management roles", $"{P}/Admin/Roles"));
        if (operations) pages.Add(new("Seat findings", $"{P}/Operations/Findings"));
        if (owner) pages.Add(new("Sync and freshness", $"{P}/Operations/Sync"));
        return pages.Count == 0 ? [] : [new("Copilot Seat Management", "Each line of business's Copilot license holders and their use", [.. pages.OrderBy(p => p.Title, StringComparer.OrdinalIgnoreCase)])];
    }

    /// <summary>
    /// Whether an AI Insights administrator may name the first Platform Owner: with seats only, while nobody holds the
    /// role, as Seat management roles allows. False when the Workbench cannot be read, so the menu still loads.
    /// </summary>
    static async Task<bool> FirstOwnerAsync(HttpContext ctx, WebPrincipal me, bool seats)
    {
        if (!seats || !me.AppRoles.Contains(AppRoles.Admin) || SeatReportAccess.IsPlatformOwner(me)) return false;
        try { return !await ctx.RequestServices.GetRequiredService<Governance.Application.Queries.RegistryQueries>().HasPlatformOwnerAsync(); }
        catch (Exception ex)
        {
            ctx.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(WorkbenchNav)).LogWarning(ex, "Whether a Platform Owner is named could not be read; Seat management roles is left out of the menu.");
            return false;
        }
    }

    /// <summary>The Workbench page roles the signed-in person's Insights grants give, roles and sections.</summary>
    static async Task<HashSet<string>> PageRolesAsync(HttpContext ctx)
    {
        var viewer = await ctx.RequestServices.GetRequiredService<CopilotInsights.Infrastructure.ViewerService>().GetAsync();
        return PrincipalLoader.PageRoles(viewer.Roles, viewer.SectionKeys);
    }

    /// <summary>The Workbench sections this person may open: none when the Workbench is off or they could not be loaded.</summary>
    public static IReadOnlyList<NavGroup> For(WebPrincipal? me, bool on, bool seatsOnly = false, bool firstOwner = false)
    {
        if (!on || me is not { IsAuthenticated: true }) return [];
        var central = me.AppRoles.Contains(AppRoles.Central) || me.AppRoles.Contains(AppRoles.Admin);
        var oper = me.AppRoles.Contains(AppRoles.Operator);
        var isAdmin = me.AppRoles.Contains(AppRoles.Admin);
        var settings = isAdmin || me.HasCentral(Roles.PlatformOwner, Roles.Steering);
        var auditor = me.AppRoles.Contains(AppRoles.Auditor) || me.AppRoles.Contains(AppRoles.Central);
        /* With seats only, the Platform Owner and administrators read the seats themselves (Sync and freshness). */
        if (seatsOnly) return SeatsOnly(me, central && (oper || isAdmin || me.HasCentral(Roles.PlatformOwner)), settings, auditor, firstOwner);

        /* The two everyday sections need a grant that opens them (Admin › Access), or a central role or Admin. */
        var groups = new List<NavGroup>();
        if (me.SeesOwnership)
            groups.Add(new("Ownership and approvals", "Requests, approvals and the workloads you own", [
                new("Start", $"{P}/Start"), new("My work", $"{P}/MyWork"), new("Requests", $"{P}/Requests"),
                new("Report a consumption problem", $"{P}/Events/Report"), new("Recertification", $"{P}/Recertification"),
                new("Exceptions", $"{P}/Exceptions"), new("Retirement", $"{P}/Retirement"), new("Your Workbench roles", $"{P}/Me")]));
        if (central)
            groups.Add(new("Approval queues", "Intake, specialists and decision makers", [
                new("Intake", $"{P}/Queues/Intake"), new("Classification", $"{P}/Queues/Classification"), new("Specialist reviews", $"{P}/Queues/Reviews"),
                new("Decisions", $"{P}/Queues/Decisions"), new("Fulfillment and verification", $"{P}/Queues/Fulfillment")]));

        var registry = new List<NavPage> { new("Funding owners", $"{P}/Registry/FundingOwners"), new("Workloads", $"{P}/Registry/Workloads"), new("Envelopes", $"{P}/Registry/Envelopes") };
        if (Governance.Web.Pages.Registry.SeatsModel.CanOpen(me))
        {
            registry.Add(new("Copilot seats", $"{P}/Registry/Seats"));
            registry.Add(new("Weekly reservation", $"{P}/Registry/Seats/Weekly"));
        }
        registry.Add(new("Services", $"{P}/Registry/Services"));
        registry.Add(new("Control templates", $"{P}/Registry/Templates"));
        if (central)
        {
            registry.Add(new("Cost centers", $"{P}/Registry/CostCenters"));
            registry.Add(new("Commercial", $"{P}/Registry/Commercial"));
            registry.Add(new("Discovery", $"{P}/Registry/Discovery"));
        }
        if (me.SeesRegistry) groups.Add(new("Ownership registry", "Funding owners, workloads, seats and the service catalog", registry));

        var ops = new List<NavPage>();
        if (central)
        {
            ops.Add(new("Consumption events", $"{P}/Operations/Events"));
            ops.Add(new("Drift and findings", $"{P}/Operations/Findings"));
            if (oper)
            {
                ops.Add(new("Sync and freshness", $"{P}/Operations/Sync"));
                ops.Add(new("Attestations", $"{P}/Operations/Attestations"));
            }
        }
        if (auditor)
        {
            ops.Add(new("Governance KPIs", $"{P}/Reports/Kpis"));
            ops.Add(new("Audit trail", $"{P}/Reports/Audit"));
            ops.Add(new("Seat chargeback", $"{P}/Reports/SeatChargeback"));
        }
        if (SeatReportAccess.CanOpen(me))
        {
            ops.Add(new("Reservation summary", $"{P}/Reports/ReservationSummary"));
            ops.Add(new("Exception report", $"{P}/Reports/SeatAudit/Exceptions"));
            ops.Add(new("New hire report", $"{P}/Reports/SeatAudit/NewHires"));
            ops.Add(new("Duplicate review", $"{P}/Reports/SeatMultipleGroups"));
        }
        if (SeatReportAccess.IsPlatformOwner(me))
        {
            ops.Add(new("Hierarchy audit", $"{P}/Reports/SeatAudit"));
            ops.Add(new("Hierarchy mapping", $"{P}/Admin/SeatMapping"));
        }
        if (ops.Count > 0) groups.Add(new("Governance operations", "The platform team, FinOps and auditors", ops));

        if (settings)
        {
            var s = new List<NavPage> { new("RACI", $"{P}/Admin/Raci") };
            if (isAdmin)
            {
                s.Add(new("Workflows", $"{P}/Admin/Workflows"));
                s.Add(new("SLAs and escalation", $"{P}/Admin/Sla"));
                s.Add(new("Notifications", $"{P}/Admin/Notifications"));
            }
            s.Add(new("Workbench roles", $"{P}/Admin/Roles"));
            s.Add(new("Seat groups", $"{P}/Admin/SeatGroups"));
            if (isAdmin) s.Add(new("Integrations", $"{P}/Admin/Integrations"));
            s.Add(new("Intake switch", $"{P}/Admin/Intake"));
            s.Add(new("Wording", $"{P}/Admin/Text"));
            s.Add(new("Settings", $"{P}/Admin/Settings"));
            groups.Add(new("Workbench settings", "Administrators, the Platform Owner and Steering", s));
        }
        return groups;
    }
}
