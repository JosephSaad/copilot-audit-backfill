using CopilotInsights.Data;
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

    [Fact]
    public void Stories_are_not_offered() => Assert.False(SuccessStories.Offered);

    [Fact]
    public void The_menu_has_no_Success_stories_and_the_page_goes_to_Start()
    {
        var layout = Source("dashboard", "CopilotInsights", "Pages", "Shared", "_Layout.cshtml");
        var at = layout.IndexOf("href=\"/stories\"", StringComparison.Ordinal);
        Assert.True(at > 0);
        Assert.Contains("@if (CopilotInsights.Data.SuccessStories.Offered)", layout[Math.Max(0, at - 300)..at]);
        /* Every handler, a visit or a change, runs through the filter: none is reached while stories are not offered. */
        var page = Source("dashboard", "CopilotInsights", "Pages", "Enablement", "Stories.cs");
        Assert.Contains("""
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
        Assert.Contains("""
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
