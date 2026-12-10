using Governance.Application;
using Governance.Application.Data;
using Governance.Application.Queries;
using Governance.Domain;
using Governance.Web.Infrastructure;
using Governance.Application.Commands;
using Governance.Application.Integrations;
using Governance.Application.Queries;
using Microsoft.AspNetCore.Mvc;

namespace Governance.Web.Pages.Admin;

/// <summary>The Workbench's own settings, each changed on the page with its value checked (no SQL by hand).</summary>
public class SettingsModel(AdminQueries admin, AdminCommands commands, Microsoft.Extensions.Caching.Memory.IMemoryCache cache) : GovPage
{
    public IReadOnlyList<SettingRow> Settings { get; private set; } = Array.Empty<SettingRow>();
    public bool CanEdit => Principal.Can(Permissions.AdminConfigure) || Principal.HasCentral(Roles.PlatformOwner);

    /// <summary>The table below the scope choice: with seats only, the settings the seat pages and the worker still read.</summary>
    public async Task OnGetAsync() => Settings = (await admin.EditableSettingsAsync())
        .Where(s => s.SettingKey != WorkbenchScope.Key && (!SeatsOnly || WorkbenchSettings.SeatSettings.Contains(s.SettingKey))).ToList();

    public Task<IActionResult> OnPostSaveAsync(string key, string? value) => Act(async () =>
    {
        await commands.SaveSettingAsync(Idem, key, value);
        /* This server shows the new scope at once; the others within 30 seconds. */
        if (key == WorkbenchScope.Key) WorkbenchMode.Forget(cache);
    }, key == WorkbenchScope.Key
        ? (WorkbenchScope.SeatsOnly(value) ? "The Workbench now shows Copilot seats per line of business only." : "The whole governance Workbench is back.")
        : $"{key} saved.");
}

public class RaciModel(AdminQueries admin, AdminCommands commands) : GovPage
{
    [BindProperty(SupportsGet = true, Name = "v")] public int? VersionNo { get; set; }
    [BindProperty(SupportsGet = true)] public bool Simplified { get; set; }
    public RaciMatrix? M { get; private set; }
    public IReadOnlyList<RaciVersionRow> Versions { get; private set; } = Array.Empty<RaciVersionRow>();
    public bool CanEdit => M?.Version.Status == "DRAFT" && (Principal.Can(Permissions.AdminConfigure) || Principal.HasCentral(Roles.PlatformOwner));

    public async Task OnGetAsync()
    {
        Versions = await admin.RaciVersionsAsync();
        M = await admin.RaciAsync(VersionNo);
    }

    public async Task<IActionResult> OnGetCsvAsync()
    {
        var m = await admin.RaciAsync(VersionNo);
        if (m is null) return NotFound();
        var rows = m.Activities.Select(a => new RaciCsvRow(a.Name, a.Stages,
            m.Functions.Select(f => $"{f.Name}={(m.Cells.TryGetValue((a.Code, f.FunctionCode), out var v) ? v : "I")}").Aggregate((x, y) => x + "; " + y)));
        return Csv(rows, $"raci-v{m.Version.VersionNo}");
    }

    public sealed record RaciCsvRow(string Activity, string Stages, string Cells);

    public Task<IActionResult> OnPostDraftAsync(string? notes)
        => Act(() => commands.DraftRaciAsync(Idem, notes), v => $"Draft version {v} created from the active one.", v => Redirect($"/workbench/Admin/Raci?v={v}"));

    public Task<IActionResult> OnPostCellAsync(string activity, string function, string value)
        => Act(() => commands.SetRaciCellAsync(Idem, VersionNo ?? 0, activity, function, value), "Cell saved. Approvals given so far were cleared.", () => Redirect($"/workbench/Admin/Raci?v={VersionNo}"));

    public Task<IActionResult> OnPostApproveAsync(string asRole)
        => Act(() => commands.ApproveRaciAsync(Idem, VersionNo ?? 0, asRole), "Approval recorded. The version activates after both approvals.", () => Redirect($"/workbench/Admin/Raci?v={VersionNo}"));
}

public class WorkflowsModel(AdminQueries admin) : GovPage
{
    public IReadOnlyList<(string JourneyCode, string Name, int VersionNo, IReadOnlyList<StageDefinition> Stages, IReadOnlyList<TransitionDefinition> Transitions)> Journeys { get; private set; }
        = Array.Empty<(string, string, int, IReadOnlyList<StageDefinition>, IReadOnlyList<TransitionDefinition>)>();
    public async Task OnGetAsync() => Journeys = await admin.WorkflowsAsync();
}

public class SlaModel(AdminQueries admin, AdminCommands commands) : GovPage
{
    public IReadOnlyList<SlaPolicy> Policies { get; private set; } = Array.Empty<SlaPolicy>();
    public IReadOnlyList<(string LadderCode, int Level, string RoleCode, string ScopeKind)> Ladders { get; private set; } = Array.Empty<(string, int, string, string)>();
    public async Task OnGetAsync()
    {
        Policies = await admin.SlaPoliciesAsync();
        Ladders = await admin.LaddersAsync();
    }
    public Task<IActionResult> OnPostAsync(string code, int duration) => Act(() => commands.SetSlaAsync(Idem, code, duration), "Service level changed. New tasks use it; open tasks keep their due time.");
}

public class NotificationsModel(AdminQueries admin, AdminCommands commands) : GovPage
{
    public IReadOnlyList<AdminQueries.NotificationRuleRow> Rules { get; private set; } = Array.Empty<AdminQueries.NotificationRuleRow>();
    public (int Pending, int DeadLettered, DateTime? OldestPendingUtc) Outbox { get; private set; }
    public async Task OnGetAsync()
    {
        Rules = await admin.NotificationRulesAsync();
        Outbox = await admin.OutboxAsync();
    }
    public Task<IActionResult> OnPostAsync(string code, bool enabled) => Act(() => commands.SetNotificationRuleAsync(Idem, code, enabled), enabled ? "Rule enabled." : "Rule disabled.");
}

/// <summary>
/// The Workbench's central roles, laid out as Admin › Access is: the people who hold one with everything each holds, one
/// editor a person that saves in one step, every assignment with its period, and the Entra groups a role is synced from.
/// The role codes stored, and who may assign or end a role, are the commands' and unchanged.
/// </summary>
public class RolesModel(RegistryQueries registry, AdminQueries admin, RegistryCommands registryCommands, AdminCommands commands) : GovPage
{
    public static readonly IReadOnlyList<CopilotInsights.Pages.PageTab> Tabs = [new("people", "People"), new("assignments", "Assignments"), new("groups", "Entra groups")];
    public override IReadOnlyList<CopilotInsights.Pages.PageTab> Parts => Tabs;

    /// <summary>One person and the central roles they hold today: assigned in the Workbench, or through an Entra group.</summary>
    public sealed record Holder(int PersonId, string Name, string? Upn, IReadOnlyList<(string RoleCode, string RoleName, bool FromGroup)> Roles);

    /// <summary>The people holding a central role today, for the People tab.</summary>
    public IReadOnlyList<Holder> Holders { get; private set; } = Array.Empty<Holder>();
    /// <summary>The person whose roles are being changed (?edit=), with what they hold; no roles when they hold none yet.</summary>
    [BindProperty(SupportsGet = true, Name = "edit")] public int? EditId { get; set; }
    public Holder? Editing { get; private set; }

    /// <summary>
    /// Each person's central roles today, from every assignment: one row a person, the roles in the list's order, a role
    /// held twice (assigned and through a group) once, as assigned. Pure, for the tests.
    /// </summary>
    public static IReadOnlyList<Holder> HoldersOf(IEnumerable<RoleAssignmentRow> assignments, DateTime today) =>
        [.. assignments.Where(a => a.EffectiveFrom <= today && (a.EffectiveTo is null || a.EffectiveTo >= today))
            .GroupBy(a => a.PersonId)
            .Select(g => new Holder(g.Key, g.First().PersonName, g.First().Upn,
                [.. g.GroupBy(a => a.RoleCode).Select(r => (r.Key, r.First().RoleName, r.All(a => a.Source == "ENTRA_GROUP")))]))
            .OrderBy(h => h.Name, StringComparer.OrdinalIgnoreCase)];

    public Paged<RoleAssignmentRow> Items { get; private set; } = new();
    public IReadOnlyList<Option> People { get; private set; } = Array.Empty<Option>();
    public IReadOnlyList<AdminQueries.RoleOption> CentralRoles { get; private set; } = Array.Empty<AdminQueries.RoleOption>();
    public IReadOnlyList<AdminQueries.GroupMapRow> Groups { get; private set; } = Array.Empty<AdminQueries.GroupMapRow>();
    public bool CanAssign => Principal.Can(Permissions.RoleAssignCentral) || FirstOwner;
    /// <summary>Nobody holds Platform Owner yet and the viewer is an AI Insights administrator: they name the first one.</summary>
    public bool FirstOwner { get; private set; }

    /// <summary>
    /// With seats only, Seat management roles is the Platform Owner's alone, and an AI Insights administrator's while
    /// nobody holds Platform Owner, to name the first. With the whole Workbench it keeps its own rule (Policies.PlatformGovernance).
    /// Pure, for the tests.
    /// </summary>
    public static bool MayOpen(WebPrincipal p, bool seatsOnly, bool firstOwner) => !seatsOnly || SeatReportAccess.IsPlatformOwner(p) || firstOwner;

    /// <summary>Every handler, a visit or a change: refused with seats only to anyone but the Platform Owner (<see cref="MayOpen"/>).</summary>
    public override async Task OnPageHandlerExecutionAsync(Microsoft.AspNetCore.Mvc.Filters.PageHandlerExecutingContext context, Microsoft.AspNetCore.Mvc.Filters.PageHandlerExecutionDelegate next)
    {
        if (SeatsOnly && !SeatReportAccess.IsPlatformOwner(Principal))
        {
            var first = Principal.AppRoles.Contains(AppRoles.Admin) && !await registry.HasPlatformOwnerAsync();
            if (!MayOpen(Principal, true, first)) { context.Result = Forbid(); return; }
        }
        await next();
    }

    public async Task OnGetAsync()
    {
        FirstOwner = !Principal.Can(Permissions.RoleAssignCentral) && Principal.AppRoles.Contains(AppRoles.Admin) && !await registry.HasPlatformOwnerAsync();
        CentralRoles = (await admin.RolesAsync()).Where(r => r.IsCentral && (!FirstOwner || r.RoleCode == Roles.PlatformOwner)).ToList();
        if (OnTab("assignments")) Items = await registry.RoleAssignmentsAsync(Query, centralOnly: true);
        if (OnTab("groups")) Groups = await admin.GroupMapAsync();
        if (!OnTab("people")) return;
        Holders = HoldersOf((await registry.RoleAssignmentsAsync(Query.All(), centralOnly: true)).Items, DateTime.UtcNow.Date);
        if (!CanAssign) return;
        People = await registry.PeopleOptionsAsync();
        if (EditId is int id && !FirstOwner)
        {
            /* Whoever is searched for in the list above, the editor shows all the person holds. */
            var all = string.IsNullOrEmpty(Search) ? Holders : HoldersOf((await registry.RoleAssignmentsAsync(new ListQuery(null, null, false, 1).All(), centralOnly: true)).Items, DateTime.UtcNow.Date);
            Editing = all.FirstOrDefault(h => h.PersonId == id)
                ?? (People.FirstOrDefault(p => p.Value == id.ToString(System.Globalization.CultureInfo.InvariantCulture)) is { } p ? new Holder(id, p.Text, null, []) : null);
        }
    }

    /// <summary>
    /// One person's central roles, saved in one step: what is ticked and not held is assigned, what was assigned here
    /// and is no longer ticked is ended. The page comes back to the editor, with what changed or why nothing did.
    /// </summary>
    public async Task<IActionResult> OnPostSaveAsync(int personId, string[]? role, DateTime? effectiveTo)
    {
        var back = Back("role-editor", new { edit = personId });
        await Act(() => registryCommands.SetCentralRolesAsync(Idem, personId, role ?? [], effectiveTo), Said, _ => back);
        return back;
    }

    /// <summary>What a save did, in words.</summary>
    public static string Said(RegistryCommands.CentralRoleChange? done) =>
        done is null ? "Central roles saved."
        : done.Nothing ? "Nothing changed: the person holds exactly these roles."
        : string.Join(" ", new[] { done.Assigned.Count > 0 ? "Assigned: " + string.Join(", ", done.Assigned) + "." : null,
                                   done.Ended.Count > 0 ? "Ended: " + string.Join(", ", done.Ended) + "." : null }.Where(s => s is not null));

    public async Task<IActionResult> OnGetCsvAsync() => Csv((await registry.RoleAssignmentsAsync(Query.All(), centralOnly: true)).Items, "central-roles");
    public Task<IActionResult> OnPostAssignAsync(int personId, string roleCode, DateTime? effectiveTo) => Act(() => registryCommands.AssignRoleAsync(Idem, personId, roleCode, null, effectiveTo), "Role assigned.");
    public Task<IActionResult> OnPostEndAsync(Guid role) => Act(() => registryCommands.EndRoleAsync(Idem, role), "Role ended.");
    public Task<IActionResult> OnPostMapAsync(Guid groupId, string roleCode, string? groupName, bool remove)
        => Act(() => commands.MapGroupAsync(Idem, groupId, roleCode, groupName, remove), remove ? "Mapping removed." : "Mapped. The directory sync assigns the role to the group's members.");
}

public class IntegrationsModel(AdminQueries admin, OperationsQueries ops, IServiceProvider services) : GovPage
{
    public IReadOnlyList<(string JobName, DateTime? LastSuccessUtc, DateTime? LastRunUtc, string? LastStatus, string? Message)> Jobs { get; private set; } = Array.Empty<(string, DateTime?, DateTime?, string?, string?)>();
    public IReadOnlyList<IntegrationHealth> Health { get; private set; } = Array.Empty<IntegrationHealth>();
    public IReadOnlyList<(string Integration, DateTime? LastSuccessUtc, DateTime? LastRunUtc, string? LastStatus)> Freshness { get; private set; } = Array.Empty<(string, DateTime?, DateTime?, string?)>();
    public (int Pending, int DeadLettered, DateTime? OldestPendingUtc) Outbox { get; private set; }
    public bool InfrastructureInstalled { get; private set; }

    public async Task OnGetAsync()
    {
        Jobs = await admin.JobsAsync();
        Freshness = await ops.FreshnessAsync();
        Outbox = await admin.OutboxAsync();
        var status = services.GetService<IIntegrationStatus>();
        InfrastructureInstalled = status is not null;
        if (status is not null)
        {
            try { Health = await status.GetAsync(HttpContext.RequestAborted); }
            catch (Exception ex) { ShowErrorNow(Incident.Note(Log, ex, "reading integration health")); }
        }
    }
}

public class IntakeModel(WorkQueries work, AdminCommands commands) : GovPage
{
    public IReadOnlyList<SetupStep> Steps { get; private set; } = Array.Empty<SetupStep>();
    public bool Open { get; private set; }
    public async Task OnGetAsync()
    {
        Steps = await work.SetupAsync();
        Open = await work.IntakeOpenAsync();
    }
    public Task<IActionResult> OnPostSwitchAsync(bool open) => Act(() => commands.SetIntakeAsync(Idem, open), open ? "Intake is open. The Start page accepts new requests." : "Intake is closed.");
    public Task<IActionResult> OnPostStandardsAsync() => Act(() => commands.ApproveStandardsAsync(Idem), "Standards approved (setup step 5).");
}

public class TextModel(AdminQueries admin, AdminCommands commands, HelpText help) : GovPage
{
    public IReadOnlyList<AdminQueries.TextBlockRow> Blocks { get; private set; } = Array.Empty<AdminQueries.TextBlockRow>();
    public async Task OnGetAsync() => Blocks = await admin.TextBlocksAsync();
    public Task<IActionResult> OnPostSaveAsync(string key, string body) => Act(() => commands.SaveTextAsync(Idem, key, body), "Draft saved. The Platform Owner approves it to show it.");
    public Task<IActionResult> OnPostApproveAsync(string key, int version)
        => Act(async () => { await commands.ApproveTextAsync(Idem, key, version); await help.ReloadAsync(); }, "Approved. The new wording shows now.");
}
