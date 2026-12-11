using System.Reflection;
using System.Runtime.CompilerServices;
using CopilotInsights.Data;
using CopilotInsights.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Xunit;

namespace CopilotInsights.Tests;

/// <summary>
/// Success stories are no longer offered: no menu link, the page's address goes to Start for every visit and change, the
/// Stories role is not offered (only removed where held), Admin › Email keeps the story settings as saved without showing
/// them, and the weekly report quotes no story and sends no curators' reminder. The stories already entered stay.
/// </summary>
public class StoriesHiddenTests
{
    static string Repo()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "dashboard", "CopilotInsights", "Pages"))) return d.FullName;
        throw new DirectoryNotFoundException("dashboard/CopilotInsights");
    }

    static string Source(params string[] path) => File.ReadAllText(Path.Combine([Repo(), .. path])).Replace("\r\n", "\n");

    /* This file may be checked out with CRLF, so its multi-line text is compared as LF, as the source is. */
    static void Has(string expected, string text) => Assert.Contains(expected.Replace("\r\n", "\n"), text);

    [Fact]
    public void Stories_are_not_offered() => Assert.False(SuccessStories.Offered);

    static CopilotInsights.Pages.Enablement.StoriesModel Page()
    {
        /* Nothing run and no services: whatever the page tried to read would fail the test. */
        var m = (CopilotInsights.Pages.Enablement.StoriesModel)RuntimeHelpers.GetUninitializedObject(typeof(CopilotInsights.Pages.Enablement.StoriesModel));
        m.PageContext = new PageContext(new ActionContext(new DefaultHttpContext(), new Microsoft.AspNetCore.Routing.RouteData(), new Microsoft.AspNetCore.Mvc.RazorPages.CompiledPageActionDescriptor()));
        return m;
    }

    [Theory]
    [InlineData("GET", null)]
    [InlineData("POST", "Add")]
    [InlineData("POST", "Approve")]
    [InlineData("GET", "Csv")]
    public async Task Every_visit_and_change_goes_to_Start_and_runs_no_handler(string method, string? handler)
    {
        var page = Page();
        page.HttpContext.Request.Method = method;
        if (handler is not null) page.HttpContext.Request.QueryString = new QueryString("?handler=" + handler);
        var context = new PageHandlerExecutingContext(page.PageContext, [], new Microsoft.AspNetCore.Mvc.RazorPages.Infrastructure.HandlerMethodDescriptor(),
            new Dictionary<string, object?>(), page);
        var ran = false;
        await page.OnPageHandlerExecutionAsync(context, () => { ran = true; return Task.FromResult<PageHandlerExecutedContext>(null!); });
        Assert.False(ran);
        Assert.Equal("~/", Assert.IsType<LocalRedirectResult>(context.Result).Url);
    }

    [Fact]
    public async Task The_page_reads_nothing_even_when_built_without_its_filter()
    {
        /* The morning pre-cache builds pages directly. With no database behind it, any read would throw. */
        var build = typeof(CopilotInsights.Pages.Enablement.StoriesModel).GetMethod("BuildAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        await (Task)build.Invoke(Page(), null)!;
    }

    [Fact]
    public void A_profile_is_not_given_Stories_but_one_that_has_it_keeps_it_until_unticked()
    {
        var check = typeof(CopilotInsights.Pages.Admin.AccessModel).GetMethod("NoNewStories", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;
        void Run(ProfileRole[] roles, ProfileRole[] before)
        {
            try { check.Invoke(null, [roles, before]); }
            catch (TargetInvocationException e) when (e.InnerException is not null) { throw e.InnerException; }
        }
        var stories = new ProfileRole(Roles.Stories, false, null);
        var org = new ProfileRole(Roles.Organization, false, null);
        Assert.Throws<ArgumentException>(() => Run([org, stories], []));
        Assert.Throws<ArgumentException>(() => Run([org, stories], [org]));
        Run([org, stories], [stories]);   // held already: kept
        Run([org], [stories]);            // unticked: removed
        Run([org], []);
    }

    [Fact]
    public void Help_describes_success_stories_to_no_one_who_does_not_administer()
    {
        /* Every article open to someone with every section and seat management but no Admin page. */
        var library = HelpLibrary.Current;
        var reader = new HelpReader(library.Articles.SelectMany(a => a.Sections).ToHashSet(StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase), Seats: true, AnyAdmin: false, FullAdmin: false);
        var open = library.Articles.Where(a => HelpLibrary.Open(a, reader)).ToList();
        Assert.NotEmpty(open);
        foreach (var a in open)
            Assert.False(a.Lines.Any(l => l.Contains("success stor", StringComparison.OrdinalIgnoreCase) || l.Contains("/stories", StringComparison.OrdinalIgnoreCase)), a.Address);
        Assert.Contains(open, a => a.Title == "Beta reports");
    }

    [Fact]
    public void The_roles_description_says_it_is_no_longer_offered() =>
        Assert.StartsWith("No longer offered", Roles.Describe[Roles.Stories]);

    [Fact]
    public void The_menu_has_no_Success_stories_and_the_page_goes_to_Start()
    {
        var layout = Source("dashboard", "CopilotInsights", "Pages", "Shared", "_Layout.cshtml");
        var at = layout.IndexOf("href=\"/stories\"", StringComparison.Ordinal);
        Assert.True(at > 0);
        Assert.Contains("@if (CopilotInsights.Data.SuccessStories.Offered)", layout[Math.Max(0, at - 300)..at]);
        /* Every handler, a visit or a change, runs through the filter: none is reached while stories are not offered. */
        var page = Source("dashboard", "CopilotInsights", "Pages", "Enablement", "Stories.cs");
        Has("""
            public override Task OnPageHandlerExecutionAsync(PageHandlerExecutingContext context, PageHandlerExecutionDelegate next)
                {
                    if (SuccessStories.Offered) return base.OnPageHandlerExecutionAsync(context, next);
                    context.Result = LocalRedirect("~/");
                    return Task.CompletedTask;
                }
            """, page);
        var redirect = typeof(CopilotInsights.Pages.Enablement.StoriesModel).GetMethod("OnPageHandlerExecutionAsync");
        Assert.Equal(typeof(CopilotInsights.Pages.Enablement.StoriesModel), redirect!.DeclaringType);
    }

    [Fact]
    public void The_Stories_role_is_offered_only_where_it_is_held_so_it_can_be_removed()
    {
        var admin = Source("dashboard", "CopilotInsights", "Pages", "Admin", "Admin.cs");
        const string Held = "(r == Roles.Stories && (SuccessStories.Offered || rows.Any(x => Is(x.Role, r))))";
        /* The form's boxes and what a save may give or take: the same rule in both. */
        Assert.Equal(2, admin.Split(Held).Length - 1);
        Assert.DoesNotContain("r == Roles.Preview || r == Roles.Stories", admin);
    }

    [Fact]
    public void Admin_email_keeps_the_story_settings_as_saved_and_does_not_show_them()
    {
        var ops = Source("dashboard", "CopilotInsights", "Pages", "Admin", "Operations.cs");
        Has("""
                    if (!CopilotInsights.Data.SuccessStories.Offered)
                        return SettingWriter.Saved(await SettingWriter.SaveAsync(Db, S.Settings, Viewer.Upn ?? Viewer.WindowsName,
                            new Dictionary<string, string?> { ["WeeklyReportGroupCount"] = WeeklyReportGroupCount }, showValues: true));
            """, ops);
        Assert.Contains("(CopilotInsights.Data.SuccessStories.Offered\n                    ? Input(\"StoriesPerReport\"", ops);
    }

    [Fact]
    public void The_weekly_report_quotes_no_story_and_reminds_no_curator()
    {
        var report = Source("tools", "Send-CopilotWeeklyReport.ps1");
        Assert.Contains("$script:StoriesOffered = $false", report);
        /* Both readers return nothing before they touch the database: no quote, no Stories sheet, nothing stamped, no reminder. */
        Assert.Contains("    param($Connection, [switch] $All)\n    if (-not $script:StoriesOffered) { return }\n", report);
        Assert.Contains("    param($Connection, [datetime] $Week)\n    if (-not $script:StoriesOffered) { return }\n    $ds = Invoke-ReportQuery", report);
        Assert.Contains("if ($Library.Count) {", report);
    }
}
