using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Security.Claims;
using System.Text.RegularExpressions;
using CopilotInsights.Infrastructure;
using CopilotInsights.Pages;
using Governance.Application;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.RazorPages.Infrastructure;
using Microsoft.AspNetCore.Routing;

namespace Governance.Web.Infrastructure;

/// <summary>
/// A Copilot Seat Management report a person may have sent to them by email: its name in the menu, its page, the
/// filters a subscription keeps, and what of its list the email's body shows (the file sent with it has every column).
/// </summary>
/// <param name="Template">The page's route, as its @page directive or its added route gives it.</param>
/// <param name="Keep">The page's own filters a subscription keeps, as query keys.</param>
/// <param name="Columns">The columns of the page's CSV export the email's body shows, those the export has, in this order.</param>
/// <param name="CountBy">A column whose values are counted for the headline figures.</param>
/// <param name="Sums">Columns of numbers added up for the headline figures.</param>
/// <param name="Metrics">The export is a list of figures (Metric, Value): its first rows are the headline figures.</param>
public sealed record SeatReport(string Title, string Template, string[] Keep, string[] Columns, string? CountBy = null, string[]? Sums = null, bool Metrics = false);

/// <summary>A seat report at an address: the report, the address as the site spells it, and the line of business it names.</summary>
public sealed record SeatReportAt(SeatReport Report, string Path, Guid? Id);

/// <summary>
/// The Copilot Seat Management reports that can be subscribed to: the pages people read, each with a list and its CSV
/// export. Not the pages the seats are set up on (Lines of business, Hierarchy mapping, Seat groups, roles, settings),
/// nor the operators' pages (Seat findings, Sync and freshness). A report is sent as it stands at the send: a
/// certified month chosen on its page is not kept. Pure, for the pages, the sender and the tests.
/// </summary>
public static class SeatReports
{
    public static readonly IReadOnlyList<SeatReport> All =
    [
        new("Copilot seats", "workbench/Registry/Seats", ["show"],
            ["Lob", "Reserved", "TrackingMembers", "Assigned", "Over", "UnusedReserved", "InactiveSeats", "DisplayName", "UserPrincipalName", "HowAssigned", "State", "LastCopilotActivity"],
            Sums: ["Reserved", "Assigned", "Over", "UnusedReserved", "InactiveSeats"]),
        new("Copilot seats of a line of business", "workbench/Registry/Seats/{id:guid}", ["holders", "weeks"],
            ["DisplayName", "UserPrincipalName", "Seat", "State", "Direct", "LastCopilotActivity", "Interactions", "ActiveDays"], CountBy: "Seat"),
        new("Weekly reservation", "workbench/Registry/Seats/Weekly", [],
            ["Lob", "Status", "ReservedLicenses", "PeakSeats", "WeekEndSeats", "ChargedSeats", "WeeklyCharge", "Overage"],
            Sums: ["ReservedLicenses", "PeakSeats", "ChargedSeats", "WeeklyCharge", "Overage"]),
        new("Copilot Studio in a line of business", "workbench/Registry/Seats/{id:guid}/Studio", ["show", "studio", "type"],
            ["DisplayName", "UserPrincipalName", "EmployeeType", "Maker", "BuildingActions", "AgentsCreated", "StudioAgentInteractions"], CountBy: "Maker"),
        new("Reservation summary", "workbench/Reports/ReservationSummary", [],
            ["Lob", "ReservedLicenses", "PeakSeats", "MonthEndSeats", "ChargedSeats", "MonthlyCharge", "Overage", "AllocatedLicenses", "RemainingLicenses", "OverUnderReservation", "MonthlyActualCost"],
            Sums: ["ReservedLicenses", "ChargedSeats", "AllocatedLicenses"]),
        new("Seat chargeback", "workbench/Reports/SeatChargeback", [],
            ["Month", "Lob", "Reserved", "Assigned", "Over", "Charged", "Amount", "Status"], Sums: ["Reserved", "Assigned", "Over", "Charged"]),
        new("Hierarchy audit", "workbench/Reports/SeatAudit", [], ["Metric", "Value", "Definition"], Metrics: true),
        new("Exception report", "workbench/Reports/SeatAudit/Exceptions", ["group", "why", "q"],
            ["EmployeeName", "SignIn", "CurrentTrackingGroup", "ExpectedLeader", "ActualNameAtExpectedLevel", "PrimaryAuditStatus", "PotentialCorrectTrackingGroup"], CountBy: "PrimaryAuditStatus"),
        new("New hire report", "workbench/Reports/SeatAudit/NewHires", ["group", "q"],
            ["EmployeeName", "SignIn", "CurrentTrackingGroup", "LineOfBusiness", "HireDate", "HireDateSource"], CountBy: "LineOfBusiness"),
        new("Detailed audit", "workbench/Reports/SeatAudit/Detail", ["status", "group", "why", "q"],
            ["EmployeeName", "SignIn", "CurrentTrackingGroup", "ExpectedLeader", "ActualNameAtExpectedLevel", "PrimaryAuditStatus", "PotentialCorrectTrackingGroup"], CountBy: "PrimaryAuditStatus"),
        new("Duplicate review", "workbench/Reports/SeatMultipleGroups", ["show"],
            ["Name", "SignIn", "HoldsSeat", "TrackingGroupCount", "TrackingGroups", "Recommendation", "LicensedThrough"], CountBy: "HoldsSeat"),
    ];

    /// <summary>
    /// The period kept with a seat report's subscription. The report has none (it is the list as it stands when sent);
    /// the column needs a value, and 30 days is one that may be sent daily.
    /// </summary>
    public const int Days = 30;

    const string GuidPattern = "(?<id>[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})";

    static readonly (SeatReport Report, Regex At)[] Routes =
        [.. All.Select(r => (r, new Regex("^/" + Regex.Escape(r.Template).Replace(@"\{id:guid}", GuidPattern) + "/?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)))];

    /// <summary>The seat report at an address, or null for any other address.</summary>
    public static SeatReportAt? Match(string? path)
    {
        if (string.IsNullOrEmpty(path) || path.Length > 200) return null;
        foreach (var (report, at) in Routes)
        {
            if (at.Match(path) is not { Success: true } m) continue;
            Guid? id = m.Groups["id"].Success ? Guid.Parse(m.Groups["id"].Value) : null;
            return new(report, "/" + report.Template.Replace("{id:guid}", id?.ToString("D")), id);
        }
        return null;
    }

    /// <summary>The report's own filters kept with a subscription: only the keys the report names, each as asked.</summary>
    public static string? KeepQuery(SeatReport report, IEnumerable<KeyValuePair<string, string>> query)
    {
        var given = query.Where(kv => !string.IsNullOrWhiteSpace(kv.Value) && kv.Value.Length <= 400)
            .GroupBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Value, StringComparer.OrdinalIgnoreCase);
        var kept = report.Keep.Where(given.ContainsKey).Select(k => k + "=" + Uri.EscapeDataString(given[k].Trim())).ToList();
        return kept.Count == 0 ? null : string.Join("&", kept);
    }

    /// <summary>The report's address as sent: its path and the kept filters. It has no period.</summary>
    public static string Address(string path, string? query) => path + (string.IsNullOrEmpty(query) ? "" : "?" + query);

    static readonly Dictionary<string, string> Named = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Lob"] = "Line of business", ["SignIn"] = "Sign-in", ["UserPrincipalName"] = "Sign-in", ["DisplayName"] = "Name", ["EmployeeName"] = "Employee",
        ["LastCopilotActivity"] = "Last Copilot activity", ["StudioAgentInteractions"] = "Copilot Studio agent interactions",
    };

    /// <summary>A CSV heading in words: "CurrentTrackingGroup" is "Current tracking group".</summary>
    public static string Words(string heading)
    {
        if (Named.TryGetValue(heading, out var named)) return named;
        var spaced = Regex.Replace(heading, "(?<=[a-z0-9])(?=[A-Z])", " ");
        return spaced.Length == 0 ? spaced : char.ToUpperInvariant(spaced[0]) + spaced[1..].ToLowerInvariant();
    }

    /// <summary>The columns of the export the email's body shows: the report's, where the export has them, at most <see cref="ReportEmail.ListColumns"/>.</summary>
    public static int[] Shown(SeatReport report, IReadOnlyList<string> headers) =>
        [.. report.Columns.Select(c => headers.ToList().FindIndex(h => string.Equals(h, c, StringComparison.OrdinalIgnoreCase))).Where(i => i >= 0).Take(ReportEmail.ListColumns)];

    /// <summary>
    /// The headline figures over the whole list: how many records, the totals of the report's number columns, and how
    /// many of each value of its counted column, six at most. A list of figures gives its first four.
    /// </summary>
    public static List<(string Label, string Value)> Figures(SeatReport report, IReadOnlyList<string> headers, IReadOnlyList<string[]> rows)
    {
        int Col(string name) => headers.ToList().FindIndex(h => string.Equals(h, name, StringComparison.OrdinalIgnoreCase));
        if (report.Metrics && Col("Metric") is >= 0 and var m && Col("Value") is >= 0 and var v)
            return [.. rows.Take(4).Select(r => (r[m], r[v]))];
        var list = new List<(string Label, string Value)> { (rows.Count == 1 ? "Record" : "Records", rows.Count.ToString("#,0", CultureInfo.InvariantCulture)) };
        foreach (var name in report.Sums ?? [])
        {
            if (Col(name) is not (>= 0 and var i)) continue;
            var numbers = rows.Select(r => decimal.TryParse(r[i], NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : (decimal?)null).OfType<decimal>().ToList();
            if (numbers.Count > 0) list.Add((Words(name), numbers.Sum().ToString("#,0.##", CultureInfo.InvariantCulture)));
        }
        if (report.CountBy is { } by && Col(by) is >= 0 and var c)
            foreach (var g in rows.GroupBy(r => r[c].Length == 0 ? "Not given" : r[c]).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase).Take(Math.Max(0, 6 - list.Count)))
                list.Add(($"{Words(by)}: {g.Key}", g.Count().ToString("#,0", CultureInfo.InvariantCulture)));
        return [.. list.Take(6)];
    }
}

/// <summary>
/// Builds a Copilot Seat Management report for a person who is not signed in, for a report subscription: the page's
/// own CSV export, run for them as their visit would run it. The same gates, in the same order, as a request to the
/// page: the Workbench person loaded from their grants as they are now, the pages open with what the Workbench is used
/// for, a page turned off in Admin › Reports shown, the page's authorization policy, then the page's own check. Any
/// of them refusing means nothing is built, and why is said.
/// </summary>
public sealed class SeatReportMail(IServiceProvider services, IActionDescriptorCollectionProvider actions, PageLoader loader, IAuthorizationPolicyProvider policies,
    IAuthorizationService authorization, IHttpContextAccessor accessor, ViewerService viewers, PrincipalLoader principals, WebPrincipal principal, WorkbenchMode mode,
    WorkbenchState state, TenantAccessor tenants, Settings settings, AuditLog audit)
{
    /// <summary>What was built: why not (<see cref="Denied"/>), or the report, its title, its CSV file and its name.</summary>
    public sealed record Built(string? Denied, SeatReport? Report = null, string Title = "", string FileName = "", byte[]? Csv = null);

    const string NotOpen = "this report is not open to you without your sign-in. If you can open it in the browser, your access to it comes through a group the dashboard checks only while you are signed in: an administrator can grant it to you by name, or to a group the nightly directory load records.";

    /// <param name="viewer">The person as the dashboard knows them without a sign-in (<see cref="ViewerService.WithoutSignInAsync"/>).</param>
    /// <param name="record">Write the audit log's row for a list built to be emailed. Not for the check made when subscribing, which sends nothing.</param>
    public async Task<Built> BuildAsync(Viewer viewer, string path, string? query, bool record, CancellationToken ct = default)
    {
        if (SeatReports.Match(path) is not { } at) return new("this page cannot be sent by email.");
        if (!state.OnFor(tenants)) return new("Copilot Seat Management belongs to another tenant of this site: choose that tenant, then subscribe from the report.");

        /* A request made for the person: their filters, and no sign-in behind it. */
        var http = new DefaultHttpContext { RequestServices = services, RequestAborted = ct };
        http.Request.Method = HttpMethods.Get;
        http.Request.Scheme = "https";
        http.Request.Host = new HostString("localhost");
        http.Request.Path = at.Path;
        http.Request.QueryString = new QueryString(string.IsNullOrEmpty(query) ? "" : "?" + query);
        http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, viewer.WindowsName)], "ReportSubscription"));
        accessor.HttpContext = http;
        viewers.Use(viewer);

        /* As PrincipalMiddleware: the Workbench person, read only. Nobody the Workbench has not recorded gets a report. */
        await principals.LoadAsync(http, principal, create: false);
        if (!principal.IsAuthenticated) return new("Copilot Seat Management has no record of you, or your account is disabled there. Open the report in the browser once, then subscribe again.");
        /* As WorkbenchScopeMiddleware. */
        var seatsOnly = await mode.SeatsOnlyAsync();
        http.Items[WorkbenchScopeMiddleware.ItemKey] = seatsOnly;
        if (!WorkbenchScope.PageOpen(at.Path, seatsOnly)) return new("this page is closed while Copilot Seat Management is all the Workbench is used for.");
        /* As SeatPagesShownMiddleware, but for one thing: settings that cannot be read stop the send (the error is the sender's to report). */
        var hidden = await HiddenReports.GetAsync(settings);
        var beta = await HiddenReports.BetaAsync(settings);
        /* Turned off, or in beta and not open to this person: the person the email is for, never whoever is signed in. */
        var closed = SeatPagesShown.ClosedTo(hidden, beta, viewer);
        http.Items[SeatPagesShownMiddleware.HiddenKey] = closed;
        http.Items[SeatPagesShownMiddleware.BetaSetKey] = SeatPagesShown.AnyBeta(beta) ? SeatPagesShown.BetaOf(beta) : null;
        if (SeatPagesShown.Off(SeatPagesShown.TurnedOff(hidden), at.Path) is { } off) return new($"{off.Title} is turned off for everyone (Admin › Reports shown).");
        if (SeatPagesShown.Off(closed, at.Path) is { } early) return new($"{early.Title} is in beta, and not open to you for now (Admin › Reports shown).");

        /* The page's authorization policy, as the site's authorization would check it. A page with none is not sent. */
        var descriptor = actions.ActionDescriptors.Items.OfType<PageActionDescriptor>()
            .FirstOrDefault(d => string.Equals((d.AttributeRouteInfo?.Template ?? "").Trim('/'), at.Report.Template, StringComparison.OrdinalIgnoreCase));
        if (descriptor is null) return new("this page is no longer part of the site.");
        var page = await loader.LoadAsync(descriptor, EndpointMetadataCollection.Empty);
        var rules = (page.Endpoint?.Metadata.GetOrderedMetadata<IAuthorizeData>() ?? []).Concat(page.EndpointMetadata?.OfType<IAuthorizeData>() ?? []).Distinct().ToList();
        if (rules.Count == 0 || await AuthorizationPolicy.CombineAsync(policies, rules) is not { } policy) return new(NotOpen);
        if (!(await authorization.AuthorizeAsync(http.User, http, policy)).Succeeded) return new(NotOpen);

        /* The page's own CSV export, with its own check of who may have it and of which lines of business. */
        var type = page.ModelTypeInfo!.AsType();
        var export = type.GetMethod("OnGetCsvAsync", BindingFlags.Public | BindingFlags.Instance, Type.EmptyTypes)
                     ?? throw new InvalidOperationException($"{type.Name} has no CSV export.");
        var model = (PageModel)ActivatorUtilities.CreateInstance(services, type);
        var route = new RouteData();
        if (at.Id is { } id) route.Values["id"] = id.ToString("D");
        model.PageContext = new PageContext(new ActionContext(http, route, page));
        Bind(model, http.Request.Query, route.Values);
        var result = await (Task<IActionResult>)export.Invoke(model, null)!;
        if (result is not FileContentResult file)
            return new(result is NotFoundResult ? "it is no longer there, or no longer open to you." : NotOpen);

        var line = model switch
        {
            Pages.Registry.SeatLobModel lob => lob.D.LobName,
            Pages.Registry.SeatStudioModel studio => studio.D.LobName,
            _ => null,
        };
        var title = at.Id is null ? at.Report.Title
            : at.Report.Title.Replace("a line of business", string.IsNullOrWhiteSpace(line) ? "a line of business" : line, StringComparison.Ordinal);
        var name = string.IsNullOrWhiteSpace(file.FileDownloadName) ? "list.csv" : file.FileDownloadName;
        if (record) await audit.WriteAsync(viewer, "Email", at.Path, null, $"{name}{http.Request.QueryString}");
        return new(null, at.Report, title, name, file.FileContents);
    }

    /// <summary>
    /// Fills the page's filters from the request, as model binding does for a visit: each property the page marks as
    /// bound on a GET, from the query string by its name, else from the route. A value that does not fit is left unset.
    /// </summary>
    static void Bind(PageModel model, IQueryCollection query, RouteValueDictionary route)
    {
        foreach (var p in model.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (p.GetCustomAttribute<BindPropertyAttribute>() is not { SupportsGet: true } bound || p.SetMethod is not { IsPublic: true }) continue;
            var name = bound.Name ?? p.Name;
            var raw = query.TryGetValue(name, out var q) ? q.ToString() : route.TryGetValue(name, out var r) ? Convert.ToString(r, CultureInfo.InvariantCulture) : null;
            if (string.IsNullOrEmpty(raw)) continue;
            var to = Nullable.GetUnderlyingType(p.PropertyType) ?? p.PropertyType;
            try { p.SetValue(model, to == typeof(string) ? raw : TypeDescriptor.GetConverter(to).ConvertFromInvariantString(raw)); }
            catch (Exception ex) when (ex is FormatException or NotSupportedException or ArgumentException or InvalidCastException) { }
        }
    }
}
