using System.Globalization;
using System.Text;
using CopilotInsights.Infrastructure;
using Microsoft.AspNetCore.Html;

namespace CopilotInsights.Pages.Adhoc;

/// <summary>
/// Whose use an ad hoc report covers: a manager's whole organization as it stands today (the manager in it or not), a
/// line of business (the Workbench's tracking groups), or an AD group the nightly directory load records. And from
/// which day to which, both included; blank, all the data there is.
/// </summary>
public sealed record AdhocScope(string Kind, string? Manager, bool WithManager, string? Lob, string? Group, DateTime? From, DateTime? To)
{
    public const string ByManager = "manager", ByLob = "lob", ByGroup = "group", ByMicrosoft = "m365";

    /// <summary>The scope the address asks for; Kind is empty until one is chosen with what it needs.</summary>
    public static AdhocScope Parse(IQueryCollection q)
    {
        static string? V(IQueryCollection q, string k) => q[k].FirstOrDefault()?.Trim() is { Length: > 0 and <= 256 } v ? v : null;
        var kind = V(q, "scope") switch { ByLob => ByLob, ByGroup => ByGroup, _ => ByManager };
        string? lob = V(q, "lob"), group = V(q, "group");
        /* One list holds them all: a line of business as lob:CODE, a Microsoft group as m365:ID, an AD group as ad:NAME
           (a bare name, an older link's group). */
        if (kind != ByManager && group is not null)
        {
            if (group.StartsWith("lob:", StringComparison.OrdinalIgnoreCase)) { kind = ByLob; lob = group[4..]; group = null; }
            else if (group.StartsWith("m365:", StringComparison.OrdinalIgnoreCase)) { kind = ByMicrosoft; group = Guid.TryParse(group[5..], out var id) ? id.ToString() : null; }
            else { kind = ByGroup; if (group.StartsWith("ad:", StringComparison.OrdinalIgnoreCase)) group = group[3..]; }
            if (lob?.Length == 0) lob = null;
            if (group?.Length == 0) group = null;
        }
        var s = new AdhocScope(kind, V(q, "manager"), q["self"].FirstOrDefault() == "1", lob, group, Date(V(q, "from")), Date(V(q, "to")));
        var ready = kind switch { ByLob => s.Lob is not null, ByGroup or ByMicrosoft => s.Group is not null, _ => s.Manager is not null };
        return ready ? s : s with { Kind = "" };
    }

    /// <summary>A day as yyyy-MM-dd, the date box's value; anything else is blank.</summary>
    public static DateTime? Date(string? v) =>
        DateTime.TryParseExact(v, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.Date : null;

    public bool Chosen => Kind.Length > 0;

    /// <summary>The group list's value for the line of business or AD group chosen.</summary>
    public string? GroupValue => Kind == ByMicrosoft ? (Group is null ? null : "m365:" + Group)
        : Lob is not null && Kind != ByGroup ? "lob:" + Lob : Group is not null ? "ad:" + Group : null;

    /// <summary>The first and last date keys: blank dates cover every day; a To before the From is taken as the From.</summary>
    public (int From, int To) Keys()
    {
        var from = From is { } f ? ReportContext.Key(f) : 19000101;
        var to = To is { } t ? ReportContext.Key(t) : 99991231;
        return (from, Math.Max(from, to));
    }

    /// <summary>The dates in words: "1 Nov 2026 to 30 Nov 2026", "from 1 Nov 2026", "all the data".</summary>
    public string Dates => (From, To) switch
    {
        (null, null) => "all the data",
        ({ } f, null) => $"from {f:d MMM yyyy}",
        (null, { } t) => $"to {t:d MMM yyyy}",
        ({ } f, { } t) => $"{f:d MMM yyyy} to {(t < f ? f : t):d MMM yyyy}",
    };

    /// <summary>The dates as query values ("&amp;from=...&amp;to=..."), for a link to a page that follows them; empty for all the data.</summary>
    public string DatesQuery() =>
        (From is { } f ? "&from=" + f.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "") +
        (To is { } t ? "&to=" + t.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "");

    /// <summary>The query values that carry this scope onto the page's own links.</summary>
    public string Query()
    {
        var q = new List<string> { "scope=" + (Kind == ByManager ? ByManager : ByGroup) };
        if (Manager is not null) q.Add("manager=" + Uri.EscapeDataString(Manager));
        if (WithManager) q.Add("self=1");
        if (Kind == ByLob && Lob is not null) q.Add("group=" + Uri.EscapeDataString(GroupValue!));
        else if (Kind is ByGroup or ByMicrosoft && Group is not null) q.Add("group=" + Uri.EscapeDataString(GroupValue!));
        if (From is { } f) q.Add("from=" + f.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        if (To is { } t) q.Add("to=" + t.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        return string.Join("&", q);
    }
}

/// <summary>
/// The Ad hoc reporting section's pages: named people, for the scope chosen on the page, with dates of the holder's
/// choosing. The role opens them whatever the holder's own place; privacy mode closes them, as every list naming people.
/// </summary>
public abstract class AdhocPage(PageServices s) : InsightsPage(s)
{
    public override string Persona => "Ad hoc reporting";
    public override string? RequiredRole => Roles.AdhocReporting;
    /// <summary>The scope and the dates are the page's own: no period box, no way down the organization.</summary>
    public override bool UsesFilters => false;
    public override bool UsesPeriod => false;
    public override bool UsesTeam => false;
    /// <summary>The Manager box offers anyone with people reporting to them: the role opens every manager's organization.</summary>
    public override CopilotInsights.Data.LookupKind Lookup => CopilotInsights.Data.LookupKind.AnyManager;

    protected AdhocScope Scope { get; private set; } = new("", null, false, null, null, null, null);

    /// <summary>
    /// The list is of the viewer's own organization (everyone who reports to them, at any depth, in the directory as it
    /// stands today), and nothing about whose use is chosen on the page: no manager, no line of business, no group. The
    /// time is one of the report periods, or two dates of the viewer's own. The Leadership section's lists of a manager's
    /// own people, which run the same queries as the ad hoc reports.
    /// </summary>
    protected virtual bool OwnOrganization => false;

    /// <summary>The report period, for a page of the viewer's own organization (which follows it): its first and last day, both blank for all the data.</summary>
    protected virtual (DateTime? From, DateTime? To) Period => (null, null);

    /// <summary>Whose use the list is of, in the page's words: through a view shared with the viewer, the leader's organization.</summary>
    protected string Who => OwnOrganization ? (ViewingFor is { } g ? $"{g.Leader}'s organization" : "your organization") : "the scope";
    protected string Whose => OwnOrganization ? (ViewingFor is { } g ? $"{g.Leader}'s organization's" : "your organization's") : "the scope's";

    /// <summary>Whether the organization shown has anyone in it: set once the page's own organization is read (<see cref="ScopeAsync"/>).</summary>
    protected bool OrgHasPeople { get; private set; }

    /// <summary>Whether the viewer's own dates are in force, in place of the period (their own organization only).</summary>
    bool _ownDates;

    /// <summary>The page's own filters, as query keys, which its scope form carries and its links keep.</summary>
    protected virtual IReadOnlyList<string> OwnKeys => [];

    /// <summary>The page's own filter boxes, inside the scope form.</summary>
    protected virtual string OwnBoxes() => "";

    /// <summary>A link to this page with the scope and the page's own filters, and <paramref name="extra"/>.</summary>
    protected string Link(string? extra = null, params string[] drop)
    {
        var q = new List<string> { OwnOrganization ? OwnQuery(!drop.Contains("from")) + ForQuery : Scope.Query() };
        foreach (var k in OwnKeys.Where(k => !drop.Contains(k)))
            if (Request.Query[k].FirstOrDefault() is { Length: > 0 } v) q.Add(k + "=" + Uri.EscapeDataString(v));
        if (extra is not null) q.Add(extra);
        return Ctx.PathBase + Request.Path + "?" + string.Join("&", q);
    }

    /// <summary>The scope form, then the scope's people as #people (Upn, UserKey) in the SQL the page runs after it, and their parameters.</summary>
    protected async Task<(string Sql, Dapper.DynamicParameters Args, string Label)?> ScopeAsync()
    {
        if (OwnOrganization) return await OwnScopeAsync();
        Scope = AdhocScope.Parse(Request.Query);
        var lines = HttpContext.RequestServices.GetService<global::Governance.Web.Infrastructure.WorkbenchLines>();
        var lobs = lines is { On: true } ? await lines.NamesAsync() : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        /* The groups the nightly directory load records; a database without its tables (before the directory load ran) has none. */
        var tracking = lines is { On: true } ? await lines.TrackingGroupNamesAsync() : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var groups = await Db.QueryAsync<string>(@"
IF OBJECT_ID(N'audit.GroupMember', N'U') IS NULL OR OBJECT_ID(N'audit.ReportGroupMember', N'U') IS NULL SELECT CAST(NULL AS NVARCHAR(256)) WHERE 1 = 0;
ELSE EXEC (N'SELECT g FROM (SELECT DISTINCT GroupName AS g FROM audit.GroupMember UNION SELECT DISTINCT GroupName FROM audit.ReportGroupMember) AS x ORDER BY g;');");
        /* A line of business's tracking group is listed under its line, not again among the AD groups. */
        var others = groups.Where(g => !tracking.Contains(g)).ToList();
        /* The Microsoft groups for reporting the job server reads from Entra each night; none before it has run. */
        var microsoft = (await Db.QueryAsync<(string Id, string Name)>(@"
IF OBJECT_ID(N'audit.MicrosoftGroup', N'U') IS NULL SELECT CAST(NULL AS NVARCHAR(36)), CAST(NULL AS NVARCHAR(256)) WHERE 1 = 0;
ELSE EXEC (N'SELECT CAST(GroupId AS NVARCHAR(36)), GroupName FROM audit.MicrosoftGroup ORDER BY GroupName;');")).ToList();
        Panels.Add(new("Whose use", new HtmlString(Form(lobs, others, microsoft)),
            "A manager's organization is everyone who reports to them, at any depth, in the directory as it stands today. A group is a line of business (everyone in its tracking groups in Copilot Seat Management today) " +
            "or another AD group the nightly directory load records: the groups named in a grant in Admin › Access, and the Copilot license and Copilot Chat groups. " +
            "A Microsoft group is a Microsoft 365, Teams or Entra group listed in Seat groups as a Microsoft group for reporting, whose members the job server reads from Entra each night. Blank dates cover all the data; both days are included."));
        if (!Scope.Chosen) { Notice = "Choose whose use to show: a manager's organization or a group."; return null; }

        var (k0, k1) = Scope.Keys();
        var args = new Dapper.DynamicParameters(new { a0 = k0, a1 = k1, endKey = Ctx.EndKey });
        string fill, label;
        switch (Scope.Kind)
        {
            case AdhocScope.ByLob:
                if (lines is not { On: true } || !lobs.TryGetValue(Scope.Lob!, out var lobName)) { Notice = "That line of business is not in Copilot Seat Management."; return null; }
                var upns = await lines.MembersAsync(Scope.Lob!);
                args.Add("upns", System.Text.Json.JsonSerializer.Serialize(upns));
                fill = "INSERT INTO #people (Upn) SELECT DISTINCT LEFT(j.[value], 256) FROM OPENJSON(@upns) AS j WHERE j.[value] IS NOT NULL;";
                label = $"line of business {lobName} ({Scope.Lob})";
                break;
            case AdhocScope.ByGroup:
                args.Add("grp", Scope.Group);
                fill = @"INSERT INTO #people (Upn)
SELECT UserPrincipalName FROM audit.GroupMember WHERE GroupName = @grp
UNION SELECT UserPrincipalName FROM audit.ReportGroupMember WHERE GroupName = @grp;";
                label = $"AD group {Scope.Group}";
                break;
            case AdhocScope.ByMicrosoft:
                if (microsoft.FirstOrDefault(m => string.Equals(m.Id, Scope.Group, StringComparison.OrdinalIgnoreCase)) is not { Name: not null } mg) { Notice = "That Microsoft group is not among those read for reporting."; return null; }
                args.Add("mg", Guid.Parse(Scope.Group!));
                fill = "INSERT INTO #people (Upn) SELECT UserPrincipalName FROM audit.MicrosoftGroupMember WHERE GroupId = @mg;";
                label = $"Microsoft group {mg.Name}";
                break;
            default:
                var name = await Db.ScalarAsync<string?>("SELECT COALESCE(DisplayName, Upn) FROM dash.Person WHERE Upn = @m;", new { m = Scope.Manager });
                if (name is null) { Notice = $"{Scope.Manager} is not in the directory. Choose a manager from the names offered."; return null; }
                args.Add("mgr", Scope.Manager);
                args.Add("self", Scope.WithManager ? 1 : 0);
                fill = ManagerFill;
                label = $"{name}'s organization{(Scope.WithManager ? ", with them" : "")}";
                break;
        }
        return (PeopleSql(fill), args, label);
    }

    /// <summary>
    /// A manager's organization from the closure the refresh keeps: one seek on the manager, whatever its size. Planned
    /// for the manager asked for: a plan made for a team of fifty and reused for an organization of 210,000 sorted them
    /// in a sliver of memory and spilled to tempdb, up to four seconds where its own plan takes a fifth of one.
    /// </summary>
    const string ManagerFill = "INSERT INTO #people (Upn, UserKey) SELECT c.DescendantUpn, c.DescendantKey FROM dash.OrgClosure AS c WHERE c.AncestorUpn = @mgr AND (@self = 1 OR c.Depth > 0)\nOPTION (RECOMPILE);";

    /// <summary>Each person once, with their key in the data where they have one (the closure carries it; others by the sign-in's unique index).</summary>
    static string PeopleSql(string fill) => $@"
CREATE TABLE #people (Upn NVARCHAR(256) COLLATE DATABASE_DEFAULT NOT NULL PRIMARY KEY, UserKey INT NULL);
{fill}
UPDATE p SET UserKey = u.UserKey FROM #people AS p JOIN bi.DimUser AS u ON u.UserPrincipalName = p.Upn WHERE p.UserKey IS NULL;
CREATE INDEX IX_people_Key ON #people (UserKey);";

    /// <summary>
    /// The viewer's own organization as the scope: the people under them in the closure, and the time range, which is
    /// the report period chosen (the last 7 to 730 days, or all the data) unless they gave dates of their own. Nobody
    /// else's organization can be asked for: the manager is the viewer, never a value from the address, or the leader of
    /// a view shared with the viewer and checked on this request (<see cref="InsightsPage.OrgRoot"/>).
    /// </summary>
    async Task<(string Sql, Dapper.DynamicParameters Args, string Label)?> OwnScopeAsync()
    {
        if (OrgRoot is not { } me)
        {
            Notice = "Your account is not in the people directory yet, so the dashboard does not know who reports to you. An administrator can check it in Admin › Access.";
            return null;
        }
        if (await Db.ScalarAsync<int>("SELECT COUNT(*) FROM dash.OrgClosure WHERE AncestorUpn = @me AND Depth > 0;", new { me }) == 0)
        {
            Notice = ViewingFor is { } g
                ? $"Nobody reports to {g.Leader} in the directory as it stands today, so there is nobody to list."
                : "Nobody reports to you in the directory as it stands today, so there is nobody to list. This report is always of your own organization: everyone who reports to you, at any depth.";
            return null;
        }
        OrgHasPeople = true;
        DateTime? from = AdhocScope.Date(Request.Query["from"].FirstOrDefault()), to = AdhocScope.Date(Request.Query["to"].FirstOrDefault());
        _ownDates = from is not null || to is not null;
        Scope = new AdhocScope(AdhocScope.ByManager, me, false, null, null, _ownDates ? from : Period.From, _ownDates ? to : Period.To);
        var whose = ViewingFor is { } shared
            ? $"The list is of {shared.Leader}'s organization, shared with you: everyone who reports to them, at any depth, in the directory as it stands today. "
            : "The list is always of your own organization: everyone who reports to you, at any depth, in the directory as it stands today. ";
        var byEmail = ViewingFor is null
            ? "By email (Email me this report) the list covers the period, as it stands at each send; dates of your own are not kept."
            : "A view shared with you is for the pages only: it is not sent by email.";
        Panels.Add(new("Time range", new HtmlString(OwnForm()),
            whose +
            "Choose a period (the last 7, 14, 30, 90, 180, 365 or 730 days, or all the data), which ends on the latest day loaded; or give dates of your own, both days included, which are then used in place of the period, and the Period box shows " + OwnDatesChoice + ". " +
            byEmail));
        var (k0, k1) = Scope.Keys();
        return (PeopleSql(ManagerFill), new Dapper.DynamicParameters(new { a0 = k0, a1 = k1, endKey = Ctx.EndKey, mgr = me, self = 0 }), Who);
    }

    /// <summary>The query values a link of the page keeps for the viewer's own organization: the period, and their own dates where given.</summary>
    string OwnQuery(bool dates) => "d=" + Ctx.Choice.ToString(CultureInfo.InvariantCulture) +
        (dates && _ownDates && Scope.From is { } f ? "&from=" + f.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "") +
        (dates && _ownDates && Scope.To is { } t ? "&to=" + t.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "");

    /// <summary>
    /// The viewer's own dates as query values ("&amp;from=...&amp;to=..."), for a link to a page that follows them; empty
    /// while a period of days is in force; "&amp;dates=all" for All data, which the list reads to the latest record.
    /// </summary>
    protected string OwnDatesQuery => OwnQuery(true)[("d=" + Ctx.Choice.ToString(CultureInfo.InvariantCulture)).Length..] +
        (!_ownDates && Scope.From is null && Scope.To is null ? "&dates=" + Compliance.PersonModel.AllDates : "");

    /// <summary>The empty first choice of the Period box: the viewer's own dates, beside it, are in force.</summary>
    public const string OwnDatesChoice = "Your own dates";

    /// <summary>
    /// The time range and the page's own filters, for the viewer's own organization: no box says whose. A period or
    /// two dates of the viewer's own, one or the other: "or" between them, and the Period box shows its empty choice
    /// while the dates are in force. With script, choosing a period clears the dates and giving both dates empties the
    /// period (site.js, form[data-period-or]); without it the dates win when given, and an empty period is the default one.
    /// </summary>
    string OwnForm()
    {
        var periods = ReportContext.DayChoices.Select(d => (d.ToString(CultureInfo.InvariantCulture), ReportContext.ChoiceLabel(d))).Prepend(("", OwnDatesChoice));
        return $"<form class=\"admin\" method=\"get\" action=\"{E(Ctx.PathBase + Request.Path)}\" data-period-or>" +
            (ViewingFor is { } g ? Hidden(Delegation.Key, g.LeaderUpn) : "") +
            /* Every information icon beside its label's words, as the page's own boxes have theirs: the boxes then sit level. */
            Select("d", "Period", periods, _ownDates ? "" : Ctx.Choice.ToString(CultureInfo.InvariantCulture), tipBeside: true) +
            "<span class=\"or\">or</span>" +
            Input("from", "From", _ownDates ? Scope.From?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null, 10, "date", tipBeside: true) +
            Input("to", "To", _ownDates ? Scope.To?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null, 10, "date", tipBeside: true) +
            OwnBoxes() + "<button class=\"btn\" type=\"submit\">Show</button></form>" +
            (_ownDates
                ? $"<p class=\"sub\">Showing your own dates, {E(Scope.Dates)}, in place of the period. <a href=\"{E(Link(null, "from", "to"))}\">Clear the dates and use the period</a></p>"
                : $"<p class=\"sub\">Showing {E(Scope.Dates)}.</p>");
    }

    string Form(Dictionary<string, string> lobs, IReadOnlyList<string> groups, IReadOnlyList<(string Id, string Name)> microsoft)
    {
        var sb = new StringBuilder($"<form class=\"admin\" method=\"get\" action=\"{E(Ctx.PathBase + Request.Path)}\">");
        string Opt(string v, string text, string? cur) => $"<option value=\"{E(v)}\"{(string.Equals(v, cur, StringComparison.OrdinalIgnoreCase) ? " selected" : "")}>{E(text)}</option>";
        var byGroup = Scope.Kind is AdhocScope.ByLob or AdhocScope.ByGroup or AdhocScope.ByMicrosoft;
        var any = lobs.Count + groups.Count + microsoft.Count > 0;
        /* Every box's information icon beside its label's words, none under its box: the boxes then all sit level with the button. */
        sb.Append($"<label>{Beside("Whose use", "A manager's organization: everyone who reports to them, at any depth, in today's directory. A line of business or group: everyone in it today.")}<select name=\"scope\">")
          .Append(Opt(AdhocScope.ByManager, "A manager's organization", byGroup ? null : AdhocScope.ByManager))
          .Append(any ? Opt(AdhocScope.ByGroup, "A line of business or group", byGroup ? AdhocScope.ByGroup : null) : "")
          .Append("</select></label>");
        sb.Append(PersonBox("manager", "Manager", Scope.Manager, tip: "Everyone who reports to them, at any depth, in today's directory."));
        sb.Append($"<label class=\"check\"><input type=\"checkbox\" name=\"self\" value=\"1\"{(Scope.WithManager ? " checked" : "")}/> {Beside("Include the manager", "Counts the manager's own use with their people's. Not ticked: only the people who report to them.")}</label>");
        /* Lines of business first, by name, then the AD groups that track no line, then the Microsoft groups, each under its own heading. */
        if (any)
        {
            sb.Append($"<label>{Beside("Line of business or group", "A line of business, an AD group, or a Microsoft group listed in Seat groups as a Microsoft group for reporting. Used when Whose use is a line of business or group.")}<select name=\"group\"><option value=\"\">Choose one</option>");
            if (lobs.Count > 0)
                sb.Append("<optgroup label=\"Lines of business\">")
                  .Append(string.Concat(lobs.OrderBy(l => l.Value, StringComparer.OrdinalIgnoreCase).Select(l => Opt("lob:" + l.Key, l.Value, Scope.GroupValue))))
                  .Append("</optgroup>");
            if (groups.Count > 0)
                sb.Append("<optgroup label=\"AD groups\">")
                  .Append(string.Concat(groups.OrderBy(g => g, StringComparer.OrdinalIgnoreCase).Select(g => Opt("ad:" + g, g, Scope.GroupValue))))
                  .Append("</optgroup>");
            if (microsoft.Count > 0)
                sb.Append("<optgroup label=\"Microsoft groups\">")
                  .Append(string.Concat(microsoft.Select(m => Opt("m365:" + m.Id, m.Name, Scope.GroupValue))))
                  .Append("</optgroup>");
            sb.Append("</select></label>");
        }
        sb.Append($"<label>{Beside("From", "The first day counted. Empty: from the first day loaded.")}<input type=\"date\" name=\"from\" value=\"{Scope.From:yyyy-MM-dd}\"/></label>");
        sb.Append($"<label>{Beside("To", "The last day counted, included. Empty: up to the latest day loaded.")}<input type=\"date\" name=\"to\" value=\"{Scope.To:yyyy-MM-dd}\"/></label>");
        sb.Append(OwnBoxes());
        sb.Append("<button class=\"btn\" type=\"submit\">Show</button></form>");
        return sb.ToString();
    }

    /// <summary>A choice with its information icon beside the label's words, as every box of this form has it.</summary>
    protected string Sel(string name, string label, string? cur, params (string Value, string Text)[] options) =>
        $"<label>{LabelWithTip(name, label)}<select name=\"{E(name)}\">" +
        string.Concat(options.Select(o => $"<option value=\"{E(o.Value)}\"{(o.Value == (cur ?? options[0].Value) ? " selected" : "")}>{E(o.Text)}</option>")) + "</select></label>";

    protected static DateTime? Day(int? key) => key is int k and > 0 ? ReportContext.Day(k) : null;
}
