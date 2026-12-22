using System.Text;
using CopilotInsights.Data;
using CopilotInsights.Infrastructure;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;

namespace CopilotInsights.Pages.Admin;

/// <summary>The admin pages: administrators only, no report filters, a message after each change.</summary>
public abstract class AdminPage(PageServices s) : InsightsPage(s)
{
    public override string Persona => "Admin";
    public override bool AdminOnly => true;
    public override bool UsesFilters => false;
    /* An administrator names a person to grant, check or exempt: anyone in the directory can be found. */
    public override CopilotInsights.Data.LookupKind Lookup => CopilotInsights.Data.LookupKind.Directory;

    /// <summary>Whether a grant's principal is the signed-in account itself.</summary>
    protected bool IsMe(string principal) =>
        string.Equals(principal, Viewer.Upn, StringComparison.OrdinalIgnoreCase) || string.Equals(principal, Viewer.WindowsName, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// An Entra group named in the grant form, by its object ID or its exact name, looked up in Microsoft Graph so the
    /// grant holds the ID (a name can change; the ID cannot) and the name as it is today.
    /// </summary>
    protected async Task<(Guid? Id, string? Name)> EntraGroupAsync(string given)
    {
        var graph = HttpContext.RequestServices.GetRequiredService<EntraGraph>();
        if (!graph.Available)
            throw new ArgumentException("a group is DOMAIN\\Group. Entra groups need the app registration in Insights:Entra (docs/ENTRA-SIGN-IN.md).");
        if (EntraPrincipal.TryParse(given, out var parsed) || Guid.TryParse(given, out parsed))
            return (parsed, await graph.GroupNameAsync(parsed) ?? throw new ArgumentException($"no Entra group has the object ID {parsed}."));
        var found = (await graph.FindGroupsAsync(given)).Where(g => string.Equals(g.Name, given, StringComparison.OrdinalIgnoreCase)).ToList();
        return found.Count switch
        {
            0 => throw new ArgumentException($"no Entra group is named {given}. Give its exact name or its object ID."),
            1 => (found[0].Id, found[0].Name),
            _ => throw new ArgumentException($"{found.Count} Entra groups are named {given}. Give the one you mean by its object ID: {string.Join(", ", found.Select(f => f.Id))}."),
        };
    }

}

/* ---- Health ------------------------------------------------------------------------------ */

public sealed class HealthModel(PageServices s) : AdminPage(s)
{
    public override string Title => "Health";
    public override string Intro => "Is the data current, and did the last run work? The figures answer that; under them, a tab each for the steps of the pipeline and a manual refresh, the directory behind who sees what, the certificates and the other sources, and how the reports are kept fast.";
    public static readonly IReadOnlyList<PageTab> Parts = [new("pipeline", "Pipeline"), new("directory", "Directory"), new("sources", "Certificates and sources"), new("servers", "Web servers"), new("speed", "Report speed")];
    public override IReadOnlyList<PageTab> Tabs => Parts;

    /* A step by a name that says what it is, with a line on what it does ("bi star schema" and "Dashboard rollups"
       told an administrator nothing). Optional: the way records are fetched from the audit log, which a site loaded from files may never use. */
    sealed record Step(string Name, string What, DateTime? Finished, string Rows, string? Note, bool Optional = false);
    const string NotInstalled = "Not installed in this database";

    protected override async Task BuildAsync()
    {
        ShowDone();
        var steps = new List<Step>();
        async Task Try(string name, string what, string sql, string note, bool optional = false)
        {
            try
            {
                var r = (await Db.QueryAsync<(DateTime? At, long? Rows, string? Extra)>(sql)).FirstOrDefault();
                steps.Add(new(name, what, r.At, r.Rows?.ToString("#,0") ?? "—", r.Extra ?? note, optional));
            }
            catch (Microsoft.Data.SqlClient.SqlException) { steps.Add(new(name, what, null, "—", NotInstalled, optional)); }
        }
        await Try("Audit download", "Copilot audit records fetched from Microsoft Purview", "SELECT TOP (1) MergedUtc, RowsAdded, CONCAT(N'range to ', FORMAT(RangeEndUtc, 'yyyy-MM-dd HH:mm')) FROM audit.CopilotLoad WHERE MergedUtc IS NOT NULL ORDER BY MergedUtc DESC;", "rows added", optional: true);
        await Try("Sessions", "Records grouped into sessions, for session counts and lengths", "SELECT TOP (1) RunEndUtc, CAST(SessionsWritten AS BIGINT), ReportingTimeZone FROM audit.CopilotSessionRun ORDER BY RunId DESC;", "sessions written");
        await Try("Report tables", "The tables every report and Power BI read (bi.usp_RefreshBi)", "SELECT TOP (1) EndedUtc, InteractionRows, CASE WHEN SinceUtc IS NULL THEN N'full rebuild' ELSE CONCAT(N'since ', FORMAT(SinceUtc, 'yyyy-MM-dd')) END FROM bi.RefreshRun ORDER BY RunId DESC;", "interactions written");
        await Try("Dashboard totals", "Daily totals for each person and the org chart, which these pages read (dash.usp_RefreshDashboard)", "SELECT TOP (1) EndedUtc, CAST(UserDayRows AS BIGINT), CONCAT(FORMAT(People, 'N0'), N' people, ', FORMAT(ClosureRows, 'N0'), N' org pairs') FROM dash.RefreshRun ORDER BY RunId DESC;", "person-days written");
        await Try("People directory", "People, managers and departments from Active Directory", "SELECT MAX(LoadedUtc), COUNT_BIG(*), NULL FROM audit.UserDirectory;", "people");
        /* The agent workbook, from the last load that reached the tables; a later load that failed says so. */
        await Try("Agent inventory (Excel)", "The agent workbook loaded into the agent tables (tools\\Import-AgentWorkbook.ps1)", @"
SELECT TOP (1) s.EndedUtc, CAST(s.InventoryRows AS BIGINT),
       CONCAT(N'agents; ', FORMAT(s.Matched, 'N0'), N' in the audit log; file ', ISNULL(s.Source, N'?'),
              CASE WHEN s.FileCreatedUtc IS NOT NULL THEN CONCAT(N', created ', FORMAT(s.FileCreatedUtc, 'yyyy-MM-dd HH:mm'), N' UTC') END,
              CASE WHEN f.RunId IS NOT NULL THEN CONCAT(N'. The last load failed: ', f.Message) END)
FROM dash.AgentInventoryRun AS s
OUTER APPLY (SELECT TOP (1) x.RunId, x.Message FROM dash.AgentInventoryRun AS x
             WHERE x.RunId > s.RunId AND x.Status = N'Failed' ORDER BY x.RunId DESC) AS f
WHERE s.Status = N'Succeeded' ORDER BY s.RunId DESC;", "agents loaded", optional: true);

        var t = new Table { Zone = Zone, Headers = ["Step", "Last finished (UTC)", "Age", "Rows", "Detail", "Status"], Numeric = new HashSet<int> { 3 }, Sortable = false };
        var fresh = await S.Settings.IntAsync("FreshnessHours", 36);
        var behind = new List<string>();
        var old = false;
        foreach (var st in steps)
        {
            var age = st.Finished is null ? (TimeSpan?)null : DateTime.UtcNow - st.Finished.Value;
            var status = st.Finished is null ? (st.Optional ? ("muted", "Not used") : ("status-warn", "Never ran"))
                : age!.Value.TotalHours <= fresh ? ("status-ok", "Fresh") : age.Value.TotalDays <= 7 ? ("status-warn", "Stale") : ("status-bad", "Old");
            if (status.Item2 is "Never ran" or "Stale" or "Old") behind.Add(st.Name);
            old |= status.Item2 == "Old";
            t.Rows.Add([new HtmlString($"{E(st.Name)}<span class=\"cellnote\">{E(st.What)}</span>"), st.Finished,
                        age is null ? null : age.Value.TotalHours < 48 ? $"{age.Value.TotalHours:0} h" : $"{age.Value.TotalDays:0} days",
                        st.Rows, st.Finished is null && st.Note != NotInstalled ? null : st.Note, new HtmlString($"<span class=\"{status.Item1}\">{status.Item2}</span>")]);
        }
        if (OnTab("pipeline"))
            Panels.Add(new("Pipeline", t.Render(),
                $"Fresh: finished in the last {fresh} hours. Stale: in the last 7 days. Old: longer ago. Not used: this way of loading records has never run here."));

        /* The runs Invoke-CopilotPipeline.ps1 records, with the failing step and its last lines. */
        var runs0 = await HttpContext.RequestServices.GetRequiredService<CopilotInsights.Data.OpsData>().PipelineRunsAsync(10);
        if (runs0.Count > 0 && OnTab("pipeline"))
        {
            var pr = new Table { Zone = Zone, Headers = ["Run", "Started (UTC)", "Took", "Result", "Stopped at", "Server", "Last lines"] };
            foreach (var r in runs0)
                pr.Rows.Add([r.Kind, r.StartedUtc, r.EndedUtc is null ? null : $"{(r.EndedUtc.Value - r.StartedUtc).TotalMinutes:0} min",
                    new HtmlString($"<span class=\"{(r.Status == "Succeeded" ? "status-ok" : r.Status == "Running" ? "status-warn" : "status-bad")}\">{E(r.Status)}</span>"),
                    r.FailedStep, r.Host, r.Detail is null ? null : new HtmlString($"<details><summary>show</summary><pre class=\"log\">{E(r.Detail)}</pre></details>")]);
            Panels.Add(new("Pipeline runs", pr.Render(), "Recorded by Invoke-CopilotPipeline.ps1 on the job server. A failed or stuck run also raises an alert (Admin › Alerts and digests)."));
        }

        var d = (await Db.QueryAsync<(int Found, int NotFound, int NotLooked, int People, int Levelled, int Enabled, int? LastKey)>(@"
SELECT (SELECT COUNT(*) FROM bi.DimUser WHERE DirectoryStatus = N'Found'),
       (SELECT COUNT(*) FROM bi.DimUser WHERE DirectoryStatus = N'NotFound'),
       (SELECT COUNT(*) FROM bi.DimUser WHERE DirectoryStatus = N'Not looked up'),
       (SELECT COUNT(*) FROM dash.Person), (SELECT COUNT(*) FROM dash.Person WHERE Level IS NOT NULL),
       (SELECT COUNT(*) FROM dash.Person WHERE AccountEnabled = 1),
       (SELECT MAX(DateKey) FROM dash.UserDay);")).Single();
        /* The answer first. How current the reports are, whether the last run worked, and how many steps are behind;
           the tables below are the detail. */
        var today = CopilotInsights.Data.Zones.FromUtc(DateTime.UtcNow, Zone).Date;
        var lastDay = d.LastKey is int k ? new DateTime(k / 10000, k / 100 % 100, k % 100) : (DateTime?)null;
        var daysBack = lastDay is null ? 0 : (int)(today - lastDay.Value).TotalDays;
        Kpis.Add(new("Reports show data up to", lastDay?.ToString("d MMM yyyy") ?? "No data yet",
            lastDay is null ? "nothing has been loaded" : daysBack <= 1 ? "the last complete day" : daysBack == 2 ? "2 days ago" : $"{daysBack} days ago: newer records have not been loaded",
            lastDay is null ? "crit" : daysBack > 2 ? "warn" : null));
        var last = runs0.FirstOrDefault();
        if (last is null)
            Kpis.Add(new("Last pipeline run", "None recorded", "Invoke-CopilotPipeline.ps1 records each run; a load started another way is not listed"));
        else
        {
            var quiet = last.Status != "Running" && last.StartedUtc < DateTime.UtcNow.AddHours(-fresh);
            Kpis.Add(new("Last pipeline run", last.Status,
                $"{last.Kind}, started {When(last.StartedUtc)}" + (last.FailedStep is null ? "" : $"; stopped at {last.FailedStep}") + (quiet ? "; none since" : ""),
                last.Status is "Succeeded" or "Running" ? (quiet ? "warn" : null) : "crit"));
        }
        Kpis.Add(new("Steps behind", Num(behind.Count), behind.Count == 0 ? $"every step in use finished in the last {fresh} hours" : string.Join(", ", behind),
            behind.Count == 0 ? null : old ? "crit" : "warn"));

        var top = Ctx.OrgTopUpn;
        var topName = top is null ? null : await Db.ScalarAsync<string>("SELECT DisplayName FROM dash.Person WHERE Upn = @top", new { top });
        var sb = new StringBuilder("<div class=\"cards\">");
        void Card(string title, string body, string cls) => sb.Append($"<div class=\"card\"><h3 class=\"{cls}\">{E(title)}</h3><p>{body}</p></div>");
        var topSet = await S.Settings.StringAsync("OrgTopUpn") is not null;
        Card("Top of the organization", top is null ? "None found: no one person has half the directory under them, so nobody sees the whole organization by level. Set it on the Access page."
            : topName is null ? $"{E(top)} is not in the directory. Check the UPN on the Access page."
            : $"{E(topName)} ({E(top)}), {(topSet ? "set on the Access page" : "found in the org chart")}.",
            top is not null && topName is not null ? "status-ok" : "status-bad");
        Card("People placed in the org chart", $"{d.Levelled:#,0} of {d.People:#,0} directory people sit under the top. The rest see only themselves and the people under them.",
            d.People > 0 && d.Levelled >= d.People * 0.95 ? "status-ok" : "status-warn");
        var seen = d.Found + d.NotFound + d.NotLooked;
        Card("Users matched to the directory", $"{d.Found:#,0} of {seen:#,0} people in the audit data are in AD. {d.NotFound:#,0} {(d.NotFound == 1 ? "was" : "were")} not found in AD (usually people who have left); {d.NotLooked:#,0} {(d.NotLooked == 1 ? "was" : "were")} never looked up. Unmatched people count only in whole-organization views.",
            seen > 0 && d.Found >= seen * 0.95 ? "status-ok" : "status-warn");
        Card("Latest day with data", d.LastKey is null ? "No data yet." : $"{d.LastKey / 10000}-{d.LastKey / 100 % 100:00}-{d.LastKey % 100:00}", d.LastKey is null ? "status-bad" : "status-ok");
        if (OnTab("directory")) Panels.Add(new("Directory and security model", new HtmlString(sb.Append("</div>").ToString())));

        /* The certificates the pipeline signs in with (the audit app's and, where the agent workbook comes from SharePoint
           Online, that app's), and the audit searches waiting at Microsoft. */
        var ops = new StringBuilder("<div class=\"cards\">");
        void OpsCard(string title, string body, string cls) => ops.Append($"<div class=\"card\"><h3 class=\"{cls}\">{E(title)}</h3><p>{body}</p></div>");
        List<PipelineCertificate> certs = [];
        try
        {
            certs = await Certificates.ReadAsync(Db);
            var warn = await S.Settings.IntAsync("CertificateWarnDays", 30);
            if (certs.Count == 0)
                OpsCard("App certificates", "Not recorded yet: the pipeline records each certificate it signs in with at the start of every run.", "status-warn");
            /* The next certificate to expire is a figure at the top, beside the steps behind: it sat mid-page. */
            if (certs.Where(c => c.ExpiresUtc is not null).OrderBy(c => c.ExpiresUtc).FirstOrDefault() is { } soonest)
            {
                var left = (int)Math.Floor(Certificates.DaysLeft(soonest, DateTime.UtcNow) ?? 0);
                Kpis.Add(new("Next certificate to expire", left < 0 ? "Expired" : Count(left, "day"), $"{Certificates.Name(soonest.Purpose)}, on {When(soonest.ExpiresUtc)}",
                    left < 0 ? "crit" : left <= warn ? "warn" : null));
            }
            foreach (var c in certs)
            {
                var (text, cls) = Certificates.Status(c, warn, DateTime.UtcNow);
                OpsCard(Certificates.Name(c.Purpose), $"{E(text)}{(string.IsNullOrWhiteSpace(c.Subject) ? "" : $" Subject: {E(c.Subject)}.")}{(c.SeenUtc is null ? "" : $" Checked by the run of {E(When(c.SeenUtc))}.")} Its details are in the table below.", cls);
            }
        }
        catch (Microsoft.Data.SqlClient.SqlException) { OpsCard("App certificates", "Not recorded in this database (run Install-CopilotAudit.ps1 from the current release).", "status-warn"); }
        try
        {
            /* The searches of a load are rows of audit.CopilotLoadWindow only while it runs: the merge empties it. So the
               card says what is in the window tables now, then what the last merged load took (audit.CopilotLoad), which
               the merge keeps with it; a database from before that has the load's records and not its searches. */
            var q = (await Db.QueryAsync<(int Submitted, int Waiting, int Failed, int Resubmitted, DateTime? Oldest)>(@"
WITH w AS (SELECT 1 AS OfLoad, Status, Submissions, StartUtc FROM audit.CopilotLoadWindow
           UNION ALL SELECT 0, Status, Submissions, StartUtc FROM audit.CopilotBackfillWindow)
SELECT COUNT(CASE WHEN OfLoad = 1 AND Submissions > 0 THEN 1 END),
       COUNT(CASE WHEN Status IN ('Pending', 'Submitted', 'Ready', 'Downloading') THEN 1 END),
       COUNT(CASE WHEN Status = 'Failed' THEN 1 END),
       COUNT(CASE WHEN Submissions > 1 THEN 1 END),
       MIN(CASE WHEN Status IN ('Pending', 'Submitted', 'Ready', 'Downloading') THEN StartUtc END)
FROM w;")).Single();
            var kept = await Db.ScalarAsync<int>("SELECT CASE WHEN COL_LENGTH(N'audit.CopilotLoad', N'Searches') IS NULL THEN 0 ELSE 1 END") == 1;
            var l = (await Db.QueryAsync<(DateTime? MergedUtc, long? Staged, long? Added, int? Searches, int? Resubmitted)>(
                $"SELECT TOP (1) MergedUtc, RowsStaged, RowsAdded, {(kept ? "Searches, SearchesResubmitted" : "CAST(NULL AS INT), CAST(NULL AS INT)")} FROM audit.CopilotLoad WHERE MergedUtc IS NOT NULL ORDER BY MergedUtc DESC;")).FirstOrDefault();
            var (text, cls) = AuditSearches.Describe(
                new(q.Submitted, q.Waiting, q.Failed, q.Resubmitted, q.Oldest is null ? null : When(q.Oldest)),
                l.MergedUtc is null ? null : new(When(l.MergedUtc), l.Staged ?? 0, l.Added ?? 0, l.Searches, l.Resubmitted));
            OpsCard("Audit searches", E(text), cls);
        }
        catch (Microsoft.Data.SqlClient.SqlException) { OpsCard("Audit searches", "No search windows in this database (records were not fetched from the audit log here, or this is not installed).", "status-warn"); }
        if (OnTab("sources")) Panels.Add(new("Certificates and audit searches", new HtmlString(ops.Append("</div>").ToString()),
            "The pipeline signs in with one certificate to read the audit log from Microsoft Purview, and with a second to fetch the agent workbook from SharePoint Online, where one is set up; the Foundry usage load can have one of its own. Each expires on its own date, and an alert goes out before any does (Admin › Alerts and digests)."));
        if (certs.Count > 0 && OnTab("sources"))
        {
            /* Every detail the job server recorded, a certificate to a column, so two read side by side. */
            var fields = certs.Select(c => Certificates.Details(c, d => When(d))).ToList();
            var ct = new Table { Headers = ["Detail", .. certs.Select(c => Certificates.Name(c.Purpose))], Sortable = false };
            for (var i = 0; i < fields[0].Count; i++)
                if (fields.Any(f => !string.IsNullOrWhiteSpace(f[i].Value)))
                    ct.Rows.Add([fields[0][i].Field, .. fields.Select(f => (object?)f[i].Value)]);
            Panels.Add(new("Certificate details", ct.Render(),
                "As the job server held each certificate at the start of its last run. A certificate the settings name that the job server does not hold is shown as not found."));
        }

        /* AI usage outside Microsoft 365 Copilot: the last run of each optional loader. */
        if (OnTab("sources")) try
        {
            var loaded = await ExternalUsage.ReadAsync(Db);
            var ext = new StringBuilder("<div class=\"cards\">");
            foreach (var source in new[] { ExternalUsage.GitHub, ExternalUsage.Foundry })
            {
                var (text, cls) = ExternalUsage.Status(source, loaded.FirstOrDefault(r => r.Source == source), DateTime.UtcNow, d => When(d));
                ext.Append($"<div class=\"card\"><h3 class=\"{cls}\">{E(ExternalUsage.Name(source))}</h3><p>{E(text)}</p></div>");
            }
            Panels.Add(new("Other AI usage: GitHub Copilot and Foundry", new HtmlString(ext.Append("</div>").ToString()),
                "Optional loads of usage and cost from GitHub Copilot and from Foundry and Azure OpenAI, each run recorded with what it loaded. Leadership › Costs and savings and Governance › AI apps beyond Copilot read them."));
        }
        catch (Microsoft.Data.SqlClient.SqlException) { /* A site account not yet granted the table (the installer grants it): the panel is left out. */ }

        if (OnTab("pipeline"))
        {
            var runs = await Db.QueryAsync<(DateTime StartedUtc, DateTime EndedUtc, DateTime? SinceUtc, int People, int ClosureRows, int UserDayRows)>(
                "SELECT TOP (10) StartedUtc, EndedUtc, SinceUtc, People, ClosureRows, UserDayRows FROM dash.RefreshRun ORDER BY RunId DESC;");
            var rt = new Table { Zone = Zone, Headers = ["Started (UTC)", "Took", "From", "People", "Org pairs", "Person-days"], Numeric = new HashSet<int> { 3, 4, 5 }, EmptyText = "Never refreshed." };
            foreach (var r in runs)
                rt.Rows.Add([r.StartedUtc, $"{(r.EndedUtc - r.StartedUtc).TotalSeconds:0} s", r.SinceUtc is null ? "Every day" : r.SinceUtc.Value, r.People, r.ClosureRows, r.UserDayRows]);
            Panels.Add(new("Refresh the dashboard", new HtmlString(
                Form("refresh", "<input type=\"hidden\" name=\"days\" value=\"7\"/>" + Button("Refresh the last 7 days")) +
                Form("refresh", "<input type=\"hidden\" name=\"days\" value=\"0\"/>" + Button("Rebuild every day", "Rebuild every day of the rollups? On a large tenant this takes minutes.", quiet: true)) +
                rt.Render().Value),
                "The scheduled backfill refreshes the dashboard after each run. Refresh by hand after changing the directory, the top of the organization or app categories."));
        }

        if (OnTab("servers"))
        {
            /* Which release each web server runs, as each last reported itself: a server a rolling upgrade missed shows here. */
            var nodes = await WebNodes.ReadAsync(Db);
            var now = DateTime.UtcNow;
            var wt = new Table { Zone = Zone, Headers = ["Web server", "Site folder", "Version", "Started (UTC)", "Last seen (UTC)", "State"], Sortable = false,
                                 EmptyText = "No web server has reported itself yet. Install-CopilotAudit.ps1 -Dashboard adds the table this needs (dash.WebNode); each server then reports within a minute of answering a page." };
            foreach (var n in nodes)
            {
                var st = WebNodes.State(n, InsightsRelease.Version, now);
                wt.Rows.Add([n.MachineName, n.SitePath, n.Version, n.StartedUtc, n.LastSeenUtc,
                    st == "Current" ? "Current" : st == "Other version" ? $"Other version: this server runs {InsightsRelease.Version}" : $"Not seen for {(now - n.LastSeenUtc).TotalMinutes:#,0} minutes"]);
            }
            var live = nodes.Where(n => WebNodes.State(n, InsightsRelease.Version, now) != "Not seen").ToList();
            var versions = live.Select(n => n.Version).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            var listed = string.Join(", ", live.Select(n => n.Version).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(v => v, StringComparer.OrdinalIgnoreCase));
            var verdict = nodes.Count == 0 ? ""
                : live.Count == 0 ? $"<p class=\"warn\">No web server has reported in the last {WebNodes.Quiet.TotalMinutes:0} minutes.</p>"
                : versions > 1 ? $"<p class=\"warn\">{live.Count:#,0} web servers answered in the last {WebNodes.Quiet.TotalMinutes:0} minutes, on {versions} different versions ({E(listed)}). An upgrade is part way: finish it on the servers still on the older one.</p>"
                : $"<p>{live.Count:#,0} web server{(live.Count == 1 ? "" : "s")} answered in the last {WebNodes.Quiet.TotalMinutes:0} minutes, all on {E(live.FirstOrDefault()?.Version ?? InsightsRelease.Version)}.</p>";
            Panels.Add(new("Web servers", new HtmlString(verdict + wt.Render().Value),
                $"The page you are reading came from {Environment.MachineName}, on version {InsightsRelease.Version}. Web server: the machine's name. Site folder: where the site runs from on it. " +
                "Version: the release that server's site is running now, as it reported itself, not what is on its disk. Started: when its site last started (after an upgrade or a recycle). " +
                $"Last seen: the last time it reported, which it does at most once a minute when it answers a page or the load balancer's probe ({HealthProbe.Path}). " +
                $"State: Current (the same version as this server), Other version (finish or roll back the upgrade there), or Not seen (no report for {WebNodes.Quiet.TotalMinutes:0} minutes: stopped, out of the load balancer, or serving nobody). " +
                $"A server not seen for 30 days is dropped from the list. The probe also answers with its version: the {WebNodes.Header} header, or {HealthProbe.Path}?v=1.", "full"));
        }

        if (!OnTab("speed")) return;
        /* The report pages' queries are kept until the data changes, and built ahead for the whole organization. */
        var qc = HttpContext.RequestServices.GetRequiredService<QueryCache>();
        var warmer = HttpContext.RequestServices.GetRequiredService<PageWarmer>();
        var tenant = HttpContext.RequestServices.GetRequiredService<TenantAccessor>().Current.Name;
        var (hits, misses) = qc.Counts;
        var warm = warmer.Last.GetValueOrDefault(tenant);
        var state = !qc.Enabled ? "Off (Insights:QueryCacheMinutes is 0): every page reads the database every time."
            : warm is null ? "On. The pages have not been built ahead yet on this web server; it starts shortly after the site does."
            : warm.EndedUtc is null ? $"On. Building the pages ahead now: {warm.Pages:#,0} page views so far, started {When(warm.StartedUtc)}."
            : $"On. Built ahead {When(warm.EndedUtc)}: {warm.Pages:#,0} page views in {warm.Seconds / 60:0.#} minutes{(warm.Failed > 0 ? $", {warm.Failed:#,0} not built" : "")}.";
        /* The daily pre-cache, which Invoke-InsightsPrecache.ps1 asks for. */
        var pre = warmer.LastPrecache;
        var slowest = pre?.Tenants.Select(x => x.SlowestFromMemorySeconds).DefaultIfEmpty(0).Max() ?? 0;
        var over = pre?.Tenants.Sum(x => x.OverOneSecond) ?? 0;
        var precache = pre is null ? "No pre-cache on this web server since the site started (Invoke-InsightsPrecache.ps1; the installer schedules it daily)."
            : pre.EndedUtc is null ? $"Pre-cache asked for {When(pre.RequestedUtc ?? pre.StartedUtc)}: building every page again now."
            : $"Last pre-cache {When(pre.EndedUtc)}: {pre.Outcome}, {pre.Tenants.Sum(x => x.Pages):#,0} page views built again; from memory the slowest took {slowest:0.00} s{(over > 0 ? $", {over:#,0} over a second" : "")}.";
        /* The results the web servers share, in the database. */
        var shared = HttpContext.RequestServices.GetRequiredService<SharedCache>();
        var (sHits, sStored, _) = shared.Counts;
        var size = shared.Enabled ? await shared.SizeAsync() : null;
        var sharing = !shared.Enabled ? "Shared with the other web servers: off on this one (Insights:SharedQueryCache)."
            : size is not { } sz ? "Shared with the other web servers: not yet; Install-CopilotAudit.ps1 -Dashboard adds the table it needs (dash.QueryCacheShared)."
            : $"Shared with the other web servers, in the database: {sz.Results:#,0} results, {sz.Bytes / 1048576.0:#,0.#} MB. Since the site started, this one read {sHits:#,0} from there and kept {sStored:#,0}.";
        Panels.Add(new("Report speed", new HtmlString($"<p>{E(state)}</p><p>{E(precache)}</p><p>{E(sharing)}</p><p class=\"sub\">Since the site started on this web server: {hits:#,0} queries answered from memory, {misses:#,0} read from the database.</p>"),
            "A report page's queries are kept in memory until the data changes: a refresh, a finished pipeline run, a license or directory read, or a change to a setting or reference data. " +
            "After each change, and again when the results expire, every report is built once in the background for the whole organization, at every period, so the top two levels and the holders of Company-wide access get each page at once. " +
            "A manager's own part of the organization is kept from the first time someone opens it. A list edited all day (flag triage, exported license actions, confirmed accounts) has a version of its own, " +
            "read from the database for every page: a page that reads one is kept until that list changes, on this web server or another. With several web servers, each keeps results in its own memory and shares them " +
            "through the database, and the morning build runs on one at a time: the others read what it kept.", "half"));
    }

    public Task<IActionResult> OnPostRefreshAsync(int days) => AdminChangeAsync(false, async () =>
    {
        DateTime? since = days > 0 ? DateTime.UtcNow.Date.AddDays(-days) : null;
        await Db.ExecuteAsync("EXEC dash.usp_RefreshDashboard @SinceUtc = @since;", new { since }, timeout: 3600);
        return since is null ? "Dashboard rebuilt: every day." : $"Dashboard refreshed from {since:yyyy-MM-dd}.";
    });
}

/* ---- Reports shown ----------------------------------------------------------------------- */

/// <summary>Which reports the dashboard shows: laid out as the start page is, a box to tick for each.</summary>
public sealed class ReportsModel(PageServices s) : AdminPage(s)
{
    public override string Title => "Reports shown";
    public override string Intro => "Turn a report off and it is gone for everyone, administrators too: from the navigation, from the start page, and at its address. " +
        "Mark one Beta and it is shown only to administrators and to the people given a preview of it in Admin › Access. Change either here at any time. Nothing is deleted. " +
        "Where Copilot Seat Management is set up, its pages are listed last and are turned off or marked Beta the same way.";

    protected override async Task BuildAsync()
    {
        ShowDone();
        /* The page's own HiddenReports leaves out the beta reports for a viewer without a preview; this page shows the settings.
           Copilot seats is never turned off: a row for it written by hand is read as not there. */
        var hidden = global::Governance.Web.Infrastructure.SeatPagesShown.TurnedOff(await CopilotInsights.Pages.HiddenReports.GetAsync(S.Settings))!;
        var beta = BetaReports;
        var all = CopilotInsights.Pages.HiddenReports.Choices.ToList();
        /* The seat pages with Copilot seats first: it can be marked Beta, not turned off. */
        var seat = await SeatChoicesAsync() is { } sc ? sc with { Pages = global::Governance.Web.Infrastructure.SeatPagesShown.BetaPages } : null;
        if (seat is not null) all.Add(seat);
        static bool Fixed(NavPage p) => p.Path == global::Governance.Web.Infrastructure.SeatPagesShown.Seats.Path;
        var total = all.Sum(g => g.Pages.Count);
        var off = all.Sum(g => g.Pages.Count(p => CopilotInsights.Pages.HiddenReports.Is(hidden, p.Path)));
        var inBeta = all.Sum(g => g.Pages.Count(p => !CopilotInsights.Pages.HiddenReports.Is(hidden, p.Path) && CopilotInsights.Pages.HiddenReports.Is(beta, p.Path)));
        Kpis.Add(new("Reports shown", Num(total - off - inBeta), $"of {total:#,0}"));
        Kpis.Add(new("Beta", Num(inBeta), inBeta == 0 ? "none in beta" : "administrators and previews only", inBeta > 0 ? "warn" : null));
        Kpis.Add(new("Turned off", Num(off), off == 0 ? "every report is shown" : "gone for everyone", off > 0 ? "warn" : null));

        var cards = string.Concat(all.Select(g =>
            $"<div class=\"card pick\"><h3 class=\"cat\">{E(g.Persona)}</h3><p>{E(g.Who)}</p>" +
            $"<label class=\"all\"><input type=\"checkbox\" data-all{(g.Pages.All(p => !CopilotInsights.Pages.HiddenReports.Is(hidden, p.Path)) ? " checked" : "")}/> All of {E(g.Persona)}</label><ul>" +
            string.Concat(g.Pages.Select(p =>
                /* Copilot seats is always shown: its box is ticked and cannot be changed, and is not sent. */
                (ReferenceEquals(g, seat) && Fixed(p)
                    ? $"<li><label title=\"{E($"{p.Title} and its line-of-business pages cannot be turned off: a closed seat page sends people there")}\"><input type=\"checkbox\" checked disabled/> {E(p.Title)} <span class=\"sub\">always shown</span></label>"
                    : $"<li><label><input type=\"checkbox\" name=\"show\" value=\"{E(p.Path)}\"{(CopilotInsights.Pages.HiddenReports.Is(hidden, p.Path) ? "" : " checked")}/> {E(p.Title)}" +
                      (p.Role is null ? "" : $" <span class=\"sub\">{E(p.Role)} role</span>") + "</label>") +
                $" <label class=\"sub\" title=\"{E($"Beta: {p.Title} is shown only to administrators and to the people given a preview of it")}\"><input type=\"checkbox\" name=\"beta\" value=\"{E(p.Path)}\"" +
                $"{(CopilotInsights.Pages.HiddenReports.Is(beta, p.Path) ? " checked" : "")}/> Beta</label></li>")) +
            "</ul></div>"));
        Panels.Add(new("Reports", new HtmlString(
            "<p class=\"sub\">A ticked report is shown to the people who may open it; its roles and levels still apply. Untick a report to turn it off for everyone. " +
            "Tick Beta as well to show it only to administrators and to the people given a preview of it (Admin › Access, Beta reports they preview).</p>" +
            Form("save", $"<div class=\"cards\">{cards}</div><p>{Button("Save")}</p>")),
            "A report that is turned off is not found at its address, and its exports and forms are refused. Links to it from other reports stop working, so turn off a detail page (Agent detail, App detail, Person record) together with the lists that open it. " +
            "A beta report is the same for anyone not given a preview of it, and shows a Beta badge to those who are: their sections, scope, named lists, minimum group size and privacy mode still apply. " +
            "The morning pre-cache leaves beta reports out. Untick Beta to show the report to everyone with its section; the previews granted for it then do nothing. " +
            "Scheduled digests, extracts, the board pack and the data API are set on their own pages and are not changed here. Admin pages cannot be turned off." +
            (seat is null ? "" : " The Copilot seat pages are turned off or marked Beta the same way. A seat page in beta is shown only to administrators and to the people given a preview, and to them only where the seat roles open it already: a preview never opens a seat page on its own. " +
                                 "Copilot seats (with its line-of-business pages) cannot be turned off, but it can be marked Beta: to try Copilot Seat Management with a few people first, mark it and the seat pages Beta. Anyone else who opens it is told it is in beta. " +
                                 "The pages the seats are set up on (Lines of business, Seat groups, Seat management roles and settings) always stay. " +
                                 "Detailed audit keeps its filters when Exception report or New hire report is turned off, and the figures on Hierarchy audit open Detailed audit, so turn those off together."), "full"));
    }

    /// <summary>
    /// The Copilot seat pages that can be turned off (<see cref="global::Governance.Web.Infrastructure.SeatPagesShown"/>), where the
    /// Workbench is set up in this tenant: a card like a section's, named as the menu names the Workbench's pages.
    /// </summary>
    async Task<NavGroup?> SeatChoicesAsync()
    {
        var tenants = HttpContext.RequestServices.GetRequiredService<TenantAccessor>();
        if (!HttpContext.RequestServices.GetRequiredService<global::Governance.Web.Infrastructure.WorkbenchState>().OnFor(tenants)) return null;
        var choices = global::Governance.Web.Infrastructure.SeatPagesShown.Choices;
        return await global::Governance.Web.Infrastructure.WorkbenchMode.SeatsOnlyAsync(HttpContext) ? choices : choices with { Persona = "Governance Workbench: Copilot seat pages" };
    }

    public Task<IActionResult> OnPostSaveAsync(string[] show, string[]? beta) => AdminChangeAsync(async () =>
    {
        var shown = new HashSet<string>(show ?? [], StringComparer.OrdinalIgnoreCase);
        var betaNow = new HashSet<string>(beta ?? [], StringComparer.OrdinalIgnoreCase);
        var pages = CopilotInsights.Pages.HiddenReports.Choices.SelectMany(g => g.Pages).ToList();
        var before = await CopilotInsights.Pages.HiddenReports.GetAsync(S.Settings);
        var betaBefore = await CopilotInsights.Pages.HiddenReports.BetaAsync(S.Settings);
        var by = Viewer.Upn ?? Viewer.WindowsName;
        var off = new List<string>(); var on = new List<string>(); var toBeta = new List<string>(); var fromBeta = new List<string>();
        async Task SetAsync(string name, bool value, string description)
        {
            if (value)
                await Db.ExecuteAsync(@"
UPDATE dash.Setting SET Value = N'1', UpdatedBy = @by, UpdatedUtc = SYSUTCDATETIME() WHERE Name = @name;
IF @@ROWCOUNT = 0 INSERT INTO dash.Setting (Name, Value, Description, UpdatedBy) VALUES (@name, N'1', @description, @by);", new { name, by, description });
            else
                await Db.ExecuteAsync("DELETE FROM dash.Setting WHERE Name = @name;", new { name });
        }
        /* The Copilot seat pages after the reports: turned off and marked Beta the same way; Copilot seats marked Beta only. */
        var seatPages = await SeatChoicesAsync() is null ? [] : global::Governance.Web.Infrastructure.SeatPagesShown.BetaPages;
        var seats = global::Governance.Web.Infrastructure.SeatPagesShown.Seats;
        foreach (var (p, mayTurnOff) in pages.Select(p => (p, true)).Concat(seatPages.Select(p => (p, p.Path != seats.Path))))
        {
            var hide = !shown.Contains(p.Path);
            if (mayTurnOff && hide != CopilotInsights.Pages.HiddenReports.Is(before, p.Path))
            {
                (hide ? off : on).Add(p.Title);
                await SetAsync(CopilotInsights.Pages.HiddenReports.Prefix + p.Path, hide, "This report is turned off (Admin › Reports shown).");
            }
            var isBeta = betaNow.Contains(p.Path);
            if (isBeta != CopilotInsights.Pages.HiddenReports.Is(betaBefore, p.Path))
            {
                (isBeta ? toBeta : fromBeta).Add(p.Title);
                await SetAsync(CopilotInsights.Pages.HiddenReports.BetaPrefix + p.Path, isBeta, "This report is in beta: administrators and the people given a preview of it (Admin › Reports shown).");
            }
        }
        S.Settings.Invalidate();
        if (off.Count + on.Count + toBeta.Count + fromBeta.Count == 0) return "The reports shown are unchanged.";
        return "Reports shown changed." + (off.Count > 0 ? $" Turned off: {string.Join(", ", off)}." : "") + (on.Count > 0 ? $" Turned on: {string.Join(", ", on)}." : "") +
               (toBeta.Count > 0 ? $" Now beta: {string.Join(", ", toBeta)}." : "") + (fromBeta.Count > 0 ? $" Out of beta, shown to everyone with its section: {string.Join(", ", fromBeta)}." : "");
    });
}

/* ---- Access ------------------------------------------------------------------------------ */

/// <summary>
/// Who sees what, in one place: the people and groups with everything each holds and one editor for each, the profiles,
/// the rules that apply to everyone, and one person's access worked out. The Profiles part keeps the address it had as
/// a page of its own as its right, so an Admin grant limited to either page opens exactly what it opened before.
/// </summary>
public sealed partial class AccessModel(PageServices s) : AdminPage(s)
{
    public override string Title => "Access";
    public override string Intro => "Who sees which sections, and how much of the organization. Every section of the menu is granted here: a section no grant opens for a person is not in their menu and its reports are refused, whatever their level. " +
        "Levels decide how much a section shows: levels 1 and 2 below the top see the whole company, everyone else their own part of it, unless a grant says the whole company for its sections or they hold Company-wide access.";

    public const string Address = "/admin/access", ProfilesAddress = "/admin/profiles";

    /// <summary>The page's parts: who holds what, the profiles, the rules that apply to everyone, one person's access worked out, and the views of leaders' organizations given to others.</summary>
    public static readonly IReadOnlyList<PageTab> Parts = [new("people", "People and groups"), new("profiles", "Profiles"), new("rules", "Rules"), new("check", "Check access"), new("views", "Organization views")];

    /// <summary>The Admin page a part needs: Profiles its own, as when it was a page; the others Access.</summary>
    public static string RightOf(string tab) => tab == "profiles" ? ProfilesAddress : Address;

    /* One part at a time, and only the parts the viewer's Admin role covers. */
    public override IReadOnlyList<PageTab> Tabs => Viewer is null ? Parts : [.. Parts.Where(t => Viewer.CanAdmin(RightOf(t.Key)))];
    bool MayPeople => Viewer.CanAdmin(Address);
    bool MayProfiles => Viewer.CanAdmin(ProfilesAddress);
    protected override bool MayOpenAdmin => MayPeople || MayProfiles;
    /* A change to a profile (its handlers begin "profile") needs the Profiles part; every other change, Access. */
    protected override bool MayChangeAdmin => Request.Query["handler"].ToString().StartsWith("profile", StringComparison.OrdinalIgnoreCase) ? MayProfiles : MayPeople;
    bool On(string key) => OnTab(key) && Viewer.CanAdmin(RightOf(key));

    const string EditorId = "p-editor", ListId = "p-grants", WhoId = "p-who";

    sealed class GrantRow
    {
        public int GrantId { get; set; }
        public string Principal { get; set; } = "";
        public string PrincipalType { get; set; } = "";
        public string Role { get; set; } = "";
        public string? Note { get; set; }
        public string GrantedBy { get; set; } = "";
        public DateTime GrantedUtc { get; set; }
        public string? DisplayName { get; set; }
        public string? Pages { get; set; }
        public bool OrgWide { get; set; }
        public string? PrincipalName { get; set; }
        public string? Sections { get; set; }
        public bool NamedPeople { get; set; }
    }

    /// <summary>Whether this database has 3.1.0's section grants (dash.RoleGrant.Sections).</summary>
    async Task<bool> HasSectionsAsync() => await Db.ScalarAsync<int>("SELECT CASE WHEN COL_LENGTH(N'dash.RoleGrant', N'Sections') IS NULL THEN 0 ELSE 1 END;") == 1;

    /// <summary>Whether dash.RoleGrant has the Pages column that limits an Admin grant to some pages (added by the schema script).</summary>
    async Task<bool> HasPagesAsync() => await Db.ScalarAsync<int>("SELECT CASE WHEN COL_LENGTH(N'dash.RoleGrant', N'Pages') IS NULL THEN 0 ELSE 1 END;") == 1;

    /// <summary>Whether this database has 2.8.0's grant columns (the whole organization, Entra groups).</summary>
    async Task<bool> Has28Async() => await Db.ScalarAsync<int>("SELECT CASE WHEN COL_LENGTH(N'dash.RoleGrant', N'OrgWide') IS NULL THEN 0 ELSE 1 END;") == 1;

    /* What this database has, read once a request: an older one still opens the page, with less on it. */
    bool _has28, _hasPages, _has31, _profilesOn, _workbenchOn, _seatsOnly;

    async Task SchemaAsync()
    {
        _has28 = await Has28Async();
        _hasPages = await HasPagesAsync();
        _has31 = await HasSectionsAsync();
        _profilesOn = await InstalledAsync();
        /* The Workbench's roles and sections only where the Workbench is set up. */
        _workbenchOn = HttpContext.RequestServices.GetRequiredService<global::Governance.Web.Infrastructure.WorkbenchState>().On;
        /* What the Workbench is used for decides what its sections and roles are called here, as it does in the menu. */
        _seatsOnly = await global::Governance.Web.Infrastructure.WorkbenchMode.SeatsOnlyAsync(HttpContext);
    }

    static bool Is(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    protected override async Task BuildAsync()
    {
        ShowDone();
        await SchemaAsync();
        if (On("people")) await BuildPeopleAsync();
        if (On("profiles")) await BuildProfilesAsync();
        if (On("rules")) await BuildRulesAsync();
        if (On("check")) await BuildCheckAsync();
        if (On("views")) await BuildViewsAsync();
    }

    /* ---- Rules: what applies to everyone ---- */

    async Task BuildRulesAsync()
    {
        var set = await S.Settings.AllAsync();
        var levels = await Db.QueryAsync<(byte? Level, int N)>("SELECT Level, COUNT(*) FROM dash.Person WHERE AccountEnabled = 1 GROUP BY Level ORDER BY Level;");
        var max = Math.Clamp(int.TryParse(set.GetValueOrDefault("MaxViewerLevel"), out var mv) ? mv : 0, 0, 15);
        /* The two settings that decide who sees what. The period, the thresholds, the prices and the time zone, which
           were here too, are on Targets and assumptions. */
        Panels.Add(new("Settings", new HtmlString(Form("settings",
            Input("OrgTopUpn", "Top of the organization (UPN)", set.GetValueOrDefault("OrgTopUpn"), 34) +
            Input("MinGroupSize", "Minimum group size", set.GetValueOrDefault("MinGroupSize"), 4, "number") +
            Button("Save settings")) +
            Fold("What each setting does", "<ul class=\"tips sub\">" +
            $"<li><b>Top of the organization.</b> Usually the CEO: they and their direct reports (levels 1 and 2) see the whole company in the sections granted to them. Empty by default: the dashboard then uses the one the org chart shows{(set.GetValueOrDefault("OrgTopUpnDetected") is { Length: > 0 } det ? $" ({E(det)})" : "")}.</li>" +
            "<li><b>Minimum group size.</b> A group smaller than this is folded into \"Smaller groups\" wherever reports break figures down, and what is folded reaches it too, so no figure describes one or two people. It is also the smallest part of the organization a report can be narrowed to. Default 5.</li>" +
            "</ul>")),
            "A change takes effect at once, and is recorded in the audit log. The default period, the unused and reclaim thresholds, the license price, the currency and the time zone are on Admin › Targets and assumptions."));

        /* Who can open the dashboard: levels 1 to N below the top, with each choice's head count. */
        var deepest = Math.Min(15, Math.Max(max, levels.Where(l => l.Level is not null).Select(l => (int)l.Level!.Value).DefaultIfEmpty(0).Max()));
        var everyone = levels.Sum(l => l.N);
        var granted = await Db.QueryAsync<(string PrincipalType, int N)>(
            "SELECT PrincipalType, COUNT(DISTINCT Principal) FROM dash.RoleGrant WHERE Role <> 'Admin' GROUP BY PrincipalType;");
        int Grants(string type) => granted.FirstOrDefault(g => g.PrincipalType == type).N;
        var choices = new List<(string Value, string Label)> { ("0", $"Everyone in the directory ({everyone:#,0} people)") };
        for (var n = 1; n <= deepest; n++)
            choices.Add((n.ToString(), $"Levels 1 to {n} ({levels.Where(l => l.Level is { } v && v <= n).Sum(l => l.N):#,0} people)"));
        Panels.Add(new("Who can open the dashboard", new HtmlString(Form("limit",
            $"<label>Open to<select name=\"MaxViewerLevel\">" +
            string.Concat(choices.Select(c => $"<option value=\"{c.Value}\"{(c.Value == max.ToString() ? " selected" : "")}>{E(c.Label)}</option>")) + "</select></label>" +
            Button("Save", "Change who can open the dashboard? It applies from the next page, export and data API call, on every web server, and to the manager digests within a minute."))),
            $"Level 1 is the top of the organization, level 2 reports to them, and so on. Levels open no section: within them, a person sees only the sections granted to them (People and groups), and nothing until one is. Whatever their level, anyone granted a section or a role other than Admin is let in too: " +
            $"{Grants("User"):#,0} people and {Grants("Group"):#,0} groups today. Administrators outside the levels keep the Admin pages (one limited to some pages, those), so a wrong choice can be put right here. " +
            "Managers below the levels stop getting the manager digest. People with no level (not under the top) are left out by any limit." +
            (max > 0 ? $" Now: levels 1 to {max}." : " Now: everyone.") + " Default: everyone."));

        /* What a person without access reads, in the administrator's own words (NoAccess.cs). */
        await BuildNoAccessAsync(set);

        /* Levels never on a revoke, reclaim or training list, with each choice's head count. */
        var keep = await CopilotInsights.Data.ProtectedLevels.LevelsAsync(S.Settings);
        var keepChoices = new List<(string Value, string Label)> { ("0", "None: anyone can be listed") };
        for (var n = 1; n <= Math.Max(deepest, keep); n++)
            keepChoices.Add((n.ToString(), $"Levels 1 to {n} ({levels.Where(l => l.Level is { } v && v <= n).Sum(l => l.N):#,0} people)"));
        Panels.Add(new("Never on revoke or train lists", new HtmlString(Form("protect",
            $"<label>Leave out<select name=\"ProtectedLevels\">" +
            string.Concat(keepChoices.Select(c => $"<option value=\"{c.Value}\"{(c.Value == keep.ToString() ? " selected" : "")}>{E(c.Label)}</option>")) + "</select></label>" +
            Button("Save", "Change who is never listed to revoke or train? It applies to every such list, its files, the counts, the digests and the data API."))),
            "People at these levels of the organization are never on Upgrade, train or revoke (train and revoke), Swap list, Unused licenses, Better on pay-as-you-go, " +
            "Fading use, Not started, Enablement's one-off and not-started people, or License optimization's counts, nor in their files, digests and the data API. " +
            "Lists of accounts nobody can use keep everyone: disabled and departed accounts, departures ahead and non-human accounts." +
            $" Now: {(keep == 0 ? "none" : $"levels 1 to {keep}")}. Default: levels 1 to 5."));

        /* Grants to groups only, for an identity governance tool that governs groups. */
        var groupsOnly = await GroupGrants.OnlyAsync(S.Settings);
        /* Only a full administrator changes it: an Admin role limited to Access is what it constrains. */
        Panels.Add(new("Grants to groups only", new HtmlString(Viewer.IsAdmin ? Form("groupsonly",
            $"<label>Grants to single people<select name=\"GroupGrantsOnly\">" +
            $"<option value=\"0\"{(groupsOnly ? "" : " selected")}>Allowed</option><option value=\"1\"{(groupsOnly ? " selected" : "")}>Refused: groups only</option></select></label>" +
            Button("Save", "Change whether access can be granted to single people? It applies to Access and Profiles at once."))
            : $"<p class=\"sub\">Grants to single people: {(groupsOnly ? "refused, groups only" : "allowed")}. Only a full administrator changes this.</p>"),
            "On, Access and Profiles grant sections, roles and profiles to AD or Entra groups only, so an identity governance tool (Oracle Identity Governance, Entra ID Governance and the like) " +
            "that requests, approves, reviews and removes group membership sees all of who has access. What people hold already is kept, and can be narrowed or removed, not widened. " +
            "Invoke-CopilotMaintenance.ps1 -Task GrantRole still grants to a person, for a break-glass account. dash.vGovernedGrant lists every grant for the tool to read (role CopilotGovernanceReader)." +
            $" People holding a grant of their own today: {Grants("User"):#,0}." + (groupsOnly ? " Now: groups only." : " Now: allowed.") + " Default: allowed."));

        var lt = new Table { Headers = ["Level", "People", "Sees"], Numeric = new HashSet<int> { 1 }, Sortable = false };
        foreach (var l in levels)
            lt.Rows.Add([l.Level?.ToString() ?? "Not under the top", l.N,
                         !AccessRules.MayUseDashboard(l.Level, new HashSet<string>(), max) ? "Nothing, unless granted" : l.Level is 1 or 2 ? "The sections granted to them, for the whole company" : "The sections granted to them, for their own part"]);
        Panels.Add(new("People by level", lt.Render(), null, "half"));
        await WhoLosesAccessAsync(max);
    }

    /* ---- People and groups: everything each holds, and one editor for each ---- */

    /// <summary>What a grant gives, as the list and the editor say it.</summary>
    string Holds(GrantRow g) =>
        E(Roles.Title(g.Role, _seatsOnly)) +
        (Is(g.Role, Roles.Sections) ? $" <small>({E(Sections.Names(g.Sections, _seatsOnly))}{(Sections.OnlyWorkbench(g.Sections) ? "" : g.OrgWide ? "; whole company, these sections only" : "; their own team" + E(Sections.AlwaysWideNote(g.Sections)))}{(g.NamedPeople ? "; named people" : "")})</small>"
         : AccessRules.IsOlder(g.Role) ? $" <small>(older role{(g.OrgWide ? "; whole company" : "")})</small>"
         : g.OrgWide && AccessRules.IsPersona(g.Role) ? " <small>(whole company)</small>" : "") +
        (Is(g.Role, Roles.Admin) && AdminPages.Limits(g.Pages) ? $" <small>({E(AdminPages.Names(g.Pages))})</small>" : "") +
        (Is(g.Role, Roles.Preview) && !string.IsNullOrEmpty(g.Pages) ? $" <small>({E(CopilotInsights.Pages.HiddenReports.Titles(g.Pages))})</small>" : "");

    string GrantColumns => "g.GrantId, g.Principal, g.PrincipalType, g.Role, g.Note, g.GrantedBy, g.GrantedUtc" +
        (_hasPages ? ", g.Pages" : "") + (_has28 ? ", g.OrgWide, g.PrincipalName" : "") + (_has31 ? ", g.Sections, g.NamedPeople" : "");

    /// <summary>Every role and section grant one person or group holds.</summary>
    async Task<List<GrantRow>> RowsOfAsync(string principal) =>
        (await Db.QueryAsync<GrantRow>($"SELECT {GrantColumns} FROM dash.RoleGrant AS g WHERE g.Principal = @principal;", new { principal })).ToList();

    /// <summary>The profiles, each with what it gives and whether it gives Admin.</summary>
    async Task<List<(int Id, string Name, string Gives, bool Admin)>> ProfileChoicesAsync()
    {
        if (!_profilesOn) return [];
        var roles = await RolesAsync();
        return (await Db.QueryAsync<(int Id, string Name)>("SELECT ProfileId, Name FROM dash.AccessProfile ORDER BY Name;"))
            .Select(p => (p.Id, p.Name, AccessProfiles.Describe(roles.GetValueOrDefault(p.Id) ?? []), (roles.GetValueOrDefault(p.Id) ?? []).Any(r => Is(r.Role, Roles.Admin)))).ToList();
    }

    /// <summary>The person or group the address names (a row's Edit, or the form above the list), and what is wrong with it, if anything.</summary>
    sealed record Asked(string Principal, string Type, string? Name, string? Problem);

    async Task<Asked?> AskedAsync()
    {
        var entra = Request.Query["entraGroup"].FirstOrDefault()?.Trim();
        var edit = !string.IsNullOrEmpty(entra) ? entra : Request.Query["edit"].FirstOrDefault()?.Trim();
        if (string.IsNullOrEmpty(edit)) return null;
        if (edit.Length > 256) return new(edit[..256], "User", null, "Give a UPN, DOMAIN\\Group or an Entra group.");
        /* Someone who holds something already is what their grants say they are. */
        var known = (await Db.QueryAsync<(string? Principal, string Type, string? Name)>(
            "SELECT TOP (1) Principal, PrincipalType, " + (_has28 ? "PrincipalName" : "CAST(NULL AS NVARCHAR(256))") + " FROM dash.RoleGrant WHERE Principal = @edit" +
            (_profilesOn ? " UNION ALL SELECT TOP (1) Principal, PrincipalType, PrincipalName FROM dash.ProfileGrant WHERE Principal = @edit" : "") + ";", new { edit })).FirstOrDefault();
        if (known.Principal is not null) return new(known.Principal, known.Type, known.Name, null);
        var asked = Request.Query["type"].FirstOrDefault();
        var type = !string.IsNullOrEmpty(entra) ? "Group" : asked is "User" or "Group" ? asked : edit.Contains('@') ? "User" : "Group";
        if (type == "User" && !edit.Contains('@') && !edit.Contains('\\')) return new(edit, type, null, "A user is a UPN (name@domain) or DOMAIN\\name. For a group, choose Group.");
        if (type == "Group" && !edit.Contains('\\'))
        {
            /* An Entra group, by its name or its object ID: kept by the ID. */
            try
            {
                var (id, name) = await EntraGroupAsync(edit);
                return new(EntraPrincipal.Of(id!.Value), type, name, null);
            }
            catch (ArgumentException ex) { return new(edit, type, null, char.ToUpperInvariant(ex.Message[0]) + ex.Message[1..]); }
        }
        return new(edit, type, null, null);
    }

    async Task BuildPeopleAsync()
    {
        var entraGroups = HttpContext.RequestServices.GetRequiredService<EntraGraph>().Available && _has28;
        /* ?section= ticks a section for whoever is opened next (from Who loses access). */
        var preset = Request.Query["section"].FirstOrDefault() is { } pre ? Sections.Find(pre) : null;
        if (await AskedAsync() is { } asked)
        {
            await EditorAsync(asked, preset);
            return;
        }

        Panels.Add(new("Add or change access", new HtmlString(
            $"<form class=\"admin\" method=\"get\" action=\"{E(Request.Path)}#{EditorId}\">{Hidden("tab", "people")}{(preset is null ? "" : Hidden("section", preset.Key))}" +
            PersonBox("edit", "Person (name or UPN) or group (DOMAIN\\Group)", null, 34, FieldTips.Fixed["principal"]) + Select("type", "Type", ["User", "Group"], "User", tipBeside: true) +
            (entraGroups ? EntraGroupBox(tipBeside: true) : "") + Button("Open") + "</form>" +
            (preset is null ? "" : $"<p class=\"sub\"><b>{E(preset.Name)}</b> will be ticked for whoever you open. <a href=\"{E(TabHref("people"))}#{WhoId}\">Not this time</a></p>")),
            "Name a person or a group to see everything they hold and change it in one step. Someone new holds nothing yet: tick what they should have and save. " +
            "A group grant follows AD membership at sign-in, so it is the easiest to run at scale." +
            (entraGroups ? " An Entra group is checked through Microsoft Graph at sign-in, nested groups included, and is kept by its object ID, so renaming it changes nothing." : "")) { Id = WhoId });

        /* The list: one row per person or group, with everything they hold; paged by principal. */
        var profiles = _profilesOn ? (await Db.QueryAsync<(int Id, string Name)>("SELECT ProfileId, Name FROM dash.AccessProfile ORDER BY Name;")).ToList() : [];
        var holding = Request.Query["role"].FirstOrDefault();
        var roleFilter = holding is not null && Roles.All.Contains(holding) ? holding : null;
        int? profileFilter = holding is not null && holding.StartsWith("profile:", StringComparison.Ordinal) && int.TryParse(holding[8..], out var pf) && profiles.Any(p => p.Id == pf) ? pf : null;
        var pg = new Paging(Request, new Dictionary<string, string>
        {
            ["principal"] = "g.Principal", ["new"] = "MAX(g.GrantedUtc) DESC, g.Principal",
            ["name"] = "MAX(p.DisplayName), g.Principal", ["type"] = "MAX(g.PrincipalType), g.Principal", ["by"] = "MAX(g.GrantedBy), g.Principal",
        }, "principal");
        /* Whoever holds a role, a section grant or a profile. */
        var source = _profilesOn
            ? "(SELECT Principal, PrincipalType, Note, GrantedBy, GrantedUtc FROM dash.RoleGrant UNION ALL SELECT Principal, PrincipalType, Note, GrantedBy, GrantedUtc FROM dash.ProfileGrant)"
            : "dash.RoleGrant";
        var principals = await Db.QueryAsync<(string Principal, int TotalRows)>($@"
SELECT g.Principal, COUNT(*) OVER () AS TotalRows
FROM {source} AS g LEFT JOIN dash.Person AS p ON p.Upn = g.Principal
WHERE (@role IS NULL OR EXISTS (SELECT 1 FROM dash.RoleGrant AS r WHERE r.Principal = g.Principal AND r.Role = @role))
  {(_profilesOn ? "AND (@profile IS NULL OR EXISTS (SELECT 1 FROM dash.ProfileGrant AS h WHERE h.Principal = g.Principal AND h.ProfileId = @profile))" : "")}
  AND (@q IS NULL OR g.Principal LIKE @q OR p.DisplayName LIKE @q OR g.Note LIKE @q)
GROUP BY g.Principal
{pg.OrderAndPage()};", new { role = roleFilter, profile = profileFilter, q = pg.Like });
        pg.Total = principals.FirstOrDefault().TotalRows;
        var list = principals.Select(x => x.Principal).ToList();
        var grants = list.Count == 0 ? [] : await Db.QueryAsync<GrantRow>($@"
SELECT {GrantColumns}, COALESCE(p.DisplayName{(_has28 ? ", g.PrincipalName" : "")}) AS DisplayName
FROM dash.RoleGrant AS g LEFT JOIN dash.Person AS p ON p.Upn = g.Principal
WHERE g.Principal IN @list;", new { list });
        var held = list.Count == 0 || !_profilesOn ? [] : await Db.QueryAsync<(string Principal, int ProfileId, string Type, string? Name, string? Note, string GrantedBy, DateTime GrantedUtc)>(@"
SELECT g.Principal, g.ProfileId, g.PrincipalType, COALESCE(p.DisplayName, g.PrincipalName), g.Note, g.GrantedBy, g.GrantedUtc
FROM dash.ProfileGrant AS g LEFT JOIN dash.Person AS p ON p.Upn = g.Principal
WHERE g.Principal IN @list;", new { list });
        var profileNames = profiles.ToDictionary(p => p.Id, p => p.Name);
        var t = new Table
        {
            Zone = Zone, Headers = ["Select", "Principal", "Name", "Type", "Holds", "Why", "Granted by", "Last granted (UTC)", ""], EmptyText = "Nobody holds anything yet.",
            Server = new(pg, Request, [null, "principal", "name", "type", null, null, "by", "new", null], new HashSet<int> { 7 }),
        };
        /* Everything of one person or group at once (Remove all, on their row), and of everyone ticked (below the
           table). The tick boxes belong to that one form by its id: a row's own form cannot hold them. */
        const string many = "revoke-many";
        foreach (var principal in list)
        {
            var mine = grants.Where(g => Is(g.Principal, principal)).OrderBy(g => Array.IndexOf(Roles.All, g.Role)).ToList();
            var theirs = held.Where(h => Is(h.Principal, principal)).OrderBy(h => profileNames.GetValueOrDefault(h.ProfileId)).ToList();
            if (mine.Count == 0 && theirs.Count == 0) continue;
            var holds = string.Concat(theirs.Select(h => $"<span class=\"grant\">Profile: {E(profileNames.GetValueOrDefault(h.ProfileId, "?"))}</span>")) +
                        string.Concat(mine.Select(g => $"<span class=\"grant\">{Holds(g)}</span>"));
            var act = $"<span class=\"grant\"><a class=\"btn quiet\" href=\"{E(TabHref("people") + "&edit=" + Uri.EscapeDataString(principal))}#{EditorId}\" title=\"{E($"See and change everything {principal} holds")}\">Edit</a></span>" +
                "<span class=\"grant all\">" + Form("revokeall", Hidden("principal", principal) +
                    $"<button class=\"btn quiet\" type=\"submit\" title=\"{E($"Remove everything {principal} holds")}\" data-confirm=\"{E($"Remove every role, section and profile from {principal}? They keep only what their level and their groups give them.")}\">Remove all</button>") + "</span>";
            var tick = $"<input type=\"checkbox\" name=\"principal\" value=\"{E(principal)}\" form=\"{many}\" aria-label=\"{E($"Select {principal}")}\" title=\"{E($"Select {principal}, to remove everything from several at once")}\"/>";
            t.Rows.Add([new HtmlString(tick), principal, mine.Select(g => g.DisplayName).Concat(theirs.Select(h => h.Name)).FirstOrDefault(n => n is not null),
                        mine.Select(g => g.PrincipalType).Concat(theirs.Select(h => h.Type)).First(), new HtmlString(holds),
                        string.Join("; ", mine.Select(g => g.Note).Concat(theirs.Select(h => h.Note)).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct()),
                        string.Join(", ", mine.Select(g => g.GrantedBy).Concat(theirs.Select(h => h.GrantedBy)).Distinct()),
                        mine.Select(g => g.GrantedUtc).Concat(theirs.Select(h => h.GrantedUtc)).Max(), new HtmlString(act)]);
        }
        var choices = new List<(string Value, string Label)> { ("", "Anything") };
        choices.AddRange(profiles.Select(p => ($"profile:{p.Id}", $"Profile: {p.Name}")));
        choices.AddRange(Roles.All.Where(r => _workbenchOn || !Roles.IsWorkbench(r)).Select(r => (r, Roles.Title(r, _seatsOnly) + (AccessRules.IsOlder(r) ? " (older role)" : ""))));
        var filter = $"<form class=\"admin\" method=\"get\" action=\"{E(Request.Path)}\">{Hidden("tab", "people")}<label>Holding<select name=\"role\" data-autosubmit>" +
            string.Concat(choices.Select(c => $"<option value=\"{E(c.Value)}\"{(c.Value == (holding ?? "") ? " selected" : "")}>{E(c.Label)}</option>")) +
            $"</select>{FieldTip("holding", "Holding")}</label>{Button("Show")}</form>";
        Panels.Add(new("People and groups", new HtmlString(filter +
            pg.Controls(Request, new Dictionary<string, string> { ["principal"] = "Principal", ["new"] = "Newest" }).Value + t.Render().Value +
            (list.Count == 0 ? "" :
                $"<form id=\"{many}\" class=\"admin\" method=\"post\" action=\"{E(Request.Path + "?handler=revokemany&tab=people" + TenantQuery)}\">{Token()}" +
                $"<label class=\"check\" title=\"Tick or clear every person and group on this page\"><input type=\"checkbox\" data-check-all=\"{many}\"/> Select all on this page</label>" +
                Button("Remove everything from the selected", "Remove every role, section and profile from each person and group ticked? They keep only what their level and their groups give them.") + "</form>")),
            "Edit opens everything a person or group holds, to change in one step. Remove all takes away every role, section and profile they hold; to clear several at once, tick them and use the button under the table. " +
            "Each change is recorded in the audit log and takes effect from the person's next page. " +
            "An older role is one granted before sections were: it still works, and is no longer granted. " +
            "Administrators named in the site's configuration (Insights:BootstrapAdmins) are not listed here and cannot be removed from this page.") { Id = ListId });
        await LeftAsync();
    }

    /// <summary>
    /// The older roles the install step left as they were (dash.RoleConversion), while they are still held: who, which
    /// roles, and why turning them into a section grant would not have been exactly the same access.
    /// </summary>
    async Task LeftAsync()
    {
        if (await Db.ScalarAsync<int>("SELECT CASE WHEN OBJECT_ID(N'dash.RoleConversion', N'U') IS NULL THEN 0 ELSE 1 END;") != 1) return;
        var left = await Db.QueryAsync<(string Kind, string Holder, string Roles, string? Reason)>(@"
SELECT c.Kind, c.Holder, c.Roles, c.Reason
FROM dash.RoleConversion AS c
WHERE c.Outcome = 'Left'
  AND (c.Kind <> 'Grant' OR EXISTS (SELECT 1 FROM dash.RoleGrant AS g WHERE g.Principal = c.Holder AND g.Role IN @older))
  AND (c.Kind <> 'Profile' OR EXISTS (SELECT 1 FROM dash.AccessProfile AS p JOIN dash.AccessProfileRole AS r ON r.ProfileId = p.ProfileId WHERE p.Name = c.Holder AND r.Role IN @older))
ORDER BY c.Kind, c.Holder;", new { older = AccessRules.OlderRoles });
        if (left.Count == 0) return;
        var t = new Table { Headers = ["Held by", "Older roles", "Why it was left", ""], Sortable = false };
        foreach (var l in left)
            t.Rows.Add([l.Kind == "Profile" ? $"The profile {l.Holder}" : l.Holder, l.Roles.Replace(",", ", "), l.Reason,
                l.Kind == "Profile" ? (MayProfiles ? new HtmlString($"<a class=\"btn quiet\" href=\"{E(TabHref("profiles"))}#p-profiles\">Open Profiles</a>") : null)
                : new HtmlString($"<a class=\"btn quiet\" href=\"{E(TabHref("people") + "&edit=" + Uri.EscapeDataString(l.Holder))}#{EditorId}\">Edit</a>")]);
        Panels.Add(new("Older roles left as they are", t.Render(),
            "The install turns an older role into a section grant only where that is exactly the same access. These were left, each for the reason given, and work as before. " +
            "To finish one by hand: open it, tick the sections it should have, untick its older roles and save."));
    }

    /// <summary>The one editor: everything a person or group holds, a profile offered first and custom sections second, saved in one step.</summary>
    async Task EditorAsync(Asked who, Sections.Section? preset)
    {
        var back = $"<p class=\"sub\"><a href=\"{E(TabHref("people"))}#{ListId}\">Back to people and groups</a></p>";
        if (who.Problem is not null)
        {
            Panels.Add(new("Add or change access", new HtmlString($"<div class=\"denied\">{E(who.Problem)}</div>" + back)) { Id = EditorId });
            return;
        }
        var workbenchOn = _workbenchOn;
        var rows = await RowsOfAsync(who.Principal);
        var held = _profilesOn ? (await Db.QueryAsync<int>("SELECT ProfileId FROM dash.ProfileGrant WHERE Principal = @p;", new { p = who.Principal })).ToHashSet() : [];
        var profiles = await ProfileChoicesAsync();
        var person = who.Type == "User" ? await Db.ScalarAsync<string?>("SELECT DisplayName FROM dash.Person WHERE Upn = @p;", new { p = who.Principal }) : null;
        var shown = who.Name is not null ? $"{who.Name} (Entra group)" : person is not null ? $"{person} ({who.Principal})" : who.Principal;
        var holdsNow = string.Concat(profiles.Where(p => held.Contains(p.Id)).Select(p => $"<span class=\"grant\">Profile: {E(p.Name)}</span>")) +
                       string.Concat(rows.OrderBy(g => Array.IndexOf(Roles.All, g.Role)).Select(g => $"<span class=\"grant\">{Holds(g)}</span>"));
        var step = 0;
        string Step(string legend, string tipName, string body) =>
            $"<fieldset class=\"step\"><legend>{++step}. {E(legend)}{FieldTip(tipName, legend)}</legend>{body}</fieldset>";
        string Icon(string text, string about) => ((HtmlString)InfoTip.Icon(text, about)).Value ?? "";

        /* 1. Profiles, offered first: the same bundle for many people, changed in one place. One the viewer may not
           take away (it needs the Profiles part, or gives Admin) is shown ticked and is kept. */
        string ProfileBox((int Id, string Name, string Gives, bool Admin) p)
        {
            var have = held.Contains(p.Id);
            var locked = (have && !MayProfiles) || (p.Admin && !Viewer.IsAdmin);
            return $"<label class=\"sec\"><input type=\"checkbox\" name=\"profile\" value=\"{p.Id}\"{(have ? " checked" : "")}{(locked ? " disabled" : "")}/>" +
                   (locked && have ? Hidden("profile", p.Id) : "") +
                   $"<span class=\"sn\"><b>{E(p.Name)}</b><small>{E(p.Gives)}{(locked ? (p.Admin && !Viewer.IsAdmin ? " · given and removed by a full administrator" : " · removed on the Profiles tab") : "")}</small></span></label>";
        }
        var form = Hidden("principal", who.Principal) + Hidden("type", who.Type) +
            Step("Profiles", "profile", profiles.Count == 0
                ? $"<p class=\"sub\">No profiles yet. A profile gives the same bundle to many people{(MayProfiles ? $": <a href=\"{E(TabHref("profiles"))}#p-profiles\">make one on the Profiles tab</a>" : "")}.</p>"
                : "<div class=\"secgrid\">" + string.Concat(profiles.Select(ProfileBox)) + "</div>");

        /* 2. Custom sections, for this person or group alone: folded until some are ticked. The Workbench's are in its
           own step, below. */
        var sectionRow = rows.FirstOrDefault(r => Is(r.Role, Roles.Sections));
        var ticked = new HashSet<string>(Sections.Parse(sectionRow?.Sections), StringComparer.OrdinalIgnoreCase);
        if (preset is not null) ticked.Add(preset.Key);
        if (_has31)
        {
            var own = ticked.Where(k => Sections.Find(k)?.Workbench != true).ToList();
            form += Step("Custom sections", "section",
                $"<details class=\"custom\"{(own.Count > 0 || profiles.Count == 0 ? " open" : "")}><summary>{(own.Count > 0 ? E($"{own.Count} ticked: {Sections.Names(Sections.Format(own))}") : "None ticked: open to tick sections for them alone")}</summary>" +
                SectionPicker.Boxes(ticked) +
                $"<p class=\"grouphead\">How much of the organization{FieldTip("orgWide", "How much of the organization")}</p>" + SectionPicker.Scope(sectionRow?.OrgWide == true) +
                $"<p class=\"grouphead\">Lists that name people{FieldTip("named", "Lists that name people")}</p>" + SectionPicker.Named(sectionRow?.NamedPeople == true) + "</details>");
        }

        string RoleBox(string r, string extra = "")
        {
            var have = rows.FirstOrDefault(x => Is(x.Role, r));
            return $"<label><input type=\"checkbox\" name=\"role\" value=\"{E(r)}\"{(have is not null ? " checked" : "")}/> {E(Roles.Title(r, _seatsOnly))}{extra}{Icon(Roles.Describe[r], Roles.Title(r, _seatsOnly))}</label>";
        }

        /* 3. The Workbench, where it is set up: everything that opens it in one step, under the name its menu has. Its
           section is for a person's own line of business; its three central roles are for every line of business. */
        if (workbenchOn)
            form += Step(SectionPicker.WorkbenchLegend(_seatsOnly), "seatAccess",
                SectionPicker.WorkbenchStep(ticked, _seatsOnly, _has31, string.Concat(Roles.Workbench.Select(r => RoleBox(r)))));

        /* 4. The other roles. An older role is listed only where it is held: unticking removes it, and it is no longer
           granted. Admin is given, limited and removed by a full administrator only. */
        var offered = Roles.All.Where(r => r == Roles.Organization || r == Roles.AdhocReporting || r == Roles.Preview
            || (r == Roles.Stories && (SuccessStories.Offered || rows.Any(x => Is(x.Role, r))))).ToList();
        /* Weekly report: a section given as its role, as Ad hoc reporting is, offered to everyone who grants roles. */
        offered.Add(Roles.WeeklyReport);
        /* Glossary manager: the glossary's review, for the Center of Excellence; no usage data. */
        offered.Add(Roles.GlossaryManager);
        var other = "<fieldset class=\"roles\"><legend>Roles</legend>" + string.Concat(offered.Select(r => RoleBox(r, SectionPicker.WidensNote(r)))) + "</fieldset>";
        var previewRow = rows.FirstOrDefault(r => Is(r.Role, Roles.Preview));
        if (previewRow is not null && !string.IsNullOrEmpty(previewRow.Pages))
            other += $"<label class=\"check\"><input type=\"checkbox\" name=\"previewAll\" value=\"true\"/> Open every beta report to them (their Preview is of {E(CopilotInsights.Pages.HiddenReports.Titles(previewRow.Pages))} now)</label>";
        var older = rows.Where(r => AccessRules.IsOlder(r.Role)).OrderBy(r => Array.IndexOf(Roles.All, r.Role)).ToList();
        if (older.Count > 0)
            other += "<fieldset class=\"roles\"><legend>Older roles (untick to remove; they are no longer granted)</legend>" +
                string.Concat(older.Select(r => RoleBox(Roles.All.First(x => Is(x, r.Role)), r.OrgWide ? " <small>(whole company)</small>" : ""))) + "</fieldset>";
        var adminRow = rows.FirstOrDefault(r => Is(r.Role, Roles.Admin));
        if (Viewer.IsAdmin)
            other += "<fieldset class=\"roles\"><legend>Admin</legend>" + RoleBox(Roles.Admin) + "</fieldset>" + (_hasPages ? AdminMenu.PageBoxes(AdminPages.Parse(adminRow?.Pages)) : "");
        else if (adminRow is not null)
            other += $"<p class=\"sub\">Holds Admin ({E(AdminPages.Names(adminRow.Pages))}). Admin is given, limited and removed by a full administrator.</p>";
        form += Step("Other roles", "role", other) +
            "<div class=\"row\">" + Input("note", "Why (optional)", null, 40) + Button("Save") + "</div>";

        var any = rows.Count > 0 || held.Count > 0;
        Panels.Add(new(any ? $"Edit {shown}" : $"Add {shown}", new HtmlString(
            $"<p class=\"sub\">{E(who.Type == "Group" ? "Group" : "Person")}. {(any ? "Holds now: " + holdsNow : "Holds nothing yet.")}</p>" +
            Form("save", form, "edit=" + Uri.EscapeDataString(who.Principal)).Replace("<form class=\"admin\"", "<form class=\"admin grantform\"") + back),
            "Everything this person or group holds, saved in one step: what is ticked when you save is what they hold, and the message says what changed. " +
            "A profile is the same bundle for many people, changed in one place for all of them; custom sections are for this person or group alone. " +
            (workbenchOn ? $"{SectionPicker.WorkbenchLegend(_seatsOnly)} has one step: its section and its central roles, and nothing about it is ticked anywhere else. " : "") +
            (_has31 ? SectionPicker.Help + " " : "Sections are granted once this database has the 3.1.0 schema: run Install-CopilotAudit.ps1 -Dashboard. ") +
            (Viewer.IsAdmin && _hasPages ? "With Admin, tick the Admin pages to limit it to those: the person sees and changes only them. With none ticked, Admin is every page. " : "") +
            (Viewer.IsAdmin && !_hasPages ? "To limit Admin to some pages, run Create-CopilotDashboardSchema.sql again: this database is from before 2.6.4. " : "") +
            (Viewer.IsAdmin ? "" : "Admin is given, limited and removed by a full administrator.")) { Id = EditorId });
    }

    /* ---- Check access: one person's access worked out ---- */

    async Task BuildCheckAsync()
    {
        var has28 = _has28;
        var hasPages = _hasPages;
        var max = Math.Clamp(int.TryParse((await S.Settings.AllAsync()).GetValueOrDefault("MaxViewerLevel"), out var mv) ? mv : 0, 0, 15);
        /* Effective access for one person. */
        var who = Request.Query["who"].FirstOrDefault()?.Trim();
        var body = new StringBuilder($"<form class=\"admin\" method=\"get\" action=\"{E(Request.Path)}\">{Hidden("tab", "check")}{PersonBox("who", "Person (name or UPN)", who, 34)}{Button("Check")}</form>");
        if (!string.IsNullOrEmpty(who))
        {
            var p = (await Db.QueryAsync<(string Upn, string? DisplayName, byte? Level, int PeopleBelow, string? ManagerUpn)>(
                "SELECT Upn, DisplayName, Level, PeopleBelow, ManagerUpn FROM dash.Person WHERE Upn = @who;", new { who })).FirstOrDefault();
            var upn = p.Upn ?? who;
            /* Every grant as sign-in reads it: role by role, and each access profile's roles. */
            var all = await ViewerService.GrantsAsync(Db);
            var profileNames = (await Db.QueryAsync<(int Id, string Name)>(
                "IF OBJECT_ID(N'dash.AccessProfile', N'U') IS NOT NULL SELECT ProfileId, Name FROM dash.AccessProfile;")).ToDictionary(x => x.Id, x => x.Name);
            var groupNames = !has28 ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) : (await Db.QueryAsync<(string Principal, string Name)>(@"
SELECT Principal, MAX(PrincipalName) FROM (SELECT Principal, PrincipalName FROM dash.RoleGrant
    UNION ALL SELECT Principal, PrincipalName FROM dash.ProfileGrant) AS x WHERE PrincipalName IS NOT NULL GROUP BY Principal;"))
                .ToDictionary(x => x.Principal, x => x.Name, StringComparer.OrdinalIgnoreCase);
            string Named(string principal) => groupNames.TryGetValue(principal, out var n) ? $"{n} (Entra group)" : principal;

            /* AD groups: the members the nightly directory load records for every group named in a grant. The dashboard
               itself asks Windows at sign-in, so this is as of that load. */
            var membersLoaded = await Db.ScalarAsync<int>("SELECT CASE WHEN OBJECT_ID(N'audit.GroupMember', N'U') IS NULL THEN 0 ELSE 1 END") == 1;
            var adGroups = !membersLoaded ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                : (await Db.QueryAsync<string>("SELECT GroupName FROM audit.GroupMember WHERE UserPrincipalName = @upn;", new { upn })).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var loadedUtc = !membersLoaded ? null : await Db.ScalarAsync<DateTime?>("SELECT MAX(LoadedUtc) FROM audit.GroupMember;");
            var unexpanded = !membersLoaded ? [] : all.Where(g => g.PrincipalType == "Group" && g.Principal.Contains('\\')).Select(g => g.Principal)
                .Distinct(StringComparer.OrdinalIgnoreCase).Except(await Db.QueryAsync<string>("SELECT DISTINCT GroupName FROM audit.GroupMember;"), StringComparer.OrdinalIgnoreCase).Order().ToList();

            /* Entra groups: asked of Microsoft Graph now, by the person's Entra object ID, as sign-in does. */
            var graph = HttpContext.RequestServices.GetRequiredService<EntraGraph>();
            var entraIds = all.Select(g => EntraPrincipal.TryParse(g.Principal, out var id) ? id : Guid.Empty).Where(id => id != Guid.Empty).Distinct().ToList();
            var personOid = entraIds.Count == 0 || !has28 ? null : await Db.ScalarAsync<Guid?>("SELECT TOP (1) ObjectId FROM dash.Person WHERE Upn = @upn;", new { upn });
            var inEntra = personOid is { } poid && graph.Available ? await graph.MemberOfAsync(poid, entraIds) : new HashSet<Guid>();

            /* Each grant that reaches them, and how: "" by their own name, else the group it comes through. */
            string? Through(ViewerService.GrantRow g) =>
                string.Equals(g.Principal, who, StringComparison.OrdinalIgnoreCase) || string.Equals(g.Principal, upn, StringComparison.OrdinalIgnoreCase) ? ""
                : adGroups.Contains(g.Principal) ? g.Principal
                : EntraPrincipal.TryParse(g.Principal, out var gid) && inEntra.Contains(gid) ? g.Principal : null;
            var held = all.Select(g => (Grant: g, Via: Through(g))).Where(x => x.Via is not null).ToList();
            string RoleText(ViewerService.GrantRow g) =>
                (g.Role == Roles.Admin && AdminPages.Limits(g.Pages) ? $"Admin ({AdminPages.Names(g.Pages)})" : Roles.Title(g.Role, _seatsOnly)) + (g.OrgWide && AccessRules.IsPersona(g.Role) ? " across the company" : "");

            var roles = held.Select(x => x.Grant.Role).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var wideRoles = held.Where(x => x.Grant.OrgWide && AccessRules.IsPersona(x.Grant.Role)).Select(x => x.Grant.Role).Distinct(StringComparer.OrdinalIgnoreCase).Order().ToList();
            var org = AccessRules.SeesWholeOrganization(p.Level, roles);
            body.Append(p.Upn is null
                ? $"<p>{E(who)} is not in the directory, so they have no team of their own: they see only what a grant gives for the whole company{(roles.Contains(Roles.Organization) ? " (they hold Company-wide access)" : roles.Contains(Roles.AdhocReporting) ? " (they hold Ad hoc reporting, which shows it in every section)" : "")}.</p>"
                : $"<p><b>{E(p.DisplayName ?? p.Upn)}</b>, level {(p.Level?.ToString() ?? "not under the top")}, reports to {E(p.ManagerUpn ?? "nobody")}.</p>" +
                  $"<p>Sees: <b>{(org ? "the whole company" : p.PeopleBelow > 0 ? $"themselves and the {p.PeopleBelow:#,0} people under them" : "their own use")}</b>" +
                  $"{(org && p.Level is not (1 or 2) ? roles.Contains(Roles.Organization) ? " (by the role Company-wide access)" : " (by the role Ad hoc reporting)" : "")}" +
                  (!org && wideRoles.Count > 0 ? $"; on the {E(string.Join(", ", wideRoles))} pages, the whole company" : "") + ".</p>");
            if (!AccessRules.MayUseDashboard(p.Level, roles, max))
                body.Append($"<p><b>Cannot open the dashboard</b>: it is open to levels 1 to {max}, and they hold no role{(roles.Contains(Roles.Admin) ? " other than Admin, which gives them the Admin pages only" : "")}, directly, through a profile or through a group listed below.</p>");

            /* Each section of the menu: whether they see it, how much of it, its named lists, and the grants behind it. */
            var gives = AccessRules.Resolve(held.Select(x => x.Grant));
            var workbenchOnHere = HttpContext.RequestServices.GetRequiredService<global::Governance.Web.Infrastructure.WorkbenchState>().On;
            var pageRoles = global::Governance.Web.Infrastructure.PrincipalLoader.PageRoles(gives.Roles, gives.Sections);
            string Source((ViewerService.GrantRow Grant, string? Via) x) =>
                (x.Grant.ProfileId is int pid ? $"the profile {profileNames.GetValueOrDefault(pid, $"{pid}")}"
                 : x.Grant.Role == Roles.Sections ? "a section grant" : $"the {Roles.Title(x.Grant.Role, _seatsOnly)} role") + (x.Via is "" or null ? "" : $" through {Named(x.Via)}");
            var st = new Table { Headers = ["Section", "Sees it", "How much", "Named people", "Because of"], Sortable = false, Zone = Zone };
            /* The Workbench's sections as its menu names them; with Copilot seats only, Ownership and approvals opens
               nothing in that menu and is listed only where a grant ticks it. */
            var everyLine = pageRoles.Contains(global::Governance.Domain.AppRoles.Central) || pageRoles.Contains(global::Governance.Domain.AppRoles.Admin);
            foreach (var s in Sections.All.Where(s => !s.Workbench || (workbenchOnHere && (!_seatsOnly || s.Key != Sections.WorkbenchOwnership || gives.Sections.Contains(s.Key)))))
            {
                var by = held.Where(x => (x.Grant.Role == Roles.Sections && Sections.Parse(x.Grant.Sections).Contains(s.Key)) || Sections.OfRole(x.Grant.Role).Contains(s.Key)).Select(Source).ToList();
                var sees = gives.Sections.Contains(s.Key);
                if (s.Workbench && !sees && (s.Key == Sections.WorkbenchOwnership ? pageRoles.Contains(global::Governance.Domain.AppRoles.User) : pageRoles.Contains(global::Governance.Domain.AppRoles.Registry)))
                {
                    sees = true;
                    by.Add($"the {Roles.Title(Roles.Governance, _seatsOnly)} or {Roles.Title(Roles.GovernanceOperator, _seatsOnly)} role, or Admin, which open it");
                }
                st.Rows.Add([Sections.Shown(s, _seatsOnly).Name, sees ? "Yes" : "No",
                    !sees ? null : s.Workbench ? (!_seatsOnly ? "As their Workbench roles allow" : s.Key == Sections.WorkbenchOwnership ? "Nothing in the menu with Copilot seats only"
                                                  : everyLine ? "Every line of business" : "The lines of business their seat roles cover") : org || gives.OrgWideSections.Contains(s.Key) ? "Whole company" : "Their own part",
                    !sees || (s.NamedRole is null && !Nav.NamesWithoutRole(s.Key)) ? null : (s.NamedRole is null ? gives.NamedSections.Contains(s.Key) : gives.Roles.Contains(s.NamedRole)) && !PrivacyMode ? "Yes" : "No",
                    by.Count == 0 ? "No grant opens it" : string.Join("; ", by.Distinct())]);
            }
            body.Append("<h3>Sections they see</h3>" + st.Render().Value +
                (gives.Sections.Count == 0 && !roles.Any(Roles.IsWorkbench) ? "<p><b>No section is granted to them</b>: their start page says they have no access yet, whatever their level.</p>" : ""));

            var direct = held.Where(x => x.Via == "" && x.Grant.ProfileId is null).Select(x => RoleText(x.Grant)).Distinct().ToList();
            body.Append($"<p>Roles granted to the account directly: {(direct.Count == 0 ? "none" : E(string.Join(", ", direct)))}.</p>");
            /* Administrators the site's configuration names are not grants: say so, or an administrator through it reads "none" above. */
            var siteOptions = HttpContext.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<InsightsOptions>>().Value;
            var boot = siteOptions.BootstrapAdmins.Where(b => !string.IsNullOrWhiteSpace(b)).Select(b => b.Trim()).ToList();
            if (boot.Any(b => string.Equals(b, upn, StringComparison.OrdinalIgnoreCase)))
                body.Append("<p><b>Full administrator through the site's configuration</b>: their account is named in Insights:BootstrapAdmins (appsettings.Production.json on each web server). Remove it there, on every web server, to take Admin away.</p>");
            else if (Viewer.IsAdmin && (string.Equals(upn, Viewer.Upn, StringComparison.OrdinalIgnoreCase) || string.Equals(who, Viewer.WindowsName, StringComparison.OrdinalIgnoreCase))
                     && HttpContext.RequestServices.GetRequiredService<ViewerService>().AdminByConfiguration(User, Viewer.Upn, Viewer.WindowsName))
                /* Their own access, and the configuration makes this sign-in an administrator. Asked of the sign-in itself:
                   the grants listed above cannot say, since one made to another name of the account is not among them. */
                body.Append($"<p><b>You are a full administrator through the site's configuration</b>: the account you are signed in with ({E(Viewer.WindowsName)}) is named in Insights:BootstrapAdmins " +
                            $"(appsettings.Production.json on each web server), is in a group named there, or holds the Entra app role {E(siteOptions.Entra.BootstrapAdminRole)}. " +
                            "No grant on this page gives that or takes it away: remove it there, on every web server.</p>");
            else if (boot.Any(b => b.Contains('\\')))
                body.Append($"<p>The site's configuration (Insights:BootstrapAdmins) also makes administrators of these Windows accounts and the members of these groups, with Windows sign-in: {E(string.Join(", ", boot.Where(b => b.Contains('\\'))))}. " +
                            $"Admin in their menu without an Admin grant here comes from there, or from the Entra app role {E(siteOptions.Entra.BootstrapAdminRole)}.</p>");
            var viaProfiles = held.Where(x => x.Grant.ProfileId is not null).GroupBy(x => (x.Grant.ProfileId!.Value, x.Via!)).ToList();
            if (viaProfiles.Count > 0)
                body.Append("<p>Through access profiles:</p><ul>" + string.Concat(viaProfiles.Select(g =>
                    $"<li><b>{E(profileNames.GetValueOrDefault(g.Key.Item1, $"profile {g.Key.Item1}"))}</b>: {E(string.Join(", ", g.Select(x => RoleText(x.Grant))))}" +
                    (g.Key.Item2 == "" ? ", granted to them" : $", through {E(Named(g.Key.Item2))}") + "</li>")) + "</ul>");
            var viaGroups = held.Where(x => x.Via != "" && x.Grant.ProfileId is null).GroupBy(x => x.Via!, StringComparer.OrdinalIgnoreCase).ToList();
            body.Append("<p>Roles from groups" + (membersLoaded && loadedUtc is { } at ? $" (AD groups as of the directory load, {at:yyyy-MM-dd HH:mm} UTC)" : "") + ": " +
                (viaGroups.Count == 0 ? "none. " : "</p><ul>" + string.Concat(viaGroups.Select(g =>
                    $"<li>{E(string.Join(", ", g.Select(x => RoleText(x.Grant))))} through <b>{E(Named(g.Key))}</b></li>")) + "</ul><p>") +
                (membersLoaded ? "A change to a group in Active Directory reaches the dashboard at their next sign-in, and this list after the next directory load." : "") + "</p>");
            if (!membersLoaded && all.Any(g => g.Principal.Contains('\\')))
                body.Append("<p>AD groups: not known here. Group members are recorded by the nightly directory load (tools\\Export-UsersWithHierarchy-ToSql.ps1), which has not run against this database; Windows still applies group grants when they sign in.</p>");
            if (unexpanded.Count > 0)
                body.Append($"<p>No members recorded yet for {E(string.Join(", ", unexpanded))}: granted since the last directory load, or not found in Active Directory (its log names any it could not find).</p>");
            if (entraIds.Count > 0 && !graph.Available)
                body.Append("<p>Entra groups: not checked. The app registration in Insights:Entra is not set up to call Microsoft Graph (docs/ENTRA-SIGN-IN.md).</p>");
            else if (entraIds.Count > 0 && personOid is null)
                body.Append("<p>Entra groups: not checked for them. No Entra object ID is recorded for this person yet; the license tool records it at its next run.</p>");
            var adminGrants = held.Where(x => x.Grant.Role == Roles.Admin).Select(x => x.Grant.Pages).ToList();
            if (hasPages && adminGrants.Count > 0)
                body.Append($"<p>Their Admin role covers: {E(adminGrants.Any(pg => !AdminPages.Limits(pg)) ? AdminPages.Names(null) : AdminPages.Names(string.Join(",", adminGrants.SelectMany(AdminPages.Parse))))}.</p>");
            /* The Workbench, when it is set up: the pages these roles open there, and its own roles. */
            if (HttpContext.RequestServices.GetRequiredService<global::Governance.Web.Infrastructure.WorkbenchState>().On)
                body.Append(await global::Governance.Web.Infrastructure.WorkbenchAccess.DescribeAsync(HttpContext.RequestServices, upn, roles, HttpContext.RequestAborted, gives.Sections, _seatsOnly));
        }
        Panels.Add(new("Check someone's access", new HtmlString(body.ToString())));
    }

    /* ---- Who loses access ---- */

    /// <summary>Who saw a section before every section needed a grant and has none that opens it now, by section; and Workbench work left without its section.</summary>
    sealed record Lost(string[] Open, Dictionary<string, List<(string Upn, string? Name, byte? Level)>> By, List<string>? Stranded, bool WorkbenchAsked, int EntraGroups)
    {
        public bool Any => By.Values.Any(l => l.Count > 0) || Stranded is { Count: > 0 };
    }

    /// <summary>
    /// Worked out from the grants, the directory and the AD group members the directory load records, and kept until one
    /// of them changes (the grants and profiles row by row, the directory's people and levels, the members' load), so the
    /// Rules tab knows whether anyone is listed without working it out at every visit.
    /// </summary>
    async Task<Lost> LostAsync(int max)
    {
        var workbenchOn = _workbenchOn;
        string stamp;
        try
        {
            var members = await Db.ScalarAsync<int>("SELECT CASE WHEN OBJECT_ID(N'audit.GroupMember', N'U') IS NULL THEN 0 ELSE 1 END") == 1;
            stamp = await Db.ScalarAsync<string>($@"
SELECT CONCAT((SELECT COUNT(*) FROM dash.RoleGrant), '|', (SELECT CHECKSUM_AGG(CHECKSUM(Principal, Role, OrgWide, Sections, NamedPeople, Pages)) FROM dash.RoleGrant), '|',
              (SELECT COUNT(*) FROM dash.ProfileGrant), '|', (SELECT CHECKSUM_AGG(CHECKSUM(Principal, ProfileId)) FROM dash.ProfileGrant), '|',
              (SELECT CHECKSUM_AGG(CHECKSUM(ProfileId, Role, OrgWide, Sections, NamedPeople, Pages)) FROM dash.AccessProfileRole), '|',
              (SELECT COUNT(*) FROM dash.Person WHERE AccountEnabled = 1), '|', (SELECT CHECKSUM_AGG(CHECKSUM(Upn, Level)) FROM dash.Person WHERE AccountEnabled = 1)
              {(members ? ", '|', (SELECT COUNT(*) FROM audit.GroupMember), '|', (SELECT CONVERT(VARCHAR(30), MAX(LoadedUtc), 126) FROM audit.GroupMember)" : "")});") ?? "";
        }
        catch (Microsoft.Data.SqlClient.SqlException) { stamp = Guid.NewGuid().ToString("N"); }   // an older database: worked out at each visit
        var cache = HttpContext.RequestServices.GetRequiredService<IMemoryCache>();
        var seatsOnly = _seatsOnly;
        var key = string.Join("|", "who-loses", HttpContext.RequestServices.GetRequiredService<TenantAccessor>().Current.Name, max, workbenchOn, seatsOnly, stamp);
        if (cache.TryGetValue(key, out Lost? known) && known is not null) return known;

        var map = await GrantMap.LoadAsync(Db);
        var people = await Db.QueryAsync<(string Upn, string? DisplayName, byte? Level)>("SELECT Upn, DisplayName, Level FROM dash.Person WHERE AccountEnabled = 1;");
        /* With Copilot seats only, Ownership and approvals opens nothing in the menu, so nobody is listed as losing it. */
        string[] openBefore = !workbenchOn ? [Sections.Leadership, Sections.Regions, Sections.People, Sections.AppOwners, Sections.Governance]
            : seatsOnly ? [Sections.Leadership, Sections.Regions, Sections.People, Sections.AppOwners, Sections.Governance, Sections.WorkbenchRegistry]
            : [Sections.Leadership, Sections.Regions, Sections.People, Sections.AppOwners, Sections.Governance, Sections.WorkbenchOwnership, Sections.WorkbenchRegistry];
        var lose = openBefore.ToDictionary(k => k, _ => new List<(string Upn, string? Name, byte? Level)>());
        foreach (var p in people)
        {
            var a = map.For(p.Upn);
            var admittedBefore = max <= 0 || p.Level is { } l && l >= 1 && l <= max
                                 || a.Roles.Any(r => r != Roles.Admin && r != Roles.Sections && !Roles.IsWorkbench(r));
            var pr = global::Governance.Web.Infrastructure.PrincipalLoader.PageRoles(a.Roles, a.Sections);
            foreach (var k in openBefore)
            {
                var wb = Sections.Find(k)!.Workbench;
                var sawBefore = wb || admittedBefore;
                var seesNow = a.Sections.Contains(k) || (k == Sections.WorkbenchOwnership && pr.Contains(global::Governance.Domain.AppRoles.User))
                              || (k == Sections.WorkbenchRegistry && pr.Contains(global::Governance.Domain.AppRoles.Registry));
                if (sawBefore && !seesNow) lose[k].Add((p.Upn, p.DisplayName, p.Level));
            }
        }
        /* Workbench work without the section it is done in: approvers and seat admins whose task emails would link to
           refused pages. With Copilot seats only the work is on Copilot seats, which the registry section opens. */
        var needed = WorkSection(seatsOnly) == Sections.WorkbenchRegistry ? global::Governance.Domain.AppRoles.Registry : global::Governance.Domain.AppRoles.User;
        List<string>? stranded = null;
        if (workbenchOn && await global::Governance.Web.Infrastructure.WorkbenchAccess.PeopleWithWorkAsync(HttpContext.RequestServices, HttpContext.RequestAborted) is { } w)
            stranded = w.Where(u => !global::Governance.Web.Infrastructure.PrincipalLoader.PageRoles(map.For(u).Roles, map.For(u).Sections).Contains(needed))
                        .Order(StringComparer.OrdinalIgnoreCase).ToList();
        var lost = new Lost(openBefore, lose, stranded, workbenchOn, map.EntraGroups.Count);
        cache.Set(key, lost, TimeSpan.FromMinutes(30));
        return lost;
    }

    /// <summary>The section a person's Workbench work is done in: Copilot seats with seats only, else their requests and approvals.</summary>
    public static string WorkSection(bool seatsOnly) => seatsOnly ? Sections.WorkbenchRegistry : Sections.WorkbenchOwnership;

    /// <summary>
    /// Who loses access: the people who saw a section before 3.1.0 without a grant (Leadership, Regions, People, App owners
    /// and Governance were open to everyone the dashboard let in, and the Workbench's two everyday sections to everyone
    /// signed in) and whom no grant opens it to now. Shown only when it lists someone; grants to Entra groups are not
    /// counted here.
    /// </summary>
    async Task WhoLosesAccessAsync(int max)
    {
        var lost = await LostAsync(max);
        if (!lost.Any) return;
        const string id = "p-who-loses-access";
        var t = new Table { Headers = ["Section", "People who lose it", "", ""], Numeric = new HashSet<int> { 1 }, Sortable = false };
        foreach (var k in lost.Open)
            t.Rows.Add([Sections.NameOf(k, _seatsOnly), lost.By[k].Count,
                lost.By[k].Count == 0 ? null : new HtmlString($"<a href=\"{E(TabHref("rules") + "&losesection=" + k)}#{id}\">List them</a>"),
                new HtmlString($"<a class=\"btn quiet\" href=\"{E(TabHref("people") + "&section=" + k)}#{WhoId}\">Grant it to a group</a>")]);
        var body = new StringBuilder("<div id=\"lose\">" + t.Render().Value);
        if (Request.Query["losesection"].FirstOrDefault() is { } ls && lost.By.TryGetValue(ls, out var list) && list.Count > 0)
        {
            const int Shown = 5000;
            var pt = new Table { Headers = ["Person", "Name", "Level"], Numeric = new HashSet<int> { 2 } };
            foreach (var x in list.OrderBy(x => x.Level ?? 99).ThenBy(x => x.Name).Take(Shown))
                pt.Rows.Add([x.Upn, PrivacyMode ? null : x.Name, x.Level is { } lv ? (int)lv : null]);
            body.Append($"<h3>{E(Sections.NameOf(ls, _seatsOnly))}: who loses it</h3>" + pt.Render().Value +
                (list.Count > Shown ? $"<p class=\"sub\">The first {Shown:#,0} of {list.Count:#,0}, top of the organization first.</p>" : ""));
        }
        if (lost.WorkbenchAsked)
        {
            var work = WorkSection(_seatsOnly);
            var name = Sections.NameOf(work, _seatsOnly);
            var holders = _seatsOnly ? "a seat role (a line of business's business owner or seat admin, or a central seat role) or a delegation" : "a RACI role, seat admin or a delegation";
            body.Append(lost.Stranded is null ? $"<p>{E(_seatsOnly ? "Seat roles" : "Workbench work")}: not checked; the Workbench database did not answer.</p>"
                : lost.Stranded.Count == 0 ? $"<p>Everyone with {E(holders)} has {E(name)}.</p>"
                : $"<div class=\"denied\"><b>{E(_seatsOnly ? "Seat roles" : "Workbench work")} without {E(name)}: {lost.Stranded.Count:#,0}.</b> They hold {E(holders)}, " +
                  $"so {(_seatsOnly ? "their notices arrive by email" : "their tasks arrive by email")}, but the pages those emails open would be refused: {E(string.Join(", ", lost.Stranded.Take(20)))}{(lost.Stranded.Count > 20 ? ", and more" : "")}. " +
                  $"<a href=\"{E(TabHref("people") + "&section=" + work)}#{WhoId}\">Grant {E(name)}</a> to the group they are in.</div>");
        }
        body.Append("</div>");
        Panels.Add(new("Who loses access", new HtmlString(body.ToString()),
            "Shown while it lists someone. Before 3.1.0, Leadership, Regions, People, App owners and Governance were open to everyone the dashboard let in, and the Workbench's pages to everyone signed in; " +
            "now every section needs a grant. These people saw a section then and have no grant that opens it now. Counted from the grants, the directory and the AD group members the nightly directory load records" +
            (lost.EntraGroups > 0 ? "; grants to Entra groups are not counted here (their members are checked at sign-in), so someone in one may be listed and still keep the section" : "") +
            ". Before 3.1.0, the dashboard let in " + (max <= 0 ? "everyone in the directory" : $"levels 1 to {max} and anyone granted a role") + ". Grant a section to the groups that need it; the list follows the grants.") { Id = id });
    }

    /// <summary>The two settings that decide who sees what. The others this form once held are saved by Targets and assumptions.</summary>
    public Task<IActionResult> OnPostSettingsAsync(string? OrgTopUpn, int MinGroupSize)
    {
        var newTop = false;
        return AdminChangeThenAsync(async () =>
        {
            OrgTopUpn = string.IsNullOrWhiteSpace(OrgTopUpn) ? null : OrgTopUpn.Trim();
            if (OrgTopUpn is not null && await Db.ScalarAsync<int>("SELECT COUNT(*) FROM dash.Person WHERE Upn = @OrgTopUpn", new { OrgTopUpn }) == 0)
                throw new ArgumentException($"{OrgTopUpn} is not in the directory.");
            if (MinGroupSize is < 1 or > 50) throw new ArgumentException("the minimum group size must be 1 to 50.");
            var values = new Dictionary<string, string?> { ["OrgTopUpn"] = OrgTopUpn, ["MinGroupSize"] = MinGroupSize.ToString() };
            var before = await S.Settings.AllAsync();
            var changed = values.Where(kv => before.GetValueOrDefault(kv.Key) != kv.Value).ToList();
            foreach (var kv in changed)
                await Db.ExecuteAsync(@"
UPDATE dash.Setting SET Value = @v, UpdatedBy = @by, UpdatedUtc = SYSUTCDATETIME() WHERE Name = @n;
IF @@ROWCOUNT = 0 INSERT INTO dash.Setting (Name, Value, UpdatedBy) VALUES (@n, @v, @by);", new { n = kv.Key, v = kv.Value, by = Viewer.Upn ?? Viewer.WindowsName });
            newTop = changed.Any(kv => kv.Key == "OrgTopUpn");
            S.Settings.Invalidate();
            return changed.Count == 0 ? "Settings unchanged." :
                "Settings saved: " + string.Join("; ", changed.Select(kv => $"{kv.Key} {before.GetValueOrDefault(kv.Key) ?? "(empty)"} → {kv.Value ?? "(empty)"}")) + ".";
        },
        /* A new top moves everyone's level: rebuild the org chart now (and only today's rollups). Once the setting is
           saved, not with it: the refresh commits as it goes, and fails inside the change's transaction. */
        () => !newTop ? null : new Follow(async () =>
        {
            await Db.ExecuteAsync("EXEC dash.usp_RefreshDashboard @SinceUtc = @today;", new { today = DateTime.UtcNow.Date }, timeout: 3600);
            return "The org chart was rebuilt for the new top.";
        }, "The new top is saved, but the org chart was not rebuilt for it. The nightly refresh rebuilds it, and so does Admin › Health › Refresh the last 7 days"));
    }

    public Task<IActionResult> OnPostLimitAsync(int MaxViewerLevel) => AdminChangeAsync(async () =>
    {
        if (MaxViewerLevel is < 0 or > 15) throw new ArgumentException("choose everyone, or levels 1 to 15.");
        var before = (await S.Settings.AllAsync()).GetValueOrDefault("MaxViewerLevel") is { } b && int.TryParse(b, out var bi) ? bi : 0;
        if (before == MaxViewerLevel) return "Who can open the dashboard is unchanged.";
        await Db.ExecuteAsync(@"
UPDATE dash.Setting SET Value = @v, UpdatedBy = @by, UpdatedUtc = SYSUTCDATETIME() WHERE Name = N'MaxViewerLevel';
IF @@ROWCOUNT = 0 INSERT INTO dash.Setting (Name, Value, UpdatedBy) VALUES (N'MaxViewerLevel', @v, @by);",
            new { v = MaxViewerLevel.ToString(), by = Viewer.Upn ?? Viewer.WindowsName });
        S.Settings.Invalidate();
        static string Say(int n) => n == 0 ? "everyone in the directory" : $"levels 1 to {n}";
        return $"The dashboard was open to {Say(before)}; it is now open to {Say(MaxViewerLevel)}, and to anyone granted a role.";
    });

    public Task<IActionResult> OnPostGroupsOnlyAsync(int GroupGrantsOnly) => AdminChangeAsync(async () =>
    {
        if (!Viewer.IsAdmin) throw new ArgumentException("only a full administrator changes whether access is granted to groups only.");
        if (GroupGrantsOnly is not (0 or 1)) throw new ArgumentException("choose allowed or groups only.");
        var before = await GroupGrants.OnlyAsync(S.Settings);
        if (before == (GroupGrantsOnly == 1)) return "Grants to single people are unchanged.";
        await Db.ExecuteAsync(@"
UPDATE dash.Setting SET Value = @v, UpdatedBy = @by, UpdatedUtc = SYSUTCDATETIME() WHERE Name = N'GroupGrantsOnly';
IF @@ROWCOUNT = 0 INSERT INTO dash.Setting (Name, Value, UpdatedBy) VALUES (N'GroupGrantsOnly', @v, @by);",
            new { v = GroupGrantsOnly.ToString(), by = Viewer.Upn ?? Viewer.WindowsName });
        S.Settings.Invalidate();
        return GroupGrantsOnly == 1
            ? "Access is now granted to groups only: a new or wider grant to a single person is refused. What people hold already is kept."
            : "Access can again be granted to single people.";
    });

    public Task<IActionResult> OnPostProtectAsync(int ProtectedLevels) => AdminChangeAsync(async () =>
    {
        if (ProtectedLevels is < 0 or > 15) throw new ArgumentException("choose none, or levels 1 to 15.");
        var before = await CopilotInsights.Data.ProtectedLevels.LevelsAsync(S.Settings);
        if (before == ProtectedLevels) return "The levels left off revoke and train lists are unchanged.";
        await Db.ExecuteAsync(@"
UPDATE dash.Setting SET Value = @v, UpdatedBy = @by, UpdatedUtc = SYSUTCDATETIME() WHERE Name = N'ProtectedLevels';
IF @@ROWCOUNT = 0 INSERT INTO dash.Setting (Name, Value, UpdatedBy) VALUES (N'ProtectedLevels', @v, @by);",
            new { v = ProtectedLevels.ToString(), by = Viewer.Upn ?? Viewer.WindowsName });
        S.Settings.Invalidate();
        static string Say(int n) => n == 0 ? "nobody" : $"levels 1 to {n}";
        return $"Left off revoke and train lists: {Say(before)} before, {Say(ProtectedLevels)} now.";
    });
    /* ---- Saving the editor ---- */

    Task<int> InsertGrantAsync(string principal, string type, string role, string? note, string by, Guid? objectId, string? groupName,
        string? pages = null, bool orgWide = false, string? sections = null, bool named = false) =>
        Db.ExecuteAsync(
            "INSERT INTO dash.RoleGrant (Principal, PrincipalType, Role, Note, GrantedBy" + (_hasPages ? ", Pages" : "") + (_has28 ? ", PrincipalObjectId, PrincipalName, OrgWide" : "") + (_has31 ? ", Sections, NamedPeople" : "") + ")" +
            " VALUES (@principal, @type, @role, @note, @by" + (_hasPages ? ", @pages" : "") + (_has28 ? ", @objectId, @groupName, @orgWide" : "") + (_has31 ? ", @sections, @named" : "") + ");",
            new { principal, type, role, note, by, pages, objectId, groupName, orgWide, sections, named });

    /// <summary>
    /// The editor's one step: what is ticked is what the person or group holds. Each profile, the section grant and each
    /// role is added, changed or removed to match, in one transaction with one audit entry that says what changed. What
    /// the form does not offer is left as it is: Admin for anyone but a full administrator, the Workbench's roles and
    /// sections while it is off, a profile the viewer may not take away.
    /// </summary>
    public Task<IActionResult> OnPostSaveAsync(string? principal, string? type, int[]? profile, string[]? section, string[]? role, string[]? adminPage, string? note,
        bool orgWide = false, bool named = false, bool previewAll = false) => AdminChangeAsync(async () =>
    {
        await SchemaAsync();
        principal = principal?.Trim();
        if (string.IsNullOrEmpty(principal) || principal.Length > 256) throw new ArgumentException("give a UPN, DOMAIN\\Group or an Entra group.");
        var workbenchOn = _workbenchOn;
        var rows = await RowsOfAsync(principal);
        var profilesHeld = _profilesOn ? (await Db.QueryAsync<(int GrantId, int ProfileId, string Type, string? Name)>(
            "SELECT GrantId, ProfileId, PrincipalType, PrincipalName FROM dash.ProfileGrant WHERE Principal = @principal;", new { principal })).ToList() : [];
        /* Someone who holds something already keeps the type and the name their grants have. */
        if (rows.Count > 0) type = rows[0].PrincipalType; else if (profilesHeld.Count > 0) type = profilesHeld[0].Type;
        if (type is not ("User" or "Group")) throw new ArgumentException("choose User or Group.");
        if (type == "User" && !principal.Contains('@') && !principal.Contains('\\')) throw new ArgumentException("a user is a UPN (name@domain) or DOMAIN\\name.");
        Guid? objectId = null;
        var groupName = rows.Select(r => r.PrincipalName).Concat(profilesHeld.Select(h => h.Name)).FirstOrDefault(n => n is not null);
        if (type == "Group" && !principal.Contains('\\'))
        {
            if (!EntraPrincipal.TryParse(principal, out var oid)) throw new ArgumentException("a group is DOMAIN\\Group, or an Entra group chosen by its name.");
            if (!_has28) throw new ArgumentException("grants to Entra groups need the 2.8.0 schema: run Install-CopilotAudit.ps1 -Dashboard.");
            objectId = oid;
            groupName ??= (await EntraGroupAsync(principal)).Name;
        }
        var by = Viewer.Upn ?? Viewer.WindowsName;
        var why = string.IsNullOrWhiteSpace(note) ? null : note.Trim()[..Math.Min(400, note.Trim().Length)];
        var did = new List<string>();
        /* Grants to groups only: nothing new or wider for a person; narrowing and removing still work. */
        var checkGroupsOnly = GroupGrants.ForSave(await GroupGrants.OnlyAsync(S.Settings), type, principal);

        /* Profiles: granted as the Profiles tab grants them; taken away only by whoever may there. */
        var wanted = (profile ?? []).Distinct().ToList();
        if (!_profilesOn && wanted.Count > 0) throw new ArgumentException("access profiles need the 2.8.0 schema: run Install-CopilotAudit.ps1 -Dashboard.");
        if (_profilesOn)
        {
            var all = (await Db.QueryAsync<(int Id, string Name, int Admin)>(
                "SELECT p.ProfileId, p.Name, (SELECT COUNT(*) FROM dash.AccessProfileRole AS r WHERE r.ProfileId = p.ProfileId AND r.Role = 'Admin') FROM dash.AccessProfile AS p;")).ToDictionary(x => x.Id);
            foreach (var id in wanted.Where(id => profilesHeld.All(h => h.ProfileId != id)))
            {
                if (!all.TryGetValue(id, out var p)) throw new ArgumentException("that profile is gone.");
                if (p.Admin > 0 && !Viewer.IsAdmin) throw new ArgumentException("only a full administrator can grant a profile that gives Admin.");
                checkGroupsOnly();
                await Db.ExecuteAsync(@"INSERT INTO dash.ProfileGrant (Principal, PrincipalType, PrincipalObjectId, PrincipalName, ProfileId, Note, GrantedBy)
VALUES (@principal, @type, @objectId, @groupName, @id, @why, @by);", new { principal, type, objectId, groupName, id, why, by });
                did.Add($"granted the profile {p.Name}");
            }
            foreach (var h in profilesHeld.Where(h => !wanted.Contains(h.ProfileId)))
            {
                var p = all.GetValueOrDefault(h.ProfileId);
                if (!MayProfiles) throw new ArgumentException("a profile is taken away on the Profiles tab, which your Admin role does not cover; a full administrator can.");
                if (p.Admin > 0 && !Viewer.IsAdmin) throw new ArgumentException("only a full administrator can remove a profile that gives Admin.");
                await Db.ExecuteAsync("DELETE FROM dash.ProfileGrant WHERE GrantId = @id;", new { id = h.GrantId });
                did.Add($"removed the profile {p.Name ?? h.ProfileId.ToString()}");
            }
        }

        /* The sections: one grant a person or group. The Workbench's sections are not on the form while it is off, so
           what they hold of them is kept. */
        var before = rows.FirstOrDefault(r => Is(r.Role, Roles.Sections));
        var keys = (section ?? []).Where(k => workbenchOn || Sections.Find(k)?.Workbench != true);
        if (!workbenchOn && before is not null) keys = keys.Concat(Sections.Parse(before.Sections).Where(k => Sections.Find(k)?.Workbench == true));
        var sections = Sections.Format(keys);
        if (sections is not null && !_has31) throw new ArgumentException("granting sections needs the 3.1.0 schema: run Install-CopilotAudit.ps1 -Dashboard.");
        string Say(string? keys, bool wide, bool withNames) => Sections.OnlyWorkbench(keys) ? Sections.Names(keys, _seatsOnly) :
            $"{Sections.Names(keys, _seatsOnly)} ({(wide ? "whole company, these sections only" : "their own team" + Sections.AlwaysWideNote(keys))}{(withNames ? ", with named people" : "")})";
        var had = before is null ? null : Sections.Format(Sections.Parse(before.Sections));
        if (sections is null)
        {
            /* None ticked: a grant that opened something goes; one that opened nothing is left as it is. */
            if (before is not null && had is not null)
            {
                await Db.ExecuteAsync("DELETE FROM dash.RoleGrant WHERE GrantId = @id;", new { id = before.GrantId });
                did.Add($"removed the sections {Say(had, before.OrgWide, before.NamedPeople)}");
            }
        }
        else if (before is null)
        {
            checkGroupsOnly();
            await InsertGrantAsync(principal, type, Roles.Sections, why, by, objectId, groupName, orgWide: orgWide, sections: sections, named: named);
            did.Add($"granted the sections {Say(sections, orgWide, named)}");
        }
        else if (had != sections || before.OrgWide != orgWide || before.NamedPeople != named)
        {
            /* Narrower is allowed: fewer sections, their own team, no names. */
            if (Sections.Parse(sections).Except(Sections.Parse(had), StringComparer.OrdinalIgnoreCase).Any() || (orgWide && !before.OrgWide) || (named && !before.NamedPeople))
                checkGroupsOnly();
            await Db.ExecuteAsync(@"
UPDATE dash.RoleGrant SET Sections = @sections, OrgWide = @orgWide, NamedPeople = @named, Note = COALESCE(@why, Note), GrantedBy = @by, GrantedUtc = SYSUTCDATETIME()
WHERE GrantId = @id;", new { sections, orgWide, named, why, by, id = before.GrantId });
            did.Add($"the sections were {Say(had, before.OrgWide, before.NamedPeople)}; they are now {Say(sections, orgWide, named)}");
        }

        /* The other roles. Sections are their own grant, never ticked as a role. */
        var asked = (role ?? []).Where(r => Roles.All.Contains(r) && r != Roles.Sections && (workbenchOn || !Roles.IsWorkbench(r))).Distinct().ToList();
        if (asked.Contains(Roles.Admin) && !Viewer.IsAdmin) throw new ArgumentException("only a full administrator can grant Admin.");
        /* What this form gives or takes: the roles it offers; an older role only where it is held (it is no longer
           granted); Admin for a full administrator. */
        var editable = Roles.All.Where(r => r == Roles.Organization || r == Roles.AdhocReporting || r == Roles.Preview
            || (r == Roles.Stories && (SuccessStories.Offered || rows.Any(x => Is(x.Role, r)))) || (workbenchOn && Roles.IsWorkbench(r))
            || (AccessRules.IsOlder(r) && rows.Any(x => Is(x.Role, r))) || (r == Roles.Admin && Viewer.IsAdmin)).ToList();
        editable.Add(Roles.WeeklyReport);
        editable.Add(Roles.GlossaryManager);
        /* Admin limited to the pages ticked; none, or all of them, is the whole role. */
        var pages = asked.Contains(Roles.Admin) ? AdminPages.Format(adminPage) : null;
        if (pages is not null && !_hasPages) throw new ArgumentException("limiting Admin to some pages needs the 2.6.4 schema: run Create-CopilotDashboardSchema.sql again.");
        foreach (var r in editable)
        {
            var have = rows.FirstOrDefault(x => Is(x.Role, r));
            var want = asked.Contains(r);
            if (want && have is null)
            {
                if (r == Roles.Admin && pages is not null && IsMe(principal)) throw new ArgumentException("you cannot limit your own Admin role; another administrator can.");
                checkGroupsOnly();
                await InsertGrantAsync(principal, type, r, why, by, objectId, groupName, pages: r == Roles.Admin ? pages : null);
                did.Add($"granted {Roles.Title(r, _seatsOnly)}" + (r == Roles.Admin && pages is not null ? $", limited to: {AdminPages.Names(pages)}" : ""));
            }
            else if (!want && have is not null)
            {
                await Db.ExecuteAsync("DELETE FROM dash.RoleGrant WHERE GrantId = @id;", new { id = have.GrantId });
                did.Add($"removed {Roles.Title(r, _seatsOnly)}");
            }
            else if (want && r == Roles.Admin && _hasPages && AdminPages.Format(AdminPages.Parse(have!.Pages)) != pages)
            {
                if (pages is not null && IsMe(principal)) throw new ArgumentException("you cannot limit your own Admin role; another administrator can.");
                /* The whole role, or a page a limited grant did not cover, is wider. */
                if (pages is null || (!string.IsNullOrEmpty(have.Pages) && AdminPages.Parse(pages).Except(AdminPages.Parse(have.Pages), StringComparer.OrdinalIgnoreCase).Any()))
                    checkGroupsOnly();
                await Db.ExecuteAsync("UPDATE dash.RoleGrant SET Pages = @pages, GrantedBy = @by, GrantedUtc = SYSUTCDATETIME() WHERE GrantId = @id;", new { pages, by, id = have.GrantId });
                did.Add($"Admin now covers: {AdminPages.Names(pages)}");
            }
            else if (want && r == Roles.Preview && previewAll && _hasPages && !string.IsNullOrEmpty(have!.Pages))
            {
                /* A Preview granted before names some beta reports: asked for, it opens every one. */
                checkGroupsOnly();
                await Db.ExecuteAsync("UPDATE dash.RoleGrant SET Pages = NULL, GrantedBy = @by, GrantedUtc = SYSUTCDATETIME() WHERE GrantId = @id;", new { by, id = have.GrantId });
                did.Add("Preview now of every beta report");
            }
        }

        var who = groupName is null ? principal : $"{groupName} ({principal})";
        if (did.Count > 0) return $"{who}: {string.Join("; ", did)}.";
        if (rows.Count == 0 && profilesHeld.Count == 0) throw new ArgumentException("tick at least one profile, section or role.");
        return $"Nothing changed for {who}.";
    });

    /// <summary>Entra groups whose name starts with what was typed, for the list under the group box.</summary>
    public async Task<IActionResult> OnGetGroupsAsync(string? q)
    {
        if (!await PrepareAsync() || !MayOpenAdmin) return StatusCode(403);
        var groups = await HttpContext.RequestServices.GetRequiredService<EntraGraph>().FindGroupsAsync(q ?? "");
        return new JsonResult(groups.Select(g => new { value = EntraPrincipal.Of(g.Id), label = g.Name }));
    }

    /// <summary>The box for an Entra group: its name, searched in Graph from the second letter.</summary>
    /// <param name="tipBeside">The information icon beside the label's words, as the boxes beside it in the row have theirs.</param>
    string EntraGroupBox(bool tipBeside = false) =>
        $"<label>{(tipBeside ? Beside("Or an Entra group", FieldTips.Fixed["entraGroup"]) : "Or an Entra group")}<input type=\"text\" name=\"entraGroup\" size=\"34\" list=\"entra-groups\" autocomplete=\"off\" " +
        $"data-lookup=\"{E(Request.Path + "?handler=groups" + TenantQuery)}\" data-min=\"2\" placeholder=\"2 letters of the group's name\"/>{(tipBeside ? "" : FieldTip("entraGroup", "Or an Entra group"))}</label>" +
        "<datalist id=\"entra-groups\"></datalist>";

    /// <summary>Everything one person or group holds.</summary>
    public Task<IActionResult> OnPostRevokeAllAsync(string? principal) => AdminChangeAsync(() => RemoveEverythingAsync([principal]));

    /// <summary>Everything each person and group ticked holds.</summary>
    public Task<IActionResult> OnPostRevokeManyAsync(string[]? principal) => AdminChangeAsync(() => RemoveEverythingAsync(principal));

    /// <summary>
    /// Every role and section grant of those named, and their profiles where the viewer may take a profile away (the
    /// Profiles part; a full administrator for one that gives Admin). A profile that is kept is said to be.
    /// </summary>
    async Task<string> RemoveEverythingAsync(IEnumerable<string?>? asked)
    {
        await SchemaAsync();
        var list = RoleGrants.Clean(asked);
        if (list.Count == 0) throw new ArgumentException("tick at least one person or group.");
        if (list.Count > RoleGrants.MaxAtOnce) throw new ArgumentException($"at most {RoleGrants.MaxAtOnce} at once.");
        if (!Viewer.IsAdmin && await Db.ScalarAsync<int>("SELECT COUNT(*) FROM dash.RoleGrant WHERE Principal IN @list AND Role = 'Admin';", new { list }) > 0)
            throw new ArgumentException("only a full administrator can remove Admin, and someone selected holds it.");
        var profiles = !_profilesOn ? [] : await Db.QueryAsync<(string Principal, string Name, int Admin)>(@"
SELECT g.Principal, p.Name, (SELECT COUNT(*) FROM dash.AccessProfileRole AS r WHERE r.ProfileId = p.ProfileId AND r.Role = 'Admin')
FROM dash.ProfileGrant AS g JOIN dash.AccessProfile AS p ON p.ProfileId = g.ProfileId WHERE g.Principal IN @list;", new { list });
        if (MayProfiles && !Viewer.IsAdmin && profiles.Any(p => p.Admin > 0))
            throw new ArgumentException("only a full administrator can remove a profile that gives Admin, and someone selected holds one.");
        var gone = await Db.QueryAsync<(string Principal, string Role)>(
            "DELETE FROM dash.RoleGrant OUTPUT deleted.Principal, deleted.Role WHERE Principal IN @list;", new { list });
        var said = RoleGrants.Removed(gone, list, Viewer.Upn);
        if (profiles.Count == 0) return said;
        var named = string.Join("; ", profiles.GroupBy(p => p.Principal, StringComparer.OrdinalIgnoreCase).Select(g => $"{g.Key}: {string.Join(", ", g.Select(x => x.Name))}"));
        if (!MayProfiles) return said + $" Their profiles are kept ({named}): a profile is taken away on the Profiles tab, which your Admin role does not cover.";
        await Db.ExecuteAsync("DELETE FROM dash.ProfileGrant WHERE Principal IN @list;", new { list });
        return said + $" Profiles removed: {named}.";
    }
}

/* ---- Reference data ---------------------------------------------------------------------- */

public sealed class ReferenceModel(PageServices s) : AdminPage(s)
{
    public override string Title => "Reference data";
    public override string Intro => "Names the audit log does not carry: friendly agent names and owners, sensitivity label names and their order, which apps count as Copilot Chat, and which accounts are not a person.";
    public override IReadOnlyList<PageTab> Tabs => [new("agents", "Agents"), new("labels", "Sensitivity labels"), new("apps", "App categories"), new("accounts", "Non-human accounts")];

    sealed class AgentRow
    {
        public int AgentKey { get; set; }
        public string AgentId { get; set; } = "";
        public string? AuditName { get; set; }
        public string? AgentSource { get; set; }
        public string? FriendlyName { get; set; }
        public string? Owner { get; set; }
        public DateTime FirstSeenUtc { get; set; }
        public int TotalRows { get; set; }
    }

    protected override async Task BuildAsync()
    {
        ShowDone();
        if (OnTab("agents"))
        {
            var pg = new Paging(Request, new Dictionary<string, string>
            {
                ["new"] = "a.FirstSeenUtc DESC", ["name"] = "a.AgentName", ["unnamed"] = "CASE WHEN al.AgentKey IS NULL THEN 0 ELSE 1 END, a.FirstSeenUtc DESC",
                ["audit"] = "ISNULL(a.AuditName, a.AgentId), a.AgentKey", ["source"] = "a.AgentSource, ISNULL(a.AuditName, a.AgentId), a.AgentKey",
            }, "unnamed");
            var agents = await Db.QueryAsync<AgentRow>($@"
SELECT a.AgentKey, a.AgentId, a.AuditName, a.AgentSource, al.FriendlyName, al.Owner, a.FirstSeenUtc, COUNT(*) OVER () AS TotalRows
FROM dash.Agent AS a LEFT JOIN dash.AgentAlias AS al ON al.AgentKey = a.AgentKey
WHERE a.AgentSource <> N'(no agent)'
  AND (@q IS NULL OR a.AgentName LIKE @q OR a.AuditName LIKE @q OR a.AgentId LIKE @q OR al.Owner LIKE @q)
{pg.OrderAndPage()};", new { q = pg.Like });
            pg.Total = agents.FirstOrDefault()?.TotalRows ?? 0;
            var t = new Table
            {
                Headers = ["Name in the audit log", "Source", "First used", "Friendly name and owner"], EmptyText = "No agents seen yet.",
                Server = new(pg, Request, ["audit", "source", "new", null], new HashSet<int> { 2 }),
            };
            foreach (var a in agents)
                t.Rows.Add([a.AuditName ?? a.AgentId, a.AgentSource, a.FirstSeenUtc.Date, new HtmlString(Form("alias",
                    $"<input type=\"hidden\" name=\"key\" value=\"{a.AgentKey}\"/>" + Input("name", "Friendly name", a.FriendlyName, 22) + PersonBox("owner", "Owner", a.Owner, 22) + Button("Save")))]);
            Panels.Add(new("Agents", new HtmlString(pg.Controls(Request, new Dictionary<string, string> { ["unnamed"] = "Unnamed first", ["new"] = "Newest", ["name"] = "Name" }).Value + t.Render().Value),
                "An agent appears under the friendly name the audit log gives it, the latest when its maker renames it; where the log gives none, under a name read from its id (a Copilot Studio agent's schema name). A name given here shows everywhere instead; clear it to go back."));
        }

        if (OnTab("labels"))
        {
            /* The labels seen and how often: one pass over the rollup instead of two, and kept until the data
               changes, as a report's queries are. It reads every day there is: 1.4 seconds at 120 million interactions on
               each visit to this page otherwise. The names and their order are read as they are now. */
            List<(string LabelId, long N)> seen;
            await S.Stamp.EnsureAsync();
            using (QueryCache.Use())
                seen = await Db.QueryAsync<(string LabelId, long N)>(
                    "SELECT rd.Item, SUM(CAST(rd.Interactions AS BIGINT)) FROM dash.ResourceDay AS rd WHERE rd.Kind = 'Label' GROUP BY rd.Item;");
            var named = await Db.QueryAsync<(string LabelId, string? Name, byte? Rank)>("SELECT LabelId, Name, Rank FROM dash.SensitivityLabel;");
            var labels = seen.Select(x => x.LabelId).Union(named.Select(x => x.LabelId), StringComparer.OrdinalIgnoreCase)
                .Select(id => (LabelId: id, Named: named.FirstOrDefault(x => string.Equals(x.LabelId, id, StringComparison.OrdinalIgnoreCase)),
                               N: seen.Where(x => string.Equals(x.LabelId, id, StringComparison.OrdinalIgnoreCase)).Sum(x => x.N)))
                .Select(x => (x.LabelId, x.Named.Name, x.Named.Rank, x.N))
                .OrderBy(x => x.Rank ?? 255).ThenBy(x => x.LabelId, StringComparer.OrdinalIgnoreCase).ToList();
            var lt = new Table { Headers = ["Label id", "Interactions", "Name and order"], Numeric = new HashSet<int> { 1 }, EmptyText = "No labeled content seen yet.", Sortable = false };
            foreach (var l in labels)
                lt.Rows.Add([l.LabelId, l.N, new HtmlString(Form("label", $"<input type=\"hidden\" name=\"id\" value=\"{E(l.LabelId)}\"/>" +
                    Input("name", "Name", l.Name, 22) + Input("rank", "Order (0 least)", l.Rank?.ToString(), 4, "number") + Button("Save")))]);
            Panels.Add(new("Sensitivity labels", lt.Render(),
                "The audit log records label ids only. Name them as in Purview, and order them least to most sensitive. Get-Label in Security & Compliance PowerShell lists them.", "half"));
        }

        if (OnTab("apps"))
        {
            var apps = await Db.QueryAsync<(string App, string? Category, bool Mapped)>(@"
SELECT a.App, COALESCE(c.AppCategory, a.AppCategory), CAST(CASE WHEN c.App IS NULL THEN 0 ELSE 1 END AS BIT)
FROM bi.DimApp AS a LEFT JOIN audit.SessionAppCategory AS c ON c.App = a.App ORDER BY a.App;");
            var at = new Table { Headers = ["App", "Category"] };
            foreach (var a in apps)
                at.Rows.Add([a.App + (a.Mapped ? "" : " (default)"), new HtmlString(Form("app", $"<input type=\"hidden\" name=\"app\" value=\"{E(a.App)}\"/>" +
                    Select("category", "Category", ["Copilot Chat", "In-App Copilot"], a.Category) + Button("Save")))]);
            Panels.Add(new("App categories", at.Render(),
                "Copilot Chat or Copilot inside an app. A change applies the next time the pipeline builds sessions and the report tables, and shows on the dashboard after that.", "half"));
        }

        if (OnTab("accounts"))
        {
            /* Which accounts are not a person: a Copilot license on one is a policy breach. */
            var r = await CopilotInsights.Data.NonHuman.RulesAsync(S.Settings);
            string Box(string name, string label, bool on) => $"<label><input type=\"checkbox\" name=\"{name}\" value=\"On\"{(on ? " checked" : "")}/> {E(label)}</label>";
            var set = await S.Settings.AllAsync();
            Panels.Add(new("Non-person accounts", new HtmlString(Form("nonhuman",
                Box("guests", "Guests (an #EXT# sign-in, or Entra's user type)", r.Guests) +
                Box("names", "Sign-ins and names that read like a service, shared, test or room account (svc-, service, admin, test-, noreply, shared, room-, \"shared mailbox\")", r.Names) +
                Box("nochart", "Accounts with no manager, outside the org chart", r.NoChart) +
                Input("patterns", "More sign-in patterns (comma-separated, * for any text: bot-*, *-svc)", string.Join(", ", r.Patterns), 50) +
                Input("types", "Employee types that are not people (comma-separated: SERVICE, RESOURCE)", string.Join(", ", r.EmployeeTypes), 50) +
                Input("groups", "AD groups of service accounts (DOMAIN\\Group, comma-separated)", string.Join(", ", r.Groups), 50) +
                Select("alert", "Alert Security and Licensing when one is found", ["Yes", "No"], set.GetValueOrDefault("NonHumanAlert") == "0" ? "No" : "Yes") +
                Button("Save", "Change which accounts count as not a person? It changes every count of licenses on non-person accounts, the removal files and the alerts."))),
                "A Copilot license on an account these rules match is a license on a non-person account, listed on Security, Compliance and Licensing › Copilot on non-human accounts, " +
                "unless an administrator confirms the account is a person there. The groups' members are read by the next nightly directory load. " +
                "The alert goes to the Security and Licensing alert recipients (Admin › Alerts and digests), once for each account."));
        }
    }

    /// <summary>The longest list of patterns, types or groups: dash.Setting.Value is NVARCHAR(400).</summary>
    public const int MaxList = 400;

    public Task<IActionResult> OnPostNonHumanAsync(string? guests, string? names, string? nochart, string? patterns, string? types, string? groups, string? alert) => AdminChangeAsync(async () =>
    {
        static string? Clean(string? v, int max, Func<string, bool> ok, string what)
        {
            var list = CopilotInsights.Data.NonHuman.Split(v);
            foreach (var x in list) if (x.Length > max || !ok(x)) throw new ArgumentException($"'{x}' is not {what}.");
            var joined = string.Join(", ", list);
            /* A setting holds 400 characters. This allowed 1,000: a longer list failed in SQL Server after the
               boxes before it were saved, with no audit row and no word of why. Now nothing is saved, and it says so. */
            if (joined.Length > MaxList) throw new ArgumentException($"the {what} list is longer than {MaxList} characters, the most a setting holds.");
            return joined.Length == 0 ? null : joined;
        }
        var values = new Dictionary<string, string?>
        {
            [CopilotInsights.Data.NonHuman.GuestsSetting] = guests == "On" ? "On" : "Off",
            [CopilotInsights.Data.NonHuman.NamesSetting] = names == "On" ? "On" : "Off",
            [CopilotInsights.Data.NonHuman.NoChartSetting] = nochart == "On" ? "On" : "Off",
            [CopilotInsights.Data.NonHuman.PatternsSetting] = Clean(patterns, 64, x => x.Trim('*').Length > 0, "a sign-in pattern"),
            [CopilotInsights.Data.NonHuman.TypesSetting] = Clean(types, 100, _ => true, "an employee type"),
            [CopilotInsights.Data.NonHuman.GroupsSetting] = Clean(groups, 256, x => x.Contains('\\') && !x.StartsWith('\\') && !x.EndsWith('\\'), "a DOMAIN\\Group name"),
            ["NonHumanAlert"] = alert == "No" ? "0" : "1",
        };
        return SettingWriter.Saved(await SettingWriter.SaveAsync(Db, S.Settings, Viewer.Upn ?? Viewer.WindowsName, values));
    });

    public Task<IActionResult> OnPostAliasAsync(int key, string? name, string? owner) => AdminChangeAsync(async () =>
    {
        var id = await Db.ScalarAsync<string>("SELECT AgentId FROM bi.DimAgent WHERE AgentKey = @key", new { key }) ?? throw new ArgumentException("no such agent.");
        var by = Viewer.Upn ?? Viewer.WindowsName;
        if (string.IsNullOrWhiteSpace(name))
        {
            await Db.ExecuteAsync("DELETE FROM dash.AgentAlias WHERE AgentKey = @key", new { key });
            return $"Friendly name cleared for {id}.";
        }
        name = name.Trim()[..Math.Min(200, name.Trim().Length)];
        owner = string.IsNullOrWhiteSpace(owner) ? null : owner.Trim()[..Math.Min(256, owner.Trim().Length)];
        await Db.ExecuteAsync(@"
UPDATE dash.AgentAlias SET FriendlyName = @name, Owner = @owner, UpdatedBy = @by, UpdatedUtc = SYSUTCDATETIME() WHERE AgentKey = @key;
IF @@ROWCOUNT = 0 INSERT INTO dash.AgentAlias (AgentKey, FriendlyName, Owner, UpdatedBy) VALUES (@key, @name, @owner, @by);", new { key, name, owner, by });
        return $"Agent {id} is now \"{name}\"{(owner is null ? "" : $", owned by {owner}")}.";
    });

    public Task<IActionResult> OnPostLabelAsync(string? id, string? name, int? rank) => AdminChangeAsync(async () =>
    {
        id = id?.Trim();
        if (string.IsNullOrEmpty(id) || id.Length > 64) throw new ArgumentException("no label id.");
        if (rank is < 0 or > 250) throw new ArgumentException("order must be 0 to 250.");
        var by = Viewer.Upn ?? Viewer.WindowsName;
        if (string.IsNullOrWhiteSpace(name))
        {
            await Db.ExecuteAsync("DELETE FROM dash.SensitivityLabel WHERE LabelId = @id", new { id });
            return $"Name cleared for label {id}.";
        }
        name = name.Trim()[..Math.Min(200, name.Trim().Length)];
        await Db.ExecuteAsync(@"
UPDATE dash.SensitivityLabel SET Name = @name, Rank = @rank, UpdatedBy = @by, UpdatedUtc = SYSUTCDATETIME() WHERE LabelId = @id;
IF @@ROWCOUNT = 0 INSERT INTO dash.SensitivityLabel (LabelId, Name, Rank, UpdatedBy) VALUES (@id, @name, @rank, @by);", new { id, name, rank, by });
        return $"Label {id} is now \"{name}\"{(rank is null ? "" : $", order {rank}")}.";
    });

    public Task<IActionResult> OnPostAppAsync(string? app, string? category) => AdminChangeAsync(async () =>
    {
        if (string.IsNullOrWhiteSpace(app) || await Db.ScalarAsync<int>("SELECT COUNT(*) FROM bi.DimApp WHERE App = @app", new { app }) == 0)
            throw new ArgumentException("no such app.");
        if (category is not ("Copilot Chat" or "In-App Copilot")) throw new ArgumentException("choose a category.");
        await Db.ExecuteAsync(@"
UPDATE audit.SessionAppCategory SET AppCategory = @category WHERE App = @app;
IF @@ROWCOUNT = 0 INSERT INTO audit.SessionAppCategory (App, AppCategory) VALUES (@app, @category);", new { app, category });
        return $"{app} is now {category}. It applies from the next session, bi and dashboard refresh.";
    });
}

/* ---- Audit log --------------------------------------------------------------------------- */

public sealed class AuditModel(PageServices s) : AdminPage(s)
{
    public override string Title => "Audit log";
    public override string Intro => "Every page view, refusal, export, data API call and admin change, with who, what they looked at and from where.";

    static readonly string[] Kinds = ["View", "Denied", "Export", "Api", "Admin"];

    /// <summary>
    /// A kind in words, one entry or many. The log stores View, Denied, Export, Api and Admin; the page showed
    /// those, and counted the data API's calls under a second "Admin changes". The download keeps the stored words.
    /// </summary>
    public static string KindName(string kind, bool many = false) => kind switch
    {
        "View" => many ? "Page views" : "Page view",
        "Denied" => "Refused",
        "Export" => many ? "Exports" : "Export",
        "Api" => many ? "Data API calls" : "Data API call",
        "Admin" => many ? "Admin changes" : "Admin change",
        _ => kind,
    };

    sealed class Row
    {
        public DateTime AtUtc { get; set; }
        public string Viewer { get; set; } = "";
        public string Kind { get; set; } = "";
        public string? Page { get; set; }
        public string? Scope { get; set; }
        public string? Detail { get; set; }
        public string? ClientIp { get; set; }
        public string? Change { get; set; }
        public int TotalRows { get; set; }
    }

    /// <summary>A change's record, laid out to read: the JSON indented.</summary>
    /// <summary>The audit row's record of a change, as lines a person reads: settings and grants first, then the form. The CSV keeps the JSON.</summary>
    public static string AuditChangeText(string json)
    {
        try
        {
            var root = System.Text.Json.JsonDocument.Parse(json).RootElement;
            var lines = new List<string>();
            static string V(System.Text.Json.JsonElement e) => e.ValueKind switch
            {
                System.Text.Json.JsonValueKind.Null => "(none)",
                System.Text.Json.JsonValueKind.String => e.GetString() is { Length: > 0 } s ? s : "(empty)",
                _ => e.ToString(),
            };
            if (root.TryGetProperty("settings", out var settings))
            {
                lines.Add("Settings changed:");
                foreach (var p in settings.EnumerateObject())
                    lines.Add($"  {p.Name}: {V(p.Value.GetProperty("before"))} → {V(p.Value.GetProperty("after"))}");
            }
            foreach (var (key, label) in new[] { ("granted", "Roles granted:"), ("revoked", "Roles taken away:") })
                if (root.TryGetProperty(key, out var list))
                {
                    lines.Add(label);
                    lines.AddRange(list.EnumerateArray().Select(x => "  " + V(x)));
                }
            if (root.TryGetProperty("submitted", out var submitted) && submitted.EnumerateObject().Any())
            {
                lines.Add("Submitted on the form:");
                lines.AddRange(submitted.EnumerateObject().Select(p => $"  {p.Name}: {V(p.Value)}"));
            }
            return lines.Count > 0 ? string.Join("\n", lines) : json;
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException or KeyNotFoundException) { return json; }
    }

    protected override async Task BuildAsync()
    {
        var kind = Request.Query["kind"].FirstOrDefault() is { } k && Kinds.Contains(k) ? k : null;
        var days = int.TryParse(Request.Query["d"], out var d) && ReportContext.DayChoices.Contains(d) ? d : 30;
        var pg = new Paging(Request, new Dictionary<string, string>
        {
            ["new"] = "a.AtUtc DESC, a.LogId DESC", ["old"] = "a.AtUtc, a.LogId", ["who"] = "a.Viewer, a.AtUtc DESC",
            ["kind"] = "a.Kind, a.AtUtc DESC, a.LogId DESC", ["page"] = "a.Page, a.AtUtc DESC, a.LogId DESC", ["scope"] = "a.Scope, a.AtUtc DESC, a.LogId DESC",
            ["from"] = "a.ClientIp, a.AtUtc DESC, a.LogId DESC",
        }, "new");
        /* What a change submitted and altered (dash.AuditLog.Change), where the database has the column. */
        var hasChange = await Db.ScalarAsync<int>("SELECT CASE WHEN COL_LENGTH(N'dash.AuditLog', N'Change') IS NULL THEN 0 ELSE 1 END") == 1;
        var rows = await Db.QueryAsync<Row>($@"
SELECT a.AtUtc, a.Viewer, a.Kind, a.Page, a.Scope, a.Detail, a.ClientIp, {(hasChange ? "a.Change" : "CAST(NULL AS NVARCHAR(MAX)) AS Change")}, COUNT(*) OVER () AS TotalRows
FROM dash.AuditLog AS a
WHERE (@days = 0 OR a.AtUtc >= DATEADD(DAY, -@days, SYSUTCDATETIME())) AND (@kind IS NULL OR a.Kind = @kind)
  AND (@q IS NULL OR a.Viewer LIKE @q OR a.Page LIKE @q OR a.Detail LIKE @q OR a.Scope LIKE @q)
{pg.OrderAndPage()};", new { days, kind, q = pg.Like });
        pg.Total = rows.FirstOrDefault()?.TotalRows ?? 0;
        var counts = await Db.QueryAsync<(string Kind, int N, int People)>(
            "SELECT Kind, COUNT(*), COUNT(DISTINCT Viewer) FROM dash.AuditLog WHERE @days = 0 OR AtUtc >= DATEADD(DAY, -@days, SYSUTCDATETIME()) GROUP BY Kind;", new { days });
        foreach (var kn in Kinds)
        {
            var c = counts.FirstOrDefault(x => x.Kind == kn);
            Kpis.Add(new(KindName(kn, many: true), Num(c.N), c.N == 0 ? "none in this period" : $"by {Count(c.People, "person", "people")}",
                kn == "Denied" && c.N > 0 ? "crit" : null, Metric: "dashboard-activity"));
        }
        var t = new Table
        {
            Zone = Zone, Headers = ["When (UTC)", "Who", "Kind", "Page", "Scope", "Detail", "From"], EmptyText = "Nothing logged in this period.",
            Server = new(pg, Request, ["new", "who", "kind", "page", "scope", null, "from"], new HashSet<int> { 0 }),
        };
        /* The page says each kind in words; the download keeps the words the log stores, which a tool reading it may match on. */
        var csv = new Table { Zone = Zone, Headers = [.. t.Headers, "Change"] };
        foreach (var r in rows)
        {
            object? detail = r.Change is null ? r.Detail : new HtmlString(E(r.Detail ?? "") + $"<details class=\"kwhy\"><summary>What changed</summary><pre class=\"change\">{E(AuditChangeText(r.Change))}</pre></details>");
            t.Rows.Add([r.AtUtc, r.Viewer, KindName(r.Kind), r.Page, r.Scope, detail, r.ClientIp]);
            csv.Rows.Add([r.AtUtc, r.Viewer, r.Kind, r.Page, r.Scope, r.Detail, r.ClientIp, r.Change]);
        }
        CsvTable = csv;
        string Link(string label, int dd, string? kk, bool on) =>
            $"<a href=\"{E(Request.Path + $"?d={dd}" + (kk is null ? "" : "&kind=" + kk))}\"{(on ? " class=\"on\"" : "")}>{label}</a>";
        var periodLinks = string.Join(" · ", ReportContext.DayChoices.Select(x => Link(x == ReportContext.AllData ? "All" : $"{x:#,0} days", x, kind, x == days)));
        var kindLinks = Link("All", days, null, kind is null) + string.Concat(Kinds.Select(x => " · " + Link(KindName(x, many: true), days, x, x == kind)));
        Panels.Add(new("Entries", new HtmlString($"<p class=\"sub\">Last: {periodLinks}</p><p class=\"sub\">Show: {kindLinks}</p>" +
            pg.Controls(Request, new Dictionary<string, string> { ["new"] = "Newest", ["old"] = "Oldest", ["who"] = "Who" }).Value + t.Render().Value),
            "Viewing-as entries (development only) show both accounts.", "full", CsvUrl()));
    }
}
