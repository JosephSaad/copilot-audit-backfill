using Xunit;

namespace CopilotInsights.Tests;

/// <summary>
/// Names in the lists of Leadership, Adoption, Enablement and Forecasting open their detail: a person their record, a
/// manager theirs, a department Departments, an app App detail, an agent Agent detail, a resource its detail. Each goes
/// through the page's shared helpers, which link only where the viewer may open the target, and a download keeps the text.
/// </summary>
public class UsabilityLeadershipTests
{
    static string Root()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "dashboard", "CopilotInsights", "Pages"))) return d.FullName;
        throw new DirectoryNotFoundException("dashboard/CopilotInsights");
    }

    static string Source(params string[] path) =>
        File.ReadAllText(Path.Combine([Root(), "dashboard", "CopilotInsights", .. path])).Replace("\r\n", "\n");

    /* ---- People ---- */

    [Theory]
    [InlineData("Adoption/Adoption.cs", "t.Rows.Add([PersonCell(r.DisplayName, r.UserPrincipalName), r.UserPrincipalName, r.Department, r.JobTitle,")]
    [InlineData("Adoption/ByLicense.cs", "AppCell(r.App, r.AppKey), PersonCell(r.DisplayName, r.UserPrincipalName), r.UserPrincipalName, r.SessionStart]")]
    [InlineData("Enablement/Enablement.cs", "t.Rows.Add([PersonCell(r.DisplayName, r.UserPrincipalName), r.UserPrincipalName, r.Department, r.JobTitle,")]
    [InlineData("Forecasting/Actions.cs", "t.Rows.Add([PersonCell(r.DisplayName, r.UserPrincipalName), r.UserPrincipalName, r.Department,")]
    [InlineData("Forecasting/Planning.cs", "t.Rows.Add([r.Rank, r.Wave, PersonCell(r.DisplayName, r.UserPrincipalName), r.UserPrincipalName, r.Department,")]
    [InlineData("Forecasting/Planning.cs", "r.DisplayName is null ? null : PersonCell(r.DisplayName, r.Upn), r.Upn, r.Department]")]
    [InlineData("OperationsReports.cs", "PersonCell(r.DisplayName, r.UserPrincipalName), r.UserPrincipalName, r.JobTitle,")]
    [InlineData("PeopleReports.cs", "pt.Rows.Add([PersonCell(r.Name, r.Upn), r.Upn, r.Domain,")]
    public void A_persons_name_opens_their_record_and_the_sign_in_stays_text(string file, string row) =>
        Assert.Contains(row, Source(["Pages", .. file.Split('/')]));

    [Theory]
    [InlineData("Adoption/Adoption.cs", "du.ManagerName, du.ManagerUpn, du.LicensedSinceUtc")]
    [InlineData("Enablement/Enablement.cs", "du.ManagerName, du.ManagerUpn, du.LicensedSinceUtc, p.Segment")]
    [InlineData("Forecasting/Actions.cs", "du.ManagerName, du.ManagerUpn, ISNULL(a.D, 0) AS Days")]
    [InlineData("Forecasting/Planning.cs", "du.ManagerName, du.ManagerUpn, du.JobTitle")]
    public void A_manager_opens_their_own_record_by_the_sign_in_the_list_now_reads(string file, string select)
    {
        var page = Source(["Pages", .. file.Split('/')]);
        Assert.Contains(select, page);
        Assert.Contains("public string? ManagerUpn { get; set; }", page);
        /* No manager, no cell: the manager's sign-in is not shown in the name's place. */
        Assert.Contains("r.ManagerName is null ? null : PersonCell(r.ManagerName, r.ManagerUpn)", page);
    }

    [Fact]
    public void Person_record_links_the_manager_the_app_and_the_agent()
    {
        var page = Source("Pages", "PeopleReports.cs");
        Assert.Contains("who.ManagerName is null ? null : PersonCell(who.ManagerName, who.ManagerUpn)", page);
        Assert.Contains("Named(names, r.Manager)", page);
        Assert.Contains("f.AppKey, CASE WHEN ag.AgentSource = N'(no agent)' THEN NULL ELSE f.AgentKey END AS AgentKey", page);
        Assert.Equal(2, page.Split("AppCell(r.App, r.AppKey), AgentCell(r.Agent, r.AgentKey)").Length - 1);
    }

    [Fact]
    public void A_raw_sign_in_is_shown_by_name_only_where_the_directory_knows_it()
    {
        /* Exported by, Leader, Financial owner, Accountable owner: the name with a link, or what was recorded, as it is. */
        const string resolved = "names(signIn) is { } name && !string.Equals(name, signIn.Trim(), StringComparison.OrdinalIgnoreCase) ? PersonCell(name, signIn.Trim()) : signIn";
        Assert.Contains(resolved, Source("Pages", "Leadership", "Reservations.cs"));
        Assert.Contains(resolved, Source("Pages", "Leadership", "CreditChargeback.cs"));
        Assert.Contains(resolved, Source("Pages", "PeopleReports.cs"));
        var outcomes = Source("Pages", "Forecasting", "Planning.cs");
        Assert.Contains("var exporter = await NamesAsync(batches.Select(b => b.ExportedBy));", outcomes);
        Assert.Contains("ExportedBy(b.ExportedBy), b.People, Done(b),", outcomes);
    }

    [Fact]
    public void Privacy_mode_still_names_nobody_new()
    {
        var reservations = Source("Pages", "Leadership", "Reservations.cs");
        Assert.Contains("PrivacyMode ? \"(named in the register)\" : o.LeaderMissing ? o.LeaderName ?? o.LeaderUpn : PersonCell(o.LeaderName, o.LeaderUpn)", reservations);
        Assert.Contains("var leaderName = PrivacyMode ? null : await NamesAsync(", reservations);
        var chargeback = Source("Pages", "Leadership", "CreditChargeback.cs");
        Assert.Contains("EnvironmentsPanel(v, M, C, PrivacyMode ? null : await NamesAsync(v.Lines.Select(l => l.FinancialOwner)));", chargeback);
        Assert.Contains("ownerName is null ? null : Named(ownerName, l.FinancialOwner)", chargeback);
        /* The owner of an agent in another line of business's environment: named for the Agents role only, as before. */
        Assert.Contains("var agentOwner = named ? await NamesAsync(mis.Select(x => x.Owner)) : null;", chargeback);
        Assert.Contains("OwnerCell(agentOwner!(x.Owner), x.Owner)", chargeback);
        Assert.Contains("object? Executive(string? name, string? upn) => PrivacyMode ? name ?? upn : PersonCell(name, upn);", Source("Pages", "Leadership", "ModelTokens.cs"));
        Assert.Contains("upn is null ? name ?? \"Whole organization\" : PrivacyMode ? name ?? upn : PersonCell(name, upn)", Source("Pages", "OperationsReports.cs"));
        Assert.Contains("r.RootUpn is null ? r.RootName ?? \"Whole organization\" : PrivacyMode ? r.RootName ?? r.RootUpn : PersonCell(r.RootName, r.RootUpn)", Source("Pages", "Leadership", "BoardPack.cs"));
    }

    [Fact]
    public void My_peoples_usage_keeps_its_own_link_to_Person_details()
    {
        var mine = Source("Pages", "Leadership", "MyPeople.cs");
        Assert.Contains("protected override object? PersonCell(string? name, string? upn) =>", mine);
        Assert.Contains("new Link(name ?? upn, Ctx.Url(PersonDetailsModel.PagePath, extra: \"upn=\" + Uri.EscapeDataString(upn) + OwnDatesQuery + ForQuery));", mine);
        /* The list it is built on calls its own cell, which My people's usage overrides: not the shared one. */
        Assert.Contains("protected new virtual object? PersonCell(string? name, string? upn) =>", Source("Pages", "Adhoc", "UserUsage.cs"));
    }

    /* ---- Departments, apps, agents, resources ---- */

    [Theory]
    [InlineData("OperationsReports.cs", "tb.Rows.Add([DepartmentCell(d.Name), d.People, d.Started,")]
    [InlineData("OperationsReports.cs", "tb.Rows.Add([a.Day, DepartmentCell(a.Unit), a.Kind,")]
    [InlineData("OperationsReports.cs", "tb.Rows.Add([DepartmentCell(d.Name), d.People, d.Interactions,")]
    [InlineData("OperationsReports.cs", "tb.Rows.Add([DepartmentCell(r.Dept), r.Rank,")]
    [InlineData("Enablement/Enablement.cs", "tbl.Rows.Add([DepartmentCell(d), n,")]
    [InlineData("Forecasting/Forecasting.cs", "t.Rows.Add([DepartmentCell(r.Department), r.People, r.Held,")]
    [InlineData("Leadership/BoardPack.cs", "var row = new List<object?> { DepartmentCell(d.Key) };")]
    public void A_row_that_is_a_department_opens_Departments_on_it(string file, string row) =>
        Assert.Contains(row, Source(["Pages", .. file.Split('/')]));

    [Fact]
    public void Departments_itself_still_filters_its_own_page()
    {
        var page = Source("Pages", "Adoption", "Adoption.cs");
        Assert.Contains("string Only(Row r) => Ctx.Url(Request.Path, extra: \"dept=\" + Uri.EscapeDataString(r.Department));", page);
        Assert.Contains("Pick(r) is { } href ? new Link(r.Department, href) : r.Department", page);
        Assert.DoesNotContain("DepartmentCell(", page);
    }

    [Theory]
    [InlineData("Adoption/ByLicense.cs")]
    [InlineData("Leadership/Leadership.cs")]
    [InlineData("Leadership/Compare.cs")]
    public void An_app_named_for_several_apps_has_no_one_detail_to_open(string file) =>
        /* The key comes back only where the name is one app's. */
        Assert.Contains("CASE WHEN MIN(a.AppKey) = MAX(a.AppKey) THEN CAST(MIN(a.AppKey) AS INT) END", Source(["Pages", .. file.Split('/')]));

    [Fact]
    public void App_and_agent_bars_open_their_detail_through_the_access_check()
    {
        var byLicense = Source("Pages", "Adoption", "ByLicense.cs");
        Assert.Contains("string? AppHref(int? key) => key is null ? null : Open(\"/apps/detail\", $\"app={key}\");", byLicense);
        Assert.Contains("new Bar(a.App, Ratio(a.N, interactions), AppHref(appKeys.GetValueOrDefault(a.App)),", byLicense);
        Assert.Contains("AppHref(m.Key), Note:", byLicense);
        Assert.Contains("legend.Rows.Add([AppCell(sr.Name, appKeys.GetValueOrDefault(sr.Name)),", byLicense);
        Assert.Contains("string? PersonHref(string? upn) => PersonCell(upn, upn) is Link l ? l.Href : null;", byLicense);

        Assert.Contains("Open(\"/apps/detail\", $\"app={a.AppKey}\"), $\"{a.People:#,0} people\")", Source("Pages", "Enablement", "Enablement.cs"));

        var mix = Source("Pages", "Leadership", "Leadership.cs");
        Assert.Contains("is [{ } appKey] ? Open(\"/apps/detail\", $\"app={appKey}\") : null", mix);
        Assert.Contains("a.AgentKey is { } agentKey ? Open(AgentDetailPath, $\"agent={agentKey}\") : null, AgentPeople(a.People))", mix);
        /* An agent's key only where one agent has the name; a name several share gets none. */
        Assert.Contains("CAST(MIN(ag.AgentKey) AS INT) AS AgentKey", mix);
        Assert.Contains("THEN g.UserKey END), CAST(NULL AS INT)\nFROM g JOIN #ag AS ag ON ag.AgentKey = g.Item AND ag.Keys > 1", mix);

        Assert.Contains("apps.Rows.Add([AppCell(n, appKey),", Source("Pages", "Leadership", "Compare.cs"));
    }

    [Fact]
    public void Resources_owners_and_lines_of_business_open_what_the_viewer_may_open()
    {
        var spend = Source("Pages", "Leadership", "AiSpend.cs");
        Assert.Equal(2, spend.Split("== \"Foundry and Azure OpenAI\" ? ResourceCell(").Length - 1);
        Assert.DoesNotContain("Ctx.Url(\"/governance/ai-apps/resource\"", spend);
        Assert.Contains("OwnerCell(ownerName(r.Owner), r.Owner)", Source("Pages", "OperationsReports.cs"));
        Assert.Contains("var chargeback = Open(\"/leadership/credit-chargeback\");", Source("Pages", "Forecasting", "CreditCommitment.cs"));
        Assert.Contains("l.OrgName is { } lob && reservations is not null ? new Link(lob, reservations) : l.OrgName ?? l.OrgId", Source("Pages", "Leadership", "CreditChargeback.cs"));
        Assert.Contains("Open(\"/licensing/reservation-holders\", \"res=\" + Uri.EscapeDataString(r.OrgId)) is { } people ? new Link(r.Name, people) : r.Name", Source("Pages", "Leadership", "Reservations.cs"));
    }

    /* ---- Downloads and labels ---- */

    [Fact]
    public void A_download_carries_a_links_text()
    {
        var table = new CopilotInsights.Pages.Table { Headers = ["Name", "Sign-in"] };
        table.Rows.Add([new CopilotInsights.Pages.Link("Ada Example", "/compliance/person?upn=ada%40example.com"), "ada@example.com"]);
        var csv = table.ToCsv();
        Assert.Contains("\"Ada Example\",\"ada@example.com\"", csv);
        Assert.DoesNotContain("/compliance/person", csv);
        Assert.Contains("<a href=\"/compliance/person?upn=ada%40example.com\">Ada Example</a>", table.Render().Value);
    }

    [Fact]
    public void The_average_cards_on_Usage_by_license_are_titled_in_the_unit_they_show()
    {
        var page = Source("Pages", "Adoption", "ByLicense.cs");
        /* Each card carries the session term: its minutes are the sessions' spans. */
        Assert.Contains("<div class=\\\"klabel\\\">{((HtmlString)InfoTip.After($\"Average hours used: {CardApps[i].Name}\", Glossary.Tip(Glossary.For(\"session\", null)", page);
        Assert.DoesNotContain("Average minutes used", page);
        /* The figure is unchanged: hours, with the minutes a person beneath; and the panel keeps its explanation. */
        Assert.Contains("<div class=\\\"kvalue\\\">{(avg is null ? \"—\" : E(Hours(avg.Value)))}</div>", page);
        Assert.Contains("$\"{avg.Value:#,0} min a person · {g!.People:#,0} people\"", page);
        Assert.Contains("Panels.Add(new(\"Average minutes a person, by app\", new HtmlString(sb.ToString()),\n            \"For each app, the minutes of the sessions", page);
    }
}
