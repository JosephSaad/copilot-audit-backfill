using System.Net;
using CopilotInsights.Charts;
using CopilotInsights.Data;
using CopilotInsights.Infrastructure;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc;

namespace CopilotInsights.Pages.Security
{
    /// <summary>Guests and external users in Copilot's records: who from outside is using it, and on what.</summary>
    public sealed class GuestsModel(PageServices s) : InsightsPage(s)
    {
        public override string Title => "Guests and external users";
        public override string Persona => "Security";
        public override string Intro => "Copilot use by guests: accounts from other organizations, known by an #EXT# sign-in or a user type of Guest in Entra. How much they use it, from which home organizations, and with which flags (jailbreak attempts, prompt injections, blocked files). Home organizations with fewer guests than the minimum group size are combined, and the list of named guests is shown, only to the Security role.";

        sealed class Row
        {
            public string Domain { get; set; } = "";
            public int People { get; set; }
            public int Active { get; set; }
            public long Interactions { get; set; }
            public long Flags { get; set; }
            public long Labeled { get; set; }
            public int Licensed { get; set; }
            public int Confirmed { get; set; }
        }

        /// <summary>A guest's home domain: user_fabrikam.com#EXT#@contoso.onmicrosoft.com is fabrikam.com.</summary>
        internal const string Domain = @"CASE WHEN du.UserPrincipalName NOT LIKE N'%#EXT#%'
          THEN SUBSTRING(du.UserPrincipalName, CHARINDEX(N'@', du.UserPrincipalName) + 1, 256)
     WHEN CHARINDEX(N'_', LEFT(du.UserPrincipalName, CHARINDEX(N'#EXT#', du.UserPrincipalName) - 1)) = 0
          THEN LEFT(du.UserPrincipalName, CHARINDEX(N'#EXT#', du.UserPrincipalName) - 1)
     ELSE RIGHT(LEFT(du.UserPrincipalName, CHARINDEX(N'#EXT#', du.UserPrincipalName) - 1),
                CHARINDEX(N'_', REVERSE(LEFT(du.UserPrincipalName, CHARINDEX(N'#EXT#', du.UserPrincipalName) - 1))) - 1) END";

        protected override async Task BuildAsync()
        {
            var userType = await Db.ScalarAsync<int>("SELECT CASE WHEN COL_LENGTH(N'audit.CopilotLicense', N'UserType') IS NULL THEN 0 ELSE 1 END") == 1;
            var guest = userType
                ? "(du.UserPrincipalName LIKE N'%#EXT#%' OR EXISTS (SELECT 1 FROM audit.CopilotLicense AS cl WHERE cl.UserPrincipalName = du.UserPrincipalName AND cl.UserType = N'Guest'))"
                : "du.UserPrincipalName LIKE N'%#EXT#%'";
            /* A licensed guest an administrator confirmed as a person is no breach on Copilot on non-human accounts;
               the count says how many, so the two pages agree. */
            var exceptions = await Db.ScalarAsync<int>("SELECT CASE WHEN OBJECT_ID(N'dash.NonHumanException', N'U') IS NULL THEN 0 ELSE 1 END") == 1;
            var ok = exceptions ? "CASE WHEN EXISTS (SELECT 1 FROM dash.NonHumanException AS ex WHERE ex.Upn = du.UserPrincipalName) THEN 1 ELSE 0 END" : "0";
            var rows = await Db.QueryAsync<Row>($@"
WITH g AS (SELECT du.UserKey, {Domain} AS Domain, {ok} AS Ok, CASE WHEN du.AccountEnabled = 1 THEN 1 ELSE 0 END AS En
           FROM bi.DimUser AS du {Ctx.Scope("du.UserKey")} WHERE {guest}),
a AS (SELECT pp.UserKey, pp.Interactions AS I, pp.Jailbreak + pp.PromptInjection + pp.BlockedResource AS F, pp.LabeledContent AS L
      FROM {Ctx.PerPerson()} AS pp JOIN g ON g.UserKey = pp.UserKey)   -- each guest's sums over the period, from the totals the refresh keeps
/* Guests are counted only with the account enabled today (3.1.3); their interactions and signals are everyone's. */
SELECT g.Domain, COUNT(CASE WHEN g.En = 1 THEN 1 END) AS People, COUNT(CASE WHEN a.I > 0 AND g.En = 1 THEN 1 END) AS Active, ISNULL(SUM(CAST(a.I AS BIGINT)), 0) AS Interactions,
       ISNULL(SUM(CAST(a.F AS BIGINT)), 0) AS Flags, ISNULL(SUM(CAST(a.L AS BIGINT)), 0) AS Labeled, COUNT(ld.UserKey) AS Licensed,
       COUNT(CASE WHEN ld.UserKey IS NOT NULL AND g.Ok = 1 THEN 1 END) AS Confirmed
FROM g LEFT JOIN a ON a.UserKey = g.UserKey
LEFT JOIN bi.FactLicensedDay AS ld ON ld.UserKey = g.UserKey AND ld.DateKey = @k1 AND g.En = 1   -- licensed guests: enabled ones, as Copilot on non-human accounts counts them
GROUP BY g.Domain;", Ctx.Args());
            Kpis.Add(new("Guests in Copilot's records", Num(rows.Sum(r => r.People)), "enabled today", Metric: "guests-in-records"));
            Kpis.Add(new("Used Copilot in the period", Num(rows.Sum(r => r.Active)), $"enabled guests; {rows.Sum(r => r.Interactions):#,0} interactions by all guests", Term: "active-user", Metric: "guests-used-copilot"));
            var licensed = rows.Sum(r => r.Licensed);
            var confirmed = rows.Sum(r => r.Confirmed);
            Kpis.Add(new("Holding a Copilot license", Num(licensed),
                confirmed == 0 ? "enabled guest accounts holding one of your organization's licenses" : $"enabled guest accounts holding one of your organization's licenses; {confirmed:#,0} confirmed as a person by an administrator",
                licensed > confirmed ? "warn" : null, Href: licensed > 0 ? Open(Nav.NonHuman, "why=guest") : null, Term: "licensed", Metric: "guests-holding-license"));
            Kpis.Add(new("Security flags", Num(rows.Sum(r => r.Flags)), "by all guests; an interaction can carry more than one", rows.Sum(r => r.Flags) > 0 ? "crit" : null, Metric: "guests-flagged"));
            if (rows.Count == 0) { Notice = $"No guest accounts are in Copilot's records for {Here}."; return; }

            var named = Viewer.Has(Roles.Security) && !PrivacyMode;
            var shown = named ? rows : SmallGroups.Fold(rows, r => r.People,
                small => new Row { Domain = $"{small.Count} smaller home organizations", People = small.Sum(r => r.People), Active = small.Sum(r => r.Active), Interactions = small.Sum(r => r.Interactions), Flags = small.Sum(r => r.Flags), Labeled = small.Sum(r => r.Labeled), Licensed = small.Sum(r => r.Licensed) },
                Ctx.MinGroupSize, out _);
            var t = new Table { Headers = ["Home organization", "Guests", "Used Copilot", "Interactions", "Licensed here", "Security flags", "Labeled content"], Numeric = new HashSet<int> { 1, 2, 3, 4, 5, 6 }, Terms = new Dictionary<string, string> { ["Licensed here"] = "licensed" } };
            foreach (var r in shown.OrderByDescending(r => r.Interactions)) t.Rows.Add([r.Domain, r.People, r.Active, r.Interactions, r.Licensed, r.Flags, r.Labeled]);
            Panels.Add(new("By home organization", t.Render(), "Home organization: from the guest's sign-in name. Guests, Used Copilot and Licensed here count accounts enabled today; Interactions, Security flags and Labeled content include every guest's use, disabled or removed ones too. Labeled content: interactions that read content with a sensitivity label.", Term: "guest"));

            if (!named) return;
            var pg = new Paging(Request, new Dictionary<string, string>
            {
                ["most"] = "I DESC", ["name"] = "du.DisplayName", ["upn"] = "du.UserPrincipalName", ["org"] = Domain + ", du.DisplayName, du.UserPrincipalName",
                ["signals"] = "a.F DESC, a.I DESC, du.UserPrincipalName", ["recent"] = "a.LastKey DESC, du.UserPrincipalName",
                ["since"] = SinceOrder("du.LicensedSinceUtc", "du.DisplayName, du.UserPrincipalName"),
            }, "most");
            var people = await Db.QueryAsync<(string Upn, string? Name, string Domain, DateTime? Since, long I, long F, DateTime? Last, int Total)>($@"
WITH a AS (SELECT pp.UserKey, CAST(pp.Interactions AS BIGINT) AS I, CAST(pp.Jailbreak AS BIGINT) + pp.PromptInjection + pp.BlockedResource AS F, pp.LastActiveKey AS LastKey
           FROM {Ctx.PerPerson()} AS pp)
SELECT du.UserPrincipalName, du.DisplayName, {Domain}, du.LicensedSinceUtc, a.I, a.F, dl.[Date], COUNT(*) OVER ()
FROM bi.DimUser AS du {Ctx.Scope("du.UserKey")} JOIN a ON a.UserKey = du.UserKey AND a.I > 0
LEFT JOIN bi.DimDate AS dl ON dl.DateKey = a.LastKey
WHERE {guest} AND (@q IS NULL OR du.DisplayName LIKE @q OR du.UserPrincipalName LIKE @q)
{pg.OrderAndPage()};", Ctx.Args(new { q = pg.Like }));
            pg.Total = people.FirstOrDefault().Total;
            var pt = new Table
            {
                Tips = SinceTips, Headers = ["Name", "Sign-in", "Home organization", "Licensed since", "Interactions", "Security flags", "Last used"], Numeric = new HashSet<int> { 4, 5 },
                Server = new(pg, Request, ["name", "upn", "org", "since", "most", "signals", "recent"], new HashSet<int> { 4, 5, 6 }),
            };
            foreach (var r in people) pt.Rows.Add([PersonCell(r.Name, r.Upn), r.Upn, r.Domain, r.Since?.Date, r.I, r.F, r.Last]);
            CsvTable = pt;
            Panels.Add(new("Guests using Copilot", new HtmlString(pg.Controls(Request, new Dictionary<string, string> { ["most"] = "Most use", ["name"] = "Name" }, Paging.PeopleHint).Value + pt.Render().Value),
                "Every guest with an interaction in the period, accounts since disabled or removed included. Shown to the Security role only.", "full", CsvUrl(), Term: "guest"));
        }
    }
}

namespace CopilotInsights.Pages.Compliance
{
    /// <summary>
    /// Everything recorded about one person's Copilot use, for a data-subject access request or an
    /// investigation: their directory and license record, and each interaction, downloadable. Needs
    /// the Compliance role; works in privacy mode (it is a request about one named person); every
    /// look and download is in the audit log with the person it was about (the sign-in is in the address each
    /// View and Export row keeps). Leadership's Person details is built on it (<see cref="ComplianceItems"/> and the
    /// hooks below), for a manager's own people.
    /// </summary>
    public class PersonModel(PageServices s) : InsightsPage(s)
    {
        public override string Title => "Person record";
        public override string Persona => "Compliance";
        /* Listed under Compliance and Ad hoc reporting: either role opens it. */
        public override string? RequiredRole => Viewer?.Has(Roles.AdhocReporting) == true && !Viewer.Has(Roles.Compliance) ? Roles.AdhocReporting : Roles.Compliance;
        public override bool AllowedInPrivacyMode => true;
        /* The box offers people with Copilot records, in the part of the organization the viewer may see. */
        public override CopilotInsights.Data.LookupKind Lookup => CopilotInsights.Data.LookupKind.People;
        /// <summary>The scope here only decides who can be looked up; the team box would drop the person chosen.</summary>
        public override bool UsesTeam => false;
        public override string Intro => "Everything recorded about one person's Copilot use, for a data-subject access request or an investigation. Each look and download is in the audit log, with whose record it was. Copilot's audit records hold no prompt or response text: for the content itself, use Purview eDiscovery with the record ids below.";

        /// <summary>
        /// The items for the Compliance and Ad hoc reporting roles: the card of flagged interactions, and
        /// the columns Flags, Touched labeled content, Resources read and Record id, with their sorts.
        /// </summary>
        protected virtual bool ComplianceItems => true;

        /// <summary>The panel that chooses whose record, or null for a page that takes the person only from its link.</summary>
        protected virtual Panel? WhoseRecord(string? upn)
        {
            var form = $"<form class=\"admin\" method=\"get\" action=\"{E(Request.Path)}\"><input type=\"hidden\" name=\"d\" value=\"{Ctx.Choice}\"/>" +
                       PersonBox("upn", "Person", upn, 36, "Type three letters of the person's first or last name or email address and choose them from the names offered, or type their sign-in (name@domain). Only people with Copilot records, in the part of the organization you may see, are offered.") +
                       "<button class=\"btn\" type=\"submit\">Look up</button></form>";
            return new("Whose record", new HtmlString(form), "Names are offered from three letters on, by first or last name or email address. The period at the top of the page sets how far back the interactions go; choose All data for everything the dashboard holds.", "half");
        }

        /// <summary>
        /// The person's row in bi.DimUser AS du, the FROM and WHERE of it with @upn, and their parameters: anyone with
        /// Copilot records in the part of the organization the viewer may see. Null when nobody can be shown.
        /// </summary>
        protected virtual (string FromWhere, object Args)? WhoQuery(string upn) =>
            ($"FROM bi.DimUser AS du {Ctx.Scope("du.UserKey")} WHERE du.UserPrincipalName = @upn", new { upn });

        /// <summary>
        /// Dates of the viewer's own, both included, in place of the period: for a page opened from a list that was
        /// shown with them (Ad hoc reporting's User usage, My people's usage), whose link carries them as from and to,
        /// so the person's figures cover the same days as their row. One of them is enough; neither, the period. A list
        /// shown with no dates at all counted every record there is, today's too: its link says dates=all, and the record
        /// reads every day, as the list did (the period's All data ends on the last complete day).
        /// </summary>
        protected (DateTime? From, DateTime? To)? OwnDates =>
            (Adhoc.AdhocScope.Date(Request.Query["from"].FirstOrDefault()), Adhoc.AdhocScope.Date(Request.Query["to"].FirstOrDefault())) is var (f, t)
            && (f is not null || t is not null || Request.Query["dates"].FirstOrDefault() == AllDates) ? (f, t) : null;

        /// <summary>The value of dates in a link from a list shown with no dates: every record, today's included.</summary>
        public const string AllDates = "all";

        /// <summary>What is said when the person is not found by <see cref="WhoQuery"/>.</summary>
        protected virtual Task<string> NotFoundAsync(string upn) =>
            Task.FromResult($"No Copilot records for {upn} among the people you can see. Check the sign-in; someone outside your part of the organization is not shown.");

        sealed class Who
        {
            public int UserKey { get; set; }
            public string UserPrincipalName { get; set; } = "";
            public string? DisplayName { get; set; }
            public string? Department { get; set; }
            public string? JobTitle { get; set; }
            public string? ManagerName { get; set; }
            public string? ManagerUpn { get; set; }
            public string? CompanyName { get; set; }
            public string? Country { get; set; }
            public string? DirectoryStatus { get; set; }
            public bool? AccountEnabled { get; set; }
            public DateTime? LicensedSinceUtc { get; set; }
            public string? CopilotLicenseToday { get; set; }
            public DateTime FirstSeenUtc { get; set; }
        }

        sealed class Rec
        {
            public DateTime CreatedUtc { get; set; }
            public string App { get; set; } = "";
            public string? Agent { get; set; }
            public int? AppKey { get; set; }
            public int? AgentKey { get; set; }
            public bool UsedWebSearch { get; set; }
            public bool JailbreakDetected { get; set; }
            public bool PromptInjectionDetected { get; set; }
            public bool HasBlockedResource { get; set; }
            public bool HasSensitivityLabel { get; set; }
            public int AccessedResourceCount { get; set; }
            public string RecordId { get; set; } = "";
            public int TotalRows { get; set; }
        }

        /// <summary>
        /// The person's rows in the directory's history, newest first: each stretch of days over which the directory
        /// held them the same way. Asked only for a person the page has already found among those the viewer may see
        /// (<see cref="WhoQuery"/>), so it opens no one the record itself does not. History shown as history: no
        /// figure on the page is worked out from it. Null where the history is not kept, or holds nothing of them.
        /// </summary>
        async Task<Panel?> DirectoryHistoryAsync(string upn)
        {
            if (await Db.ScalarAsync<int>("SELECT CASE WHEN OBJECT_ID(N'dash.PersonHistory', N'U') IS NULL OR OBJECT_ID(N'dash.DirectoryDay', N'U') IS NULL THEN 0 ELSE 1 END;") != 1) return null;
            var began = (await Db.QueryAsync<DateTime?>("SELECT MIN([Day]) FROM dash.DirectoryDay;")).FirstOrDefault();
            if (began is not { } first) return null;
            var kept = await Db.QueryAsync<(DateTime From, DateTime? Until, bool In, bool? Enabled, string? Manager, string? Department, string? JobTitle)>(@"
SELECT h.ValidFrom, h.ValidTo, h.InDirectory, h.AccountEnabled, h.ManagerUpn, h.Department, h.JobTitle
FROM dash.PersonHistory AS h WHERE h.Upn = @upn ORDER BY h.ValidFrom DESC;", new { upn });
            var note = $"History begins on {first:d MMM yyyy}, the first day the dashboard kept the directory; nothing before it can be read back.";
            if (kept.Count == 0)
                return new("Directory history", new HtmlString($"<p class=\"muted\">The directory's history holds no row for this person. {E(note)}</p>"), null, "full");
            var names = await NamesAsync(kept.Select(r => r.Manager));
            var t = new Table { Headers = ["From", "Until", "In the directory", "Account enabled", "Manager", "Department", "Job title"], Sortable = false };
            foreach (var r in kept)
                t.Rows.Add([r.From, r.Until is { } until ? until : "Still so", r.In ? "Yes" : "No", r.Enabled is null ? null : r.Enabled.Value ? "Yes" : "No", Named(names, r.Manager), r.Department, r.JobTitle]);
            return new("Directory history", new HtmlString($"<p class=\"sub\">{E(note)}</p>" + t.Render().Value),
                "Each row is a stretch of days over which the directory held this person the same way, newest first. From: the first day the nightly comparison saw them so. " +
                "Until: the day the next row starts; Still so for the row that holds today. In the directory: No from the day they were no longer in it, with the values last seen. " +
                "A change first seen after days that were not compared happened somewhere in them. The figures on this page are not worked out from these rows. " + note, "full");
        }

        /// <summary>A sign-in as the person's name, opening their record, where the directory has them; else the sign-in as it is.</summary>
        object? Named(Func<string?, string?> names, string? signIn) =>
            string.IsNullOrWhiteSpace(signIn) ? signIn
            : names(signIn) is { } name && !string.Equals(name, signIn.Trim(), StringComparison.OrdinalIgnoreCase) ? PersonCell(name, signIn.Trim()) : signIn;

        protected override async Task BuildAsync()
        {
            var upn = Request.Query["upn"].FirstOrDefault()?.Trim();
            if (WhoseRecord(upn) is { } whose) Panels.Add(whose);
            if (string.IsNullOrEmpty(upn)) return;

            var query = WhoQuery(upn);
            var who = query is not { } q ? null : (await Db.QueryAsync<Who>($@"
SELECT du.UserKey, du.UserPrincipalName, du.DisplayName, du.Department, du.JobTitle, du.ManagerName, du.ManagerUpn, du.CompanyName, du.Country, du.DirectoryStatus,
       du.AccountEnabled, du.LicensedSinceUtc, du.CopilotLicenseToday, du.FirstSeenUtc
{q.FromWhere};", Ctx.Args(q.Args))).FirstOrDefault();
            if (who is null) { Notice = await NotFoundAsync(upn); return; }

            /* Who the person is, first: the record's few facts a reader looks for, then their use (the figures above, the
               chart and the interactions), and the whole directory and license record folded at the foot. */
            var lastUsed = (await Db.QueryAsync<DateTime?>(Ctx.Rollups
                ? "SELECT dl.[Date] FROM dash.UserActivity AS ua JOIN bi.DimDate AS dl ON dl.DateKey = ua.LastActiveKey WHERE ua.UserKey = @key;"   // the last day of use, as the refresh keeps it
                : "SELECT MAX(dl.[Date]) FROM dash.UserDay AS ud JOIN bi.DimDate AS dl ON dl.DateKey = ud.DateKey WHERE ud.UserKey = @key AND ud.Interactions > 0;",
                new { key = who.UserKey })).FirstOrDefault();
            Panels.Add(new("Summary", Summary(who, lastUsed),
                "Who the person is, from the directory as the nightly load last read it, with their Copilot license and the last day they used Copilot. " +
                "Every field the directory and the license tool hold of them, and the directory's history, are in Directory and license at the foot of the page.",
                Panels.Count == 0 ? "full" : "half") { Id = "summary" });

            var d = new Table { Headers = ["Field", "Value"], Sortable = false };
            d.Rows.Add(["Name", who.DisplayName]); d.Rows.Add(["Sign-in", who.UserPrincipalName]); d.Rows.Add(["Department", who.Department]);
            d.Rows.Add(["Job title", who.JobTitle]); d.Rows.Add(["Manager", who.ManagerName is null ? null : PersonCell(who.ManagerName, who.ManagerUpn)]); d.Rows.Add(["Company", who.CompanyName]); d.Rows.Add(["Country", who.Country]);
            d.Rows.Add(["In the directory", who.DirectoryStatus]); d.Rows.Add(["Account enabled", who.AccountEnabled is null ? null : who.AccountEnabled.Value ? "Yes" : "No"]);
            d.Rows.Add(["Copilot license today", who.CopilotLicenseToday == "Unknown" ? "Not known" : who.CopilotLicenseToday]);
            d.Rows.Add(["Licensed since", CopilotInsights.Data.LicensedSince.Cell(who.CopilotLicenseToday, who.LicensedSinceUtc)]); d.Rows.Add(["First seen in Copilot's records", who.FirstSeenUtc]);
            var lic = (await Db.QueryAsync<(string? Sku, string? Status, DateTime? Updated)>(
                "SELECT SkuPartNumber, CapabilityStatus, UpdatedUtc FROM audit.CopilotLicense WHERE UserPrincipalName = @upn;", new { upn })).FirstOrDefault();
            if (lic.Updated is not null) { d.Rows.Add(["License (license tool)", $"{lic.Sku} {lic.Status}".Trim()]); d.Rows.Add(["License read", lic.Updated]); }
            /* Drawn last, folded: a reader came for the person's use, and the record is there for whoever needs it. */
            var record = d.Render();
            var history = await DirectoryHistoryAsync(who.UserPrincipalName);

            /* The days covered: the period, or dates of the viewer's own where the page takes them, read as the list
               that gave them reads them: a blank date is open and a To before the From is the From, so every record
               the person's row counted is counted and listed here. The trend needs a first and a last day of its own:
               the From, or the person's first day of use in the dates where there is no From or the dates run for
               more than two years; and the To, or the last day with records where there is no To or it is later. */
            (DateTime Start, DateTime End)? own = null;
            string? covered = null;
            var ownKeys = (From: 0, To: 0);
            if (OwnDates is { } od)
            {
                var asked = new Adhoc.AdhocScope("", null, false, null, null, od.From, od.To);
                ownKeys = asked.Keys();
                covered = asked.Dates;
                var last = (Ctx.LastRecord ?? Ctx.End).Date;
                var to = od.To is { } ownTo && od.From is { } before && ownTo < before ? before : od.To;
                var end = to is { } given && given < last ? given : last;
                var start = od.From ?? end;
                if (end < start) end = start;
                if (od.From is null || (end - start).Days > 730)
                    start = (await Db.QueryAsync<DateTime?>(@"
SELECT MIN(dd.[Date]) FROM dash.UserDay AS ud JOIN bi.DimDate AS dd ON dd.DateKey = ud.DateKey
WHERE ud.UserKey = @key AND ud.DateKey BETWEEN @k0 AND @k1;", new { key = who.UserKey, k0 = ownKeys.From, k1 = ownKeys.To })).FirstOrDefault() is { } firstUse && firstUse <= end ? firstUse : end;
                own = (start, end);
            }
            var days = own is { } ownSpan ? (ownSpan.End - ownSpan.Start).Days + 1 : Ctx.Days;
            var daily = own is null ? Ctx.Daily : days <= 30;
            var bucketSql = daily ? "dd.[Date]" : "dd.WeekEnding";
            Dapper.DynamicParameters Keys()
            {
                var p = Ctx.Args(new { key = who.UserKey });
                if (own is not null) { p.Add("k0", ownKeys.From); p.Add("k1", ownKeys.To); }
                return p;
            }

            /* The client asked to see one person's use over time, over 7, 14, 30, 90 days and more: by day up to 30 days,
               by week beyond, as every trend. The links are the period above, kept with the person. */
            var trend = await Db.QueryAsync<(DateTime Bucket, long Interactions, long Sessions, int Days)>($@"
SELECT {bucketSql}, SUM(CAST(ud.Interactions AS BIGINT)), SUM(CAST(ud.Sessions AS BIGINT)), COUNT(CASE WHEN ud.Interactions > 0 THEN 1 END)
FROM dash.UserDay AS ud JOIN bi.DimDate AS dd ON dd.DateKey = ud.DateKey
WHERE ud.UserKey = @key AND ud.DateKey BETWEEN @k0 AND @k1
GROUP BY {bucketSql};", Keys());
            var buckets = own is { } ownRange ? ReportContext.Buckets(ownRange.Start, ownRange.End, days, Ctx.DrawnTo) : Buckets();
            IReadOnlyList<string> axis = Labels();
            if (own is not null)
            {
                var ownAxis = new Axis(buckets.Select(b => b.Label));
                for (var at = 0; at < buckets.Count; at++)
                    if (buckets[at].Partial) ownAxis.Partial.Add(at);
                axis = ownAxis;
            }
            long At(DateTime b, Func<(DateTime Bucket, long Interactions, long Sessions, int Days), long> f) => trend.Where(x => x.Bucket == b).Sum(f);
            var windows = string.Join(" · ", ReportContext.DayChoices.Select(n =>
                $"<a href=\"{E(Ctx.Url(Request.Path, days: n, extra: "upn=" + Uri.EscapeDataString(who.UserPrincipalName) + ForQuery))}\"{(n == Ctx.Choice && own is null ? " class=\"on\"" : "")}>{E(ReportContext.ChoiceLabel(n))}</a>"));
            var ownNote = covered is null ? "" : OwnDates is (null, null)
                ? "<p class=\"sub\">Showing all the data, every record to the latest loaded, as the list you came from did. Choose a period to leave it.</p>"
                : $"<p class=\"sub\">Showing your own dates, {E(covered)}, in place of the period, as the list you came from did. Choose a period to leave them.</p>";
            var activeDays = trend.Sum(x => x.Days);
            Kpis.Add(new("Days active", Num(activeDays), covered is null ? $"of {Ctx.Days:#,0} in the period" : OwnDates is (null, null) ? $"of {days:#,0} from their first use to the latest record" : $"of {days:#,0} in your dates, {covered}", Metric: "person-days-active"));
            Kpis.Add(new("Interactions per active day", activeDays > 0 ? $"{trend.Sum(x => x.Interactions) / (double)activeDays:#,0.0}" : "—", $"over {activeDays:#,0} active days", Term: "interaction", Metric: "person-interactions-per-active-day"));
            Panels.Add(new("Use over time",
                new HtmlString(ownNote + $"<p class=\"sub\">Show: {windows}</p>" + Sized(Chart.Columns(axis, [
                    new Series("Interactions", buckets.Select(b => (double?)At(b.Key, x => x.Interactions)).ToList(), 1),
                    new Series("Sessions", buckets.Select(b => (double?)At(b.Key, x => x.Sessions)).ToList(), 3),
                ], Fmt.Count, $"{who.DisplayName ?? who.UserPrincipalName}: interactions and sessions", stacked: false))),
                $"Interactions and sessions for this person, in every app and agent. " +
                (own is null ? TrendNote : daily ? "Each point is a day; the two newest days of records are not drawn."
                    : "Each point is a whole Saturday-to-Friday week, labeled by its Friday; a week the dates cover only in part is not drawn."), "full"));

            var sorts = new Dictionary<string, string>
            {
                ["new"] = "f.CreatedUtc DESC, f.RecordId", ["old"] = "f.CreatedUtc, f.RecordId", ["app"] = "a.App, f.CreatedUtc DESC, f.RecordId",
                ["agent"] = "CASE WHEN ag.AgentSource = N'(no agent)' THEN NULL ELSE ag.AgentName END, f.CreatedUtc DESC, f.RecordId",
                ["web"] = "f.UsedWebSearch DESC, f.CreatedUtc DESC, f.RecordId",
            };
            if (ComplianceItems)
            {
                sorts["signals"] = "CAST(f.JailbreakDetected AS INT) + CAST(f.PromptInjectionDetected AS INT) + CAST(f.HasBlockedResource AS INT) DESC, f.CreatedUtc DESC, f.RecordId";
                sorts["labeled"] = "f.HasSensitivityLabel DESC, f.CreatedUtc DESC, f.RecordId";
                sorts["resources"] = "f.AccessedResourceCount DESC, f.CreatedUtc DESC, f.RecordId";
                sorts["record"] = "f.RecordId";
            }
            var pg = new Paging(Request, sorts, "new");
            const string RecFrom = @"
SELECT f.CreatedUtc, COALESCE(vn.Name, a.App) AS App, CASE WHEN ag.AgentSource = N'(no agent)' THEN NULL ELSE ag.AgentName END AS Agent,
       f.AppKey, CASE WHEN ag.AgentSource = N'(no agent)' THEN NULL ELSE f.AgentKey END AS AgentKey, f.UsedWebSearch, f.JailbreakDetected, f.PromptInjectionDetected,
       f.HasBlockedResource, f.HasSensitivityLabel, f.AccessedResourceCount, f.RecordId, COUNT(*) OVER () AS TotalRows
FROM bi.FactInteraction AS f
JOIN bi.DimApp AS a ON a.AppKey = f.AppKey
LEFT JOIN dash.ValueName AS vn ON vn.ColumnId = 2 AND vn.Value = a.App   -- 2.7.1: the app's name
JOIN dash.Agent AS ag ON ag.AgentKey = f.AgentKey
WHERE f.UserKey = @key AND f.DateKey BETWEEN @k0 AND @k1";
            var recs = await PageInTimeOrderAsync(RecFrom, pg, Keys);
            if (recs is null)
            {
                recs = await Db.QueryAsync<Rec>($"{RecFrom}\n{pg.OrderAndPage()};", Keys(), timeout: 300);
                pg.Total = recs.FirstOrDefault()?.TotalRows ?? 0;
            }
            Kpis.Add(new(covered is null ? "Interactions in the period" : "Interactions in your dates", Num(pg.Total), "by this person", Term: "interaction", Metric: "person-interactions"));
            if (ComplianceItems)
                Kpis.Add(new("Flagged interactions", Num(recs.Count(r => r.JailbreakDetected || r.PromptInjectionDetected || r.HasBlockedResource)), pg.ForExport || pg.Total <= Paging.PageSize ? null : "on this page", Metric: "person-flagged-interactions"));
            var t = ComplianceItems
                ? new Table
                {
                    Zone = Zone, Headers = ["When (UTC)", "App", "Agent", "Web search", "Flags", "Touched labeled content", "Resources read", "Record id"],
                    Terms = new Dictionary<string, string> { ["Touched labeled content"] = "sensitivity-label" },
                    Numeric = new HashSet<int> { 6 }, EmptyText = "No interactions in the period.",
                    Server = new(pg, Request, ["new", "app", "agent", "web", "signals", "labeled", "resources", "record"], new HashSet<int> { 0, 3, 4, 5, 6 }),
                }
                : new Table
                {
                    Zone = Zone, Headers = ["When (UTC)", "App", "Agent", "Web search"], EmptyText = "No interactions in the period.",
                    Server = new(pg, Request, ["new", "app", "agent", "web"], new HashSet<int> { 0, 3 }),
                };
            foreach (var r in recs)
            {
                var flags = string.Join(", ", new[] { r.JailbreakDetected ? "Jailbreak" : null, r.PromptInjectionDetected ? "Injection" : null, r.HasBlockedResource ? "Blocked" : null }.Where(x => x is not null));
                t.Rows.Add(ComplianceItems
                    ? [r.CreatedUtc, AppCell(r.App, r.AppKey), AgentCell(r.Agent, r.AgentKey), r.UsedWebSearch ? "Yes" : "", flags, r.HasSensitivityLabel ? "Yes" : "", r.AccessedResourceCount, r.RecordId]
                    : [r.CreatedUtc, AppCell(r.App, r.AppKey), AgentCell(r.Agent, r.AgentKey), r.UsedWebSearch ? "Yes" : ""]);
            }
            CsvTable = t;
            Panels.Add(new("Interactions", new HtmlString(pg.Controls(Request, new Dictionary<string, string> { ["new"] = "Newest", ["old"] = "Oldest" }).Value + t.Render().Value),
                "The download holds every interaction in the period, not only this page." + (ComplianceItems ? " Record ids find each one in Purview Audit and eDiscovery." : ""), "full", CsvUrl()));

            Panels.Add(new("Directory and license", Folded(record, history),
                "Every field the directory and the license tool hold of this person, as the nightly load last read them, and the directory's history of them where it is kept. Folded: select the line to open it.", "full"));
        }

        /// <summary>
        /// A page of the person's interactions newest or oldest first (the default order, and its reverse), read without
        /// the whole period's wide columns: the interactions table is a column store, so finding one person reads every
        /// row group of the period, and the record id (its largest column by far) with the time is most of what is read.
        /// So the person's count by day is read first, from the two narrowest columns; the page's days give a span of
        /// time a day wider on each side than any time zone (a day's key is its local date); and only that span is read
        /// whole, with what is newer (or older) than it counted from the time alone. The same rows, in the same order, as
        /// the one query over the period. Null where it does not apply (another order, a download, past the last page) or
        /// where the counts disagree, for the one query to answer.
        /// </summary>
        /// <summary>
        /// The span of time (UTC) that holds a page of a person's interactions in time order, from their count by day
        /// (day keys are local dates): from the start of the page's oldest day less a day, to the start of the day after
        /// its newest day plus a day, wide enough for any time zone. Null where the days do not hold the page. Pure, for
        /// the tests.
        /// </summary>
        public static (DateTime FromUtc, DateTime UntilUtc)? PageSpan(IEnumerable<(int DateKey, int N)> byDay, int skip, int want, bool newestFirst)
        {
            if (skip < 0 || want <= 0) return null;
            int? first = null, last = null;
            var seen = 0;
            foreach (var d in newestFirst ? byDay.OrderByDescending(x => x.DateKey) : byDay.OrderBy(x => x.DateKey))
            {
                if (d.N <= 0) continue;
                if (first is null && seen + d.N > skip) first = d.DateKey;
                seen += d.N;
                if (first is not null && seen >= skip + want) { last = d.DateKey; break; }
            }
            if (first is not { } f0 || last is not { } f1) return null;
            static DateTime Day(int key) => new(key / 10000, key / 100 % 100, key % 100, 0, 0, 0, DateTimeKind.Unspecified);
            return (Day(Math.Min(f0, f1)).AddDays(-1), Day(Math.Max(f0, f1)).AddDays(2));
        }

        async Task<List<Rec>?> PageInTimeOrderAsync(string recFrom, Paging pg, Func<Dapper.DynamicParameters> keys)
        {
            bool? newest = (pg.SortKey, pg.Reversed) switch { ("new", false) or ("old", true) => true, ("old", false) or ("new", true) => false, _ => null };
            if (pg.ForExport || newest is not { } nf) return null;
            var byDay = await Db.QueryAsync<(int DateKey, int N)>(@"
SELECT f.DateKey, COUNT(*) FROM bi.FactInteraction AS f WHERE f.UserKey = @key AND f.DateKey BETWEEN @k0 AND @k1 GROUP BY f.DateKey;", keys(), timeout: 300);
            var total = byDay.Sum(d => d.N);
            var off = (pg.Page - 1) * Paging.PageSize;
            if (total == 0 || off >= total) return null;
            var want = Math.Min(Paging.PageSize, total - off);
            if (PageSpan(byDay, off, want, nf) is not { } span) return null;
            var (from, until) = span;
            var p = keys();
            p.Add("fromUtc", from); p.Add("untilUtc", until);
            var skip = (await Db.QueryAsync<int>($@"
SELECT COUNT(*) FROM bi.FactInteraction AS f WHERE f.UserKey = @key AND f.DateKey BETWEEN @k0 AND @k1 AND {(nf ? "f.CreatedUtc >= @untilUtc" : "f.CreatedUtc < @fromUtc")};", p, timeout: 300)).FirstOrDefault();
            if (skip > off) return null;
            p.Add("skip", off - skip);
            var rows = await Db.QueryAsync<Rec>($@"{recFrom} AND f.CreatedUtc >= @fromUtc AND f.CreatedUtc < @untilUtc
ORDER BY {pg.OrderBy} OFFSET @skip ROWS FETCH NEXT {Paging.PageSize} ROWS ONLY;", p, timeout: 300);
            if (rows.Count != want) return null;
            pg.Total = total;
            return rows;
        }

        /// <summary>The help for each of the summary's fields, by its label.</summary>
        static readonly (string Label, string Help)[] SummaryFields =
        [
            ("Name", "The person's name in the directory, with their sign-in under it."),
            ("Department", "As the nightly load last read it."),
            ("Manager", "Their name opens their own record, where you may open it."),
            ("Job title", "Their job title in the directory."),
            (CopilotInsights.Data.LicensedSince.Field, CopilotInsights.Data.LicensedSince.Help),
            ("Last used", "In every record the dashboard holds, whatever the period. Never: no Copilot use on record."),
        ];

        /// <summary>
        /// Who the person is, at the top of their record: name and sign-in, department, manager, job title, their Copilot
        /// license (Licensed since a day, Not licensed, or Not known) and last used, each with its help. The counts are the headline figures above it.
        /// </summary>
        HtmlString Summary(Who who, DateTime? lastUsed)
        {
            string Value(object? v) => v switch
            {
                null => "<span class=\"muted\">—</span>",
                Link l => $"<a href=\"{E(l.Href)}\">{E(l.Text)}</a>",
                DateTime t => E(t.ToString("yyyy-MM-dd")),
                HtmlString h => h.Value ?? "",
                _ => E(v.ToString()),
            };
            var values = new object?[]
            {
                who.DisplayName ?? who.UserPrincipalName, who.Department,
                who.ManagerName is null ? null : PersonCell(who.ManagerName, who.ManagerUpn), who.JobTitle,
                CopilotInsights.Data.LicensedSince.Summary(who.CopilotLicenseToday, who.LicensedSinceUtc, who.AccountEnabled), lastUsed?.Date is { } last ? last : "Never",
            };
            var sb = new System.Text.StringBuilder("<dl class=\"psum\">");
            for (var i = 0; i < SummaryFields.Length; i++)
            {
                var (label, help) = SummaryFields[i];
                var term = Glossary.For(null, label);
                sb.Append($"<div><dt>{InfoTip.After(label, Glossary.Tip(term, help), null, term?.Key)}</dt><dd>{Value(values[i])}");
                if (i == 0 && who.DisplayName is not null) sb.Append($"<span class=\"psub\">{E(who.UserPrincipalName)}</span>");
                sb.Append("</dd></div>");
            }
            return new(sb.Append("</dl>").ToString());
        }

        /// <summary>
        /// The directory and license record, and the directory's history under it with its own help, in one fold closed
        /// to begin with, its line saying what is inside.
        /// </summary>
        static HtmlString Folded(IHtmlContent record, Panel? history)
        {
            static string Html(IHtmlContent h)
            {
                using var w = new StringWriter();
                h.WriteTo(w, System.Text.Encodings.Web.HtmlEncoder.Default);
                return w.ToString();
            }
            var inside = "Show every field held of them: name, sign-in, department, job title, manager, company, country, account, license" +
                         (history is null ? "" : ", and the directory's history");
            var sb = new System.Text.StringBuilder($"<details class=\"fold\"><summary>{E(inside)}</summary>{Html(record)}");
            if (history is not null)
                sb.Append($"<h3 class=\"fold-h\">{InfoTip.After(history.Title, history.Sub)}</h3>{Html(history.Body)}");
            return new(sb.Append("</details>").ToString());
        }
    }
}

namespace CopilotInsights.Pages.Workforce
{
    /// <summary>Adoption by job family: job titles grouped by rules an administrator sets.</summary>
    public sealed class FamiliesModel(PageServices s, OpsData ops) : InsightsPage(s)
    {
        public override string Title => "Job families";
        public override string Persona => "People";
        public override string Intro => "Copilot use by job family, for comparing like with like: job titles grouped by the rules in Admin › Classifications and events (engineers, analysts, relationship managers...). Families smaller than the minimum group size are combined.";

        protected override async Task BuildAsync()
        {
            if (!await ops.HasAsync("dash.JobFamilyRule")) { Notice = "Job families are not set up here yet. An administrator sets this up by running Install-CopilotAudit.ps1 -Dashboard from the current release."; return; }
            var rules = await Db.ScalarAsync<int>("SELECT COUNT(*) FROM dash.JobFamilyRule;");
            /* Each person's use over the period is the refresh's sum of it (dash.UserPeriod), where every person's days
               were summed and the part of the organization taken after. */
            var rows = await Db.QueryAsync<GroupRow>($@"
WITH act AS (SELECT pp.UserKey, pp.Interactions AS I, pp.LicensedUse AS L, pp.ActiveDays AS D, pp.Sessions AS S, pp.MultiTurnSessions AS MT
             FROM {Ctx.PerPerson()} AS pp),   -- each person's sums over the period, from the totals the refresh keeps
/* Everyone with use is in a family, so the families' use adds up to the total (3.1.3); only accounts enabled today
   count among the people, as in Metrics.ByAttributeAsync. */
fam AS (SELECT du.UserKey, ISNULL(r.Family, N'(no family)') AS Family, CASE WHEN du.AccountEnabled = 1 THEN 1 ELSE 0 END AS En
        FROM bi.DimUser AS du {Ctx.Scope("du.UserKey")}
        OUTER APPLY (SELECT TOP (1) jr.Family FROM dash.JobFamilyRule AS jr WHERE du.JobTitle LIKE jr.Pattern ORDER BY jr.Priority, jr.RuleId) AS r
        WHERE (du.AccountEnabled = 1) OR EXISTS (SELECT 1 FROM act AS x WHERE x.UserKey = du.UserKey))
SELECT fam.Family AS Name, COUNT(CASE WHEN fam.En = 1 THEN 1 END) AS People, COUNT(CASE WHEN ld.UserKey IS NOT NULL AND fam.En = 1 THEN 1 END) AS Licensed,
       COUNT(CASE WHEN a.I > 0 AND fam.En = 1 THEN 1 END) AS Active, COUNT(CASE WHEN a.L > 0 AND ld.UserKey IS NOT NULL AND fam.En = 1 THEN 1 END) AS ActiveLicensed,
       ISNULL(SUM(CAST(a.I AS BIGINT)), 0) AS Interactions, ISNULL(SUM(CAST(a.D AS BIGINT)), 0) AS ActiveDays,
       ISNULL(SUM(CAST(a.S AS BIGINT)), 0) AS Sessions, ISNULL(SUM(CAST(a.MT AS BIGINT)), 0) AS MultiTurn
FROM fam LEFT JOIN act AS a ON a.UserKey = fam.UserKey
LEFT JOIN bi.FactLicensedDay AS ld ON ld.UserKey = fam.UserKey AND ld.DateKey = @k1
GROUP BY fam.Family;", Ctx.Args(), timeout: 300);
            var kept = Groups.Fold(this, rows, Ctx.MinGroupSize, out var folded);
            var unmatched = rows.FirstOrDefault(r => r.Name == "(no family)")?.People ?? 0;
            Kpis.Add(new("Job families", Num(rows.Count(r => r.Name != "(no family)")), rules == 0 ? "no rules yet" : $"from {Count(rules, "rule")}", Metric: "job-families"));
            /* Counted only when "(no family)" is a row of its own: folded into "Smaller groups", its count here
               was the one, two or three people the fold kept from view. */
            if (unmatched == 0 || kept.Any(r => r.Name == "(no family)"))
                Kpis.Add(new("People without a family", Num(unmatched), rows.Sum(r => r.People) > 0 ? $"{Pct(Ratio(unmatched, rows.Sum(r => r.People)))} of people in {Here}" : null, unmatched > 0 && rules > 0 ? "warn" : null, Metric: "people-without-a-family"));
            if (rules == 0) Notice = "No job family rules yet: everyone is \"(no family)\". An administrator adds them in Admin › Classifications and events, with the titles that need one listed there.";
            Panels.Add(new("Adoption by job family", Groups.AdoptionBars(kept, "Adoption by job family", Ctx.MinGroupSize), "People are accounts enabled today.", "half", Term: "adoption"));
            var t = Groups.Table(kept, "Job family", Ctx.MinGroupSize);
            CsvTable = t;
            Panels.Add(new("Job families", t.Render(), folded > 0 ? FoldNote(folded, "job family", "job families") : null, "full", CsvUrl()));
        }
    }
}
