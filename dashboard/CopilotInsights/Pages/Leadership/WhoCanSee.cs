using System.Text;
using CopilotInsights.Infrastructure;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc;

namespace CopilotInsights.Pages.Leadership;

/// <summary>
/// My people's usage's panel Who can see your organization: the views of the viewer's organization, given by them or by
/// an administrator, with the forms to share it with one of their own people, renew and end (see <see cref="Delegation"/>).
/// It reads only dash.OrgDelegation, through Delegation; the list of people is the ad hoc page's, unchanged.
/// </summary>
public sealed partial class MyPeopleModel
{
    protected override async Task BuildAsync()
    {
        await base.BuildAsync();
        /* Who can see your organization: on the viewer's own page only, never through a view shared with them (a view
           is never passed on), nor in an email, a download or the morning pre-cache. */
        if (ViewingFor is null && OrgHasPeople && Viewer.Upn is not null && !ForEmail && !Warming && Request.Query["handler"].Count == 0)
            await SharingPanelAsync();
    }

    /// <summary>The views of the viewer's organization, given by them or by an administrator, with the forms to give, renew and end their own.</summary>
    async Task SharingPanelAsync()
    {
        if (!await Delegation.InstalledAsync(Db)) return;
        var me = Viewer.Upn!;
        var grants = await Delegation.OnLeaderAsync(Db, me);
        var now = DateTime.UtcNow;
        var lengths = Delegation.DayChoices.Select(d => (d.ToString(System.Globalization.CultureInfo.InvariantCulture), $"{d} days")).ToList();
        var give = Form("share",
            PersonBox("person", "Person", null, tip: FieldTips.Fixed["/leadership/my-people|person"]) +
            Select("days", "Lasts", lengths, Delegation.DefaultDays.ToString(System.Globalization.CultureInfo.InvariantCulture), tipBeside: true) +
            Button("Share my organization", "Share your organization with this person? They will see these pages for your people, as you see them, until the end you chose."));
        var t = new Table
        {
            Headers = ["Person", "Given by", "As", "Reason", "Given (UTC)", "Ends (UTC)", "Status", "Change"],
            EmptyText = "Nobody else can see your organization here. Share it above, or ask an administrator.",
            Zone = Zone,
        };
        foreach (var g in grants)
        {
            var status = Delegation.Status(g, now);
            var mine = g.GivenAs == Delegation.AsLeader && string.Equals(g.LeaderUpn, me, StringComparison.OrdinalIgnoreCase);
            /* Renew: a view not ended early whose person is still in the organization (one that ran out opens again). End: one not ended. */
            object? change = status == "Ended" ? null
                : !mine ? "An administrator renews or ends it"
                : new HtmlString("<div class=\"acts\">" +
                    (status is "Moved out" or Delegation.AccountDisabled ? "" : InlineForm("renewshare", Hidden("id", g.DelegationId) +
                        Select("days", "Renew for", lengths, Delegation.DefaultDays.ToString(System.Globalization.CultureInfo.InvariantCulture), tipBeside: true) + Button("Renew", quiet: true))) +
                    InlineForm("endshare", Hidden("id", g.DelegationId) + Button("End", $"End {g.Delegate}'s view of your organization now?", quiet: true)) + "</div>");
            t.Rows.Add([g.Delegate == g.DelegateUpn ? g.DelegateUpn : $"{g.Delegate} ({g.DelegateUpn})", g.GivenByName ?? g.GivenByUpn,
                g.GivenAs == Delegation.AsAdmin ? "Administrator" : "You", g.Reason, g.GivenUtc, g.EndsUtc,
                status == "Ended" ? $"Ended {When(g.EndedUtc)}" : status, change]);
        }
        Panels.Add(new("Who can see your organization", new HtmlString(
            "<p class=\"sub\">Let one of your own people see your organization on My people's usage, My people's agents and Person details, as you see it here, " +
            $"for up to {Delegation.MaxDays} days at a time. Nothing else of yours: not your other sections, not by email, and they cannot pass it on. Every page they open for you is in the audit log.</p>" +
            give + t.Render().Value),
            $"Everyone who can see your organization here, and those whose view ended or ran out in the last {Delegation.MaxDays} days. Person: who sees it. Given by and As: you, or an administrator (who gives it to anyone, with the reason shown). " +
            "Given and Ends: when it was given and when it stops working; Renew sets a new end from today. Status: Active, Expired (past its end), Ended (ended early), Not in force: account disabled (your account or theirs is disabled or gone from the directory), or Moved out (the person no longer reports to you); the last two no longer work. You renew and end the views you gave; an administrator those an administrator gave.",
            Csv: Request.Path + "?handler=sharedcsv" + TenantQuery) { Id = "who-can-see" });
    }

    /// <summary>The views of the viewer's organization as a CSV file, as the panel lists them.</summary>
    public async Task<IActionResult> OnGetSharedCsvAsync()
    {
        if (!await PrepareAsync()) return Page();
        /* Through a view shared with the viewer: refused and audited, as every other refusal there. */
        if (ViewingFor is not null)
        {
            await S.Audit.WriteAsync(Viewer, "Denied", Request.Path, AuditScope, "export refused: " + Delegation.NotPassedOn);
            return StatusCode(403);
        }
        if (Viewer.Upn is not { } me || !await Delegation.InstalledAsync(Db)) return NotFound();
        var now = DateTime.UtcNow;
        var t = new Table { Headers = ["Person", "Sign-in", "Given by", "As", "Reason", "Given (UTC)", "Ends (UTC)", "Renewed (UTC)", "Status", "Ended (UTC)", "Ended by"] };
        foreach (var g in await Delegation.OnLeaderAsync(Db, me))
            t.Rows.Add([g.Delegate, g.DelegateUpn, g.GivenByName ?? g.GivenByUpn, g.GivenAs == Delegation.AsAdmin ? "Administrator" : "You", g.Reason, g.GivenUtc, g.EndsUtc, g.RenewedUtc, Delegation.Status(g, now), g.EndedUtc, g.EndedByUpn]);
        await S.Audit.WriteAsync(Viewer, "Export", Request.Path, AuditScope, $"{t.Rows.Count} rows: the views of the viewer's organization");
        return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(t.ToCsv())).ToArray(), "text/csv", $"who-can-see-my-organization-{DateTime.UtcNow:yyyyMMdd}.csv");
    }

    /* The leader's own changes. Each is refused through a view shared with the viewer (InsightsPage refuses any change
       made there), and is always of the viewer's own organization: the leader is the signed-in person, never a value
       from the form or the address. */

    public Task<IActionResult> OnPostShareAsync(string? person, int days) => RoleChangeAsync(null, () =>
        Viewer.Upn is not { } me ? throw new ArgumentException("your account is not in the people directory yet.")
        : Delegation.GiveAsync(Db, me, person, days, Delegation.AsLeader, me, Viewer.WindowsName, null));

    public Task<IActionResult> OnPostRenewShareAsync(int id, int days) => RoleChangeAsync(null, () =>
        Viewer.Upn is not { } me ? throw new ArgumentException("your account is not in the people directory yet.")
        : Delegation.RenewAsync(Db, id, days, me, asAdmin: false));

    public Task<IActionResult> OnPostEndShareAsync(int id) => RoleChangeAsync(null, () =>
        Viewer.Upn is not { } me ? throw new ArgumentException("your account is not in the people directory yet.")
        : Delegation.EndAsync(Db, id, me, asAdmin: false));
}
