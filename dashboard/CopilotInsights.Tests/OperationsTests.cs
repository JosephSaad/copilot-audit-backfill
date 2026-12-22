using CopilotInsights.Data;
using CopilotInsights.Infrastructure;
using MailKit.Security;
using Xunit;

namespace CopilotInsights.Tests;

/// <summary>When digests are due, in the reporting time zone.</summary>
public class ScheduleTests
{
    static readonly TimeZoneInfo Eastern = Schedule.Zone("Eastern Standard Time");
    static DateTime Utc(int y, int m, int d, int h, int min = 0) => new(y, m, d, h, min, 0, DateTimeKind.Utc);

    [Fact]
    public void Daily_is_due_once_its_hour_has_passed_and_not_again_that_day()
    {
        // 07:00 Eastern on 1 October 2026 is 11:00 UTC (daylight time).
        Assert.False(Schedule.IsDue("Daily", null, null, 7, Utc(2026, 9, 30, 12), Utc(2026, 10, 1, 10, 59), Eastern));
        Assert.True(Schedule.IsDue("Daily", null, null, 7, Utc(2026, 9, 30, 12), Utc(2026, 10, 1, 11, 1), Eastern));
        Assert.False(Schedule.IsDue("Daily", null, null, 7, Utc(2026, 10, 1, 11, 2), Utc(2026, 10, 1, 23), Eastern));
    }

    [Fact]
    public void Weekly_waits_for_its_day()
    {
        // 5 October 2026 is a Monday.
        Assert.Equal(Utc(2026, 10, 5, 11), Schedule.LastDueUtc("Weekly", 1, null, 7, Utc(2026, 10, 7, 9), Eastern));
        Assert.False(Schedule.IsDue("Weekly", 1, null, 7, Utc(2026, 10, 5, 11, 5), Utc(2026, 10, 11, 9), Eastern));
        Assert.True(Schedule.IsDue("Weekly", 1, null, 7, Utc(2026, 10, 5, 11, 5), Utc(2026, 10, 12, 11, 1), Eastern));
    }

    [Fact]
    public void Monthly_uses_its_day_and_the_clock_change()
    {
        // 2 November 2026: standard time again, so 07:00 Eastern is 12:00 UTC.
        Assert.Equal(Utc(2026, 11, 2, 12), Schedule.LastDueUtc("Monthly", null, 2, 7, Utc(2026, 11, 20, 0), Eastern));
        Assert.Equal(Utc(2026, 10, 2, 11), Schedule.LastDueUtc("Monthly", null, 2, 7, Utc(2026, 11, 2, 11, 30), Eastern));
    }

    [Fact]
    public void Never_sent_is_due_and_an_unknown_frequency_never_is()
    {
        Assert.True(Schedule.IsDue("Weekly", 3, null, 7, null, Utc(2026, 10, 12, 0), Eastern));
        Assert.False(Schedule.IsDue("Hourly", null, null, 7, null, Utc(2026, 10, 12, 0), Eastern));
        Assert.Equal(TimeZoneInfo.Utc, Schedule.Zone("No Such Zone"));
    }
}

public class AlertRuleTests
{
    [Fact]
    public void A_signal_alerts_at_its_threshold_or_when_it_spikes()
    {
        var f = SecuritySignals.Findings(
        [
            new("Jailbreak attempts", 2, 0.1, 1),         // over the threshold
            new("Prompt injections", 0, 0.5, 1),           // nothing
            new("Blocked", 40, 10, 0),                     // threshold off, but four times the average
            new("Labeled", 12, 10, 100),                  // neither
            new("Tiny", 2, 0.1, 0),                        // a spike of two is noise
        ], 3);
        Assert.Equal(2, f.Count);
        Assert.StartsWith("Jailbreak attempts: 2", f[0]);
        Assert.Contains("4 times", f[1]);
    }

    static IReadOnlyDictionary<DateTime, long> Days(DateTime from, int n, Func<DateTime, long> value) =>
        Enumerable.Range(0, n).Select(i => from.AddDays(i)).ToDictionary(d => d, value);

    [Fact]
    public void A_drop_and_a_spike_are_judged_against_the_same_weekday()
    {
        var start = new DateTime(2026, 8, 3);   // a Monday
        var normal = Days(start, 42, d => d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? 5 : 100);
        var dropped = Days(start, 42, d => d == start.AddDays(38) ? 20 : d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? 5 : 100);
        var spiked = Days(start, 42, d => d == start.AddDays(39) ? 400 : d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? 5 : 100);
        var found = Anomalies.Find(new Dictionary<string, IReadOnlyDictionary<DateTime, long>> { ["Normal"] = normal, ["Dropped"] = dropped, ["Spiked"] = spiked },
            start.AddDays(28), 50, 200);
        Assert.Equal(2, found.Count);
        Assert.Contains(found, a => a.Unit == "Dropped" && a.Kind == "Drop" && a.Day == start.AddDays(38));
        Assert.Contains(found, a => a.Unit == "Spiked" && a.Kind == "Spike" && Math.Abs(a.Change - 3) < 0.01);
        // Quiet weekends are not a drop: their own weekday baseline is small.
        Assert.DoesNotContain(found, a => a.Unit == "Normal");
    }
}

public class LicenseExportTests
{
    [Fact]
    public void The_bulk_file_is_Entras_template()
    {
        var csv = LicenseExport.BulkMembersCsv(["a@contoso.com", "b,\"x\"@contoso.com"]).Split("\r\n");
        Assert.Equal("version:v1.0", csv[0]);
        Assert.Equal("Member object ID or user principal name [memberObjectIdOrUpn] Required", csv[1]);
        Assert.Equal("a@contoso.com", csv[2]);
        Assert.Equal("bx@contoso.com", csv[3]);
    }

    [Fact]
    public void The_script_uses_the_group_when_there_is_one_and_quotes_names()
    {
        var byGroup = LicenseExport.Script("revoke", ["o'brien@contoso.com"], "6c1e8b2a-3f4d-4e5f-9a0b-1c2d3e4f5a6b", "sku", "admin", DateTime.UtcNow);
        Assert.Contains("'o''brien@contoso.com'", byGroup);
        Assert.Contains("DELETE", byGroup);
        Assert.Contains("SupportsShouldProcess", byGroup);
        var direct = LicenseExport.Script("upgrade", ["a@contoso.com"], null, "639dec6b-bb19-468b-871c-c5c441c4b0cb", "admin", DateTime.UtcNow);
        Assert.Contains("addLicenses = @(@{ skuId = $skuId })", direct);
        Assert.Contains("639dec6b-bb19-468b-871c-c5c441c4b0cb", direct);
    }

    [Fact]
    public void A_sign_in_that_could_end_the_quotes_stays_out_of_the_script()
    {
        /* PowerShell ends a quoted string at a curly quote too, and Windows PowerShell 5.1 reads a file without a byte
           order mark as Windows-1252, where Ñ's bytes hold one. */
        string[] upns = ["a@contoso.com", "x’; Write-Output INJECTED; ‘@contoso.com", "peÑ; Write-Output INJECTED; Ña@contoso.com", "jane_fabrikam.com#EXT#@contoso.onmicrosoft.com"];
        var script = LicenseExport.Script("revoke", upns, "6c1e8b2a-3f4d-4e5f-9a0b-1c2d3e4f5a6b'; Write-Output G; '", null, "admin#> Write-Output B <#", DateTime.UtcNow);
        Assert.DoesNotContain("INJECTED", script);
        Assert.Contains("'a@contoso.com'", script);
        Assert.Contains("'jane_fabrikam.com#EXT#@contoso.onmicrosoft.com'", script);
        Assert.Contains("2 more are left out", script);
        Assert.Contains("remove the Copilot license from 2 people", script);
        Assert.DoesNotContain("Write-Output G", script);    // the group id: letters, digits and hyphens only
        Assert.DoesNotContain("#> Write-Output", script);   // the comment cannot be ended by a name
        Assert.True(LicenseExport.ScriptSafe("o'brien@contoso.com"));
        Assert.False(LicenseExport.ScriptSafe("o’brien@contoso.com"));
    }

    [Fact]
    public void A_script_file_starts_with_a_byte_order_mark_and_a_bulk_file_does_not()
    {
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, LicenseExport.FileBytes("x", script: true)[..3]);
        Assert.Equal((byte)'x', LicenseExport.FileBytes("x", script: false)[0]);
    }
}

/// <summary>Privacy mode on the named parts of pages that have no RequiredRole.</summary>
public class PrivacyModeGateTests
{
    static string PagesDirectory()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "CopilotInsights", "Pages", "InsightsPage.cs"))) return Path.Combine(d.FullName, "CopilotInsights", "Pages");
        throw new DirectoryNotFoundException("CopilotInsights/Pages, above " + AppContext.BaseDirectory);
    }

    [Fact]
    public void Every_role_test_that_leads_to_named_people_also_tests_privacy_mode()
    {
        /* A page with no RequiredRole is not refused in privacy mode, so the named list it shows a role holder must
           check privacy mode itself: four of them did not, and named people with privacy mode on. */
        var gate = new System.Text.RegularExpressions.Regex(
            @"if \(!Viewer\.Has\(Roles\.\w+\)[^;]*\) return;|var named = [^;]*Viewer\.Has\(Roles\.\w+\)[^;]*;|if \(Ctx\.Viewer\.Has\(Roles\.\w+\)");
        var lines = Directory.GetFiles(PagesDirectory(), "*.cs", SearchOption.AllDirectories)
            .SelectMany(f => File.ReadLines(f).Select((line, i) => (File: Path.GetFileName(f), Line: i + 1, Text: line)))
            .Where(x => gate.IsMatch(x.Text)).ToList();
        Assert.True(lines.Count >= 6, $"found {lines.Count} role tests; the pattern has stopped matching them");
        var missing = lines.Where(x => !x.Text.Contains("PrivacyMode")).Select(x => $"{x.File}:{x.Line}").ToList();
        Assert.True(missing.Count == 0, "no privacy-mode test at " + string.Join(", ", missing));
    }
}

public class CsvUploadTests
{
    [Fact]
    public void Training_rows_are_checked_line_by_line()
    {
        var (rows, errors) = CsvUpload.Training("﻿UPN,Session,Date\r\nAda@Contoso.com,\"Copilot, advanced\",2026-07-01\r\nnot-a-upn,S,2026-07-01\r\nb@contoso.com,S,01/07/2026\r\n\r\nc@contoso.com;Outlook;2026/07/02");
        Assert.Equal(2, rows.Count);
        Assert.Equal(("ada@contoso.com", "Copilot, advanced", new DateTime(2026, 7, 1)), rows[0]);
        Assert.Equal("Outlook", rows[1].Session);
        Assert.Equal(2, errors.Count);
    }

    [Fact]
    public void Value_names_need_a_column_id()
    {
        var (rows, errors) = CsvUpload.ValueNames("ColumnId,Value,Name,Note\n16,gpt-4o,GPT-4o,old\n16,gpt-5,\nx,y,z");
        Assert.Equal(2, rows.Count);
        Assert.Equal("", rows[1].Name);   // an empty name clears it
        Assert.Single(errors);
    }
}

public class MailConfigTests
{
    static IReadOnlyDictionary<string, string?> S(params (string, string?)[] kv) => kv.ToDictionary(x => x.Item1, x => x.Item2);

    [Fact]
    public void Off_says_so()
    {
        var c = MailConfig.Load(S(), null, null);
        Assert.Equal(MailMode.Off, c.Mode);
        Assert.Equal(["Email is off."], c.Problems());
    }

    [Fact]
    public void An_authenticated_relay_on_a_nonstandard_port()
    {
        var c = MailConfig.Load(S(("MailMode", "Smtp"), ("MailFrom", "insights@contoso.com"), ("SmtpHost", "relay.contoso.com"), ("SmtpPort", "2525"),
                                  ("SmtpSecurity", "starttls"), ("SmtpUser", "relay-user")), "pw", null);
        Assert.Empty(c.Problems());
        Assert.Equal(("relay.contoso.com", 2525, SecureSocketOptions.StartTls), c.Endpoint());
        var implicitTls = c with { Port = 4465, Security = "Implicit" };
        Assert.Equal(SecureSocketOptions.SslOnConnect, implicitTls.Endpoint().Tls);
        Assert.Contains("password", string.Join(" ", (c with { Password = null }).Problems()));
    }

    [Fact]
    public void Exchange_Online_is_always_office365_on_587_and_needs_its_credential()
    {
        var pw = MailConfig.Load(S(("MailMode", "ExchangeOnline"), ("MailFrom", "insights@contoso.com"), ("SmtpHost", "ignored"), ("SmtpPort", "25")), null, null);
        Assert.Equal(("smtp.office365.com", 587, SecureSocketOptions.StartTls), pw.Endpoint());
        Assert.Contains("password", string.Join(" ", pw.Problems()));
        var oauth = MailConfig.Load(S(("MailMode", "ExchangeOnline"), ("ExoAuth", "OAuth"), ("MailFrom", "insights@contoso.com"),
                                      ("ExoTenantId", "contoso.onmicrosoft.com"), ("ExoClientId", "not-a-guid")), null, "secret");
        Assert.Single(oauth.Problems());
    }

    [Fact]
    public void Recipients_are_split_and_checked()
    {
        var r = MailConfig.Recipients("a@contoso.com; b@contoso.com,\nnonsense ; ");
        Assert.Equal(["a@contoso.com", "b@contoso.com"], r.Select(x => x.Address));
    }

    [Fact]
    public void A_refused_login_is_described_as_one() =>
        Assert.StartsWith("The server refused the user name or password", Mailer.Describe(new AuthenticationException("535 bad credentials")));
}

public class FreshnessTests
{
    static readonly DateTime Now = new(2026, 9, 27, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Fresh_data_shows_no_banner() => Assert.Null(Freshness.Describe(Now.AddHours(-10), 36, "Succeeded", null, Now.AddHours(-11), Now));

    [Fact]
    public void Old_data_and_a_failed_run_do()
    {
        Assert.Contains("40 hours ago", Freshness.Describe(Now.AddHours(-40), 36, "Succeeded", null, null, Now));
        Assert.Contains("failed at \"Copilot licenses from Graph\"", Freshness.Describe(Now.AddHours(-2), 36, "Failed", "Copilot licenses from Graph", Now.AddHours(-3), Now));
    }
}

public class SignInTests
{
    const string Mine = "S-1-5-21-100-200-300-1001", Theirs = "S-1-5-21-100-200-300-1002";

    [Fact]
    public void A_person_with_a_SID_on_record_is_only_the_account_with_it()
    {
        Assert.True(AccessRules.SidMatches(Mine, Mine));
        Assert.True(AccessRules.SidMatches(Mine.ToLowerInvariant(), Mine));
        Assert.False(AccessRules.SidMatches(Theirs, Mine));
        Assert.False(AccessRules.SidMatches(Theirs, null));
    }

    [Fact]
    public void A_person_with_no_SID_on_record_is_matched_by_name() =>
        Assert.True(AccessRules.SidMatches(null, Mine) && AccessRules.SidMatches(" ", null));

    [Fact]
    public void Only_the_SID_or_an_administrators_map_can_make_an_account_a_person_with_no_SID_on_record()
    {
        /* Found by its SID: the person. */
        Assert.True(AccessRules.MayBe(UpnSource.Sid, Mine, Mine));
        /* An administrator's mapping: the person, unless the directory records someone else's SID for them. */
        Assert.True(AccessRules.MayBe(UpnSource.IdentityMap, null, Mine));
        Assert.True(AccessRules.MayBe(UpnSource.IdentityMap, Mine, Mine));
        Assert.False(AccessRules.MayBe(UpnSource.IdentityMap, Theirs, Mine));
        /* Active Directory's answer or the sign-in name: only with the account's own SID on record. In another
           forest an account can carry anyone's UPN, and with no SID on record it was let in as them. */
        Assert.False(AccessRules.MayBe(UpnSource.Directory, null, Mine));
        Assert.False(AccessRules.MayBe(UpnSource.Directory, " ", Mine));
        Assert.False(AccessRules.MayBe(UpnSource.Directory, Theirs, Mine));
        Assert.False(AccessRules.MayBe(UpnSource.Directory, Mine, null));
        Assert.True(AccessRules.MayBe(UpnSource.Directory, Mine, Mine));
    }

    [Fact]
    public void Nothing_in_the_options_lets_a_URL_choose_the_viewer() =>
        Assert.Null(typeof(InsightsOptions).GetProperty("AllowViewAs"));
}

public class PrivacyNavigationTests
{
    static Viewer V(params string[] roles) => VS([], roles);

    /// <summary>A viewer granted these sections (a Sections grant) and these roles.</summary>
    static Viewer VS(string[] sections, params string[] roles) =>
        new() { WindowsName = @"CONTOSO\me", Upn = "me@contoso.com", Level = 3, InDirectory = true, Roles = new HashSet<string>(roles, StringComparer.OrdinalIgnoreCase),
                SectionKeys = Granted.Sections(roles, sections) };

    [Fact]
    public void Privacy_mode_hides_every_page_that_names_people()
    {
        var paths = Pages.Nav.For(VS(Granted.All, Roles.All), privacyMode: true).SelectMany(g => g.Pages).ToList();
        /* The person record stays: a data-subject request is about one named person, on request. */
        Assert.Equal(["/compliance/person"], paths.Where(p => p.Role is not null).Select(p => p.Path).Distinct());
        Assert.Contains(paths, p => p.Path == "/leadership");
        Assert.Contains(paths, p => p.Path == "/admin/privacy");
    }

    [Fact]
    public void A_report_turned_off_is_gone_for_everyone_and_an_admin_page_cannot_be()
    {
        var hidden = new HashSet<string>(["/adoption/cohorts", "/Leadership/", "/admin/health"], StringComparer.OrdinalIgnoreCase);
        var paths = Pages.Nav.For(VS(Granted.All, Roles.All), hidden: hidden).SelectMany(g => g.Pages).Select(p => p.Path).ToList();
        Assert.DoesNotContain("/adoption/cohorts", paths);
        Assert.Contains("/adoption", paths);
        Assert.True(Pages.HiddenReports.Is(hidden, "/adoption/cohorts/"));
        Assert.False(Pages.HiddenReports.Is(hidden, "/adoption"));
        Assert.False(Pages.HiddenReports.Is(null, "/adoption/cohorts"));
        /* Every report can be chosen, and no Admin page: an administrator can always get back to turn one on. */
        var choices = Pages.HiddenReports.Choices.SelectMany(g => g.Pages).ToList();
        Assert.DoesNotContain(choices, p => p.Admin);
        /* Each listing of a page in a section (the non-human page in three, each with its own switch), and the parts
           that were pages of their own. */
        Assert.Equal(Pages.Nav.Groups.SelectMany(g => g.Pages).Count(p => !p.Admin) + Pages.HiddenReports.Parts.Count, choices.Count);
        Assert.Contains(Pages.Nav.Groups.SelectMany(g => g.Pages), p => p.Path == "/admin/reports" && p.Admin);
        /* A name for the setting fits its column (64). */
        Assert.All(choices, p => Assert.True((Pages.HiddenReports.Prefix + p.Path).Length <= 64));
    }

    [Fact]
    public void Every_page_says_what_it_answers_and_a_section_keeps_its_headings_together()
    {
        foreach (var g in Pages.Nav.Groups)
        {
            foreach (var p in g.Pages)
            {
                var what = Pages.NavText.What(p);
                Assert.False(string.IsNullOrWhiteSpace(what), $"{p.Path} has no description in NavText");
                Assert.True(what!.Length <= 100 && what.EndsWith('.') || what.EndsWith('?'), $"{p.Path}: one short sentence ({what.Length} characters)");
                if (p.Role is not null) Assert.Contains($"Needs the {p.Role} role.", Pages.NavText.Tip(p));
            }
            /* Under headings, or under none: and each heading once, its pages side by side in the list. */
            var subs = Pages.NavText.Sub(g.Pages).ToList();
            Assert.True(subs.All(x => x.Heading is null) ? subs.Count == 1 : subs.All(x => x.Heading is not null), g.Persona);
            Assert.Equal(subs.Count, subs.Select(x => x.Heading).Distinct().Count());
            Assert.Equal(g.Pages.Count, subs.Sum(x => x.Pages.Count));
        }
    }

    [Fact]
    public void Times_are_shown_in_the_zone_chosen_else_the_data_s_else_the_server_s()
    {
        var eastern = TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time");
        Assert.Equal("Pacific Standard Time", Data.Zones.Resolve("Pacific Standard Time", "Eastern Standard Time").Id);
        Assert.Equal("Eastern Standard Time", Data.Zones.Resolve(null, "Eastern Standard Time").Id);
        Assert.Equal("Eastern Standard Time", Data.Zones.Resolve("No such zone", "Eastern Standard Time").Id);
        Assert.Equal(TimeZoneInfo.Local.Id, Data.Zones.Resolve(" ", null).Id);
        Assert.Equal("Eastern Time", Data.Zones.Label(eastern));
        Assert.Equal("UTC", Data.Zones.Label(TimeZoneInfo.Utc));
        /* Summer and winter: the offset is the zone's on that day, not today's. */
        Assert.Equal("2026-07-01 08:45 Eastern Time", Data.Zones.Stamp(new DateTime(2026, 7, 1, 12, 45, 0), eastern));
        Assert.Equal("2026-01-15 07:45 Eastern Time", Data.Zones.Stamp(new DateTime(2026, 1, 15, 12, 45, 0), eastern));

        /* A table's (UTC) column is shown in the zone and says so, on the page and in its CSV; other columns are left alone. */
        var t = new Pages.Table { Headers = ["When (UTC)", "Day", "Who"], Zone = eastern };
        t.Rows.Add([new DateTime(2026, 10, 2, 3, 30, 0), new DateTime(2026, 10, 2), "a"]);
        var html = t.Render().Value!;
        Assert.Contains("When (Eastern Time)", html);
        Assert.Contains("2026-10-01 23:30", html);
        Assert.Contains("2026-10-02</td>", html);
        var csv = t.ToCsv();
        Assert.Contains("\"When (Eastern Time)\"", csv);
        Assert.Contains("\"2026-10-01 23:30:00\"", csv);
        /* With no zone given, it stays UTC, as its header says. */
        var u = new Pages.Table { Headers = ["When (UTC)"] };
        u.Rows.Add([new DateTime(2026, 10, 2, 3, 30, 0)]);
        Assert.Contains("When (UTC)", u.Render().Value);
        Assert.Contains("2026-10-02 03:30", u.Render().Value);

        /* The stale-data banner names the zone too. */
        Assert.Contains("(2026-10-01 20:00 Eastern Time)", Freshness.Describe(new DateTime(2026, 10, 2, 0, 0, 0), 36, null, null, null, new DateTime(2026, 10, 4, 0, 0, 0), eastern));
    }

    [Fact]
    public void A_report_has_one_name_that_no_other_report_or_section_has()
    {
        var pages = Pages.Nav.Groups.SelectMany(g => g.Pages).ToList();
        var sections = Pages.Nav.Groups.Select(g => g.Persona).ToHashSet(StringComparer.OrdinalIgnoreCase);
        /* Not the name of a section ("People" the report beside People the section), and no two alike but the one breach
           report that Licensing, Security and Compliance each carry. A section of one page may name it after itself
           (Weekly report): there is nothing beside it to mistake it for. */
        Assert.DoesNotContain(Pages.Nav.Groups.SelectMany(g => g.Pages.Select(p => (g, p))),
            x => sections.Contains(x.p.Title) && !(x.g.Pages.Count == 1 && x.g.Persona == x.p.Title));
        Assert.Equal(["Weekly report"], Pages.Nav.Groups.SelectMany(g => g.Pages).Where(p => sections.Contains(p.Title)).Select(p => p.Title));
        var twice = pages.GroupBy(p => p.Title).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        /* And AI apps beyond Copilot and a resource's detail, listed in Governance and in AI platforms (3.3.0), so a platform
           team's one grant opens them. */
        Assert.Equal(["Copilot on non-human accounts", "Person record", "AI apps beyond Copilot", "AI resource detail"], twice);
        /* The name in the list is the title on the page: every name is some page's own title. */
        var titles = typeof(Pages.InsightsPage).Assembly.GetTypes().Where(t => !t.IsAbstract && typeof(Pages.InsightsPage).IsAssignableFrom(t))
            .Select(t => ((Pages.InsightsPage) System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(t)).Title).ToHashSet();
        /* But Access profiles: a tab of Access, kept in the list as the right an Admin grant limited to it names. */
        Assert.DoesNotContain(pages, p => !titles.Contains(p.Title) && p.Path != Pages.Admin.AccessModel.ProfilesAddress);
    }

    [Fact]
    public void Your_most_used_offers_only_reports_the_viewer_may_open_now()
    {
        var groups = Pages.Nav.For(VS([Sections.Leadership, Sections.Regions], Roles.Adoption), hidden: new HashSet<string>(["/adoption/cohorts"], StringComparer.OrdinalIgnoreCase));
        /* Most opened first: an admin page, the start page, a report turned off, one of a section they do not hold, and one twice. */
        var picked = MostUsed.Pick(["/admin/health", "/adoption/", "/", "/adoption/cohorts", "/licensing/unused", "/leadership", "/adoption", "/regions"], groups);
        Assert.Equal(["/adoption", "/leadership", "/regions"], picked.Select(p => p.Path));
        /* Fewer than three is no section at all; and never more than ten. */
        Assert.Empty(MostUsed.Pick(["/adoption", "/leadership"], groups));
        Assert.Equal(10, MostUsed.Pick(groups.SelectMany(g => g.Pages).Select(p => p.Path).ToList(), groups).Count);
    }

    [Fact]
    public void The_new_named_lists_need_their_roles()
    {
        var paths = Pages.Nav.For(V()).SelectMany(g => g.Pages).Select(p => p.Path).ToList();
        Assert.DoesNotContain("/licensing/leavers", paths);
        Assert.DoesNotContain("/enablement/champions", paths);
        /* Their sections need the role too, aggregates included. */
        Assert.DoesNotContain("/licensing/pool", paths);
        Assert.DoesNotContain("/compliance/sites", paths);
        var withRoles = Pages.Nav.For(V(Roles.Licensing, Roles.Compliance)).SelectMany(g => g.Pages).Select(p => p.Path).ToList();
        Assert.Contains("/licensing/leavers", withRoles);
        Assert.Contains("/compliance/sites", withRoles);
        /* The pool is the whole tenant's: the Licensing role alone no longer opens it, the whole-organization view does. */
        Assert.DoesNotContain("/licensing/pool", withRoles);

    }
}

/// <summary>A mapping file downloaded, edited and uploaded again lands on the values it came from.</summary>
public class MappingFileTests
{
    [Fact]
    public void Value_names_survive_the_round_trip_through_a_download()
    {
        var t = new CopilotInsights.Pages.Table { Headers = ["ColumnId", "Value", "Name", "Note"] };
        t.Rows.Add([6, "-agent:7", "Travel helper", "from the CoE"]);
        t.Rows.Add([11, "@label", "Confidential", null]);
        t.Rows.Add([3, "Word, desktop", "Word", null]);
        var (rows, errors) = CopilotInsights.Data.CsvUpload.ValueNames(t.ToCsv());
        Assert.Empty(errors);
        Assert.Equal([("-agent:7", "Travel helper"), ("@label", "Confidential"), ("Word, desktop", "Word")], rows.Select(r => (r.Value, r.Name)));
        Assert.Equal((short)6, rows[0].ColumnId);
    }

    [Fact]
    public void Training_records_survive_the_round_trip_through_a_download()
    {
        var t = new CopilotInsights.Pages.Table { Headers = ["UPN", "Session", "Date"] };
        t.Rows.Add(["ada@contoso.com", "=Copilot in Excel", "2026-09-30"]);
        var (rows, errors) = CopilotInsights.Data.CsvUpload.Training(t.ToCsv());
        Assert.Empty(errors);
        Assert.Equal(("ada@contoso.com", "=Copilot in Excel", new DateTime(2026, 9, 30)), Assert.Single(rows));
    }

    [Theory]
    [InlineData("'=SUM(A1)", "=SUM(A1)")]
    [InlineData("'-3", "-3")]
    [InlineData("'quoted", "'quoted")]
    [InlineData("'", "'")]
    public void Unguard_removes_only_the_formula_guard(string cell, string expected) => Assert.Equal(expected, CopilotInsights.Data.CsvUpload.Unguard(cell));

    [Fact]
    public void The_reports_beside_a_report_are_the_ones_offered_in_its_section()
    {
        var all = CopilotInsights.Pages.Nav.Groups;
        var adoption = all.Single(g => g.Persona == "Adoption");
        var (before, after, section) = CopilotInsights.Pages.Nav.Beside(all, adoption.Pages[1].Path);
        Assert.Equal((adoption.Pages[0], adoption.Pages[2], adoption), (before, after, section));
        // The first has nothing before it, the last nothing after; neither reaches into the next section.
        Assert.Null(CopilotInsights.Pages.Nav.Beside(all, adoption.Pages[0].Path).Before);
        Assert.Null(CopilotInsights.Pages.Nav.Beside(all, adoption.Pages[^1].Path).After);
        // A page left out of what is offered (hidden, or not this person's) is stepped over, and is beside nothing.
        var without = all.Select(g => g == adoption ? g with { Pages = [.. g.Pages.Where((_, i) => i != 1)] } : g).ToList();
        Assert.Equal(adoption.Pages[2], CopilotInsights.Pages.Nav.Beside(without, adoption.Pages[0].Path).After);
        Assert.Null(CopilotInsights.Pages.Nav.Beside(without, adoption.Pages[1].Path).Section);
        Assert.Null(CopilotInsights.Pages.Nav.Beside(all, "/").Section);
    }

    [Fact]
    public void An_address_with_no_page_is_answered_with_the_reports_nearest_to_it()
    {
        var all = CopilotInsights.Pages.Nav.Groups;
        // A page that is not there, under a section that is: that section's reports.
        var near = CopilotInsights.Pages.Nav.Near(all, "/adoption/nope");
        Assert.Equal(6, near.Count);
        Assert.All(near, p => Assert.StartsWith("/adoption", p.Path));
        // A word of a report's name, wherever it sits: the unused-licenses report comes first.
        Assert.Equal("/licensing/unused", CopilotInsights.Pages.Nav.Near(all, "/reports/unused-licenses")[0].Path);
        // Nothing to go on: nothing is offered. And only what this person is offered is.
        Assert.Empty(CopilotInsights.Pages.Nav.Near(all, "/zz"));
        Assert.Empty(CopilotInsights.Pages.Nav.Near(all, null));
        var open = all.Where(g => g.Role is null).ToList();
        Assert.DoesNotContain(CopilotInsights.Pages.Nav.Near(open, "/licensing/unused"), p => p.Path.StartsWith("/licensing"));
    }

    [Fact]
    public void A_part_of_the_organization_that_is_not_shown_is_said_so()
    {
        static ReportContext C(string? root, string? asked, OrgRefusal why = OrgRefusal.None) => new()
        {
            Viewer = new Viewer { WindowsName = "x", Roles = new HashSet<string>() }, Days = 30, Start = new DateTime(2026, 9, 1), End = new DateTime(2026, 9, 30),
            Root = root, OrgAsked = asked, OrgWhy = why, MinGroupSize = 5, InactiveDays = 30,
        };
        Assert.Null(C(null, null).OrgNote);
        Assert.Null(C("ada@contoso.com", null).OrgNote);
        // Someone who sees everything, an old link: the whole organization, and why.
        Assert.StartsWith("No one in the organization directory has the sign-in gone@contoso.com, so this shows the whole organization.", C(null, "gone@contoso.com").OrgNote);
        // Someone who sees their own part: the same words whether or not there is such a person.
        Assert.Equal("ceo@contoso.com is not in your part of the organization, so this shows yours.", C("ada@contoso.com", "ceo@contoso.com").OrgNote);
        // A part smaller than the minimum group size, or any part in privacy mode, is not shown on its own.
        Assert.Equal("riley@contoso.com and the people under them are fewer than 5, the minimum group size, so they are not shown on their own. This shows the whole organization.",
            C(null, "riley@contoso.com", OrgRefusal.TooSmall).OrgNote);
        Assert.Equal("Privacy mode is on, so a report is not narrowed to a manager's part of the organization. This shows your part of the organization.",
            C("ada@contoso.com", "riley@contoso.com", OrgRefusal.Privacy).OrgNote);
        Assert.True(C(null, "riley@contoso.com", OrgRefusal.TooSmall).OrgRefused);
        Assert.False(C(null, "gone@contoso.com", OrgRefusal.NotFound).OrgRefused);
    }

    [Fact]
    public void A_heat_map_cell_says_what_its_figure_counts()
    {
        Assert.Equal("Wed, 14:00 to 14:59: 20 interactions", CopilotInsights.Charts.Chart.CellTip("Wed", "14:00 to 14:59", 20, CopilotInsights.Charts.Fmt.Count, "interactions", "interaction"));
        Assert.Equal("Wed, 03:00 to 03:59: 1 interaction", CopilotInsights.Charts.Chart.CellTip("Wed", "03:00 to 03:59", 1, CopilotInsights.Charts.Fmt.Count, "interactions", "interaction"));
        Assert.Equal("Finance, 1 Sep: 45% of its people used Copilot", CopilotInsights.Charts.Chart.CellTip("Finance", "1 Sep", 0.45, CopilotInsights.Charts.Fmt.Percent, "of its people used Copilot"));
        // No figure, no unit; and a chart that names none reads as before.
        Assert.Equal("Finance, 1 Sep: —", CopilotInsights.Charts.Chart.CellTip("Finance", "1 Sep", null, CopilotInsights.Charts.Fmt.Percent, "of its people used Copilot"));
        Assert.Equal("Finance, 1 Sep: 3", CopilotInsights.Charts.Chart.CellTip("Finance", "1 Sep", 3, CopilotInsights.Charts.Fmt.Count));
    }

    [Fact]
    public void Every_kind_in_the_audit_log_has_its_own_name()
    {
        string[] kinds = ["View", "Denied", "Export", "Api", "Admin"];
        // The data API's calls were counted under a second "Admin changes".
        Assert.Equal(kinds.Length, kinds.Select(k => CopilotInsights.Pages.Admin.AuditModel.KindName(k, many: true)).Distinct().Count());
        Assert.Equal(kinds.Length, kinds.Select(k => CopilotInsights.Pages.Admin.AuditModel.KindName(k)).Distinct().Count());
        Assert.Equal("Data API calls", CopilotInsights.Pages.Admin.AuditModel.KindName("Api", many: true));
        Assert.Equal("Admin change", CopilotInsights.Pages.Admin.AuditModel.KindName("Admin"));
    }

    [Fact]
    public void An_information_icon_is_tied_to_the_last_word_of_its_label()
    {
        static string Html(Microsoft.AspNetCore.Html.IHtmlContent c)
        {
            using var w = new StringWriter();
            c.WriteTo(w, System.Text.Encodings.Web.HtmlEncoder.Default);
            return w.ToString();
        }
        var h = Html(InfoTip.After("Hours saved (estimate)", "From the minutes in Admin."));
        Assert.StartsWith("Hours saved <span class=\"nb\">(estimate)<button", h);
        Assert.Contains("aria-label=\"Hours saved (estimate): From the minutes in Admin.\"", h);
        // One word: the whole label goes with the icon. No text: no icon, and the label is only encoded.
        Assert.StartsWith("<span class=\"nb\">Adoption<button", Html(InfoTip.After("Adoption", "x")));
        Assert.Equal("R&amp;D use", Html(InfoTip.After("R&D use", null)));
    }
}
