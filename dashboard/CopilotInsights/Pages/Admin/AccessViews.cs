using System.Globalization;
using CopilotInsights.Infrastructure;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc;

namespace CopilotInsights.Pages.Admin;

/// <summary>
/// Admin › Access › Organization views: a view of any leader's organization given to anyone, with a reason, and every
/// view given, by a leader or an administrator, to renew or end (see <see cref="Delegation"/>). A leader gives their own
/// from My people's usage; here an administrator gives one where the leader cannot (someone outside their organization,
/// a leader away), and ends any that should not stand.
/// </summary>
public sealed partial class AccessModel
{
    async Task BuildViewsAsync()
    {
        if (!await Delegation.InstalledAsync(Db))
        {
            Panels.Add(new("Organization views", new HtmlString($"<p>{E(await NotSetUpAsync("Views of a leader's organization are not set up in this database", "3.9.19", "dash.OrgDelegation"))}</p>")));
            return;
        }
        var lengths = Delegation.DayChoices.Select(d => (d.ToString(CultureInfo.InvariantCulture), $"{d} days")).ToList();
        var dflt = Delegation.DefaultDays.ToString(CultureInfo.InvariantCulture);
        Panels.Add(new("Share a leader's organization", new HtmlString(Form("viewgive",
            "<div class=\"row\">" +
            PersonBox("leader", "Leader", null, tip: FieldTips.Fixed["/admin/access|leader"], list: "view-leaders") +
            PersonBox("person", "Person who may see it", null, tip: FieldTips.Fixed["/admin/access|person"], list: "view-people") +
            Select("days", "Lasts", lengths, dflt, tipBeside: true) + "</div>" +
            $"<label>{LabelWithTip("reason", "Reason")}<input type=\"text\" name=\"reason\" size=\"80\" maxlength=\"{Delegation.ReasonLength}\" required/></label>" +
            Button("Share the organization", "Share this leader's organization with this person until the end chosen? The leader sees it, with your reason."))),
            $"Lets anyone see a leader's organization on My people's usage, My people's agents and Person details, as the leader sees it there, for up to {Delegation.MaxDays} days: inside the leader's organization or not. " +
            "Nothing else of the leader's: not their other sections, not by email, and it cannot be passed on. The leader sees it on My people's usage with your name and reason. Every page opened through it is in the audit log."));

        var all = Request.Query["show"].FirstOrDefault() == "all";
        var pg = new Paging(Request, new Dictionary<string, string>
        {
            ["ends"] = "d.EndsUtc, d.DelegationId", ["given"] = "d.GivenUtc DESC, d.DelegationId DESC",
            ["leader"] = "COALESCE(lp.DisplayName, d.LeaderUpn), d.EndsUtc", ["person"] = "COALESCE(dp.DisplayName, d.DelegateUpn), d.EndsUtc",
            ["by"] = "COALESCE(gp.DisplayName, d.GivenByUpn), d.EndsUtc", ["as"] = "d.GivenAs, d.EndsUtc",
        }, "ends");
        List<OrgGrant> rows;
        using (QueryCache.Off())
            rows = await Db.QueryAsync<OrgGrant>($@"
SELECT {Delegation.Columns}, COUNT(*) OVER () AS TotalRows
FROM dash.OrgDelegation AS d
{Delegation.Joins}
WHERE (@all = 1 OR (d.EndedUtc IS NULL AND d.EndsUtc > SYSUTCDATETIME()))
  AND (@q IS NULL OR d.LeaderUpn LIKE @q OR lp.DisplayName LIKE @q OR d.DelegateUpn LIKE @q OR dp.DisplayName LIKE @q
       OR d.GivenByUpn LIKE @q OR gp.DisplayName LIKE @q OR d.Reason LIKE @q)
{pg.OrderAndPage()};", new { all = all ? 1 : 0, q = pg.Like });
        pg.Total = rows.FirstOrDefault()?.TotalRows ?? 0;
        var now = DateTime.UtcNow;
        var t = new Table
        {
            Zone = Zone, Headers = ["Leader", "Person", "Given by", "As", "Reason", "Given (UTC)", "Ends (UTC)", "Status", "Change"],
            EmptyText = all ? "No view of a leader's organization has been given yet." : "No view of a leader's organization is in force.",
            Server = new(pg, Request, ["leader", "person", "by", "as", null, "given", "ends", null, null], new HashSet<int> { 5 }),
        };
        var csv = new Table { Zone = Zone, Headers = ["View", "Leader", "Leader sign-in", "Person", "Person sign-in", "Given by", "As", "Reason", "Given (UTC)", "Ends (UTC)", "Renewed (UTC)", "Status", "Ended (UTC)", "Ended by"] };
        foreach (var g in rows)
        {
            var status = Delegation.Status(g, now);
            object? change = status == "Ended" ? null : new HtmlString("<div class=\"acts\">" +
                (g.GivenAs == Delegation.AsAdmin
                    ? InlineForm("viewrenew", Hidden("id", g.DelegationId) + Select("days", "Renew for", lengths, dflt, tipBeside: true) + Button("Renew", quiet: true))
                    : "") +
                InlineForm("viewend", Hidden("id", g.DelegationId) + Button("End", $"End {g.Delegate}'s view of {g.Leader}'s organization now?", quiet: true)) + "</div>");
            var asText = g.GivenAs == Delegation.AsAdmin ? "Administrator" : "The leader";
            t.Rows.Add([$"{g.Leader} ({g.LeaderUpn})", $"{g.Delegate} ({g.DelegateUpn})", g.GivenByName ?? g.GivenByUpn, asText, g.Reason, g.GivenUtc, g.EndsUtc,
                status == "Ended" ? $"Ended {When(g.EndedUtc)}" : status, change]);
            csv.Rows.Add([g.DelegationId, g.Leader, g.LeaderUpn, g.Delegate, g.DelegateUpn, g.GivenByName ?? g.GivenByUpn, asText, g.Reason, g.GivenUtc, g.EndsUtc, g.RenewedUtc, status, g.EndedUtc, g.EndedByUpn]);
        }
        CsvTable = csv;
        var showLinks = $"<a href=\"{E(TabHref("views"))}\"{(all ? "" : " class=\"on\"")}>In force</a> · <a href=\"{E(TabHref("views") + "&show=all")}\"{(all ? " class=\"on\"" : "")}>All, ended and expired too</a>";
        Panels.Add(new("Views of leaders' organizations", new HtmlString($"<p class=\"sub\">Show: {showLinks}</p>" +
            pg.Controls(Request, new Dictionary<string, string> { ["ends"] = "Ending first", ["given"] = "Newest", ["leader"] = "Leader", ["person"] = "Person" }, "Search leader, person, giver or reason").Value + t.Render().Value),
            "Every view of a leader's organization, given by the leader (to one of their own people) or by an administrator (to anyone, with a reason). Status: Active, Expired (past its end), Ended (ended early), Not in force: account disabled (the leader's or the person's account is disabled or gone from the directory), or Moved out " +
            "(a leader's view whose person no longer reports to them, so it no longer works). Renew sets a new end from today, at most 90 days ahead, for the views an administrator gave; the leader renews their own. End stops any view at once.",
            "full", CsvUrl()) { Id = "org-views" });
    }

    /* Each refused through a view of someone else's organization (InsightsPage), and needs the Access part (MayChangeAdmin). */

    public Task<IActionResult> OnPostViewGiveAsync(string? leader, string? person, int days, string? reason) => AdminChangeAsync(async () =>
    {
        var l = leader?.Trim();
        if (string.IsNullOrEmpty(l) || l.Length > 256) throw new ArgumentException("choose the leader whose organization is shown.");
        return await Delegation.GiveAsync(Db, l, person, days, Delegation.AsAdmin, Viewer.Upn ?? Viewer.WindowsName, null, reason);
    });

    public Task<IActionResult> OnPostViewRenewAsync(int id, int days) => AdminChangeAsync(() =>
        Delegation.RenewAsync(Db, id, days, Viewer.Upn ?? Viewer.WindowsName, asAdmin: true));

    public Task<IActionResult> OnPostViewEndAsync(int id) => AdminChangeAsync(() =>
        Delegation.EndAsync(Db, id, Viewer.Upn ?? Viewer.WindowsName, asAdmin: true));
}
