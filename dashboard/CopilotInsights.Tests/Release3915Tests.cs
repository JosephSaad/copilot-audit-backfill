using CopilotInsights.Data;
using CopilotInsights.Infrastructure;
using CopilotInsights.Pages;
using CopilotInsights.Pages.Admin;
using CopilotInsights.Pages.Agents;
using Xunit;

namespace CopilotInsights.Tests;

/// <summary>
/// Agents shared and not shared, by use; each month's sharing kept and compared; the two company-wide choices told
/// apart, with what each opens; and a weekly email with no more than its figures.
/// </summary>
public class Release3915Tests
{
    static string Repo(params string[] path)
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "dashboard", "CopilotInsights", "Pages")))
                return File.ReadAllText(Path.Combine([d.FullName, .. path])).Replace("\r\n", "\n");
        throw new DirectoryNotFoundException("dashboard/CopilotInsights");
    }

    static string Source(params string[] path) => Repo(["dashboard", "CopilotInsights", .. path]);

    static Viewer V(bool wide, params string[] sections) => new()
    {
        WindowsName = "a@contoso.com", Upn = "a@contoso.com", Level = 5, InDirectory = true,
        SectionKeys = sections.ToHashSet(StringComparer.OrdinalIgnoreCase),
        OrgWideSections = (wide ? sections : []).ToHashSet(StringComparer.OrdinalIgnoreCase),
        Roles = new HashSet<string>(sections.Where(AccessRules.IsPersona), StringComparer.OrdinalIgnoreCase),
    };

    static List<string> Pages(Viewer v) => [.. Nav.For(v).SelectMany(g => g.Pages).Select(p => p.Path)];

    /* ---- What each of the two company-wide choices opens ---- */

    [Fact]
    public void Sections_granted_for_the_whole_company_open_their_company_wide_pages_and_no_others()
    {
        var own = Pages(V(false, Sections.Licensing, Sections.Forecasting));
        Assert.DoesNotContain("/licensing/pool", own);
        Assert.DoesNotContain("/forecasting/budget", own);
        var wide = Pages(V(true, Sections.Licensing, Sections.Forecasting));
        Assert.Contains("/licensing/pool", wide);
        Assert.Contains("/forecasting/budget", wide);
        Assert.Contains("/forecasting/spend-limits", wide);
        Assert.DoesNotContain("/leadership/costs", wide);
        /* So neither refusal sends someone for the role that widens everything. */
        Assert.Contains("so it needs this section for the whole company.", Source("Pages", "InsightsPage.cs"));
        Assert.Contains("so it needs Leadership for the whole company.", Source("Pages", "Leadership", "Costs.cs"));
    }

    [Fact]
    public void The_two_choices_are_named_by_what_they_widen()
    {
        Assert.Equal("Company-wide access (all sections)", Roles.Title(Roles.Organization));
        Assert.Equal("Organization", Roles.Organization);   // as stored, and as the views and Power BI read it
        var picker = Source("Pages", "Admin", "SectionPicker.cs");
        Assert.Contains("Their own team, these sections only", picker);
        Assert.Contains("Whole company, these sections only", picker);
        Assert.Contains("also widens the sections they get from other grants and groups", SectionPicker.CompanyWideNote);
    }

    [Fact]
    public void A_page_in_two_sections_is_reached_through_the_one_held_for_the_whole_company()
    {
        var v = new Viewer
        {
            WindowsName = "a@contoso.com", Upn = "a@contoso.com", Level = 5, InDirectory = true,
            SectionKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Sections.Governance, Sections.Platforms },
            OrgWideSections = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Sections.Platforms },
            Roles = new HashSet<string>(),
        };
        Assert.Contains("/governance/ai-apps", Pages(v));
        var reached = Nav.SectionFor("/governance/ai-apps", v)!.Key;
        Assert.Equal(Sections.Platforms, reached);
        Assert.True(v.ForSection(reached).OrgWide);
    }

    [Fact]
    public void Both_roles_that_widen_every_section_say_so_where_they_are_ticked()
    {
        Assert.NotEqual("", SectionPicker.WidensNote(Roles.Organization));
        Assert.NotEqual("", SectionPicker.WidensNote(Roles.AdhocReporting));
        foreach (var r in new[] { Roles.Admin, Roles.Licensing, Roles.Preview }) Assert.Equal("", SectionPicker.WidensNote(r));
        Assert.Contains("every other section this person has", Roles.Describe[Roles.AdhocReporting]);
    }

    [Fact]
    public void The_license_pool_of_the_api_is_for_the_whole_company_as_its_page_is()
    {
        var api = Source("Infrastructure", "DataApi.cs");
        Assert.Contains("section: Sections.Licensing, wholeCompany: true));", api);
        Assert.Contains("else if (wholeCompany && c.Root is not null) refusal =", api);
    }

    [Fact]
    public void A_refusal_offers_the_profiles_that_would_open_the_page_for_the_whole_company()
    {
        Assert.False(InsightsPage.OpensCompanyWide(false, [Roles.Sections]));
        Assert.True(InsightsPage.OpensCompanyWide(true, [Roles.Sections]));
        /* The section is for a team, and another role of the same profile widens it. */
        Assert.True(InsightsPage.OpensCompanyWide(false, [Roles.Sections, Roles.Organization]));
        Assert.True(InsightsPage.OpensCompanyWide(false, [Roles.Sections, Roles.AdhocReporting]));
        Assert.False(InsightsPage.OpensCompanyWide(false, [Roles.Sections, Roles.Preview]));
    }

    /* ---- Shared and not shared ---- */

    [Fact]
    public void Shared_counts_viewers_and_editors_and_says_when_it_is_not_recorded()
    {
        Assert.Equal("Yes", Workbook.SharedText(true));
        Assert.Equal("No", Workbook.SharedText(false));
        Assert.Equal("Not recorded", Workbook.SharedText(null));
        foreach (var c in new[] { "ViewerUsers", "ViewerGroups", "EditorUsers", "EditorGroups" }) Assert.Contains($"i.{c} > 0", Workbook.SharedSql);
        Assert.True(new SharingCounts(0, 0, 0, 1).Shared);
        Assert.False(new SharingCounts(0, 0, 0, 0).Shared);
        Assert.False(new SharingCounts(0, 0, null, null).Shared);
        Assert.Null(new SharingCounts(null, null, 0, 0).Shared);
        Assert.Null(new SharingCounts(0, null, 0, 0).Shared);
        Assert.Contains("(\"Agents\", new(\"Agent inventory: Agents not shared\", \"/agents/unshared\"))", Source("Pages", "Nav.cs"));
    }

    [Fact]
    public void What_changed_between_two_months()
    {
        static SharingCounts C(int? vu, int? vg, int? eu = 0, int? eg = 0) => new(vu, vg, eu, eg);
        Assert.Equal(SharingModel.NowShared, SharingModel.Change(C(0, 0), C(3, 0)));
        Assert.Equal(SharingModel.NoLongerShared, SharingModel.Change(C(3, 0), C(0, 0)));
        Assert.Equal(SharingModel.More, SharingModel.Change(C(3, 0), C(5, 0)));
        Assert.Equal(SharingModel.Fewer, SharingModel.Change(C(3, 1), C(3, 0)));
        Assert.Equal(SharingModel.Differently, SharingModel.Change(C(30, 0), C(0, 1)));
        Assert.Equal(SharingModel.Same, SharingModel.Change(C(3, 1), C(3, 1)));
        Assert.Equal(SharingModel.Unknown, SharingModel.Change(C(null, null), C(3, 1)));
        /* A workbook without its editor columns one month is not fewer editors. */
        Assert.Equal(SharingModel.Unknown, SharingModel.Change(C(3, 1, 2, 0), C(3, 1, null, null)));
        Assert.Equal(SharingModel.Unknown, SharingModel.Change(C(0, 0, null, null), C(0, 0, 2, 0)));
        Assert.Equal(SharingModel.NewAgent, SharingModel.Change(null, C(3, 1)));
        Assert.Equal(SharingModel.Gone, SharingModel.Change(C(3, 1), null));
        Assert.Equal(SharingModel.Gone, SharingModel.Change(null, null));
    }

    [Fact]
    public void A_months_sharing_is_replaced_while_the_month_lasts_and_kept_after()
    {
        var load = Repo("tools", "Import-AgentWorkbook.ps1");
        Assert.Contains("DELETE FROM dash.AgentSharingMonth WHERE MonthStart = @month;", load);
        Assert.Contains("OBJECT_ID(N'dash.AgentSharingMonth', N'U') IS NULL", load);
        Assert.Contains("CONSTRAINT PK_DashAgentSharingMonth PRIMARY KEY (MonthStart, InventoryAgentId)", Repo("sql", "Create-CopilotDashboardSchema.sql"));
    }

    [Fact]
    public void Interactions_of_all_copies_count_each_agent_of_the_audit_log_once()
    {
        static TrackerAgent A(string id, int? key, long n) => new() { InventoryAgentId = id, AgentKey = key, Interactions = n };
        static TrackerCopy Copy(TrackerAgent? a) => new(new TrackerLink(), a, false);
        var first = A("one", 7, 40);
        Assert.Null(new TrackerLine().InteractionsAllCopies);
        Assert.Equal(40, new TrackerLine { Agent = first }.InteractionsAllCopies);
        Assert.Equal(55, new TrackerLine { Agent = first, Copies = [Copy(first), Copy(A("two", 7, 40)), Copy(A("three", 8, 15)), Copy(A("four", null, 0))] }.InteractionsAllCopies);
    }

    /* ---- The weekly email ---- */

    [Fact]
    public void The_weekly_email_has_its_figures_one_line_and_no_definitions()
    {
        var weekly = Repo("tools", "Send-CopilotWeeklyReport.ps1");
        foreach (var gone in new[] { "Read this first", "What each number means", "Get-DisabledCallout", "Get-ValueDefinition", "a license another way" })
            Assert.DoesNotContain(gone, weekly);
        string Function(string name)
        {
            var from = weekly.IndexOf($"function {name} {{", StringComparison.Ordinal);
            return weekly[from..weekly.IndexOf("\nfunction ", from + 10, StringComparison.Ordinal)];
        }
        foreach (var body in new[] { Function("New-ReportHtml"), Function("New-ReportText") })
        {
            Assert.Contains("Get-ReportLine $Meta $Table", body);
            Assert.DoesNotContain("Get-ReportNote", body);
        }
        /* What left the email is kept, on the workbook's Notes sheet. */
        Assert.Contains("foreach ($note in (Get-ReportNote $Meta $Weeks)) { $notes += , @('This week', $note) }", weekly);
    }
}
