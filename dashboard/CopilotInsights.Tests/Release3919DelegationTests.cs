using System.Reflection;
using System.Runtime.CompilerServices;
using CopilotInsights.Data;
using CopilotInsights.Infrastructure;
using CopilotInsights.Pages;
using CopilotInsights.Pages.Leadership;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace CopilotInsights.Tests;

/// <summary>
/// A leader's organization seen by someone else (Delegation): a leader shares it with one of their own people, an
/// administrator with anyone, with a reason; for at most 90 days; on My people's usage, My people's agents and Person
/// details only; never by email, never passed on; checked against the database on every request, so a view that ends or
/// runs out stops at once. What can be checked without a database is checked here: the rules, the page gates, the root
/// every query of the three pages takes, and the cache keys. <see cref="DelegationDatabaseTests"/> runs the same rules
/// against a real database where one is given.
/// </summary>
public class Release3919DelegationTests
{
    static string Root()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "dashboard", "CopilotInsights", "Pages"))) return d.FullName;
        throw new DirectoryNotFoundException("dashboard/CopilotInsights");
    }

    /// <summary>A file of the repository, its lines ended with LF whatever the checkout gives them.</summary>
    static string Source(params string[] path) => File.ReadAllText(Path.Combine([Root(), .. path])).Replace("\r\n", "\n");

    static string App(params string[] path) => Source(["dashboard", "CopilotInsights", .. path]);

    static T Model<T>(string path, string? query = null) where T : PageModel
    {
        var m = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
        var http = new DefaultHttpContext();
        http.Request.Path = path;
        if (query is not null) http.Request.QueryString = new QueryString("?" + query);
        m.PageContext = new PageContext { HttpContext = http };
        return m;
    }

    static void Set(object o, string name, object? value)
    {
        for (var t = o.GetType(); t is not null; t = t.BaseType)
            if (t.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly) is { } p) { p.SetValue(o, value); return; }
        throw new MissingMemberException(o.GetType().Name, name);
    }

    static object? Get(object o, string name)
    {
        for (var t = o.GetType(); t is not null; t = t.BaseType)
            if (t.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly) is { } p) return p.GetValue(o);
        throw new MissingMemberException(o.GetType().Name, name);
    }

    static Viewer Me(int? level = 5, int max = 0) => new()
    {
        WindowsName = @"CONTOSO\jordan.lee", Upn = "jordan.lee@contoso.com", Level = level, InDirectory = true, MaxLevel = max, Roles = new HashSet<string>(),
        Admitted = AccessRules.MayUseDashboard(level, new HashSet<string>(), max),
    };

    static OrgGrant Grant(string leader = "avery.morgan@contoso.com", string asWhat = Delegation.AsLeader, int id = 7) => new()
    {
        DelegationId = id, LeaderUpn = leader, LeaderName = "Avery Morgan", DelegateUpn = "jordan.lee@contoso.com", GivenByUpn = leader, GivenAs = asWhat,
        GivenUtc = DateTime.UtcNow.AddDays(-1), EndsUtc = DateTime.UtcNow.AddDays(29),
    };

    /* ---- The rules ------------------------------------------------------------------------------------------------- */

    [Theory]
    [InlineData(1, true)]
    [InlineData(30, true)]
    [InlineData(90, true)]
    [InlineData(91, false)]
    [InlineData(365, false)]
    [InlineData(0, false)]
    [InlineData(-5, false)]
    public void A_view_lasts_from_one_to_ninety_days(int days, bool taken)
    {
        Assert.Equal(90, Delegation.MaxDays);
        Assert.Equal(taken, Delegation.DaysProblem(days) is null);
        Assert.All(Delegation.DayChoices, d => Assert.Null(Delegation.DaysProblem(d)));
        Assert.Null(Delegation.DaysProblem(Delegation.DefaultDays));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void An_administrator_must_give_a_reason(string? reason)
    {
        var (kept, problem) = Delegation.CheckReason(reason);
        Assert.Null(kept);
        Assert.NotNull(problem);
    }

    [Fact]
    public void A_reason_is_trimmed_and_kept_to_the_column()
    {
        Assert.Equal("Covering a leave", Delegation.CheckReason("  Covering a leave ").Reason);
        Assert.NotNull(Delegation.CheckReason(new string('x', Delegation.ReasonLength + 1)).Problem);
        Assert.Null(Delegation.CheckReason(new string('x', Delegation.ReasonLength)).Problem);
        /* The database refuses an administrator's view without one too, and any end past 90 days. */
        var sql = Source("sql", "Create-CopilotDashboardSchema.sql").Replace("\r\n", "\n");
        Assert.Contains("CHECK (GivenAs <> 'Admin' OR (Reason IS NOT NULL AND LEN(Reason) > 0))", sql);
        Assert.Contains("EndsUtc <= DATEADD(DAY, 90, ISNULL(RenewedUtc, GivenUtc))", sql);
    }

    [Fact]
    public void Ended_expired_and_moved_out_views_are_not_in_force()
    {
        var now = DateTime.UtcNow;
        var g = Grant();
        Assert.True(Delegation.Active(g, now));
        Assert.Equal("Active", Delegation.Status(g, now));
        g.EndsUtc = now.AddSeconds(-1);
        Assert.False(Delegation.Active(g, now));
        Assert.Equal("Expired", Delegation.Status(g, now));
        g = Grant();
        g.EndedUtc = now.AddMinutes(-1);
        Assert.False(Delegation.Active(g, now));
        Assert.Equal("Ended", Delegation.Status(g, now));
        g = Grant();
        g.StillInOrg = false;
        Assert.Equal("Moved out", Delegation.Status(g, now));
        /* A disabled or departed account: kept in the lists, shown as not in force, before Moved out. */
        g = Grant();
        g.AccountsEnabled = false;
        Assert.Equal("Not in force: account disabled", Delegation.Status(g, now));
        g.StillInOrg = false;
        Assert.Equal(Delegation.AccountDisabled, Delegation.Status(g, now));
        g.EndedUtc = now.AddMinutes(-1);
        Assert.Equal("Ended", Delegation.Status(g, now));
        /* The database's own rule: not ended, not run out, both accounts enabled, and a leader's view only while the
           person is in their organization. */
        Assert.Contains("d.EndedUtc IS NULL AND d.EndsUtc > SYSUTCDATETIME()", Delegation.ActiveSql);
        Assert.Contains("EXISTS (SELECT 1 FROM dash.Person AS dl WHERE dl.Upn = d.LeaderUpn AND dl.AccountEnabled = 1)", Delegation.ActiveSql);
        Assert.Contains("d.GivenAs = 'Admin' AND EXISTS (SELECT 1 FROM dash.Person AS dd WHERE dd.Upn = d.DelegateUpn AND dd.AccountEnabled = 1)", Delegation.ActiveSql);
        Assert.Contains("d.GivenAs = 'Leader' AND EXISTS (SELECT 1 FROM dash.OrgClosure AS dc WHERE dc.AncestorUpn = d.LeaderUpn AND dc.DescendantUpn = d.DelegateUpn AND dc.Depth > 0 AND dc.DescendantEnabled = 1)", Delegation.ActiveSql);
        Assert.Contains("CASE WHEN lp.AccountEnabled = 1 AND dp.AccountEnabled = 1 THEN 1 ELSE 0 END AS BIT) AS AccountsEnabled", Delegation.Columns);
        /* The leader's own check too: a disabled leader may open nothing. */
        Assert.Contains("if (level.Count == 0 || level[0].Enabled != true) return false;", App("Infrastructure", "Delegation.cs"));
    }

    [Fact]
    public void A_renewal_never_leaves_two_views_in_force_and_an_administrator_never_shares_with_themselves()
    {
        var src = App("Infrastructure", "Delegation.cs");
        var renew = src[src.IndexOf("public static async Task<string> RenewAsync", StringComparison.Ordinal)..src.IndexOf("public static async Task<string> EndAsync", StringComparison.Ordinal)];
        Assert.Contains("FROM dash.OrgDelegation WITH (UPDLOCK, HOLDLOCK)", renew);
        Assert.Contains("DelegationId <> @id AND EndedUtc IS NULL AND EndsUtc > @now", renew);
        Assert.Contains("has another view of this organization in force", renew);
        Assert.Contains("if (asAdmin && Same(g.DelegateUpn, by)) throw new ArgumentException(NotToSelf);", renew);
        var give = src[src.IndexOf("public static async Task<string> GiveAsync", StringComparison.Ordinal)..src.IndexOf("public static async Task<string> RenewAsync", StringComparison.Ordinal)];
        Assert.Contains("if (Same(person, givenBy)) throw new ArgumentException(NotToSelf);", give);
        Assert.Contains("AccountEnabled = 1;", give);
        Assert.Equal("you cannot share a leader's organization with yourself; another administrator can.", Delegation.NotToSelf);
    }

    [Fact]
    public void A_page_of_a_persons_interactions_in_time_order_reads_only_the_days_that_hold_it()
    {
        /* Three days: 30 on the 1st, 40 on the 3rd, 50 on the 5th of September; newest first. */
        (int, int)[] days = [(20260901, 30), (20260903, 40), (20260905, 50), (20260904, 0)];
        var span = Pages.Compliance.PersonModel.PageSpan(days, 0, 50, newestFirst: true);
        /* The first 50 are all on the 5th: a day wider on each side than any time zone. */
        Assert.Equal((new DateTime(2026, 9, 4), new DateTime(2026, 9, 7)), span);
        /* The next 50: the 3rd (40) and the 1st (10). */
        Assert.Equal((new DateTime(2026, 8, 31), new DateTime(2026, 9, 5)), Pages.Compliance.PersonModel.PageSpan(days, 50, 50, true));
        /* The last 20, oldest first: the 1st alone, then the 1st and the 3rd. */
        Assert.Equal((new DateTime(2026, 8, 31), new DateTime(2026, 9, 3)), Pages.Compliance.PersonModel.PageSpan(days, 0, 30, false));
        Assert.Equal((new DateTime(2026, 8, 31), new DateTime(2026, 9, 5)), Pages.Compliance.PersonModel.PageSpan(days, 20, 20, false));
        /* Past the end, or nothing to show: the one query over the period answers. */
        Assert.Null(Pages.Compliance.PersonModel.PageSpan(days, 120, 50, true));
        Assert.Null(Pages.Compliance.PersonModel.PageSpan([], 0, 50, true));

        /* Only newest or oldest first, and never a download; otherwise, or where the counts disagree, the one query. */
        var src = App("Pages", "PeopleReports.cs");
        Assert.Contains("(\"new\", false) or (\"old\", true) => true, (\"old\", false) or (\"new\", true) => false, _ => null", src);
        Assert.Contains("if (pg.ForExport || newest is not { } nf) return null;", src);
        Assert.Contains("if (skip > off) return null;", src);
        Assert.Contains("if (rows.Count != want) return null;", src);
        Assert.Contains("var recs = await PageInTimeOrderAsync(RecFrom, pg, Keys);", src);
        Assert.Contains("recs = await Db.QueryAsync<Rec>($\"{RecFrom}\\n{pg.OrderAndPage()};\", Keys(), timeout: 300);", src);
        /* What is newer (or older) than the span is counted from the time alone, so the page's place is exact. */
        Assert.Contains("f.CreatedUtc >= @untilUtc", src);
        Assert.Contains("f.CreatedUtc < @fromUtc", src);
        Assert.Contains("AND f.CreatedUtc >= @fromUtc AND f.CreatedUtc < @untilUtc", src);
    }

    [Fact]
    public void The_leaders_list_export_through_a_view_is_refused_and_audited()
    {
        var page = App("Pages", "Leadership", "WhoCanSee.cs");
        var csv = page[page.IndexOf("OnGetSharedCsvAsync", StringComparison.Ordinal)..];
        Assert.Contains("await S.Audit.WriteAsync(Viewer, \"Denied\", Request.Path, AuditScope, \"export refused: \" + Delegation.NotPassedOn);", csv);
        Assert.True(csv.IndexOf("export refused", StringComparison.Ordinal) < csv.IndexOf("return StatusCode(403);", StringComparison.Ordinal));
        Assert.True(csv.IndexOf("export refused", StringComparison.Ordinal) < csv.IndexOf("OnLeaderAsync", StringComparison.Ordinal));
    }

    [Fact]
    public void A_leaders_view_holds_only_while_the_leader_may_open_their_own_lists()
    {
        static GrantedAccess Access(params ViewerService.GrantRow[] rows) => AccessRules.Resolve(rows);
        var named = new ViewerService.GrantRow("avery.morgan@contoso.com", "User", Roles.Sections, null, false, null, Sections.Leadership, true);
        var unnamed = named with { NamedPeople = false };
        var other = named with { Sections = Sections.Adoption };
        Assert.True(Delegation.LeaderMay(3, Access(named), 0));
        Assert.False(Delegation.LeaderMay(3, Access(unnamed), 0));
        Assert.False(Delegation.LeaderMay(3, Access(other), 0));
        Assert.False(Delegation.LeaderMay(3, Access(), 0));
        /* The dashboard's level limit applies to the leader as it does at their own sign-in (a grant admits them). */
        foreach (var level in new int?[] { 2, 4, 5, null })
            Assert.Equal(AccessRules.MayUseDashboard(level, Access(named).Roles, 4), Delegation.LeaderMay(level, Access(named), 4));
    }

    /* ---- Which pages a view opens ---------------------------------------------------------------------------------- */

    [Fact]
    public void Only_the_three_pages_open_for_a_leader()
    {
        Assert.Equal(["/leadership/my-agents", "/leadership/my-people", "/leadership/person"], Delegation.Paths.OrderBy(p => p, StringComparer.Ordinal));
        Assert.True(Delegation.Opens("/leadership/my-people"));
        Assert.True(Delegation.Opens("/Leadership/Person/"));
        foreach (var p in new[] { "/", "/leadership/team", "/compliance/person", "/adhoc/user-usage", "/admin/access", "/subscriptions", "/leadership/my-people-x", null })
            Assert.False(Delegation.Opens(p));
        var delegable = typeof(InsightsPage).Assembly.GetTypes()
            .Where(t => t.IsSubclassOf(typeof(InsightsPage)) && !t.IsAbstract)
            .Where(t => (bool)Get(RuntimeHelpers.GetUninitializedObject(t), nameof(InsightsPage.Delegable))!)
            .Select(t => t.Name).OrderBy(n => n, StringComparer.Ordinal).ToList();
        Assert.Equal(["MyAgentsModel", "MyPeopleModel", "PersonDetailsModel"], delegable);
        /* Each is one of the three addresses. */
        Assert.Equal(PersonDetailsModel.PagePath, Delegation.Paths.Single(p => p.EndsWith("person", StringComparison.Ordinal)));
        foreach (var path in Delegation.Paths)
            Assert.Contains(Nav.Groups.SelectMany(g => g.Pages), p => p.Path == path);
    }

    [Fact]
    public void The_address_names_the_leader_only_on_the_three_pages_and_is_checked_on_every_request()
    {
        var page = App("Pages", "InsightsPage.cs");
        /* Read only where the page is Delegable, from the database (never memory), each request. */
        Assert.Contains("if (Delegable && Request.Query.TryGetValue(Delegation.Key, out var asked)", page);
        Assert.Contains("await Delegation.ValidAsync(Db, HttpContext.RequestServices, Viewer, leader) is not { } grant", page);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(page, @"ViewingFor = grant;"));
        var deleg = App("Infrastructure", "Delegation.cs");
        Assert.Contains("using (QueryCache.Off())\n            g = (await db.QueryAsync<OrgGrant>", deleg);
        Assert.DoesNotContain("IMemoryCache", deleg);
        Assert.DoesNotContain("RequestMemo", deleg);
        /* Two leaders at once is no leader. */
        Assert.Contains("var leader = asked.Count == 1 ? asked[0]!.Trim() : null;", page);
    }

    [Fact]
    public void The_level_limit_and_the_section_are_passed_only_for_a_grant_on_its_own_pages()
    {
        var page = App("Pages", "InsightsPage.cs");
        /* Shared: the level limit, the section and the named lists are not asked; everything else is, privacy mode too. */
        Assert.Contains("if (!shared && !Viewer.Admitted", page);
        Assert.Contains("if (!shared && !Nav.SectionOpen(", page);
        Assert.Contains("if (!shared && NamesPeople && RequiredRole is null && !Viewer.NamesIn(", page);
        Assert.Contains("if ((RequiredRole is not null || NamesPeople) && PrivacyMode && !AllowedInPrivacyMode)", page);
        Assert.Contains("if (turnedOff) return \"This report is turned off.", page);
        Assert.Contains("Denied = ViewingFor is not null ? Refusal(true) :", page);
        /* Refusal(true) only through a grant, which only a Delegable page reads. */
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(page, @"Refusal\(true\)"));
    }

    [Fact]
    public void A_delegate_on_another_page_gets_nothing_more()
    {
        /* The start page, a Compliance person record and an Admin page read nothing from the address. */
        var index = Model<Pages.IndexModel>("/", "for=avery.morgan%40contoso.com");
        Assert.False(index.Delegable);
        Assert.Null(index.ViewingFor);
        var record = Model<Pages.Compliance.PersonModel>("/compliance/person", "for=avery.morgan%40contoso.com&upn=x%40contoso.com");
        Assert.False(record.Delegable);
        Assert.False(Model<Pages.Admin.AccessModel>("/admin/access").Delegable);
        Assert.False(Model<Pages.Adhoc.UserUsageModel>("/adhoc/user-usage").Delegable);
    }

    /* ---- Refusals say nothing ------------------------------------------------------------------------------------- */

    [Fact]
    public void A_forged_leader_is_refused_the_same_way_as_one_without_a_grant()
    {
        /* One sentence for every case: no such leader, no grant, run out, ended, two leaders. */
        Assert.Equal(Delegation.NotShared("avery.morgan@contoso.com").Replace("avery.morgan@contoso.com", "X"), Delegation.NotShared("nobody.here@contoso.com").Replace("nobody.here@contoso.com", "X"));
        foreach (var word in new[] { "expired", "ended", "exist", "not found", "revoked", "ran out" })
            Assert.DoesNotContain(word, Delegation.NotShared("a@contoso.com"), StringComparison.OrdinalIgnoreCase);
        var page = App("Pages", "InsightsPage.cs");
        Assert.Contains("viewRefused = Delegation.NotShared(leader ?? asked.ToString());", page);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(page, @"Delegation\.NotShared\("));
        /* Refused as a person not found is: 403, audited as Denied. */
        Assert.Contains("await S.Audit.WriteAsync(Viewer, \"Denied\", Request.Path, AuditScope, Denied);", page);
        Assert.True(Delegation.NotShared(new string('a', 5000)).Length < 600);
    }

    /* ---- The root of the three pages ------------------------------------------------------------------------------- */

    [Fact]
    public void The_root_is_the_viewer_or_the_leader_of_the_grant()
    {
        var m = Model<MyPeopleModel>("/leadership/my-people");
        Set(m, "Viewer", Me());
        Assert.Equal("jordan.lee@contoso.com", Get(m, "OrgRoot"));
        Assert.Equal("", Get(m, "ForQuery"));
        Set(m, "ViewingFor", Grant());
        Assert.Equal("avery.morgan@contoso.com", Get(m, "OrgRoot"));
        Assert.Equal("&for=avery.morgan%40contoso.com", Get(m, "ForQuery"));
        /* The own organization's scope and Person details take it, not the sign-in. */
        var adhoc = App("Pages", "Adhoc", "Adhoc.cs");
        Assert.Contains("if (OrgRoot is not { } me)", adhoc);
        Assert.DoesNotContain("Viewer.Upn is not { } me", adhoc);
        Assert.Contains("mgr = me, self = 0", adhoc);
        var details = App("Pages", "Leadership", "PersonDetails.cs");
        Assert.DoesNotContain("Viewer.Upn", details);
        Assert.Contains("c.AncestorUpn = @orgRoot AND c.DescendantUpn = du.UserPrincipalName AND c.Depth > 0", details);
    }

    [Fact]
    public void Links_forms_and_exports_on_the_three_pages_carry_the_leader()
    {
        var adhoc = App("Pages", "Adhoc", "Adhoc.cs");
        Assert.Contains("OwnQuery(!drop.Contains(\"from\")) + ForQuery", adhoc);
        Assert.Contains("(ViewingFor is { } g ? Hidden(Delegation.Key, g.LeaderUpn) : \"\")", adhoc);
        Assert.Contains("+ OwnDatesQuery + ForQuery", App("Pages", "Leadership", "MyPeople.cs"));
        Assert.Contains("Uri.EscapeDataString(who.UserPrincipalName) + ForQuery", App("Pages", "PeopleReports.cs"));
        /* Paging, sorting, search and the CSV link keep every query value, the leader with them. */
        var paging = App("Infrastructure", "Paging.cs");
        Assert.DoesNotContain("\"for\"", paging);
    }

    [Fact]
    public void Person_details_through_a_view_is_only_for_the_leaders_people()
    {
        var m = Model<PersonDetailsModel>("/leadership/person", "upn=x%40contoso.com&for=avery.morgan%40contoso.com");
        Set(m, "Viewer", Me());
        Set(m, "ViewingFor", Grant());
        var who = typeof(PersonDetailsModel).GetMethod("WhoQuery", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var (sql, args) = ((ValueTuple<string, object>?)who.Invoke(m, ["x@contoso.com"]))!.Value;
        Assert.Contains("c.Depth > 0", sql);
        Assert.Equal("avery.morgan@contoso.com", args.GetType().GetProperty("orgRoot")!.GetValue(args));
        /* Someone outside is told in the leader's words, not whether the sign-in exists; the viewer's own words otherwise. */
        Assert.Equal(PersonDetailsModel.Refusal("o@contoso.com", "Avery Morgan").Replace("o@contoso.com", "X"), PersonDetailsModel.Refusal("p@contoso.com", "Avery Morgan").Replace("p@contoso.com", "X"));
        Assert.Contains("does not report to Avery Morgan", PersonDetailsModel.Refusal("o@contoso.com", "Avery Morgan"));
    }

    [Fact]
    public void Cache_keys_differ_by_root()
    {
        var who = typeof(PersonDetailsModel).GetMethod("WhoQuery", BindingFlags.Instance | BindingFlags.NonPublic)!;
        string KeyFor(OrgGrant? g)
        {
            var m = Model<PersonDetailsModel>("/leadership/person");
            Set(m, "Viewer", Me());
            if (g is not null) Set(m, "ViewingFor", g);
            var (sql, args) = ((ValueTuple<string, object>?)who.Invoke(m, ["x@contoso.com"]))!.Value;
            return QueryCache.Key(sql, args)!;
        }
        var own = KeyFor(null);
        var a = KeyFor(Grant("avery.morgan@contoso.com"));
        var b = KeyFor(Grant("morgan.petrov@contoso.com"));
        Assert.NotNull(own);
        Assert.Equal(3, new[] { own, a, b }.Distinct().Count());
        /* The lists' people come from the closure under @mgr, the root: a parameter, so in the key. */
        const string fill = "INSERT INTO #people (Upn, UserKey) SELECT c.DescendantUpn, c.DescendantKey FROM dash.OrgClosure AS c WHERE c.AncestorUpn = @mgr AND (@self = 1 OR c.Depth > 0)\nOPTION (RECOMPILE);";
        Assert.Contains(fill.Replace("\n", "\\n"), App("Pages", "Adhoc", "Adhoc.cs"));
        Assert.NotEqual(QueryCache.Key(fill, new Dapper.DynamicParameters(new { mgr = "jordan.lee@contoso.com", self = 0 })),
                        QueryCache.Key(fill, new Dapper.DynamicParameters(new { mgr = "avery.morgan@contoso.com", self = 0 })));
        /* A write to the grants changes no cached report, and the grants are never read from the cache. */
        Assert.Contains("\"dash.OrgDelegation\"", App("Infrastructure", "DataStamp.cs"));
    }

    /* ---- Never passed on, never by email --------------------------------------------------------------------------- */

    [Fact]
    public void A_delegate_cannot_share_onward()
    {
        var people = App("Pages", "Leadership", "WhoCanSee.cs");
        /* The panel only on the viewer's own page. */
        Assert.Contains("if (ViewingFor is null && OrgHasPeople && Viewer.Upn is not null && !ForEmail && !Warming", people);
        /* The leader is always the signed-in person: no handler takes one. */
        Assert.Contains("public Task<IActionResult> OnPostShareAsync(string? person, int days) => RoleChangeAsync(null,", people);
        Assert.Contains("Delegation.GiveAsync(Db, me, person, days, Delegation.AsLeader, me,", people);
        /* Any change made through a view is refused, audited. */
        var page = App("Pages", "InsightsPage.cs");
        Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(page, @"if \(await RefusedThroughViewAsync\(\)\) return StatusCode\(403\);").Count);
        Assert.Contains("\"change refused: \" + Delegation.NotPassedOn", page);
        /* A leader shares only with their own people: checked in the database, not the form. */
        var deleg = App("Infrastructure", "Delegation.cs");
        Assert.Contains("WHERE AncestorUpn = @leaderUpn AND DescendantUpn = @person AND Depth > 0", deleg);
        /* The name box offers only the viewer's own people, and nobody through a view. */
        Assert.Equal(LookupKind.OwnPeople, Model<MyPeopleModel>("/leadership/my-people").Lookup);
        Assert.Contains("WHERE oc.AncestorUpn = @me AND oc.DescendantUpn <> @me", App("Data", "PersonLookup.cs"));
        Assert.Contains("\"name lookup refused: \" + Delegation.NotPassedOn", page);
    }

    [Fact]
    public void A_view_is_not_sent_by_email()
    {
        var m = Model<MyPeopleModel>("/leadership/my-people");
        Set(m, "Viewer", Me());
        Assert.True(m.Subscribable);
        Set(m, "ViewingFor", Grant());
        Assert.False(m.Subscribable);
        /* The subscription keeps no leader, the save refuses one, and an email build refuses one. */
        Assert.Equal("usage=active", Subscriptions.KeepQuery([new("for", "avery.morgan@contoso.com"), new("usage", "active")]));
        Assert.Contains("throw new ArgumentException(Delegation.NotByEmailChange);", App("Pages", "Subscriptions.cs"));
        Assert.Contains("else if (ForEmail) viewRefused = Delegation.NotByEmail;", App("Pages", "InsightsPage.cs"));
    }

    /* ---- Audit ------------------------------------------------------------------------------------------------------ */

    [Fact]
    public void Every_page_viewed_for_a_leader_is_audited_with_both()
    {
        var g = Grant(asWhat: Delegation.AsAdmin, id: 42);
        var scope = Delegation.AuditScope(g);
        Assert.Contains("avery.morgan@contoso.com", scope);
        Assert.Contains("view 42", scope);
        Assert.Contains("administrator", scope);
        var page = App("Pages", "InsightsPage.cs");
        /* The viewer is the row's own; the leader is in its scope; the address (with for=) in its detail. */
        foreach (var kind in new[] { "View", "Export", "Email", "Denied" })
            Assert.Matches($"S\\.Audit\\.WriteAsync\\(Viewer, \"{kind}\", Request\\.Path, AuditScope,", page);
        Assert.Contains("$\"days={Ctx.Days}{Request.QueryString}\"", page);
        /* Grants, renewals and ends go through the audited change of their page. */
        var people = App("Pages", "Leadership", "WhoCanSee.cs");
        Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(people, @"=> RoleChangeAsync\(null,").Count);
        var admin = App("Pages", "Admin", "AccessViews.cs");
        Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(admin, @"=> AdminChangeAsync\(").Count);
        Assert.Contains("Delegation.AsAdmin, Viewer.Upn ?? Viewer.WindowsName, null, reason", admin);
    }

    [Fact]
    public void Admin_access_has_the_views_part()
    {
        Assert.Contains(Pages.Admin.AccessModel.Parts, p => p.Key == "views" && p.Label == "Organization views");
        Assert.Equal(Pages.Admin.AccessModel.Address, Pages.Admin.AccessModel.RightOf("views"));
        var sql = Source("sql", "Create-CopilotOperationsSchema.sql");
        Assert.Contains("GRANT INSERT, UPDATE ON dash.OrgDelegation TO CopilotInsightsApp;", sql);
        Assert.DoesNotContain("DELETE ON dash.OrgDelegation", sql);
        Assert.Contains("IF OBJECT_ID(N'dash.OrgDelegation', N'U') IS NULL", Source("sql", "Create-CopilotDashboardSchema.sql"));
        foreach (var key in new[] { "/admin/access|leader", "/admin/access|person", "/admin/access|days", "/admin/access|reason", "/leadership/my-people|person", "/leadership/my-people|days" })
            Assert.True(FieldTips.Fixed.ContainsKey(key), key);
    }
}

/// <summary>
/// The grants' rules against a real database: with DELEGATION_TEST_DB (a connection string to a demo database with the
/// dashboard's schema), gives, renews, ends and checks views among the demo's people, then removes every row and grant it
/// made. Does nothing without it.
/// </summary>
public class DelegationDatabaseTests
{
    sealed class Opts(InsightsOptions o) : IOptions<InsightsOptions> { public InsightsOptions Value => o; }

    [Fact]
    public async Task Grants_against_the_database()
    {
        var cs = Environment.GetEnvironmentVariable("DELEGATION_TEST_DB");
        if (string.IsNullOrEmpty(cs)) return;
        var opts = new Opts(new InsightsOptions { ConnectionString = cs, QueryCacheMinutes = 0 });
        var tenants = new TenantAccessor(opts);
        var db = new Db(tenants, new QueryCache(new MemoryCache(new MemoryCacheOptions()), opts, NullLogger<QueryCache>.Instance));
        var settings = new Settings(db, new MemoryCache(new MemoryCacheOptions()), tenants, new HttpContextAccessor(), NullLogger<Settings>.Instance);
        var sp = new ServiceCollection().AddSingleton(settings).BuildServiceProvider();
        Assert.True(await Delegation.InstalledAsync(db));

        /* A leader with people under them; one of them with people of their own; one of the leader's people outside that
           person's team; and someone outside the leader's organization. */
        var (leader, inside, sibling, outside) = (await db.QueryAsync<(string, string, string, string)>(@"
SELECT TOP (1) l.Upn, i.DescendantUpn, s.DescendantUpn, o.Upn
FROM dash.Person AS l
JOIN dash.OrgClosure AS i ON i.AncestorUpn = l.Upn AND i.Depth = 1 AND i.DescendantEnabled = 1
JOIN dash.Person AS ip ON ip.Upn = i.DescendantUpn AND ip.PeopleBelow > 0 AND ip.AccountEnabled = 1
JOIN dash.OrgClosure AS s ON s.AncestorUpn = l.Upn AND s.Depth = 1 AND s.DescendantUpn <> i.DescendantUpn AND s.DescendantEnabled = 1
CROSS APPLY (SELECT TOP (1) p.Upn FROM dash.Person AS p WHERE p.Upn <> l.Upn AND p.AccountEnabled = 1
             AND NOT EXISTS (SELECT 1 FROM dash.OrgClosure AS x WHERE x.AncestorUpn = l.Upn AND x.DescendantUpn = p.Upn) ORDER BY p.Upn) AS o
WHERE l.PeopleBelow BETWEEN 10 AND 500 AND l.AccountEnabled = 1
ORDER BY l.Level, l.Upn;")).Single();
        var before = await db.ScalarAsync<int>("SELECT ISNULL(MAX(DelegationId), 0) FROM dash.OrgDelegation;");
        Viewer As(string upn) => new() { WindowsName = @"CONTOSO\test", Upn = upn, InDirectory = true, Roles = new HashSet<string>() };
        try
        {
            /* The leader may open their own lists: a Leadership grant with the lists that name people. */
            await db.ExecuteAsync("INSERT INTO dash.RoleGrant (Principal, PrincipalType, Role, Note, GrantedBy, Sections, NamedPeople) VALUES (@leader, 'User', 'Sections', N'delegation test', N'test', N'leadership', 1);", new { leader });

            /* A leader shares with someone inside: it works. */
            Assert.Contains("Shared", await Delegation.GiveAsync(db, leader, inside, 30, Delegation.AsLeader, leader, null, null));
            var g = await Delegation.ValidAsync(db, sp, As(inside), leader);
            Assert.NotNull(g);
            Assert.Equal(leader, g!.LeaderUpn, ignoreCase: true);
            Assert.Contains(await Delegation.SharedWithAsync(db, sp, As(inside)), x => x.LeaderUpn.Equals(leader, StringComparison.OrdinalIgnoreCase));
            /* Twice is refused: renew instead. */
            await Assert.ThrowsAsync<ArgumentException>(() => Delegation.GiveAsync(db, leader, inside, 30, Delegation.AsLeader, leader, null, null));
            /* Someone outside: refused. More than 90 days: refused. */
            await Assert.ThrowsAsync<ArgumentException>(() => Delegation.GiveAsync(db, leader, outside, 30, Delegation.AsLeader, leader, null, null));
            await Assert.ThrowsAsync<ArgumentException>(() => Delegation.GiveAsync(db, leader, sibling, 91, Delegation.AsLeader, leader, null, null));
            /* The delegate, a leader themself, cannot pass the leader's organization on: only their own people. */
            await Assert.ThrowsAsync<ArgumentException>(() => Delegation.GiveAsync(db, inside, sibling, 30, Delegation.AsLeader, inside, null, null));
            Assert.Null(await Delegation.ValidAsync(db, sp, As(sibling), leader));
            /* A forged leader, and the leader themself: nothing. */
            Assert.Null(await Delegation.ValidAsync(db, sp, As(inside), "nobody.at.all@contoso.com"));
            Assert.Null(await Delegation.ValidAsync(db, sp, As(outside), leader));
            Assert.Null(await Delegation.ValidAsync(db, sp, As(leader), leader));

            /* An administrator without a reason: refused; with one, to someone outside: it works. */
            await Assert.ThrowsAsync<ArgumentException>(() => Delegation.GiveAsync(db, leader, outside, 30, Delegation.AsAdmin, "admin@contoso.com", null, " "));
            Assert.Contains("administrator", await Delegation.GiveAsync(db, leader, outside, 30, Delegation.AsAdmin, "admin@contoso.com", null, "Covering a leave"));
            Assert.NotNull(await Delegation.ValidAsync(db, sp, As(outside), leader));
            /* The leader cannot end or renew the administrator's; the administrator renews it. */
            var adminId = (await db.QueryAsync<int>("SELECT DelegationId FROM dash.OrgDelegation WHERE LeaderUpn = @leader AND DelegateUpn = @outside AND DelegationId > @before;", new { leader, outside, before })).Single();
            await Assert.ThrowsAsync<ArgumentException>(() => Delegation.EndAsync(db, adminId, leader, asAdmin: false));
            await Assert.ThrowsAsync<ArgumentException>(() => Delegation.RenewAsync(db, adminId, 30, leader, asAdmin: false));
            await Assert.ThrowsAsync<ArgumentException>(() => Delegation.RenewAsync(db, adminId, 91, "admin@contoso.com", asAdmin: true));
            Assert.Contains("Renewed", await Delegation.RenewAsync(db, adminId, 90, "admin@contoso.com", asAdmin: true));

            /* Expired: refused on the next request. */
            var leaderId = g.DelegationId;
            await db.ExecuteAsync("UPDATE dash.OrgDelegation SET GivenUtc = DATEADD(DAY, -10, SYSUTCDATETIME()), RenewedUtc = NULL, EndsUtc = DATEADD(MINUTE, -1, SYSUTCDATETIME()) WHERE DelegationId = @leaderId;", new { leaderId });
            Assert.Null(await Delegation.ValidAsync(db, sp, As(inside), leader));
            /* Renewed by the leader: works again. */
            Assert.Contains("Renewed", await Delegation.RenewAsync(db, leaderId, 7, leader, asAdmin: false));
            Assert.NotNull(await Delegation.ValidAsync(db, sp, As(inside), leader));
            /* Ended: refused on the next request; an ended view cannot be renewed. */
            Assert.Contains("Ended", await Delegation.EndAsync(db, leaderId, leader, asAdmin: false));
            Assert.Null(await Delegation.ValidAsync(db, sp, As(inside), leader));
            await Assert.ThrowsAsync<ArgumentException>(() => Delegation.RenewAsync(db, leaderId, 7, leader, asAdmin: false));

            /* A view that ran out is not renewed while another is in force on the same pair: never two in force. */
            Assert.Contains("Shared", await Delegation.GiveAsync(db, leader, sibling, 30, Delegation.AsLeader, leader, null, null));
            var firstId = await db.ScalarAsync<int>("SELECT MAX(DelegationId) FROM dash.OrgDelegation WHERE LeaderUpn = @leader AND DelegateUpn = @sibling;", new { leader, sibling });
            await db.ExecuteAsync("UPDATE dash.OrgDelegation SET GivenUtc = DATEADD(DAY, -10, SYSUTCDATETIME()), RenewedUtc = NULL, EndsUtc = DATEADD(MINUTE, -1, SYSUTCDATETIME()) WHERE DelegationId = @firstId;", new { firstId });
            Assert.Contains("Shared", await Delegation.GiveAsync(db, leader, sibling, 30, Delegation.AsLeader, leader, null, null));
            var twice = await Assert.ThrowsAsync<ArgumentException>(() => Delegation.RenewAsync(db, firstId, 30, leader, asAdmin: false));
            Assert.Contains("has another view of this organization in force", twice.Message);
            Assert.Equal(1, await db.ScalarAsync<int>("SELECT COUNT(*) FROM dash.OrgDelegation WHERE LeaderUpn = @leader AND DelegateUpn = @sibling AND EndedUtc IS NULL AND EndsUtc > SYSUTCDATETIME();", new { leader, sibling }));

            /* An administrator never shares a leader's organization with themselves, nor renews a view given to them. */
            var self = await Assert.ThrowsAsync<ArgumentException>(() => Delegation.GiveAsync(db, leader, sibling, 30, Delegation.AsAdmin, sibling, null, "For myself"));
            Assert.Equal(Delegation.NotToSelf, self.Message);
            self = await Assert.ThrowsAsync<ArgumentException>(() => Delegation.RenewAsync(db, adminId, 30, outside, asAdmin: true));
            Assert.Equal(Delegation.NotToSelf, self.Message);

            /* A disabled person: the leader's view of them stops on the next request, stays in the leader's list as not in
               force, and no new one is given. */
            Assert.NotNull(await Delegation.ValidAsync(db, sp, As(sibling), leader));
            await db.ExecuteAsync("UPDATE dash.OrgClosure SET DescendantEnabled = 0 WHERE DescendantUpn = @sibling; UPDATE dash.Person SET AccountEnabled = 0 WHERE Upn = @sibling;", new { sibling });
            Assert.Null(await Delegation.ValidAsync(db, sp, As(sibling), leader));
            Assert.DoesNotContain(await Delegation.SharedWithAsync(db, sp, As(sibling)), x => x.LeaderUpn.Equals(leader, StringComparison.OrdinalIgnoreCase));
            Assert.Contains(await Delegation.OnLeaderAsync(db, leader), x => x.DelegateUpn.Equals(sibling, StringComparison.OrdinalIgnoreCase) && Delegation.Status(x, DateTime.UtcNow) == Delegation.AccountDisabled);
            Assert.Contains("disabled", (await Assert.ThrowsAsync<ArgumentException>(() => Delegation.GiveAsync(db, leader, sibling, 30, Delegation.AsAdmin, "admin@contoso.com", null, "Covering a leave"))).Message);
            await db.ExecuteAsync("UPDATE dash.OrgClosure SET DescendantEnabled = 1 WHERE DescendantUpn = @sibling; UPDATE dash.Person SET AccountEnabled = 1 WHERE Upn = @sibling;", new { sibling });
            Assert.NotNull(await Delegation.ValidAsync(db, sp, As(sibling), leader));
            /* A disabled person holding an administrator's view: it stops too. */
            Assert.NotNull(await Delegation.ValidAsync(db, sp, As(outside), leader));
            await db.ExecuteAsync("UPDATE dash.Person SET AccountEnabled = 0 WHERE Upn = @outside;", new { outside });
            Assert.Null(await Delegation.ValidAsync(db, sp, As(outside), leader));
            await db.ExecuteAsync("UPDATE dash.Person SET AccountEnabled = 1 WHERE Upn = @outside;", new { outside });
            Assert.NotNull(await Delegation.ValidAsync(db, sp, As(outside), leader));
            /* A disabled leader: every view of their organization stops, whoever gave it. */
            await db.ExecuteAsync("UPDATE dash.Person SET AccountEnabled = 0 WHERE Upn = @leader;", new { leader });
            Assert.Null(await Delegation.ValidAsync(db, sp, As(sibling), leader));
            Assert.Null(await Delegation.ValidAsync(db, sp, As(outside), leader));
            Assert.False(await Delegation.LeaderMayAsync(db, sp, leader, null));
            Assert.All((await Delegation.OnLeaderAsync(db, leader)).Where(x => x.EndedUtc is null && x.EndsUtc > DateTime.UtcNow),
                x => Assert.Equal(Delegation.AccountDisabled, Delegation.Status(x, DateTime.UtcNow)));
            await db.ExecuteAsync("UPDATE dash.Person SET AccountEnabled = 1 WHERE Upn = @leader;", new { leader });
            Assert.NotNull(await Delegation.ValidAsync(db, sp, As(sibling), leader));

            /* A leader who can no longer open their lists: their view stops; an administrator's holds. */
            Assert.Contains("Shared", await Delegation.GiveAsync(db, leader, inside, 30, Delegation.AsLeader, leader, null, null));
            Assert.NotNull(await Delegation.ValidAsync(db, sp, As(inside), leader));
            await db.ExecuteAsync("DELETE FROM dash.RoleGrant WHERE Principal = @leader AND Note = N'delegation test';", new { leader });
            Assert.Null(await Delegation.ValidAsync(db, sp, As(inside), leader));
            Assert.NotNull(await Delegation.ValidAsync(db, sp, As(outside), leader));

            /* The leader's list has both, with who gave them. */
            var list = await Delegation.OnLeaderAsync(db, leader);
            Assert.Contains(list, x => x.GivenAs == Delegation.AsAdmin && x.Reason == "Covering a leave");
            Assert.Contains(list, x => x.GivenAs == Delegation.AsLeader && x.EndedUtc is not null);

            /* The database refuses past 90 days whatever the code says. */
            await Assert.ThrowsAnyAsync<Microsoft.Data.SqlClient.SqlException>(() => db.ExecuteAsync(
                "INSERT INTO dash.OrgDelegation (LeaderUpn, DelegateUpn, GivenByUpn, GivenAs, Reason, EndsUtc) VALUES (@leader, @outside, N'x', 'Admin', N'r', DATEADD(DAY, 91, SYSUTCDATETIME()));", new { leader, outside }));
            await Assert.ThrowsAnyAsync<Microsoft.Data.SqlClient.SqlException>(() => db.ExecuteAsync(
                "INSERT INTO dash.OrgDelegation (LeaderUpn, DelegateUpn, GivenByUpn, GivenAs, EndsUtc) VALUES (@leader, @outside, N'x', 'Admin', DATEADD(DAY, 9, SYSUTCDATETIME()));", new { leader, outside }));
        }
        finally
        {
            await db.ExecuteAsync("DELETE FROM dash.OrgDelegation WHERE DelegationId > @before; DELETE FROM dash.RoleGrant WHERE Principal = @leader AND Note = N'delegation test';", new { before, leader });
            /* The people were chosen enabled: as they were. */
            await db.ExecuteAsync("UPDATE dash.Person SET AccountEnabled = 1 WHERE Upn IN (@leader, @sibling, @outside); UPDATE dash.OrgClosure SET DescendantEnabled = 1 WHERE DescendantUpn = @sibling;", new { leader, sibling, outside });
        }
    }
}
