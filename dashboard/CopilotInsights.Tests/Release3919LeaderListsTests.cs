using System.Reflection;
using System.Runtime.CompilerServices;
using CopilotInsights.Infrastructure;
using CopilotInsights.Pages;
using CopilotInsights.Pages.Adhoc;
using CopilotInsights.Pages.Leadership;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Xunit;

namespace CopilotInsights.Tests;

/// <summary>
/// My people's usage (and Ad hoc User usage, which runs the same query) gains the columns a leader coaches with: when
/// a license started, weeks active, active days and interactions per week and per active day, use in Outlook, Teams,
/// Word, Excel and PowerPoint and with agents, the trend from the first half of the dates to the second, and whether
/// the person is a heavy user; the CSV a column per whole week. All from the summaries the refresh keeps, in the pass
/// that already read each person's days. My people's agents gains Ad hoc Agent usage's Agents choice.
/// </summary>
public class Release3919LeaderListsTests
{
    static string Root()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "dashboard", "CopilotInsights", "Pages"))) return d.FullName;
        throw new DirectoryNotFoundException("dashboard/CopilotInsights");
    }

    static string Source(params string[] path) => File.ReadAllText(Path.Combine([Root(), "dashboard", "CopilotInsights", .. path])).Replace("\r\n", "\n");

    static string Doc(string name) => File.ReadAllText(Path.Combine(Root(), "docs", name)).Replace("\r\n", "\n");

    static T Model<T>(string? query = null) where T : PageModel
    {
        var m = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
        var http = new DefaultHttpContext();
        if (query is not null) http.Request.QueryString = new QueryString(query);
        m.PageContext = new PageContext { HttpContext = http };
        return m;
    }

    static object? Get(object o, string name)
    {
        for (var t = o.GetType(); t is not null; t = t.BaseType)
            if (t.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly) is { } p) return p.GetValue(o);
        throw new MissingMemberException(o.GetType().Name, name);
    }

    /// <summary>A method of the page with no arguments, its own or a base page's (a private one too).</summary>
    static string Call(object o, string name)
    {
        for (var t = o.GetType(); t is not null; t = t.BaseType)
            if (t.GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly) is { } m) return (string)m.Invoke(o, null)!;
        throw new MissingMethodException(o.GetType().Name, name);
    }

    /* ---- Trend --------------------------------------------------------------------------------------------- */

    [Theory]
    [InlineData(0, 0, UserUsageModel.TrendNone)]
    [InlineData(0, 1, UserUsageModel.TrendNew)]
    [InlineData(5, 0, UserUsageModel.TrendStopped)]
    [InlineData(4, 5, UserUsageModel.TrendRising)]     // up exactly 25%
    [InlineData(100, 125, UserUsageModel.TrendRising)]
    [InlineData(100, 124, UserUsageModel.TrendSteady)]
    [InlineData(4, 4, UserUsageModel.TrendSteady)]
    [InlineData(100, 76, UserUsageModel.TrendSteady)]
    [InlineData(100, 75, UserUsageModel.TrendFalling)]  // down exactly 25%
    [InlineData(4, 3, UserUsageModel.TrendFalling)]
    [InlineData(1, 30, UserUsageModel.TrendRising)]
    public void Trend_compares_the_second_half_with_the_first(int first, int second, int expected) =>
        Assert.Equal(expected, UserUsageModel.Trend(first, second));

    [Fact]
    public void Trend_sql_is_the_same_rule_in_whole_numbers_and_sorts_picking_up_first()
    {
        var sql = UserUsageModel.TrendSql("f", "s");
        Assert.Equal($"CASE WHEN f = 0 AND s = 0 THEN {UserUsageModel.TrendNone} WHEN f = 0 THEN {UserUsageModel.TrendNew} WHEN s = 0 THEN {UserUsageModel.TrendStopped} " +
                     $"WHEN s * 4 >= f * 5 THEN {UserUsageModel.TrendRising} WHEN s * 4 <= f * 3 THEN {UserUsageModel.TrendFalling} ELSE {UserUsageModel.TrendSteady} END", sql);
        /* New, Rising, Steady, Falling, Stopped, then the blank ones: the order the Trend sort and the box's ranges rely on. */
        int[] order = [UserUsageModel.TrendNew, UserUsageModel.TrendRising, UserUsageModel.TrendSteady, UserUsageModel.TrendFalling, UserUsageModel.TrendStopped, UserUsageModel.TrendNone];
        Assert.Equal(order.OrderBy(x => x), order);
        Assert.Equal(["New", "Rising", "Steady", "Falling", "Stopped", null], order.Select(UserUsageModel.TrendName));
    }

    [Fact]
    public void Trend_box_offers_each_trend_and_picking_up_or_dropping_off()
    {
        var choices = UserUsageModel.TrendChoices.ToDictionary(c => c.Key);
        Assert.Equal((0, 99), (choices["all"].From, choices["all"].To));
        Assert.Equal((UserUsageModel.TrendNew, UserUsageModel.TrendRising), (choices["up"].From, choices["up"].To));
        Assert.Equal((UserUsageModel.TrendFalling, UserUsageModel.TrendStopped), (choices["down"].From, choices["down"].To));
        foreach (var (key, code) in new[] { ("new", 1), ("rising", 2), ("steady", 3), ("falling", 4), ("stopped", 5) })
            Assert.Equal((code, code), (choices[key].From, choices[key].To));

        foreach (var page in new PageModel[] { Model<MyPeopleModel>("?trend=down"), Model<UserUsageModel>("?trend=down") })
        {
            var boxes = Call(page, "OwnBoxes");
            Assert.Contains("name=\"trend\"", boxes);
            Assert.Contains("<option value=\"down\" selected>Falling or stopped</option>", boxes);
            Assert.Contains("trend", (IReadOnlyList<string>)Get(page, "OwnKeys")!);
        }
        Assert.Equal("all", Get(Model<MyPeopleModel>("?trend=sideways"), "TrendKey"));
        var tips = Source("Infrastructure", "FieldTips.cs");
        Assert.Contains("[\"/leadership/my-people|trend\"]", tips);
        Assert.Contains("[\"/adhoc/user-usage|trend\"]", tips);
        Assert.Contains("AND TrendCode BETWEEN @tlo AND @thi", Source("Pages", "Adhoc", "UserUsage.cs"));
    }

    /* ---- The days the weeks and the halves are counted over ---------------------------------------------- */

    [Fact]
    public void Ninety_days_to_a_thursday_hold_twelve_whole_weeks_and_two_halves_of_45_days()
    {
        var s = new UserUsageModel.Span(new DateTime(2026, 9, 5), new DateTime(2026, 12, 3));
        Assert.Equal(90, s.Days);
        Assert.Equal(new DateTime(2026, 9, 5), s.FirstSaturday);
        Assert.Equal(DayOfWeek.Saturday, s.FirstSaturday.DayOfWeek);
        Assert.Equal(new DateTime(2026, 11, 27), s.LastFriday);
        Assert.Equal(DayOfWeek.Friday, s.LastFriday.DayOfWeek);
        Assert.Equal(12, s.Weeks);
        var h = s.Halves!.Value;
        Assert.Equal((new DateTime(2026, 9, 5), new DateTime(2026, 10, 19), new DateTime(2026, 10, 20), new DateTime(2026, 12, 3)), h);
    }

    [Fact]
    public void An_odd_day_in_the_middle_is_left_out_and_short_spans_have_no_week()
    {
        var odd = new UserUsageModel.Span(new DateTime(2026, 11, 1), new DateTime(2026, 11, 3));
        Assert.Equal((new DateTime(2026, 11, 1), new DateTime(2026, 11, 1), new DateTime(2026, 11, 3), new DateTime(2026, 11, 3)), odd.Halves!.Value);
        Assert.Equal(0, odd.Weeks);
        /* Seven days from a Friday to a Thursday cut two weeks and hold none whole. */
        Assert.Equal(0, new UserUsageModel.Span(new DateTime(2026, 11, 27), new DateTime(2026, 12, 3)).Weeks);
        Assert.Equal(1, new UserUsageModel.Span(new DateTime(2026, 11, 21), new DateTime(2026, 11, 27)).Weeks);
        Assert.Null(new UserUsageModel.Span(new DateTime(2026, 11, 1), new DateTime(2026, 11, 1)).Halves);
        var none = new UserUsageModel.Span(new DateTime(2026, 12, 5), new DateTime(2026, 12, 3));
        Assert.False(none.Any);
        Assert.Equal(0, none.Weeks);
        Assert.Null(none.Halves);
        Assert.Empty(none.LastWeeks(UserUsageModel.CsvWeeks));
    }

    [Fact]
    public void The_csv_has_the_last_26_whole_weeks_at_most_oldest_first()
    {
        var two = new UserUsageModel.Span(new DateTime(2024, 12, 4), new DateTime(2026, 12, 3));
        Assert.Equal(103, two.Weeks);  // Saturday 7 Dec 2024 to Friday 27 Nov 2026
        var weeks = two.LastWeeks(UserUsageModel.CsvWeeks);
        Assert.Equal(26, UserUsageModel.CsvWeeks);
        Assert.Equal(26, weeks.Count);
        Assert.Equal(new DateTime(2026, 11, 27), weeks[^1]);
        Assert.Equal(new DateTime(2026, 11, 27).AddDays(-7 * 25), weeks[0]);
        Assert.All(weeks, w => Assert.Equal(DayOfWeek.Friday, w.DayOfWeek));
        Assert.Equal(12, new UserUsageModel.Span(new DateTime(2026, 9, 5), new DateTime(2026, 12, 3)).LastWeeks(26).Count);
        var page = Source("Pages", "Adhoc", "UserUsage.cs");
        /* Headed by the day the week starts, in the CSV only; the help says the cap. */
        Assert.Contains("\"Week from \" + f.AddDays(-6).ToString(\"yyyy-MM-dd\"", page);
        Assert.Contains("var csvWeeks = pg.ForExport ? span.LastWeeks(CsvWeeks) : [];", page);
        Assert.Contains("the last {CsvWeeks} at most", page);
    }

    [Fact]
    public void The_csv_weeks_come_as_a_row_a_person_and_fill_the_weeks_without_use_with_nought()
    {
        /* Three bits a week: week 1 has 5 days, week 3 has 3, week 13 (the first of the second number) 7, week 25 1. */
        long lo = (5L << 3) | (3L << 9), hi = 7L | (1L << 36);
        var days = UserUsageModel.WeekDaysOf(lo, hi, UserUsageModel.CsvWeeks);
        Assert.Equal([0, 5, 0, 3], days[..4]);
        Assert.Equal(7, days[13]);
        Assert.Equal(1, days[25]);
        Assert.Equal(16, days.Sum());
        Assert.Equal([0, 0], UserUsageModel.WeekDaysOf(0, 0, 2));
        /* Fewer weeks than the numbers carry: only those. */
        Assert.Equal([0, 5], UserUsageModel.WeekDaysOf(lo, hi, 2));
        Assert.True(UserUsageModel.CsvWeeks <= 2 * UserUsageModel.WeeksPerNumber);
        var page = Source("Pages", "Adhoc", "UserUsage.cs");
        Assert.Contains("SUM(CASE WHEN x.K < {WeeksPerNumber} THEN x.D * POWER(CAST(8 AS BIGINT), x.K) ELSE 0 END) AS Lo", page);
        Assert.DoesNotContain("STRING_AGG(CONCAT", page);
        Assert.Contains("WHERE p.Upn IN (SELECT Upn FROM #x WHERE {matches})", page);
    }

    /* ---- Apps, agents, heavy users: the rules the other pages use ------------------------------------------ */

    [Fact]
    public void The_app_columns_group_apps_as_usage_by_license_does_and_add_word_excel_and_powerpoint()
    {
        var cols = UserUsageModel.AppColumns.ToDictionary(c => c.Name, c => c.Apps);
        Assert.Equal(["Outlook", "Teams", "Word", "Excel", "PowerPoint"], UserUsageModel.AppColumns.Select(c => c.Name));
        Assert.Equal(CopilotInsights.Pages.Adoption.ByLicenseModel.CardApps.First(c => c.Name == "Teams").Apps, cols["Teams"]);
        Assert.Equal(CopilotInsights.Pages.Adoption.ByLicenseModel.CardApps.First(c => c.Name == "Outlook").Apps, cols["Outlook"]);
        Assert.Contains("Microsoft Teams", cols["Teams"]);
        var sql = UserUsageModel.AppSql();
        Assert.Contains("LEFT JOIN dash.ValueName AS vn ON vn.ColumnId = 2 AND vn.Value = a.App", sql);
        Assert.Contains("WHEN a.App IN (N'Teams', N'Microsoft Teams') OR vn.Name IN (N'Teams', N'Microsoft Teams') THEN 2", sql);
        Assert.Contains("WHEN a.App IN (N'PowerPoint') OR vn.Name IN (N'PowerPoint') THEN 5", sql);
        Assert.Contains("DELETE FROM #app WHERE G IS NULL;", sql);
    }

    [Fact]
    public void Every_new_measure_comes_from_the_summaries_never_from_each_interaction()
    {
        var page = Source("Pages", "Adhoc", "UserUsage.cs");
        /* For dates of one's own, one pass over each person's days carries the sums, the second half and the agents. */
        var own = UserUsageModel.DaysSql(null).Replace("\r\n", "\n");
        Assert.Equal(1, Count(own, "FROM dash.UserDay AS d\nWHERE d.DateKey BETWEEN @a0 AND @a1"));
        foreach (var part in new[] { "SUM(d.AgentInteractions) AS AgentInteractions", "COUNT(CASE WHEN d.DateKey BETWEEN @u0 AND @u1 THEN 1 END) AS SecondHalf" })
            Assert.Contains(part, own);
        Assert.DoesNotContain("dash.UserPeriod", own);
        Assert.DoesNotContain("d.Interactions = 0", own);
        /* For a period the refresh keeps, its totals, and the days once more only for the first day and the second half. */
        var kept = UserUsageModel.DaysSql(730).Replace("\r\n", "\n");
        Assert.Contains("FROM dash.UserPeriod AS up WHERE up.EndKey = @k1 AND up.Days = 730", kept);
        Assert.Equal(1, Count(kept, "FROM dash.UserDay AS d\nWHERE d.DateKey BETWEEN @a0 AND @a1"));
        Assert.Contains("SELECT d.UserKey, MIN(d.DateKey) AS FirstKey, COUNT(CASE WHEN d.DateKey BETWEEN @u0 AND @u1 THEN 1 END) AS SecondHalf\nINTO #h", kept);
        Assert.DoesNotContain("SUM(d.Interactions) AS Interactions", kept);
        /* Sessions on days without an interaction, which the period's totals count, are taken back out. */
        Assert.Contains("d.DateKey BETWEEN @a0 AND @k1 AND d.Interactions = 0", kept);
        Assert.Contains("-o.IdleSessions, -o.IdleMultiTurn", kept);
        Assert.Contains("FROM dash.UserDay AS d WHERE d.DateKey > @k1 AND d.DateKey <= @a1 AND d.Interactions > 0", kept);
        /* A period from the first day loaded: the first day from the refresh's per-person row, the days for the second half alone. */
        var whole = UserUsageModel.DaysSql(0, fromStart: true).Replace("\r\n", "\n");
        Assert.Contains("FROM dash.UserActivity AS ua WHERE ua.FirstActiveKey BETWEEN @a0 AND @a1", whole);
        Assert.Contains("FROM dash.UserDay AS d\nWHERE d.DateKey BETWEEN @u0 AND @u1 AND d.Interactions > 0", whole);
        Assert.Equal(0, Count(whole, "WHERE d.DateKey BETWEEN @a0 AND @a1"));
        Assert.DoesNotContain("dash.UserActivity", kept);
        /* The first half is the active days less the second half and the days outside both. */
        Assert.Contains("TrendSql(\"(ISNULL(t.ActiveDays, 0) - ISNULL(t.SecondHalf, 0) - ISNULL(o.Other, 0))\", \"ISNULL(t.SecondHalf, 0)\")", page);
        Assert.Contains("LEFT JOIN #o AS o ON o.UserKey = p.UserKey", page);
        /* The whole weeks' active days and interactions come with the weeks active, from the weekly totals. */
        Assert.Contains("SELECT uw.UserKey, COUNT(*) AS WeeksActive, SUM(CAST(uw.ActiveDays AS INT)) AS WeekDays, SUM(CAST(uw.Interactions AS BIGINT)) AS WeekInteractions", page);
        Assert.DoesNotContain("BETWEEN @w0 AND @w1 THEN", page);
        /* Weeks active from the weekly totals, the apps from the per-app period or days, a heavy user from the 30-day totals. */
        Assert.Contains("FROM dash.UserWeek AS uw", page);
        Assert.Contains("FROM dash.UserItemPeriod AS ip WHERE ip.EndKey = @k1 AND ip.Days = {c} AND ip.Kind = 'A'", page);
        Assert.Contains("FROM dash.UserItemDay AS ui WHERE ui.Kind = 'A' AND ui.DateKey BETWEEN @a0 AND @a1", page);
        /* Dates of one's own: the whole weeks from the weekly per-app totals, only the days either side from the days. */
        Assert.Contains("FROM dash.UserItemWeek AS uw\n      WHERE uw.Kind = 'A' AND uw.WeekEnding BETWEEN", page);
        Assert.Contains("ui.DateKey >= @a0 AND ui.DateKey < @w0", page);
        Assert.Contains("ui.DateKey > @w1 AND ui.DateKey <= @a1", page);
        Assert.Contains("LEFT JOIN {Ctx.PerPerson(30, \"@h0\")} AS hv ON hv.UserKey = p.UserKey", page);
        Assert.Contains("scope.Args.Add(\"h0\", ReportContext.Key(Ctx.End.AddDays(-29)));", page);
        Assert.Contains("scope.Args.Add(\"heavy\", Ctx.HeavyDays);", page);
        /* The interactions are read only before the refresh has built the per-app totals, as every page falls back. */
        Assert.Equal(1, Count(page, "FROM bi.FactInteraction"));
        Assert.Contains("if (!Ctx.Rollups)\n            return \"SELECT f.UserKey, f.AppKey AS Item", page);
        /* Weeks are bounded by date keys, not a datetime the date column would be converted to. */
        Assert.DoesNotContain("@wf0", page);
        /* The leader's organization is chosen as before: nothing here reads the closure or the viewer's sign-in. */
        Assert.DoesNotContain("OrgClosure", page);
        Assert.DoesNotContain("Viewer.Upn", page);
    }

    [Fact]
    public void Licensed_since_is_the_current_license_start_only_for_someone_licensed_today()
    {
        var page = Source("Pages", "Adhoc", "UserUsage.cs");
        Assert.Contains("CASE WHEN ld.UserKey IS NOT NULL AND du.AccountEnabled = 1", page);
        /* Today's license began by the period's end, or the cell stays blank: one taken away and given again later began after it. */
        Assert.Contains("AND du.LicensedSinceUtc < DATEADD(DAY, 1, CAST((SELECT dd.[Date] FROM bi.DimDate AS dd WHERE dd.DateKey = @lk) AS DATETIME2))", page);
        Assert.Contains("THEN du.LicensedSinceUtc END AS LicensedSince", page);
        Assert.Contains("r.LicensedSince?.Date", page);
    }

    /* ---- The columns, their help, and the emails ------------------------------------------------------------ */

    static readonly string[] Columns = ["Person", "Sign-in", "Department", "Manager", "Account", "Licensed at period end", "Licensed since", "Interactions", "Copilot Chat interactions",
        "Premium interactions", "Sessions", "Multi-turn sessions", "Active days", "Weeks active", "Active days per week", "Interactions per active day", "Interactions per week",
        "Outlook", "Teams", "Word", "Excel", "PowerPoint", "Agent interactions", "Trend", "Heavy user", "First use", "Last use"];

    [Fact]
    public void Every_column_has_help_saying_what_it_counts()
    {
        var page = Source("Pages", "Adhoc", "UserUsage.cs");
        /* Help is the column's own tip, or its glossary term's meaning where the term says it all. */
        foreach (var c in Columns.Except(UserUsageModel.AppColumns.Select(a => a.Name)))
            Assert.True(page.Contains($"[\"{c}\"] = ") || CopilotInsights.Infrastructure.Glossary.For(null, c) is not null, c);
        Assert.Contains("foreach (var (name, apps) in AppColumns)\n            tips[name] = ", page);
        Assert.Contains("Tips = tips,", page);
        Assert.Contains("KeepFirstColumn = true,", page);
        /* Headings in this order, the apps between Interactions per week and Agent interactions. */
        var at = Columns.Where(c => !UserUsageModel.AppColumns.Any(a => a.Name == c)).Select(c => page.IndexOf($"\"{c}\"", page.IndexOf("string[] headers = ", StringComparison.Ordinal), StringComparison.Ordinal)).ToList();
        Assert.All(at, i => Assert.True(i > 0));
        Assert.Equal(at.OrderBy(i => i), at);
    }

    [Fact]
    public void The_emails_stay_within_seven_columns_and_name_columns_the_lists_have()
    {
        var people = Model<MyPeopleModel>();
        Assert.Equal(["Person", "Department", "Licensed at period end", "Licensed since", "Interactions", "Active days", "Last use"], people.EmailColumns);
        Assert.All(people.EmailColumns, c => Assert.Contains(c, Columns));
        var agents = Model<MyAgentsModel>();
        Assert.Contains("Created or owned in your organization", agents.EmailColumns);
        Assert.True(people.EmailColumns.Count <= ReportEmail.ListColumns);
        Assert.True(agents.EmailColumns.Count <= ReportEmail.ListColumns);
    }

    [Fact]
    public void A_column_tip_sits_beside_the_sort_link_and_the_csv_keeps_the_heading_alone()
    {
        var t = new Table { Headers = ["Name", "Trend"], Tips = new Dictionary<string, string> { ["Trend"] = "Up or down." }, KeepFirstColumn = true };
        t.Rows.Add(["Avery Morgan", "Rising"]);
        t.Rows.Add(["Jordan Lee", "Steady"]);
        var html = t.Render().Value!;
        Assert.Contains("class=\"sortable keep-first\"", html);
        Assert.Contains("<button type=\"button\" class=\"sort\">Trend</button><button type=\"button\" class=\"infob\" data-tip=\"Up or down.\"", html);
        Assert.Contains("<button type=\"button\" class=\"sort\">Name</button></th>", html);
        Assert.StartsWith("\"Name\",\"Trend\"", t.ToCsv());
        Assert.DoesNotContain("Up or down", t.ToCsv());
        var css = Source("wwwroot", "site.css");
        Assert.Contains("table.keep-first th:first-child, table.keep-first td:first-child { position: sticky; left: 0;", css);
    }

    /* ---- My people's agents --------------------------------------------------------------------------------- */

    [Fact]
    public void My_peoples_agents_lists_agents_built_elsewhere_that_the_people_used()
    {
        var mine = Model<MyAgentsModel>();
        Assert.Equal("either", Get(mine, "Rel"));
        Assert.Contains("used", mine.Intro);
        Assert.Contains("wherever the agent was built", mine.Intro);
        var usage = Source("Pages", "Adhoc", "AgentUsage.cs");
        /* The agents only used are added for every page now that none is created or owned only. */
        Assert.Contains("{(OwnedOnly ? \"\" : UsedOnlySql)}", usage);
        /* Agent detail stays for viewers with the Agents section. */
        Assert.Contains("var detail = !OwnOrganization || Viewer.Sees(Sections.Agents);", usage);
        Assert.Contains("wherever it was built and whoever owns it", usage);
        Assert.Contains("[$\"Created or owned in {Who}\"] = ", usage);
    }

    [Fact]
    public void My_peoples_agents_names_no_creator_or_owner_outside_the_organization()
    {
        Assert.Equal("Outside your organization", AgentUsageModel.Outside);
        /* The list of one's own organization (or one shared): a creator or owner not among its people is not even read out. */
        var own = Call(Model<MyAgentsModel>(), "get_PeopleSql");
        Assert.Contains("CASE WHEN w.Creator IN (SELECT Upn FROM #people) THEN w.Creator END AS Creator", own);
        Assert.Contains("CASE WHEN COALESCE(w.Owner, al.Owner) IN (SELECT Upn FROM #people) THEN COALESCE(w.Owner, al.Owner) END AS Owner", own);
        Assert.Contains("AS CreatorOutside", own);
        Assert.Contains("AS OwnerOutside", own);
        /* Ad hoc reporting's Agent usage, for anyone in the directory, names them as before. */
        var adhoc = Call(Model<AgentUsageModel>(), "get_PeopleSql");
        Assert.StartsWith("w.Creator, COALESCE(w.Owner, al.Owner) AS Owner, CAST(0 AS BIT) AS CreatorOutside", adhoc);
        var page = Source("Pages", "Adhoc", "AgentUsage.cs");
        Assert.Contains("{TypeSql} AS AgentType, {PeopleSql}, i.Environment", page);
        /* Plain text in the page, the CSV and the email: no link, no name looked up. */
        Assert.Contains("r.CreatorOutside ? Outside : r.Creator is null ? null : PersonCell(owners(r.Creator), r.Creator)", page);
        Assert.Contains("r.OwnerOutside ? Outside : r.Owner is null ? null :", page);
        Assert.Contains("[\"Creator\"] = \"Who created the agent, as the agent workbook names them. Blank where the workbook does not say or does not list the agent.\" + outsideTip", page);
    }

    [Fact]
    public void Licensed_since_keeps_people_without_a_license_last_in_both_directions()
    {
        var sorts = (Dictionary<string, string>)typeof(UserUsageModel).GetField("Sorts", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        Assert.Equal(InsightsPage.SinceOrder("LicensedSince", "Name, Upn"), sorts["since"]);
        Assert.StartsWith("CASE WHEN LicensedSince IS NULL THEN 1 ELSE 0 END /* kept */, LicensedSince DESC", Paging.Reverse(sorts["since"]));
    }

    [Fact]
    public void The_csv_gives_weeks_active_and_the_whole_weeks_as_two_numbers()
    {
        Assert.Equal("Whole weeks in the period", UserUsageModel.WholeWeeks);
        var page = Source("Pages", "Adhoc", "UserUsage.cs");
        Assert.Contains("Headers = [.. headers[..(weeksAt + 1)], WholeWeeks, .. headers[(weeksAt + 1)..],", page);
        Assert.Contains("csv.Rows.Add([.. cells[..weeksAt], weeks > 0 ? r.WeeksActive : null, weeks > 0 ? weeks : null, .. cells[(weeksAt + 1)..],", page);
        /* The page keeps "n of N", in the column the CSV splits. */
        Assert.Contains("weeks > 0 ? $\"{r.WeeksActive} of {weeks}\" : null", page);
        Assert.Equal(13, Array.IndexOf(Columns, "Weeks active"));
    }

    [Fact]
    public void The_leader_lists_say_they_may_be_a_leaders_organization_shared_with_you()
    {
        foreach (var intro in new[] { Model<MyPeopleModel>().Intro, Model<MyAgentsModel>().Intro })
        {
            Assert.Contains("or of a leader's organization shared with you", intro);
            Assert.DoesNotContain("always of your own organization", intro);
        }
    }

    [Fact]
    public void The_guide_describes_the_new_columns_and_the_agents_choice()
    {
        var doc = Doc("DASHBOARD.md");
        foreach (var words in new[] { "Licensed since", "Weeks active", "Active days per week", "Interactions per active day", "Interactions per week",
                                      "Agent interactions", "Heavy user", "Rising", "Falling", "Stopped", "26", "Created, owned or used" })
            Assert.Contains(words, doc);
    }

    [Fact]
    public void The_first_half_is_the_active_days_less_the_second_half_and_the_days_outside_both()
    {
        /* As DaysSql counts it: the days outside both halves are before the first (none: the span starts at the first
           day loaded), the odd day in the middle, and any day after the span (one still loading). */
        foreach (var (from, to, extra) in new[] { (new DateTime(2026, 9, 1), new DateTime(2026, 9, 30), 0), (new DateTime(2026, 9, 1), new DateTime(2026, 10, 1), 0),
                                                 (new DateTime(2026, 9, 1), new DateTime(2026, 10, 1), 1), (new DateTime(2026, 9, 1), new DateTime(2026, 9, 1), 1) })
        {
            var span = new UserUsageModel.Span(from, to);
            var h = span.Halves;
            int Key(DateTime d) => ReportContext.Key(d);
            int t0 = h is { } a ? Key(a.From) : 0, t1 = h is { } b ? Key(b.To) : 0, u0 = h is { } c ? Key(c.From2) : 0, u1 = h is { } e ? Key(e.To2) : 0;
            var rng = new Random(span.Days + extra);
            var days = Enumerable.Range(0, span.Days + extra).Select(i => Key(from.AddDays(i))).Where(_ => rng.Next(3) > 0).ToList();
            var first = days.Count(k => k >= t0 && k <= t1);
            var second = days.Count(k => k >= u0 && k <= u1);
            var other = days.Count(k => k < t0 || (k > t1 && k < u0) || k > u1);
            Assert.Equal(first, days.Count - second - other);
        }
    }

    static int Count(string text, string part)
    {
        var n = 0;
        for (var i = text.IndexOf(part, StringComparison.Ordinal); i >= 0; i = text.IndexOf(part, i + part.Length, StringComparison.Ordinal)) n++;
        return n;
    }
}
