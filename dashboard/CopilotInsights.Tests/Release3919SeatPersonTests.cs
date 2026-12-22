using System.Reflection;
using System.Runtime.CompilerServices;
using Governance.Application.Queries;
using Governance.Domain;
using Governance.Web.Infrastructure;
using Governance.Web.Pages.Registry;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CopilotInsights.Tests;

/// <summary>
/// Seat holder details: one seat holder's use, opened from a name on the seat pages by the people who manage that line of
/// business's seats. Who may open it (a line's business owner or seat admins, a central seat role; nobody else), whom
/// (a holder of the viewer's lines, today or on a day of the period; one refusal for everyone else), privacy mode, none
/// of Person record's compliance items, and where a name leads (Person record, then this page, then text).
/// </summary>
public class Release3919SeatPersonTests
{
    static string Repo(params string[] path)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "CHANGELOG.md"))) dir = dir.Parent;
        return File.ReadAllText(Path.Combine([dir!.FullName, .. path])).Replace("\r\n", "\n");
    }
    static string Source(params string[] path) => Repo(["dashboard", "CopilotInsights", .. path]);

    static HashSet<string> Set(params string[] s) => new(s, StringComparer.OrdinalIgnoreCase);

    /// <summary>A person holding these roles in these lines of business.</summary>
    static WebPrincipal Holding(string role, params int[] lines) => new()
    {
        IsAuthenticated = true, AppRoles = Set(AppRoles.Registry),
        Roles = [.. lines.Select(l => new RoleGrant(role, ScopeTypes.FundingOwner, l))],
    };

    static WebPrincipal SeatAdmin(params int[] lines) => Holding(SeatAccess.LobSeatAdmin, lines);

    /// <summary>A central seat role: FinOps, the Platform Owner, an auditor (seats.view, central).</summary>
    static WebPrincipal CentralRole() => new() { IsAuthenticated = true, IsCentral = true, AppRoles = Set(AppRoles.Central), Permissions = Set(SeatAccess.View) };

    /// <summary>The page with nothing run, for this person, in or out of privacy mode, with an address.</summary>
    static SeatPersonModel Page(WebPrincipal who, bool privacy = false, string? query = null)
    {
        var m = (SeatPersonModel)RuntimeHelpers.GetUninitializedObject(typeof(SeatPersonModel));
        var http = new DefaultHttpContext { RequestServices = new ServiceCollection().AddSingleton(who).BuildServiceProvider() };
        if (query is not null) http.Request.QueryString = new QueryString(query);
        m.PageContext = new PageContext { HttpContext = http };
        typeof(CopilotInsights.Pages.InsightsPage).GetProperty("PrivacyMode")!.SetValue(m, privacy);
        return m;
    }

    static object? Call(object o, string name, params object?[] args)
    {
        for (var t = o.GetType(); t is not null; t = t.BaseType)
            if (t.GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly) is { } m) return m.Invoke(o, args);
        throw new MissingMethodException(o.GetType().Name, name);
    }

    static object? Get(object o, string name)
    {
        for (var t = o.GetType(); t is not null; t = t.BaseType)
            if (t.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly) is { } p) return p.GetValue(o);
        throw new MissingMemberException(o.GetType().Name, name);
    }

    static void Allow(SeatPersonModel m, bool may) =>
        typeof(SeatPersonModel).GetField("_may", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(m, may);

    static string? Refused(SeatPersonModel m) => ((Task<string?>)Call(m, "RefusalAsync")!).GetAwaiter().GetResult();

    /* ---- Who may open the page ---- */

    [Fact]
    public void A_lines_business_owner_or_seat_admins_or_a_central_seat_role_open_it_and_nobody_else()
    {
        Assert.Null(Refused(Page(SeatAdmin(7))));
        Assert.Null(Refused(Page(Holding(Roles.LobBusinessOwner, 7))));
        Assert.Null(Refused(Page(Holding(Roles.SharedServiceOwner, 7))));
        Assert.Null(Refused(Page(CentralRole())));

        /* No seat role: the registry section alone, another line role, a central role without seats.view, signed out. */
        foreach (var who in new[]
                 {
                     new WebPrincipal { IsAuthenticated = true, AppRoles = Set(AppRoles.Registry) },
                     Holding(Roles.DelegatedApprover, 7),
                     new WebPrincipal { IsAuthenticated = true, IsCentral = true, AppRoles = Set(AppRoles.Central) },
                     new WebPrincipal { IsAuthenticated = false, Roles = [new RoleGrant(SeatAccess.LobSeatAdmin, ScopeTypes.FundingOwner, 7)] },
                     new WebPrincipal(),
                 })
            Assert.Equal(SeatPersonModel.NoSeatRole, Refused(Page(who)));
        /* A seat admin's grant is for a line: one with no line given opens nothing. */
        Assert.Equal(SeatPersonModel.NoSeatRole, Refused(Page(new WebPrincipal { IsAuthenticated = true, Roles = [new RoleGrant(SeatAccess.LobSeatAdmin, ScopeTypes.FundingOwner, null)] })));
        Assert.Equal(SeatPersonModel.NoSeatRole, Refused(Page(new WebPrincipal { IsAuthenticated = true, Roles = [new RoleGrant(SeatAccess.LobSeatAdmin, ScopeTypes.Tenant, 7)] })));
    }

    [Fact]
    public void The_lines_are_the_viewers_own_and_a_central_seat_role_has_every_one()
    {
        var both = new WebPrincipal
        {
            IsAuthenticated = true,
            Roles = [new(SeatAccess.LobSeatAdmin, ScopeTypes.FundingOwner, 7), new(Roles.LobBusinessOwner, ScopeTypes.FundingOwner, 9), new(Roles.DelegatedApprover, ScopeTypes.FundingOwner, 11)],
        };
        Assert.Equal([7, 9], SeatPersonLinks.Lines(both).Order());
        Assert.False(SeatPersonLinks.Central(both));
        Assert.True(SeatPersonLinks.Central(CentralRole()));
        Assert.Empty(SeatPersonLinks.Lines(CentralRole()));
        Assert.True(SeatPersonLinks.HasSeatRole(CentralRole()));
    }

    [Fact]
    public void Privacy_mode_closes_the_page_for_everyone_seat_role_or_not()
    {
        Assert.False(Page(SeatAdmin(7)).AllowedInPrivacyMode);
        foreach (var who in new[] { SeatAdmin(7), CentralRole(), new WebPrincipal() })
            Assert.Equal(SeatPersonModel.PrivacyClosed, Refused(Page(who, privacy: true)));
        /* The same words as every page that names people. */
        Assert.Contains($"return \"{SeatPersonModel.PrivacyClosed}\";", Source("Pages", "InsightsPage.cs"));
    }

    [Fact]
    public void The_pages_own_rule_is_checked_with_the_others_on_the_page_its_download_and_its_email()
    {
        var page = Source("Pages", "InsightsPage.cs");
        Assert.Contains("if (Denied is null && await RefusalAsync() is { } own) Denied = own;", page);
        Assert.Contains("protected virtual Task<string?> RefusalAsync() => Task.FromResult<string?>(null);", page);
        /* After the role check and before anything is built: the download and the email go through PrepareAsync too. */
        Assert.True(page.IndexOf("if (Denied is null && await RefusalAsync()", StringComparison.Ordinal) > page.IndexOf("Denied = ViewingFor is not null ? Refusal(true)", StringComparison.Ordinal));
        Assert.Contains("if (!await PrepareAsync()) return Page();\n        await BuildAsync();", page);
    }

    /* ---- Whom ---- */

    [Fact]
    public void Someone_outside_the_viewers_lines_is_refused_with_the_words_given_to_a_sign_in_nobody_holds()
    {
        var other = SeatPersonModel.Refusal("peer@contoso.com");
        var unknown = SeatPersonModel.Refusal("nobody@contoso.com");
        Assert.Equal(other.Replace("peer@contoso.com", "X"), unknown.Replace("nobody@contoso.com", "X"));
        foreach (var word in new[] { "exist", "not found", "no Copilot records", "unknown", "another line" })
            Assert.DoesNotContain(word, other, StringComparison.OrdinalIgnoreCase);

        /* Not let through: no row is read for them, and the page's not-found answer is the same refusal. */
        var m = Page(SeatAdmin(7), query: "?upn=peer%40contoso.com");
        Allow(m, false);
        Assert.Null(Call(m, "WhoQuery", "peer@contoso.com"));
        Assert.Equal(SeatPersonModel.Refusal("peer@contoso.com"), ((Task<string>)Call(m, "NotFoundAsync", "peer@contoso.com")!).Result);
        /* The page itself: refused before anything is built. */
        var src = Source("Pages", "Workbench", "Registry", "SeatPerson.cshtml.cs");
        var refused = src[src.IndexOf("if (!_may)", StringComparison.Ordinal)..src.IndexOf("await base.BuildAsync();", StringComparison.Ordinal)];
        Assert.Contains("Notice = Refusal(upn);", refused);
        Assert.Contains("return;", refused);
        /* And kept in the audit log as a refusal, the download's too. */
        Assert.Contains("await S.Audit.WriteAsync(Viewer, \"Denied\", Request.Path, Ctx.ScopeLabel, $\"not a seat holder of the viewer's lines{Request.QueryString}\");", refused);

        /* Let through: their own row, by sign-in, with no part of the organization in it (the seat role is the scope). */
        Allow(m, true);
        var q = ((string FromWhere, object Args)?)Call(m, "WhoQuery", "peer@contoso.com");
        Assert.Equal("FROM bi.DimUser AS du WHERE du.UserPrincipalName = @upn", q!.Value.FromWhere);
        Assert.NotEqual(SeatPersonModel.Refusal("peer@contoso.com"), ((Task<string>)Call(m, "NotFoundAsync", "peer@contoso.com")!).Result);
    }

    [Fact]
    public void Whom_is_one_keyed_query_holders_today_in_the_viewers_lines_or_on_a_day_of_the_period()
    {
        var sql = SeatPersonLinks.MaySql.Replace("\r\n", "\n");
        /* The person by sign-in: the seat read's and the Workbench's own, to the directory object, an active Copilot seat. */
        Assert.Contains("WHERE s.UserPrincipalName = @upn AND s.State IN ('Active','ActiveWithError')", sql);
        Assert.Contains("WHERE p.UserPrincipalName = @upn AND s.State IN ('Active','ActiveWithError');", sql);
        Assert.Contains("k.Kind = 'COPILOT_ADDON' AND k.IsActive = 1", sql);
        /* Today: in the tracking group of one of the viewer's lines, by the member key. A central role: any seat. */
        Assert.Contains("JOIN intg.GroupMember AS gm ON gm.GroupId = gk.GroupKey AND gm.MemberObjectId = w.MemberObjectId", sql);
        Assert.Contains("WHERE g.Purpose = 'LOB_TRACKING' AND g.EffectiveTo IS NULL AND gk.GroupKey IS NOT NULL\n                  AND g.FundingOwnerId IN (SELECT l.FundingOwnerId FROM @lines AS l)", sql);
        Assert.Contains("IF @all = 1 AND EXISTS (SELECT 1 FROM @who) SET @may = 1;", sql);
        /* Earlier in the period: a kept span that overlaps it, in one of the viewer's lines (any, for a central role). */
        Assert.Contains("WHERE sp.UserPrincipalName = @upn AND sp.FirstDay <= @to AND sp.LastDay >= @from\n                                    AND (@all = 1 OR sp.FundingOwnerId IN (SELECT l.FundingOwnerId FROM @lines AS l))", sql);
        /* A Workbench database not yet upgraded: no spans, today's holders only. */
        Assert.Contains("IF @may = 0 AND OBJECT_ID(N'intg.SeatHolderSpan', N'U') IS NOT NULL", sql);
        /* Never a list of holders: no seat-holder function, no scan of every line's members, no SELECT *. */
        foreach (var scan in new[] { "fn_SeatHolders", "SELECT *", "LIKE", "UPPER(", "LOWER(" })
            Assert.DoesNotContain(scan, sql);

        /* The keys it seeks on, added with the table that keeps the spans. */
        var schema = Repo("governance", "src", "Governance.Database", "Scripts", "070-seats.sql");
        Assert.Contains("CREATE INDEX IX_SeatHolder_Upn ON intg.SeatHolder (UserPrincipalName) INCLUDE (SkuId, State);", schema);
        Assert.Contains("CONSTRAINT PK_SeatHolderSpan PRIMARY KEY (FundingOwnerId, MemberObjectId, FirstDay)", schema);
        Assert.Contains("CREATE INDEX IX_SeatHolderSpan_Upn ON intg.SeatHolderSpan (UserPrincipalName, FundingOwnerId) INCLUDE (FirstDay, LastDay);", schema);
        /* Only grown: each guarded, nothing dropped. */
        Assert.Contains("IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_SeatHolder_Upn' AND object_id = OBJECT_ID('intg.SeatHolder'))", schema);
        Assert.Contains("IF OBJECT_ID('intg.SeatHolderSpan') IS NULL\nCREATE TABLE intg.SeatHolderSpan", schema);
        Assert.Contains("IF OBJECT_ID('intg.SeatHolderSpanDay') IS NULL\nCREATE TABLE intg.SeatHolderSpanDay", schema);
        var added = schema[schema.IndexOf("IX_SeatHolder_Upn", StringComparison.Ordinal)..];
        added = added[..(added.IndexOf("SeatHolderSpanDay_Updated", StringComparison.Ordinal) + 30)];
        Assert.DoesNotContain("DROP ", added.ToUpperInvariant());
    }

    [Fact]
    public void Nobody_without_a_seat_role_reaches_the_query_and_a_seat_admin_asks_for_their_own_lines_only()
    {
        var src = Source("Workbench", "SeatPersonLinks.cs");
        Assert.Contains("if (!central && lines.Count == 0) return false;", src);
        Assert.Contains("all = central,\n            ids = System.Text.Json.JsonSerializer.Serialize(lines.Order().ToArray()),", src);
        /* The lines come from the signed-in person's own Workbench roles, never from the address. */
        Assert.DoesNotContain("Request.Query", src);
        var page = Source("Pages", "Workbench", "Registry", "SeatPerson.cshtml.cs");
        Assert.Contains("else if (SeatPersonLinks.Central(me)) _may = await SeatPersonLinks.MayOpenAsync(workbench, me, upn, from, to);", page);
        Assert.Contains("_held = SeatPersonLinks.Clip(await SeatPersonLinks.HeldAsync(workbench, me, upn, DateTime.UtcNow), from, to < last ? to : last);\n                _may = _held.Count > 0;", page);
        Assert.Contains("if (lines.Count == 0) return [];", src);
    }

    /* ---- Which days a line's own roles see ---- */

    static readonly DateTime D2000 = new(2000, 1, 1);
    static (DateTime, DateTime) R(int m0, int d0, int m1, int d1) => (new DateTime(2026, m0, d0), new DateTime(2026, m1, d1));

    [Fact]
    public void All_the_data_is_kept_to_the_days_the_person_held_a_seat_in_the_viewers_lines()
    {
        /* One day in March, as the seat reads kept it: dates=all (2000-01-01 to the data's last day) shows that day only. */
        var held = SeatPersonLinks.Merge([R(3, 10, 3, 10)]);
        Assert.Equal([R(3, 10, 3, 10)], SeatPersonLinks.Clip(held, D2000, new DateTime(2026, 12, 4)));
        Assert.Equal("10 Mar 2026", SeatPersonModel.HeldDays(SeatPersonLinks.Clip(held, D2000, new DateTime(2026, 12, 4))));
        /* A period that misses it: nothing, so the page refuses with the one refusal. */
        Assert.Empty(SeatPersonLinks.Clip(held, new DateTime(2026, 4, 1), new DateTime(2026, 12, 4)));
        /* The queries read the person's rows by key and the days' outer range, then only the days held. */
        Assert.Equal("[{\"k0\":20260310,\"k1\":20260310}]", SeatPersonModel.HeldKeys(held));
    }

    [Fact]
    public void A_new_holder_shows_no_day_before_joining()
    {
        /* Joined on 25 Nov and still holds it (the current span runs on to today, 21 Dec): the 90 days chosen show from 25 Nov only. */
        var held = SeatPersonLinks.Merge([R(11, 25, 12, 20), R(11, 25, 12, 21)]);
        Assert.Equal([R(11, 25, 12, 4)], SeatPersonLinks.Clip(held, new DateTime(2026, 9, 6), new DateTime(2026, 12, 4)));
        /* Joined after the data's last day: no day to show, refused. */
        Assert.Empty(SeatPersonLinks.Clip(SeatPersonLinks.Merge([R(12, 21, 12, 21)]), new DateTime(2026, 9, 6), new DateTime(2026, 12, 4)));
    }

    [Fact]
    public void A_gap_between_two_spans_is_not_shown()
    {
        var held = SeatPersonLinks.Merge([R(11, 15, 11, 20), R(10, 1, 10, 10), R(10, 5, 10, 8)]);
        Assert.Equal([R(10, 1, 10, 10), R(11, 15, 11, 20)], held);
        Assert.Equal([R(10, 3, 10, 10), R(11, 15, 11, 18)], SeatPersonLinks.Clip(held, new DateTime(2026, 10, 3), new DateTime(2026, 11, 18)));
        Assert.Equal("3 Oct 2026 to 10 Oct 2026, 15 Nov 2026 to 18 Nov 2026", SeatPersonModel.HeldDays(SeatPersonLinks.Clip(held, new DateTime(2026, 10, 3), new DateTime(2026, 11, 18))));
        Assert.Equal("[{\"k0\":20261001,\"k1\":20261010},{\"k0\":20261115,\"k1\":20261120}]", SeatPersonModel.HeldKeys(held));
        /* Days that touch are one stretch; a day apart is two. */
        Assert.Equal([R(10, 1, 10, 20)], SeatPersonLinks.Merge([R(10, 1, 10, 10), R(10, 11, 10, 20)]));
        Assert.Equal(2, SeatPersonLinks.Merge([R(10, 1, 10, 10), R(10, 12, 10, 20)]).Count);

        /* Every figure, the chart, the list and the download are read through the days held, and say so. */
        var page = Source("Pages", "Workbench", "Registry", "SeatPerson.cshtml.cs");
        var build = page[page.IndexOf("async Task BuildHeldAsync", StringComparison.Ordinal)..];
        Assert.Equal(3, build.Split("{HeldTable}").Length - 1);
        Assert.Contains("JOIN @held AS h ON ud.DateKey BETWEEN h.k0 AND h.k1\nWHERE ud.UserKey = @key AND ud.DateKey BETWEEN @k0 AND @k1", build);
        Assert.Contains("JOIN @held AS h ON f.DateKey BETWEEN h.k0 AND h.k1", build);
        Assert.Contains("WHERE f.UserKey = @key AND f.DateKey BETWEEN @k0 AND @k1", build);
        Assert.Contains("CsvTable = t;", build);
        Assert.DoesNotContain("DirectoryHistory", build);
        Assert.DoesNotContain("base.BuildAsync", build);
        Assert.Contains("Shows only the days they held a Copilot seat in your line of business: {E(HeldDays(held))}", page);
        Assert.Contains("INSERT INTO @held (k0, k1) SELECT j.k0, j.k1 FROM OPENJSON(@ranges) WITH (k0 int '$.k0', k1 int '$.k1') AS j;", page);
    }

    [Fact]
    public void Today_counts_for_a_holder_today_and_the_query_stays_keyed()
    {
        var sql = SeatPersonLinks.HeldSql.Replace("\r\n", "\n");
        Assert.Contains("WHERE sp.UserPrincipalName = @upn AND sp.FundingOwnerId IN (SELECT l.FundingOwnerId FROM @lines AS l);", sql);
        /* A holder today: from the first day of the span the latest read carried on, else today only. */
        Assert.Contains("WHERE sp.FundingOwnerId = n.FundingOwnerId AND sp.MemberObjectId = n.MemberObjectId AND sp.LastDay >= @read\n                 ORDER BY sp.FirstDay DESC) AS cur;", sql);
        Assert.Contains("INSERT INTO @held (FirstDay, LastDay) SELECT NULL, NULL FROM @now;", sql);
        Assert.Contains("return Merge(rows.Select(r => ((r.First ?? today).Date, (r.Last ?? today).Date)));", Source("Workbench", "SeatPersonLinks.cs"));
        foreach (var scan in new[] { "fn_SeatHolders", "SELECT *", "LIKE", "UPPER(", "LOWER(" })
            Assert.DoesNotContain(scan, sql);
    }

    [Fact]
    public void A_lines_own_roles_read_it_top_down_as_Person_record_with_the_record_folded_at_the_foot()
    {
        var page = Source("Pages", "Workbench", "Registry", "SeatPerson.cshtml.cs");
        var build = page[page.IndexOf("async Task BuildHeldAsync", StringComparison.Ordinal)..];
        build = build[..build.IndexOf("static readonly (string Label, string Help)[] SummaryFields", StringComparison.Ordinal)];
        /* Who the person is first, then the chart, then the interactions, and the record last. */
        int At(string s) { var i = build.IndexOf(s, StringComparison.Ordinal); Assert.True(i >= 0, s); return i; }
        Assert.True(At("Panels.Add(new(\"Summary\"") < At("Panels.Add(new(\"Use over time\""));
        Assert.True(At("Panels.Add(new(\"Use over time\"") < At("Panels.Add(new(\"Interactions\""));
        Assert.True(At("Panels.Add(new(\"Interactions\"") < At("Panels.Add(new(\"Directory and license\", FoldedRecord(record)"));
        Assert.Equal(4, build.Split("Panels.Add(").Length - 1);
        /* What it leaves out: the directory history, the first day in Copilot's records, and any last use outside the days held. */
        Assert.DoesNotContain("First seen", build);
        Assert.DoesNotContain("UserActivity", build);
        var last = build[build.IndexOf("var lastUsed", StringComparison.Ordinal)..build.IndexOf("Panels.Add(new(\"Summary\"", StringComparison.Ordinal)];
        Assert.Contains("JOIN @held AS h ON ud.DateKey BETWEEN h.k0 AND h.k1", last);
        Assert.Contains("(\"Last used on the days held\",", page);

        /* The fold is closed to begin with and says what is inside. */
        var fold = (Microsoft.AspNetCore.Html.HtmlString)typeof(SeatPersonModel).GetMethod("FoldedRecord", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, [new Microsoft.AspNetCore.Html.HtmlString("<table></table>")])!;
        Assert.StartsWith("<details class=\"fold\"><summary>Show every field held of them:", fold.Value);
        Assert.DoesNotContain(" open", fold.Value);
        Assert.EndsWith("<table></table></details>", fold.Value);
    }

    [Fact]
    public void A_central_seat_role_keeps_the_period_chosen()
    {
        /* No days held are worked out for them: the period, Person details' panels, nothing beside the period. */
        var central = Page(CentralRole());
        Assert.Null(central.BesidePeriod);
        var page = Source("Pages", "Workbench", "Registry", "SeatPerson.cshtml.cs");
        Assert.Contains("if (_held is { } held) await BuildHeldAsync(upn, held);\n        else await base.BuildAsync();", page);
        Assert.True(page.IndexOf("else if (SeatPersonLinks.Central(me))", StringComparison.Ordinal) < page.IndexOf("_held = SeatPersonLinks.Clip(", StringComparison.Ordinal));
        /* A line's own role: the days, beside the period. */
        var line = Page(SeatAdmin(7));
        typeof(SeatPersonModel).GetField("_held", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(line, (IReadOnlyList<(DateTime, DateTime)>)[R(11, 15, 11, 20)]);
        Assert.Contains("Shows only the days they held a Copilot seat in your line of business: 15 Nov 2026 to 20 Nov 2026", line.BesidePeriod!.Value);
    }

    [Fact]
    public void Who_held_a_seat_is_kept_as_spans_of_days_at_each_seat_read()
    {
        var sync = Repo("governance", "src", "Governance.Application", "Integrations", "SeatSyncService.cs");
        Assert.Contains("await Seats.SeatHolderSpans.RecordAsync(uow, clock.UtcNow);", sync);
        var spans = Repo("governance", "src", "Governance.Application", "Seats", "SeatHolderSpans.cs");
        /* A span carries on from the last read day only, so a day with no seat ends it; a second read on a day changes nothing. */
        Assert.Contains("DECLARE @prev date = (SELECT MAX(Day) FROM intg.SeatHolderSpanDay WHERE Day < @day);", spans);
        Assert.Contains("WHERE @prev IS NOT NULL AND sp.LastDay >= @prev AND sp.LastDay < @day", spans);
        Assert.Contains("WHERE t.FundingOwnerId = sp.FundingOwnerId AND t.MemberObjectId = sp.MemberObjectId AND t.LastDay >= @day);", spans);
        Assert.Contains("IF OBJECT_ID(N'intg.SeatHolderSpan', N'U') IS NULL OR OBJECT_ID(N'intg.SeatHolderSpanDay', N'U') IS NULL RETURN;", spans);
    }

    [Fact]
    public void Someone_who_held_a_seat_earlier_in_the_period_is_asked_about_over_the_period_the_seat_list_carried()
    {
        var m = Page(SeatAdmin(7), query: "?upn=avery.morgan%40contoso.com&from=2026-11-01&to=2026-11-28");
        Assert.Equal((new DateTime(2026, 11, 1), new DateTime(2026, 11, 28)), m.SeatDays());
        /* A To before the From is the From, as Person record reads it. */
        Assert.Equal((new DateTime(2026, 11, 28), new DateTime(2026, 11, 28)), Page(SeatAdmin(7), query: "?upn=a%40contoso.com&from=2026-11-28&to=2026-11-01").SeatDays());
    }

    /* ---- What it shows ---- */

    [Fact]
    public void It_shows_none_of_Person_records_compliance_items_and_no_box_to_type_a_name_into()
    {
        var m = Page(SeatAdmin(7));
        Assert.Equal(false, Get(m, "ComplianceItems"));
        Assert.Null(Call(m, "WhoseRecord", "avery.morgan@contoso.com"));
        Assert.Equal(CopilotInsights.Data.LookupKind.None, m.Lookup);
        Assert.Null(m.RequiredRole);
        Assert.Equal("Seat holder details", m.Title);
        Assert.IsAssignableFrom<CopilotInsights.Pages.Compliance.PersonModel>(m);
        /* Person record's compliance columns and card come only with ComplianceItems (LeadershipPeopleTweaksTests). */
        var person = Source("Pages", "PeopleReports.cs");
        Assert.Contains("if (ComplianceItems)\n                Kpis.Add(new(\"With a security signal\"", person);
        Assert.Contains("@page \"/workbench/Registry/Seats/Person\"", Source("Pages", "Workbench", "Registry", "SeatPerson.cshtml"));
        Assert.Equal("/workbench/Registry/Seats/Person", SeatPersonModel.PagePath);
    }

    [Fact]
    public void It_is_not_in_the_menu_and_not_sent_by_email()
    {
        Assert.DoesNotContain(CopilotInsights.Pages.Nav.Groups.SelectMany(g => g.Pages), p => p.Path.Equals(SeatPersonLinks.PagePath, StringComparison.OrdinalIgnoreCase));
        Assert.Null(CopilotInsights.Data.Subscriptions.Report(SeatPersonLinks.PagePath));
        /* Allowed in seats-only mode: under the seat pages' own prefix. */
        Assert.StartsWith("/workbench/Registry/Seats", SeatPersonLinks.PagePath);
    }

    /* ---- Where a name leads ---- */

    [Fact]
    public void A_name_opens_Person_record_then_Seat_holder_details_then_stays_text()
    {
        DateTime from = new(2026, 11, 1), to = new(2026, 11, 28);
        const string upn = "avery.morgan@contoso.com";
        var record = new SeatPersonLinks.Choice(true, false, new HashSet<int>());
        var line7 = new SeatPersonLinks.Choice(false, false, new HashSet<int> { 7 });
        var central = new SeatPersonLinks.Choice(false, true, new HashSet<int>());

        /* Person record first, whoever's line it is. */
        Assert.Equal("/compliance/person?upn=avery.morgan%40contoso.com&from=2026-11-01&to=2026-11-28", record.Href(upn, false, from, to));
        Assert.Equal("/compliance/person?upn=avery.morgan%40contoso.com&from=2026-11-01&to=2026-11-28", new SeatPersonLinks.Choice(true, false, new HashSet<int> { 7 }).Href(upn, true, from, to));
        /* Then Seat holder details, for a holder of a line the viewer manages, over the same days. */
        Assert.True(line7.Manages(7));
        Assert.Equal("/workbench/Registry/Seats/Person?upn=avery.morgan%40contoso.com&from=2026-11-01&to=2026-11-28", line7.Href(upn, line7.Manages(7), from, to));
        /* Else text: another line, the seats no line claims, no sign-in. */
        Assert.False(line7.Manages(9));
        Assert.Null(line7.Href(upn, line7.Manages(9), from, to));
        Assert.False(line7.Manages(null));
        Assert.Null(line7.Href(null, true, from, to));
        Assert.Null(line7.Href("not-a-sign-in", true, from, to));
        Assert.Null(SeatPersonLinks.Choice.None.Href(upn, SeatPersonLinks.Choice.None.Manages(7), from, to));
        /* A central seat role manages every line, and the seats no line claims. */
        Assert.True(central.Manages(9) && central.Manages(null));
        Assert.NotNull(central.Href(upn, central.Manages(null), from, to));

        /* Privacy mode: no line, so Person record (open in privacy mode) or text. */
        var links = Source("Workbench", "SeatPersonLinks.cs");
        Assert.Contains("return privacy ? new Choice(record, false, NoLines) : new Choice(record, Central(p), Lines(p));", links);
        Assert.Contains("privacy = true;", links);
    }

    [Fact]
    public void Every_seat_list_that_names_holders_links_them_this_way()
    {
        var seats = Source("Pages", "Workbench", "Registry", "Seats.cshtml.cs");
        /* A line's people and its reclaims, its Copilot Studio list: a holder with a seat in this line. */
        Assert.Contains("Links.Href(UpnOf(h), h.HasSeat && Links.Manages(D.FundingOwnerId), UsePeriod.From, UsePeriod.To)", seats);
        Assert.Contains("public string? ReclaimHref(SeatReclaimRow r) => HoldersByPerson.TryGetValue(r.PersonId, out var h) ? RecordHref(h) : null;", seats);
        Assert.Contains("return Links.Href(r.Upn, r.Holder.HasSeat && Links.Manages(D.FundingOwnerId), from, to);", seats);
        /* The seats no line claims: central seat roles only. */
        Assert.Contains("return Links.Href(UpnOf(h), Links.Manages(null), from, to);", seats);
        var reports = Source("Pages", "Workbench", "SeatReports", "SeatAudit.cshtml.cs");
        Assert.Contains("return Links.Href(r.Upn, Links.Manages(r.FundingOwnerId), from, to);", reports);
        Assert.Contains("return Links.Href(UpnOf(r), r.HasSeat && (Links.Central || r.In(Links.Lines, [])), from, to);", reports);

        Assert.Contains("@if (Model.RecordHref(h) is string rec) { <a href=\"@rec\">@Model.NameOf(h)</a> } else { @Model.NameOf(h) }", Source("Pages", "Workbench", "Registry", "Seats.cshtml"));
        Assert.Contains("@if (Model.ReclaimHref(r) is string rec) { <a href=\"@rec\">@r.DisplayName</a> } else { @r.DisplayName }", Source("Pages", "Workbench", "Registry", "SeatLob.cshtml"));
        Assert.Contains("@if (Model.PersonHref(r) is string rec) { <a href=\"@rec\">@Model.NameOf(r)</a> } else { @Model.NameOf(r) }", Source("Pages", "Workbench", "SeatReports", "SeatMultipleGroups.cshtml"));
        Assert.Contains("@if (Model.PersonHref(r) is string rec) { <a href=\"@rec\">@r.Name</a> } else { @r.Name }", Source("Pages", "Workbench", "SeatReports", "SeatAuditDetail.cshtml"));
    }

    [Fact]
    public void The_guides_say_where_it_is_reached_from()
    {
        var dashboard = Repo("docs", "DASHBOARD.md");
        Assert.Contains("Seat holder details", dashboard);
        Assert.Contains("/workbench/Registry/Seats/Person", dashboard);
        Assert.Contains("A line's own roles see only the days the person held a seat in their line of business", dashboard);
        var ops = Repo("docs", "OPERATIONS.md");
        Assert.Contains("intg.SeatHolderSpan", ops);
    }

    [Fact]
    public void A_seat_role_admits_its_holder_to_the_page_without_a_dashboard_grant()
    {
        /* A line's seat admins reach it from Workbench lists their seat role opens; the dashboard's levels and grants must
           not refuse them first. The seat check still decides which holders and days they see. */
        var page = Source("Pages", "Workbench", "Registry", "SeatPerson.cshtml.cs");
        Assert.Contains("protected override bool AdmitsOwnWay => SeatPersonLinks.HasSeatRole(Me);", page);
        var basePage = Source("Pages", "InsightsPage.cs");
        Assert.Contains("protected virtual bool AdmitsOwnWay => false;", basePage);
        Assert.Contains("!Viewer.Admitted && !AdmitsOwnWay &&", basePage);
        Assert.Contains("!SeatPersonLinks.HasSeatRole(Me) ? NoSeatRole", page);
    }
}
