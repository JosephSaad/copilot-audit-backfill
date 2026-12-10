using Governance.Application;
using Governance.Application.Data;
using Governance.Application.Queries;
using Governance.Domain;
using Governance.Web.Infrastructure;
using Governance.Application.Commands;
using Governance.Application.Queries;
using Microsoft.AspNetCore.Mvc;

namespace Governance.Web.Pages.Admin;

/// <summary>Which Entra groups carry or describe Copilot seats, which SKUs count as Copilot, and the seat settings.</summary>
public class SeatGroupsModel(SeatQueries seats, SeatCommands commands, RegistryQueries registry, ReservationImport import, CopilotInsights.Infrastructure.Db insights) : GovPage
{
    /* "Start from Insights' reservations": the register's rows today, the funding owners, and who may confirm. */
    public IReadOnlyList<InsightsReservation> ImportRows { get; private set; } = Array.Empty<InsightsReservation>();
    public IReadOnlyList<ImportOwner> ImportOwners { get; private set; } = Array.Empty<ImportOwner>();
    public bool CanImport => Principal.Can(Permissions.RegistryFinance);
    /// <summary>Offered while the register has rows and a funding owner is still without a reservation.</summary>
    public bool ImportOffered => ImportRows.Count > 0 && ImportOwners.Any(o => !o.Reserved);

    [BindProperty(SupportsGet = true, Name = "edit")] public Guid? EditId { get; set; }
    public IReadOnlyList<SeatGroupRow> Groups { get; private set; } = Array.Empty<SeatGroupRow>();
    public IReadOnlyList<SeatSkuRow> Skus { get; private set; } = Array.Empty<SeatSkuRow>();
    public IReadOnlyList<SettingRow> Settings { get; private set; } = Array.Empty<SettingRow>();
    public IReadOnlyList<Option> Lobs { get; private set; } = Array.Empty<Option>();
    public SeatGroupRow? Editing { get; private set; }
    /// <summary>The job server's last read of the Microsoft groups for reporting, which the seat read does not read.</summary>
    public IReadOnlyList<MicrosoftGroupReads.Read> MicrosoftReads { get; private set; } = Array.Empty<MicrosoftGroupReads.Read>();
    public bool CanEdit => Principal.Can(Permissions.AdminConfigure) || Principal.Can(Permissions.RegistryEdit);

    /* The page a part at a time. "First reservations" is offered while there is something to start from, and to the form
       sent from it. */
    static readonly IReadOnlyList<CopilotInsights.Pages.PageTab> AllParts =
        [new("groups", "Seat groups"), new("import", "First reservations"), new("environments", "Copilot Studio environments"), new("skus", "Copilot SKUs"), new("settings", "Seat settings")];
    public override IReadOnlyList<CopilotInsights.Pages.PageTab> Parts =>
        ImportOffered || string.Equals(TabAsked, "import", StringComparison.OrdinalIgnoreCase) ? AllParts : [.. AllParts.Where(t => t.Key != "import")];

    public static readonly IReadOnlyDictionary<string, (string Label, string Help)> Purposes = new Dictionary<string, (string, string)>
    {
        ["LICENSE"] = ("License group", "Group-based licensing assigns the Copilot add-on to its members. Shared by every LOB."),
        ["LOB_TRACKING"] = ("LOB tracking group", "Its members belong to one LOB: their seat is that LOB's and is charged to it."),
        ["EXCLUSION"] = ("Exclusion", "Its members should not hold a seat. A holder in it raises a finding once the purpose is confirmed."),
        ["CHAT_ONLY"] = ("Copilot Chat only", "People with Copilot Chat but not the paid license."),
        ["MANAGER"] = ("Managers or delegates", "Recorded for reference; no rule uses it."),
        ["STUDIO_LICENSE"] = ("Copilot Studio license", "The group that gives the Copilot Studio license. With the Copilot Studio access group, a person in both is a Copilot Studio maker on each line of business's seats page."),
        ["STUDIO_ACCESS"] = ("Copilot Studio access", "The group that lets people reach Copilot Studio (for example a web gateway policy). With the Copilot Studio license group, a person in both is a Copilot Studio maker."),
        ["REPORTING"] = ("Microsoft group for reporting", "A Microsoft 365, Teams or Entra group whose people Ad hoc reporting can report on. The job server's nightly run reads its members from Entra with an app of its own; no seat rule uses it. Its source is Cloud."),
        ["OTHER"] = ("Other", "Recorded for reference; no rule uses it."),
    };

    /// <summary>The Copilot Studio personal environments list's latest load, or null when never loaded.</summary>
    public StudioEnvironments.LoadRow? Environments { get; private set; }

    /// <summary>
    /// The personal environments list's CSV export, replacing the list whole (until the next nightly read, where the
    /// settings name the list). Recorded in the audit trail.
    /// </summary>
    public async Task<IActionResult> OnPostEnvironmentsAsync(IFormFile? file)
    {
        if (!CanEdit) { FlashError = "The Platform Owner or a Workbench administrator uploads the personal environments list."; return Back("environments"); }
        if (file is null || file.Length == 0 || file.Length > 10 * 1024 * 1024) { FlashError = "Choose the list's CSV export, up to 10 MB."; return Back("environments"); }
        string csv;
        using (var reader = new StreamReader(file.OpenReadStream(), System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: true)) csv = await reader.ReadToEndAsync();
        var parsed = StudioEnvironments.Parse(csv);
        if (parsed.Rows.Count == 0) { FlashError = parsed.Problem ?? "No sign-in names were found in the file."; return Back("environments"); }
        try
        {
            await StudioEnvironments.SaveAsync(insights, parsed, "Upload", Me.Upn ?? Me.DisplayName, Path.GetFileName(file.FileName));
            await AuditViewAsync("seat.studio-environments.upload", "StudioEnvironment", $"{parsed.Rows.Count} people, {parsed.Rows.Count(r => r.EnvironmentId is not null)} with an environment");
            Flash = $"Personal environments loaded: {parsed.Rows.Count:N0} people, {parsed.Rows.Count(r => r.EnvironmentId is not null):N0} with an environment"
                    + (parsed.Skipped > 0 ? $"; {parsed.Skipped:N0} {(parsed.Skipped == 1 ? "row" : "rows")} without a sign-in name left out." : ".");
        }
        catch (Exception ex)
        {
            FlashError = "The list could not be saved. " + CopilotInsights.Infrastructure.Incident.Note(Log, ex, "saving the personal environments list");
        }
        return Back("environments");
    }

    public async Task OnGetAsync()
    {
        /* Whether there is something to start from decides the parts, so it is read first; then what the part shown needs. */
        await ImportAsync();
        if (OnTab("environments"))
        {
            try { Environments = await StudioEnvironments.LatestAsync(insights); }
            catch (Exception ex) { CopilotInsights.Infrastructure.Incident.Note(Log, ex, "reading the personal environments list's last load"); }
        }
        if (OnTab("groups"))
        {
            Groups = await seats.GroupsAsync();
            Lobs = await registry.FundingOwnerOptionsAsync();
            if (EditId is Guid g) Editing = Groups.FirstOrDefault(x => x.PublicId == g);
            if (Groups.Any(x => x.Purpose == MicrosoftGroupReads.Purpose))
            {
                /* The list stands without them: those rows then say they are not read yet. */
                try { MicrosoftReads = await MicrosoftGroupReads.AllAsync(insights); }
                catch (Exception ex) { CopilotInsights.Infrastructure.Incident.Note(Log, ex, "reading the job server's read of the Microsoft groups for reporting"); }
            }
        }
        if (OnTab("skus")) Skus = await seats.SkusAsync();
        if (OnTab("settings")) Settings = await seats.SeatSettingRowsAsync();
    }

    async Task ImportAsync()
    {
        try
        {
            ImportRows = await import.RowsAsync();
            if (ImportRows.Count > 0) ImportOwners = await import.OwnersAsync();
        }
        catch (Exception ex)
        {
            /* The rest of the page stands without the offer. */
            ShowErrorNow(Incident.Note(Log, ex, "reading AI Insights' reservation register"));
        }
    }

    /// <summary>
    /// Records each chosen row as its funding owner's first reservation, through the Workbench's own command (audited,
    /// allowed once a line of business). The rows are read again here, not taken from the form; a funding owner that
    /// already has a reservation is skipped and said.
    /// </summary>
    public async Task<IActionResult> OnPostImportAsync(List<string>? org, List<string>? owner)
    {
        if (!CanImport) { FlashError = "FinOps records a line of business's first seat reservation: someone with the FinOps role confirms this."; return Back(); }
        var chosen = new Dictionary<string, Guid>(StringComparer.Ordinal);
        for (var i = 0; i < Math.Min(org?.Count ?? 0, owner?.Count ?? 0); i++)
            if (!string.IsNullOrWhiteSpace(org![i]) && Guid.TryParse(owner![i], out var g)) chosen[org[i]] = g;
        if (chosen.Count == 0) { FlashError = "Choose a funding owner for at least one row: rows left without one are not copied."; return Back(); }
        var done = new List<string>();
        var notDone = new List<string>();
        try
        {
            var (record, skipped) = ReservationImport.Plan(await import.RowsAsync(), chosen, await import.OwnersAsync());
            notDone.AddRange(skipped);
            foreach (var item in record)
            {
                try
                {
                    await commands.RecordInitialReservationAsync(ReservationImport.Key(Idem, item.FundingOwner), item.FundingOwner, item.Seats, item.From, item.Notes);
                    done.Add($"{item.Name}: {item.Seats:#,0} seats from {item.From:yyyy-MM-dd}");
                }
                catch (DomainException ex) { notDone.Add($"{item.Name}: {ex.Message}"); }
            }
        }
        catch (Exception ex)
        {
            FlashError = Incident.Note(Log, ex, "starting the seat reservations from AI Insights' register") +
                         (done.Count > 0 ? $" Recorded before it stopped: {string.Join("; ", done)}." : "");
            return Back();
        }
        if (done.Count > 0) Flash = $"First reservations recorded from AI Insights' register: {string.Join("; ", done)}. Later changes go through a seat reservation request.";
        if (notDone.Count > 0) FlashError = "Not recorded: " + string.Join(" ", notDone);
        return Back();
    }

    public Task<IActionResult> OnPostSaveAsync(Guid? id, string displayName, string purpose, int? fundingOwnerId, string? oimRoleName, string source, bool purposeConfirmed, string? notes, Guid? entraGroupId)
        => Act(() => commands.SaveGroupAsync(Idem, id, new SeatGroupInput(displayName, purpose, fundingOwnerId, oimRoleName, source, purposeConfirmed, notes, entraGroupId)),
            id is not null ? "Group mapping changed. The old mapping is kept in history."
            : purpose == MicrosoftGroupReads.Purpose ? "Group added. The job server reads its members from Entra in tonight's run; Ad hoc reporting lists it after that."
            : entraGroupId is null ? "Group added. The next license read finds it in Entra by name." : "Group added. The next license read finds it in Entra by its object ID.", () => Back());

    public Task<IActionResult> OnPostEndAsync(Guid id) => Act(() => commands.EndGroupAsync(Idem, id), "Group mapping ended.");

    /// <summary>Who changes the seat settings on this page: a Workbench administrator, the Platform Owner or FinOps.</summary>
    public bool CanSetSettings => CanEdit || Principal.Can(Permissions.RegistryFinance);
    public Task<IActionResult> OnPostSettingAsync(string key, string? value) => Act(() => commands.SaveSettingAsync(Idem, key, value), $"{key} saved.");

    public Task<IActionResult> OnPostSkuAsync(Guid skuId, string partNumber, string? name, string kind, bool isActive, string? notes)
        => Act(() => commands.SaveSkuAsync(Idem, skuId, partNumber, name ?? partNumber, kind, isActive, notes), "SKU saved.");
}
