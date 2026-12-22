using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using CopilotInsights.Charts;
using CopilotInsights.Data;
using CopilotInsights.Infrastructure;
using CopilotInsights.Pages;
using CopilotInsights.Pages.Weekly;
using Xunit;
using GrantRow = CopilotInsights.Infrastructure.ViewerService.GrantRow;

namespace CopilotInsights.Tests;

/// <summary>
/// The Weekly report: a section and a role of that name, the weekly Copilot email's figures for any week as they were
/// emailed (audit.WeeklyReportSnapshot) or worked out again, in the email's words, and a workbook for Excel written
/// without a library.
/// </summary>
public class Release3919WeeklyReportTests
{
    static string Repo(params string[] path)
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine([d.FullName, .. path]))) return File.ReadAllText(Path.Combine([d.FullName, .. path])).Replace("\r\n", "\n");
        throw new FileNotFoundException(string.Join('/', path));
    }

    static GrantRow Role(string role, string? pages = null, bool wide = false) => new("avery.morgan@contoso.com", "User", role, pages, wide, null);

    static GrantRow Section(string keys, bool wide = false, bool named = false) => new("avery.morgan@contoso.com", "User", Roles.Sections, null, wide, null, keys, named);

    /// <summary>A viewer as ViewerService builds one: their grants, what full administrators have besides, and the level limit (3).</summary>
    static Viewer V(int? level, bool inDirectory, params GrantRow[] grants)
    {
        var a = AccessRules.WithAdminSections(AccessRules.Resolve(grants));
        return new()
        {
            WindowsName = @"CONTOSO\avery", Upn = "avery.morgan@contoso.com", Level = level, InDirectory = inDirectory, Roles = a.Roles, AdminPaths = a.Paths,
            SectionKeys = a.Sections, OrgWideSections = a.OrgWideSections, NamedSectionKeys = a.NamedSections, OrgWideRoles = a.OrgWideRoles,
            MaxLevel = 3, Admitted = AccessRules.MayUseDashboard(level, a.Roles, 3),
        };
    }

    static bool InMenu(Viewer v) => Nav.For(v).Any(g => g.Key == Sections.WeeklyReport && g.Pages.Any(p => p.Path == Nav.WeeklyReport));

    /// <summary>
    /// Whether the page lets a viewer in, by its two gates in the order the page checks them: admitted to the dashboard (or,
    /// for a page open to administrators, any administrator), then its section granted to them.
    /// </summary>
    static bool Opens(Viewer v)
    {
        var page = (WeeklyReportModel)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(WeeklyReportModel));
        return (v.Admitted || page.OpenToAdmins && v.AnyAdmin) && Nav.SectionOpen(Nav.WeeklyReport, v);
    }

    /* ---- The section and the role ---------------------------------------------------------------------------- */

    [Fact]
    public void The_section_and_the_role_are_both_named_Weekly_report()
    {
        Assert.Contains(Roles.WeeklyReport, Roles.All);
        Assert.Equal("Weekly report", Roles.Title(Roles.WeeklyReport));
        Assert.Contains("opens no other section", Roles.Describe[Roles.WeeklyReport]);
        var s = Sections.Find(Sections.WeeklyReport)!;
        Assert.Equal("Weekly report", s.Name);
        Assert.True(s.AlwaysWide);
        Assert.True(s.Admins);
        Assert.Null(s.NamedRole);
        Assert.Equal([Sections.WeeklyReport], Sections.OfRole(Roles.WeeklyReport));
        var g = Assert.Single(Nav.Groups, g => g.Key == Sections.WeeklyReport);
        Assert.Equal("Weekly report", g.Persona);
        Assert.Equal(Roles.WeeklyReport, g.Role);
        var page = Assert.Single(g.Pages);
        Assert.Equal(("Weekly report", "/weekly-report"), (page.Title, page.Path));
        Assert.Equal(Nav.WeeklyReport, page.Path);
        /* In the reports, A to Z, given as its role in Access and in profiles, never as a section box. */
        Assert.Equal(SiteMenu.Part.Reports, SiteMenu.PartOf(g));
        Assert.True(Pages.Admin.SectionPicker.GivenAsRole(Sections.WeeklyReport));
        Assert.DoesNotContain("value=\"weekly-report\"", Pages.Admin.SectionPicker.Boxes(new HashSet<string>()));
        /* Known everywhere a role or a section must be: the database's checks, the conversion of older grants, the task that grants roles. */
        Assert.Contains("'WeeklyReport'", Repo("sql", "Create-CopilotDashboardSchema.sql"));
        Assert.Contains("(16, 'weekly-report', NULL)", Repo("sql", "Create-CopilotDashboardProcedure.sql"));
        Assert.Contains("'AdhocReporting', 'WeeklyReport')][string] $Role", Repo("tools", "Invoke-CopilotMaintenance.ps1"));
        Assert.Contains("offered.Add(Roles.WeeklyReport);", Repo("dashboard", "CopilotInsights", "Pages", "Admin", "Admin.cs"));
        Assert.Contains("editable.Add(Roles.WeeklyReport);", Repo("dashboard", "CopilotInsights", "Pages", "Admin", "Admin.cs"));
        Assert.Contains("r == Roles.AdhocReporting || current.Any(c => c.Role == r) || r == Roles.WeeklyReport)", Repo("dashboard", "CopilotInsights", "Pages", "Admin", "Profiles.cs"));
        /* Its page has its words in the menu, its guidance, a color, and somewhere to go next. */
        Assert.True(Guidance.For(Nav.WeeklyReport) is not null);
        Assert.True(RelatedReports.For(Nav.WeeklyReport).Count >= 2);
        Assert.Contains("body[data-section=\"weekly-report\"]", Repo("dashboard", "CopilotInsights", "wwwroot", "site.css"));
    }

    [Fact]
    public void The_role_opens_this_section_and_nothing_else()
    {
        var a = AccessRules.Resolve([Role(Roles.WeeklyReport)]);
        Assert.Equal([Roles.WeeklyReport], a.Roles);
        Assert.Equal([Sections.WeeklyReport], a.Sections);
        Assert.Equal([Sections.WeeklyReport], a.OrgWideSections);
        Assert.Empty(a.NamedSections);
        Assert.Empty(a.OrgWideRoles);
        Assert.Empty(a.Paths);
        /* It widens nothing else: not a company-wide role, and a holder's own sections stay their own team's. */
        Assert.False(AccessRules.SeesWholeOrganization(6, a.Roles));
        var both = AccessRules.Resolve([Role(Roles.WeeklyReport), Section(Sections.Adoption)]);
        Assert.Equal([Sections.WeeklyReport], both.OrgWideSections);
        /* Granted alone, to someone outside the dashboard's levels and outside the directory: the one section, the one page. */
        foreach (var inDirectory in new[] { true, false })
        {
            var v = V(7, inDirectory, Role(Roles.WeeklyReport));
            Assert.True(v.Admitted);
            var menu = Nav.For(v);
            var g = Assert.Single(menu);
            Assert.Equal(Sections.WeeklyReport, g.Key);
            Assert.Equal([Nav.WeeklyReport], g.Pages.Select(p => p.Path));
            Assert.True(Nav.SectionOpen(Nav.WeeklyReport, v));
            /* It sees the whole company there, and only there. */
            Assert.True(v.ForSection(Sections.WeeklyReport).OrgWide);
            Assert.False(v.OrgWide);
            Assert.False(v.ForSection(Sections.Adoption).OrgWide);
            foreach (var other in Sections.Keys.Where(k => k != Sections.WeeklyReport)) Assert.False(v.Sees(other));
        }
    }

    [Fact]
    public void Without_the_role_the_section_is_not_in_the_menu_and_its_address_is_refused()
    {
        /* Every other section, for the whole company with the named lists, Company-wide access and Ad hoc reporting: not this one. */
        var others = string.Join(",", Sections.Keys.Where(k => k != Sections.WeeklyReport));
        var v = V(1, true, Section(others, true, true), Role(Roles.Organization), Role(Roles.AdhocReporting), Role(Roles.Licensing));
        Assert.False(v.Sees(Sections.WeeklyReport));
        Assert.False(InMenu(v));
        Assert.False(Nav.SectionOpen(Nav.WeeklyReport, v));
        /* So the page refuses it, as every section page does, naming the section. */
        Assert.Contains("if (!shared && !Nav.SectionOpen(Request.Path, Viewer, HiddenReports) && Nav.SectionOf(Request.Path) is { Key: not null } g)", Repo("dashboard", "CopilotInsights", "Pages", "InsightsPage.cs"));
        Assert.Equal(Sections.WeeklyReport, Nav.SectionOf(Nav.WeeklyReport)?.Key);
        /* Turned off in Admin › Reports shown, it is gone even with the role. */
        var holder = V(5, true, Role(Roles.WeeklyReport));
        Assert.False(Nav.SectionOpen(Nav.WeeklyReport, holder, new HashSet<string>([Nav.WeeklyReport], StringComparer.OrdinalIgnoreCase)));
    }

    [Fact]
    public void Administrators_see_it_too_and_a_limited_administrator_does_not()
    {
        var admin = V(2, true, Role(Roles.Admin));
        Assert.True(admin.Sees(Sections.WeeklyReport));
        Assert.True(InMenu(admin));
        Assert.True(Nav.SectionOpen(Nav.WeeklyReport, admin));
        /* What an administrator has besides their grants, added where every viewer is built. */
        Assert.Contains("access = AccessRules.WithAdminSections(access);", Repo("dashboard", "CopilotInsights", "Infrastructure", "Viewer.cs"));
        /* An Admin grant limited to some Admin pages is not a full administrator. */
        var limited = V(2, true, Role(Roles.Admin, "/admin/health"));
        Assert.False(limited.Sees(Sections.WeeklyReport));
        Assert.False(InMenu(limited));
        /* Admin alone admits no one outside the levels, so the menu of an administrator outside them is the Admin pages, as
           before; the page is open to administrators, so a full administrator outside the levels still opens it. */
        var outside = V(7, true, Role(Roles.Admin));
        Assert.False(outside.Admitted);
        Assert.False(InMenu(outside));
        Assert.True(Opens(outside));
        Assert.True(Opens(admin));
        /* An Admin grant limited to some Admin pages opens it neither inside the levels nor outside them. */
        Assert.False(Opens(limited));
        Assert.False(Opens(V(7, true, Role(Roles.Admin, "/admin/health"))));
        /* Nor does anyone else outside the levels without the role; the role holder inside them does. */
        Assert.False(Opens(V(7, true, Role(Roles.Organization))));
        Assert.True(Opens(V(2, true, Role(Roles.WeeklyReport))));
        /* The page's gate, as the page declares it. */
        Assert.Contains("public override bool OpenToAdmins => true;", Repo("dashboard", "CopilotInsights", "Pages", "Weekly", "WeeklyReport.cs"));
        /* And no one else gets it from the administrators' rule. */
        Assert.DoesNotContain(Sections.WeeklyReport, AccessRules.WithAdminSections(AccessRules.Resolve([Role(Roles.Organization)])).Sections);
        Assert.Equal([Sections.WeeklyReport], Sections.All.Where(s => s.Admins).Select(s => s.Key));
    }

    /* ---- The email's words --------------------------------------------------------------------------------- */

    [Fact]
    public void People_outside_their_group_are_held_back_under_the_minimum_group_size()
    {
        var m = Meta(groups: new(2026, 11, 26), m365Outside: 1, chatOutside: 12);
        var notes = WeeklyEmail.WeekNotes(m, Weeks(), 10);
        Assert.Equal("Fewer than 10 people in M365 Copilot's Active Users were not found among the members of the Copilot license group, so are not in its Users Enabled.", notes[0]);
        Assert.Equal("12 people in Copilot Chat's Active Users were not found among the members of the Copilot Chat group, so are not in its Users Enabled.", notes[1]);
        Assert.DoesNotContain(notes, n => n.StartsWith("1 person", StringComparison.Ordinal));
        /* At the minimum it is shown; and the Notes sheet, on the page and in the workbook, carries the same notes. */
        Assert.StartsWith("10 people in Copilot Chat's", WeeklyEmail.WeekNotes(Meta(groups: new(2026, 11, 26), chatOutside: 10), Weeks(), 10).Single());
        Assert.Contains(("This week", notes[0]), WeeklyEmail.Notes(m, Weeks(), 10));
        var page = Repo("dashboard", "CopilotInsights", "Pages", "Weekly", "WeeklyReport.cs");
        Assert.Equal(3, Regex.Matches(page, @"WeeklyEmail\.Notes\([^)]*, min\)").Count);
        Assert.DoesNotMatch(@"WeeklyEmail\.Notes\([^,)]*,[^,)]*\)", page);
        /* Actions taken and Security Alerts count interactions and flags, not people: shown whatever their size. */
        Assert.False(WeeklyEmail.CountsPeople(new WeeklyMetric { SortOrder = 3 }));
        Assert.False(WeeklyEmail.CountsPeople(new WeeklyMetric { SortOrder = 4 }));
    }


    static string Script() => Repo("tools", "Send-CopilotWeeklyReport.ps1");

    static string Body(string script, string function)
    {
        var at = script.IndexOf("function " + function + " {", StringComparison.Ordinal);
        Assert.True(at >= 0, function);
        var next = script.IndexOf("\nfunction ", at + 10, StringComparison.Ordinal);
        return script[at..(next < 0 ? script.Length : next)];
    }

    static WeeklyMeta Meta(bool all = false, bool? estimated = false, DateTime? groups = null, bool complete = true, long? m365Outside = null, long? chatOutside = null) => new()
    {
        WeekStart = new(2026, 11, 21), WeekEnding = new(2026, 11, 27), WeekLabel = "11/21 - 11/27/2026", DataThrough = new(2026, 12, 3), DataComplete = complete,
        GroupsCounted = groups, GroupCount = all ? "All" : "Enabled", M365Group = "CopilotLicenseGroup", M365Estimated = estimated, GroupsFirstCounted = new(2026, 10, 1),
        ChatGroup = "CopilotChatGroup", ReportingTimeZone = "Eastern Standard Time", M365OutsideGroup = m365Outside, ChatOutsideGroup = chatOutside,
    };

    static List<WeeklyMetric> Table(long? m365Enabled = 2655, long? chatEnabled = 812) =>
    [
        new() { SortOrder = 1, Metric = "Number of Users Enabled", WeekM365 = m365Enabled, WeekChat = chatEnabled },
        new() { SortOrder = 2, Metric = "Active Users", WeekM365 = 1900, WeekChat = 199 },
        new() { SortOrder = 3, Metric = "Number of actions taken", WeekM365 = 27905, WeekChat = 1623 },
        new() { SortOrder = 4, Metric = "Security Alerts", WeekM365 = 50, WeekChat = 1 },
    ];

    static List<WeeklyPoint> Weeks(int n = 3, bool estimated = false) =>
        [.. Enumerable.Range(0, n).Select(i => new WeeklyPoint
        {
            WeekEnding = new DateTime(2026, 11, 27).AddDays(-7 * (n - 1 - i)), WeekStart = new DateTime(2026, 11, 21).AddDays(-7 * (n - 1 - i)),
            WeekLabel = new DateTime(2026, 11, 21).AddDays(-7 * (n - 1 - i)).ToString("M/d", System.Globalization.CultureInfo.InvariantCulture),
            M365Enabled = 2600 + i, M365Active = 1800 + i, M365Actions = 27000 + i, M365Signals = 40 + i,
            ChatEnabled = i == 0 ? null : 800 + i, ChatActive = 190 + i, ChatActions = 1500 + i, ChatSignals = i, M365Estimated = estimated && i == 0,
        })];

    [Fact]
    public void The_line_under_the_table_says_what_the_email_says()
    {
        Assert.Equal("Users leave out disabled accounts. Actions and alerts count all use in the week.", WeeklyEmail.Line(Meta(), Table()));
        Assert.Equal("Users include disabled accounts and people who have left. Actions and alerts count all use in the week.", WeeklyEmail.Line(Meta(all: true), Table()));
        Assert.EndsWith(" M365 Copilot users enabled is an estimate this week, and Copilot Chat's was not counted.", WeeklyEmail.Line(Meta(estimated: true), Table(chatEnabled: null)));
        Assert.EndsWith(" M365 Copilot users enabled is an estimate this week.", WeeklyEmail.Line(Meta(estimated: true), Table()));
        Assert.EndsWith(" Users enabled was not counted this week.", WeeklyEmail.Line(Meta(), Table(null, null)));
        Assert.EndsWith(" Copilot Chat users enabled was not counted this week.", WeeklyEmail.Line(Meta(), Table(chatEnabled: null)));
        Assert.EndsWith(" M365 Copilot users enabled was not counted this week.", WeeklyEmail.Line(Meta(), Table(m365Enabled: null)));
        Assert.Null(WeeklyEmail.Warning(Meta()));
        Assert.Equal("The data reaches 12/3/2026 so far, so the last days of the week may be low.", WeeklyEmail.Warning(Meta(complete: false)));
        /* Every piece is the script's, word for word. */
        var line = Body(Script(), "Get-ReportLine");
        foreach (var piece in new[] { "'Users include disabled accounts and people who have left.'", "'Users leave out disabled accounts.'", "' Actions and alerts count all use in the week.'",
                                      "\" M365 Copilot users enabled is an estimate this week", "', and Copilot Chat''s was not counted'", "' Users enabled was not counted this week.'", " users enabled was not counted this week.\"" })
            Assert.Contains(piece, line);
        Assert.Contains("$warnings.Add(\"The data reaches $through so far, so the last days of the week may be low.\")", Script());
        Assert.Contains("Copilot Chat and M365 Copilot: Adoption and Security", Script());
        Assert.Equal("2,655", WeeklyEmail.Count(2655));
        Assert.Equal("\u2013", WeeklyEmail.Count(null));
    }

    [Fact]
    public void The_notes_are_the_workbooks_notes_word_for_word()
    {
        var notes = WeeklyEmail.Notes(Meta(groups: new(2026, 11, 26), m365Outside: 1, chatOutside: 12), Weeks(3, estimated: true), 0);
        Assert.Equal(["Week", "M365 Copilot", "Copilot Chat", "Who is counted", "Users Enabled", "Active Users", "Actions taken", "Security Alerts", "Data through", "Source", "This week", "This week", "This week"],
            notes.Select(n => n.Label));
        var script = Script();
        var book = Body(script, "New-ReportWorkbook");
        /* The fixed sentences, as the script writes them. */
        foreach (var (label, text) in notes.Take(10))
        {
            if (label is "Week" or "Users Enabled" or "Data through" or "Active Users") continue;   // these carry the week's own values
            Assert.Contains($"'{text.Replace("'", "''")}'", book);
        }
        Assert.Contains("Saturday 00:00 to Friday 23:59:59.9999 in the reporting time zone (Eastern Standard Time): the weeks the dashboard and Power BI model use.", notes[0].Text);
        Assert.StartsWith("The members whose AD account is enabled of each column's AD group (M365 Copilot: CopilotLicenseGroup; Copilot Chat: CopilotChatGroup; named on the dashboard, Admin > Directory quality,", notes[4].Text);
        Assert.Contains("(counted on 11/26/2026). Blank for a week before the groups were counted.", notes[4].Text);
        Assert.Equal("12/3/2026. Data is complete when it reaches the Monday after the week: True.", notes[8].Text);
        Assert.Equal("M365 Copilot Users Enabled is estimated for 1 of the weeks shown (the AD groups were first counted on 10/1/2026), from the people holding a Microsoft 365 Copilot license on each week's last day. Copilot Chat Users Enabled has no such history and is blank for those weeks.", notes[10].Text);
        Assert.Equal("1 person in M365 Copilot's Active Users was not found among the members of the Copilot license group, so is not in its Users Enabled.", notes[11].Text);
        Assert.Equal("12 people in Copilot Chat's Active Users were not found among the members of the Copilot Chat group, so are not in its Users Enabled.", notes[12].Text);
        var note = Body(script, "Get-ReportNote");
        Assert.Contains("from the people holding a Microsoft 365 Copilot license on each week's last day. Copilot Chat Users Enabled has no such history and is blank for those weeks.", note);
        Assert.Contains("'Users Enabled was not counted this week: the nightly AD load counts the two groups named on the dashboard (Admin > Directory quality) or in copilot-audit.settings.psd1, from the night they are set.'", note);
        Assert.Contains("not found among the members of $($o[1]), so", note);
        /* The week's ungrouped note, and none estimated where the week's M365 Copilot figure is the license holders. */
        Assert.Contains("Users Enabled was not counted this week: the nightly AD load", WeeklyEmail.WeekNotes(Meta(groups: null), Weeks(), 0).Single());
        Assert.Empty(WeeklyEmail.WeekNotes(Meta(estimated: true, groups: null, m365Outside: 5), Weeks(), 0));
        /* The Weekly sheet's headers and the charts' names, as the workbook and the email have them. */
        foreach (var h in WeeklyEmail.WeeklyHeaders) Assert.Contains($"'{h}'", book);
        foreach (var t in new[] { WeeklyEmail.ChatChartTitle, WeeklyEmail.M365ChartTitle, "Chat Users Enabled", "Chat Users Active", "Chat Actions Taken", "M365 Copilot Users Enabled", "M365 Copilot Users Active", "M365 Copilot Actions Taken" })
            Assert.Contains($"'{t}'", script);
        foreach (var t in new[] { WeeklyEmail.WeekAxis, WeeklyEmail.UsersAxis, WeeklyEmail.ActionsAxis }) Assert.Contains($"'{t}'", Body(script, "New-WeeklyChartPng"));
        Assert.Contains("'Estimated from licenses'", book);
        Assert.Contains("'AD group'", book);
        Assert.Contains("'How the figures are counted'", book);
        Assert.Contains("' The Notes sheet says how each figure is counted.'", book);
    }

    [Fact]
    public void The_week_first_shown_is_the_one_the_script_would_send()
    {
        /* Yesterday back to a Friday, in the reporting time zone. */
        Assert.Equal(new DateTime(2026, 12, 18), WeeklyEmail.ScriptWeek(new DateTime(2026, 12, 21)));   // a Monday
        Assert.Equal(new DateTime(2026, 12, 11), WeeklyEmail.ScriptWeek(new DateTime(2026, 12, 18)));   // a Friday: the week before
        Assert.Equal(new DateTime(2026, 12, 18), WeeklyEmail.ScriptWeek(new DateTime(2026, 12, 19)));   // a Saturday: the week just ended
        Assert.Contains("$week = $nowLocal.Date.AddDays(-1)\n        while ($week.DayOfWeek -ne [DayOfWeek]::Friday) { $week = $week.AddDays(-1) }", Script());
        /* Every Friday with data up to it, newest first, and every week sent; none after the week it would send. */
        var weeks = WeeklyReportModel.Offered(new DateTime(2026, 11, 3), new DateTime(2026, 12, 3), new DateTime(2026, 12, 18), [new DateTime(2026, 10, 23), new DateTime(2026, 12, 25), new DateTime(2026, 11, 26)]);
        Assert.Equal([new DateTime(2026, 12, 4), new DateTime(2026, 11, 27), new DateTime(2026, 11, 20), new DateTime(2026, 11, 13), new DateTime(2026, 11, 6), new DateTime(2026, 10, 23)], weeks);
        Assert.Empty(WeeklyReportModel.Offered(null, null, new DateTime(2026, 12, 18), []));
        Assert.Equal("11/21 \u2013 11/27/2026", WeeklyReportModel.Label(new DateTime(2026, 11, 27)));
    }

    /* ---- As emailed, or worked out again ------------------------------------------------------------------- */

    [Fact]
    public void A_week_kept_when_it_was_emailed_is_shown_from_its_copy_and_any_other_is_worked_out_and_says_so()
    {
        Assert.Equal("Worked out again from today's data: this week was emailed before the report stored its figures.", WeeklyEmail.WorkedOutSent);
        Assert.Equal(WeeklyEmail.WorkedOutSent, WeeklyReportModel.SourceNote(false, "Sent", null));
        Assert.Equal("Worked out again from today's data: this week was not emailed.", WeeklyReportModel.SourceNote(false, null, null));
        Assert.Equal(WeeklyEmail.WorkedOutNotSent, WeeklyReportModel.SourceNote(false, "Failed", null));
        Assert.StartsWith("As emailed on 2026-11-24 08:02 Eastern Time:", WeeklyReportModel.SourceNote(true, "Sent", "on 2026-11-24 08:02 Eastern Time"));
        /* The copy is read back whole, as the script writes it (ConvertTo-ReportJson): never mixed with today's figures. */
        var f = WeeklyEmail.FromSnapshot(
            "[{\"WeekStart\":\"2026-11-21\",\"WeekEnding\":\"2026-11-27\",\"WeekLabel\":\"11/21 - 11/27/2026\",\"DataThrough\":\"2026-12-03\",\"DataComplete\":true,\"GroupsCounted\":null,\"GroupCount\":\"Enabled\",\"M365Group\":null,\"M365Estimated\":true,\"GroupsFirstCounted\":null,\"ChatGroup\":null,\"ReportingTimeZone\":\"Eastern Standard Time\",\"M365OutsideGroup\":null,\"ChatOutsideGroup\":null}]",
            "[{\"SortOrder\":2,\"Metric\":\"Active Users\",\"WeekM365\":1900,\"WeekChat\":199},{\"SortOrder\":1,\"Metric\":\"Number of Users Enabled\",\"WeekM365\":2655,\"WeekChat\":null}]",
            "[{\"WeekStart\":\"2026-11-21\",\"WeekEnding\":\"2026-11-27\",\"WeekLabel\":\"11/21\",\"WeekRange\":\"11/21-11/27\",\"M365Enabled\":2655,\"M365Active\":1900,\"M365Actions\":27905,\"M365Signals\":50,\"ChatEnabled\":null,\"ChatActive\":199,\"ChatActions\":1623,\"ChatSignals\":1,\"M365Estimated\":1}," +
            "{\"WeekStart\":\"2026-11-14\",\"WeekEnding\":\"2026-11-20\",\"WeekLabel\":\"11/14\",\"WeekRange\":\"11/14-11/20\",\"M365Enabled\":2664,\"M365Active\":1861,\"M365Actions\":27897,\"M365Signals\":49,\"ChatEnabled\":null,\"ChatActive\":204,\"ChatActions\":1597,\"ChatSignals\":0,\"M365Estimated\":0}]",
            13, new DateTime(2026, 11, 24, 13, 2, 0));
        Assert.True(f.Stored);
        Assert.Equal(13, f.WeeksShown);
        Assert.Equal(new DateTime(2026, 11, 27), f.Meta.WeekEnding);
        Assert.True(f.Meta.DataComplete);
        Assert.True(WeeklyEmail.Estimated(f.Meta));
        Assert.Equal([1, 2], f.Table.Select(r => r.SortOrder));
        Assert.Null(f.Table[0].WeekChat);
        Assert.Equal([new DateTime(2026, 11, 20), new DateTime(2026, 11, 27)], f.Weeks.Select(w => w.WeekEnding));
        Assert.True(f.Weeks[1].M365Estimated);
        Assert.False(f.Weeks[0].M365Estimated);
        Assert.Throws<FormatException>(() => WeeklyEmail.FromSnapshot("[]", "[]", "[]", 13, DateTime.UtcNow));
        Assert.ThrowsAny<System.Text.Json.JsonException>(() => WeeklyEmail.FromSnapshot("[{", "[]", "[]", 13, DateTime.UtcNow));
        /* The page reads the copy when the week has one, and runs the procedure only when it has none (or cannot be read). */
        var page = Repo("dashboard", "CopilotInsights", "Pages", "Weekly", "WeeklyReport.cs");
        var kept = page.IndexOf("if (keptBy.ContainsKey(week))", StringComparison.Ordinal);
        var worked = page.IndexOf("if (figures is null)", StringComparison.Ordinal);
        var exec = page.IndexOf("EXEC bi.usp_WeeklyCopilotReport", StringComparison.Ordinal);
        Assert.True(kept > 0 && kept < worked && worked < exec);
        Assert.Contains("using (QueryCache.Off())", page);
        /* Every view and every file is in the audit log. */
        Assert.Contains("await S.Audit.WriteAsync(Viewer, \"Export\", Request.Path, Ctx.ScopeLabel, $\"xlsx week=", page);
        Assert.DoesNotContain("override async Task<IActionResult> OnGetAsync", page);   // the page view is written by InsightsPage
        Assert.DoesNotContain("override async Task<IActionResult> OnGetCsvAsync", page);
    }

    [Fact]
    public void Fewer_people_than_the_minimum_group_size_are_not_shown()
    {
        Assert.Null(WeeklyEmail.AtMin(4, 10));
        Assert.Equal(0, WeeklyEmail.AtMin(0, 10));
        Assert.Equal(10, WeeklyEmail.AtMin(10, 10));
        Assert.Null(WeeklyEmail.AtMin(null, 10));
        Assert.True(WeeklyEmail.HeldBack(9, 10));
        Assert.False(WeeklyEmail.HeldBack(0, 10));
        Assert.True(WeeklyEmail.CountsPeople(Table()[0]) && WeeklyEmail.CountsPeople(Table()[1]));
        Assert.False(WeeklyEmail.CountsPeople(Table()[2]) || WeeklyEmail.CountsPeople(Table()[3]));
    }

    /* ---- The script keeps what it sent ------------------------------------------------------------------- */

    [Fact]
    public void The_script_keeps_the_figures_only_after_a_real_send_is_recorded_as_sent()
    {
        var s = Script();
        var preview = s.IndexOf("    if ($Preview) {\n        $fileRefs", StringComparison.Ordinal);
        var failed = s.IndexOf("Set-SendRecord -Connection $conn -Week $week -Status 'Failed'", StringComparison.Ordinal);
        var sent = s.IndexOf("if ($keepRecord) { Set-SendRecord -Connection $conn -Week $week -Status 'Sent'", StringComparison.Ordinal);
        var keep = s.IndexOf("if (Test-SnapshotWanted -Preview ([bool] $Preview) -To $To -Sent $keepRecord) {", StringComparison.Ordinal);
        var save = s.IndexOf("$kept = Save-ReportSnapshot -Connection $conn -Week $week -Data $ds", StringComparison.Ordinal);
        Assert.True(preview > 0 && preview < failed && failed < sent && sent < keep && keep < save, $"{preview} {failed} {sent} {keep} {save}");
        Assert.Contains("$keepRecord = -not $To", s);
        /* Only when it went, was recorded, and was neither a preview nor a test to other addresses. */
        Assert.Contains("$Sent -and -not $Preview -and -not @($To | Where-Object { $_ }).Count", Body(s, "Test-SnapshotWanted"));
        /* A copy that cannot be kept is a warning, after the week is already marked sent: it never sends again. */
        Assert.Contains("catch { Write-ReportLog \"The figures sent were not kept for the dashboard, which works the week out again from the data instead: $($_.Exception.Message)\" 'WARN' }", s);
        var store = Body(s, "Save-ReportSnapshot");
        Assert.Contains("MERGE audit.WeeklyReportSnapshot AS t", store);
        Assert.Contains("OBJECT_ID(N'audit.WeeklyReportSnapshot', N'U') IS NULL", store);
        /* Windows PowerShell 5.1, plain ASCII. */
        Assert.StartsWith("#Requires -Version 5.1", s);
        Assert.DoesNotMatch("[^\\x00-\\x7F]", s);
        Assert.Contains("keeps the figures it\n    was made from in audit.WeeklyReportSnapshot", s);
    }

    [Fact]
    public void The_procedure_reads_the_interactions_once_and_keeps_no_table_of_everyones_weeks()
    {
        /* The page works a week out with the procedure the email runs, so it stays set-based: the trend's weeks summed
           in one statement, the license holders read with one pass over the people, and the reported week's people
           kept only when a group's members are listed for the footnote. */
        var sql = Repo("sql", "Create-WeeklyReport.sql");
        var proc = sql[sql.IndexOf("CREATE OR ALTER PROCEDURE bi.usp_WeeklyCopilotReport", StringComparison.Ordinal)..];
        Assert.DoesNotContain("#use", proc);
        Assert.Equal(2, Regex.Matches(proc, @"FROM bi\.FactInteraction AS f").Count);
        Assert.Contains("WHERE DateKey >= @rangeKey);", proc);
        Assert.Contains("GROUP BY p.WeekEnding, p.IsLic;", proc);
        Assert.Contains("LEFT JOIN #act AS l ON l.WeekEnding = w.WeekEnding AND l.IsLic = 1", proc);
        Assert.Contains("INNER LOOP JOIN bi.FactLicensedDay AS ld ON ld.DateKey = k.DateKey", proc);
        Assert.Contains("LEFT HASH JOIN bi.DimUser AS u ON u.UserKey = ld.UserKey", proc);
        Assert.Contains("IF @m365Listed = 1 OR @chatListed = 1", proc);
        Assert.Contains("WHERE f.DateKey BETWEEN @startKey AND @endKey", proc);
        /* No per-week subquery over a temporary table. */
        Assert.DoesNotMatch(@"\(SELECT COUNT\(\*\) FROM #\w+ AS u WHERE u\.WeekEnding = w\.WeekEnding", proc);
    }

    [Fact]
    public void The_copy_has_its_table_and_the_dashboard_may_read_it()
    {
        var sql = Repo("sql", "Create-WeeklyReport.sql");
        Assert.Contains("IF OBJECT_ID(N'audit.WeeklyReportSnapshot', N'U') IS NULL\n    CREATE TABLE audit.WeeklyReportSnapshot", sql);
        foreach (var c in new[] { "WeekEnding   DATE           NOT NULL CONSTRAINT PK_WeeklyReportSnapshot PRIMARY KEY", "GroupCount   VARCHAR(8)     NOT NULL", "Weeks        INT            NOT NULL",
                                  "WeekJson     NVARCHAR(MAX)  NOT NULL", "TableJson    NVARCHAR(MAX)  NOT NULL", "WeeksJson    NVARCHAR(MAX)  NOT NULL", "StoredUtc    DATETIME2(0)   NOT NULL" })
            Assert.Contains(c, sql);
        Assert.DoesNotContain("DROP TABLE", sql);
        var grants = Repo("sql", "Create-CopilotOperationsSchema.sql");
        Assert.Contains("(N'WeeklyReportSnapshot')", grants);
        Assert.Contains("GRANT EXECUTE ON bi.usp_WeeklyCopilotReport TO CopilotInsightsApp;", grants);
        Assert.Contains("### audit.WeeklyReportSnapshot", Repo("docs", "SCHEMA.md"));
    }

    /* ---- The workbook for Excel ---------------------------------------------------------------------------- */

    static XDocument Part(ZipArchive zip, string name)
    {
        var e = zip.GetEntry(name);
        Assert.True(e is not null, name);
        using var s = e!.Open();
        return XDocument.Load(s);
    }

    static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    static readonly XNamespace Pkg = "http://schemas.openxmlformats.org/package/2006/relationships";

    static string? Cell(XDocument sheet, string at)
    {
        var c = sheet.Descendants(Main + "c").FirstOrDefault(x => (string?)x.Attribute("r") == at);
        return c is null ? null : (string?)c.Attribute("t") == "inlineStr" ? string.Concat(c.Descendants(Main + "t").Select(t => t.Value)) : c.Element(Main + "v")?.Value;
    }

    [Fact]
    public void The_download_is_a_valid_workbook_with_the_email_workbooks_three_sheets()
    {
        var f = new WeeklyFigures(Meta(m365Outside: 3), Table(), Weeks(13), 13, null);
        var bytes = WeeklyReportModel.Workbook(f, 10, new DateTime(2026, 12, 21, 9, 0, 0, DateTimeKind.Utc));
        using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        /* Every part is well-formed XML, and every part the package names is there with its content type. */
        foreach (var e in zip.Entries) { using var s = e.Open(); XDocument.Load(s); }
        var types = Part(zip, "[Content_Types].xml");
        XNamespace ct = "http://schemas.openxmlformats.org/package/2006/content-types";
        var overrides = types.Root!.Elements(ct + "Override").Select(o => (string)o.Attribute("PartName")!.Value).ToList();
        foreach (var p in overrides) Assert.NotNull(zip.GetEntry(p.TrimStart('/')));
        Assert.Contains(types.Root!.Elements(ct + "Default"), d => (string?)d.Attribute("Extension") == "rels");
        var rels = Part(zip, "_rels/.rels");
        Assert.Contains(rels.Root!.Elements(Pkg + "Relationship"), r => (string?)r.Attribute("Target") == "xl/workbook.xml" && ((string?)r.Attribute("Type"))!.EndsWith("/officeDocument"));
        var book = Part(zip, "xl/workbook.xml");
        var sheets = book.Descendants(Main + "sheet").ToList();
        Assert.Equal(["Summary", "Weekly", "Notes"], sheets.Select(s => (string)s.Attribute("name")!));
        var bookRels = Part(zip, "xl/_rels/workbook.xml.rels").Root!.Elements(Pkg + "Relationship").ToDictionary(r => (string)r.Attribute("Id")!, r => (string)r.Attribute("Target")!);
        var parts = sheets.Select(s => Part(zip, "xl/" + bookRels[(string)s.Attribute(R + "id")!])).ToList();
        Assert.Contains(bookRels.Values, v => v == "styles.xml");
        /* No charts and no drawings: the help says so. */
        Assert.DoesNotContain(zip.Entries, e => e.FullName.Contains("chart", StringComparison.OrdinalIgnoreCase) || e.FullName.Contains("drawing", StringComparison.OrdinalIgnoreCase));

        /* Summary: the email's table, as the email workbook lays it out. */
        var summary = parts[0];
        Assert.Equal(WeeklyEmail.Title, Cell(summary, "B2"));
        Assert.Equal("Week of 11/21 - 11/27/2026", Cell(summary, "B3"));
        Assert.Equal("Week of 11/21 - 11/27/2026", Cell(summary, "C5"));
        Assert.Equal(("M365 Copilot", "Copilot Chat"), (Cell(summary, "C6"), Cell(summary, "D6")));
        Assert.Equal(["Number of Users Enabled", "Active Users", "Number of actions taken", "Security Alerts"], new[] { "B7", "B8", "B9", "B10" }.Select(a => Cell(summary, a)));
        Assert.Equal(("2655", "812"), (Cell(summary, "C7"), Cell(summary, "D7")));
        Assert.Equal(WeeklyEmail.Line(f.Meta, f.Table) + " The Notes sheet says how each figure is counted.", Cell(summary, "B12"));
        Assert.Equal(["C5:D5", "B5:B6", "B12:D12"], summary.Descendants(Main + "mergeCell").Select(m => (string)m.Attribute("ref")!));

        /* Weekly: the workbook's twelve headers, one row a week, dates as dates and counts as numbers, frozen at B2. */
        var weekly = parts[1];
        Assert.Equal(WeeklyEmail.WeeklyHeaders, Enumerable.Range(1, 12).Select(c => Cell(weekly, Xlsx.Ref(1, c))));
        Assert.Equal(14, weekly.Descendants(Main + "row").Count());
        Assert.Equal(new DateTime(2026, 11, 21).ToOADate().ToString("R", System.Globalization.CultureInfo.InvariantCulture), Cell(weekly, "B14"));
        Assert.Equal("2612", Cell(weekly, "D14"));
        Assert.Null(Cell(weekly, "H2"));   // no Copilot Chat count that week: an empty cell
        Assert.Equal("AD group", Cell(weekly, "L2"));
        Assert.Equal("B2", (string?)weekly.Descendants(Main + "pane").Single().Attribute("topLeftCell"));

        /* Notes: how the figures are counted, then this week's notes. */
        var notes = parts[2];
        Assert.Equal("How the figures are counted", Cell(notes, "A1"));
        var expected = WeeklyEmail.Notes(f.Meta, f.Weeks, 10);
        for (var i = 0; i < expected.Count; i++)
        {
            Assert.Equal(expected[i].Label, Cell(notes, $"A{i + 3}"));
            Assert.Equal(expected[i].Text, Cell(notes, $"B{i + 3}"));
        }

        /* The styles: a date format and the count format, and every cell's style is one that exists. */
        var styles = Part(zip, "xl/styles.xml");
        Assert.Contains(styles.Descendants(Main + "numFmt"), n => (string?)n.Attribute("formatCode") == "m/d/yyyy");
        var xfs = styles.Root!.Element(Main + "cellXfs")!.Elements(Main + "xf").Count();
        Assert.Equal(Enum.GetValues<XlsxStyle>().Length, xfs);
        Assert.Equal(xfs, int.Parse((string)styles.Root!.Element(Main + "cellXfs")!.Attribute("count")!));
        foreach (var c in parts.SelectMany(p => p.Descendants(Main + "c")))
            if (c.Attribute("s") is { } s) Assert.InRange(int.Parse(s.Value), 0, xfs - 1);
        /* Text that would break XML is escaped or left out. */
        using var odd = new ZipArchive(new MemoryStream(Xlsx.Write([new XlsxSheet("Odd").Set(1, 1, "a < b & \"c\" \u0001 > d")])), ZipArchiveMode.Read);
        Assert.Equal("a < b & \"c\"  > d", Cell(Part(odd, "xl/worksheets/sheet1.xml"), "A1"));
        Assert.Throws<ArgumentException>(() => Xlsx.Write([new XlsxSheet("a/b")]));
        Assert.Throws<ArgumentException>(() => Xlsx.Write([new XlsxSheet("Same"), new XlsxSheet("same")]));
        Assert.Equal("AB5", Xlsx.Ref(5, 28));
        Assert.Equal("XFD1", Xlsx.Ref(1, 16384));
    }

    [Fact]
    public void The_download_holds_back_small_counts_of_people_and_says_so()
    {
        var table = Table();
        table[1].WeekChat = 4;
        var f = new WeeklyFigures(Meta(), table, Weeks(2), 13, null);
        using var zip = new ZipArchive(new MemoryStream(WeeklyReportModel.Workbook(f, 10, DateTime.UtcNow)), ZipArchiveMode.Read);
        var summary = Part(zip, "xl/worksheets/sheet1.xml");
        Assert.Null(Cell(summary, "D8"));
        Assert.EndsWith(" A count of fewer than 10 people, the minimum group size, is left empty.", Cell(summary, "B12"));
        /* Actions taken and alerts are not people: they are shown whatever their size. */
        table[3].WeekChat = 1;
        using var zip2 = new ZipArchive(new MemoryStream(WeeklyReportModel.Workbook(f, 10, DateTime.UtcNow)), ZipArchiveMode.Read);
        Assert.Equal("1", Cell(Part(zip2, "xl/worksheets/sheet1.xml"), "D10"));
    }

    /* ---- The charts ---------------------------------------------------------------------------------------- */

    [Fact]
    public void The_charts_have_users_on_the_left_and_actions_taken_on_the_right()
    {
        var html = Chart.Combo(["11/7", "11/14", "11/21"],
            [new("Chat Users Enabled", [null, 820, 830], 1), new("Chat Users Active", [190, null, 199], 2)],
            new("Chat Actions Taken", [1500, 1597, 1623], 3), WeeklyEmail.ChatChartTitle, WeeklyEmail.UsersAxis, WeeklyEmail.ActionsAxis, WeeklyEmail.WeekAxis).Value!;
        Assert.Contains("<svg class=\"chart\"", html);
        Assert.Contains(">Users</text>", html);
        Assert.Contains(">Actions taken</text>", html);
        Assert.Contains(">Week of (Saturday)</text>", html);
        Assert.Contains("aria-label=\"Copilot Chat Enabled vs. Active vs. Actions Taken\"", html);
        foreach (var n in new[] { "Chat Users Enabled", "Chat Users Active", "Chat Actions Taken" }) Assert.Contains(n, html);
        /* A week without a value breaks its line rather than drawing across it. */
        var active = Regex.Match(html, "<path class=\"line\" d=\"([^\"]+)\" style=\"stroke:var\\(--s2\\)").Groups[1].Value;
        Assert.Equal(2, Regex.Matches(active, "M").Count);
        Assert.DoesNotContain("L", active);
        Assert.Contains("data-tip=\"11/14: Chat Users Enabled 820; Chat Users Active \u2014; Chat Actions Taken 1,597\"", html);
        Assert.Contains("No data for these weeks.", Chart.Combo([], [], new("x", [], 3), "a", "b", "c", "d").Value);
    }

    /* ---- The guides ------------------------------------------------------------------------------------------ */

    [Fact]
    public void The_guides_describe_the_section_the_role_the_copy_and_the_download()
    {
        var dash = Repo("docs", "DASHBOARD.md");
        Assert.Contains("| Weekly report | Weekly report |", dash);
        Assert.Contains("### The Weekly report (3.9.19)", dash);
        Assert.Contains("*Worked out again from today's data: this week was emailed before the report stored its figures.*", dash);
        Assert.Contains("it has **no charts**", dash);
        Assert.Contains("| Weekly report (3.9.19) | The Weekly report section and nothing else", dash);
        var ops = Repo("docs", "OPERATIONS.md");
        Assert.Contains("| Weekly report (3.9.19) |", ops);
        Assert.Contains("**The weekly report on the dashboard (3.9.19).**", ops);
        Assert.Contains("M -Task GrantRole -Role WeeklyReport", ops);
        Assert.Contains("audit.WeeklyReportSnapshot", Repo("docs", "WEEKLY-REPORT.md"));
        Assert.Contains("DROP TABLE IF EXISTS audit.WeeklyReportSnapshot;", Repo("docs", "WEEKLY-REPORT.md"));
        Assert.Contains("`audit.WeeklyReportSnapshot`", Repo("docs", "SCRIPTS.md"));
    }
}
