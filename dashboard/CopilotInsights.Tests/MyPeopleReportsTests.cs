using CopilotInsights.Data;
using CopilotInsights.Infrastructure;
using CopilotInsights.Pages;
using Xunit;

namespace CopilotInsights.Tests;

/// <summary>
/// The two Leadership lists of a manager's own people (My people's usage, My people's agents): who they are open to,
/// whose people they list, their time range, and how they go by email. They name people without a role, so what
/// keeps them safe is checked here: only for someone granted Leadership with the lists that name people; only the
/// viewer's own reporting line, never one named in the address; closed in privacy mode; and the ad hoc pages they are
/// built on still need their role.
/// </summary>
public class MyPeopleReportsTests
{
    const string People = "/leadership/my-people", Agents = "/leadership/my-agents";

    static string Root()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "dashboard", "CopilotInsights", "Pages"))) return Path.Combine(d.FullName, "dashboard", "CopilotInsights");
        throw new DirectoryNotFoundException("dashboard/CopilotInsights");
    }

    static string Source(params string[] path) => File.ReadAllText(Path.Combine([Root(), .. path]));

    static Viewer V(string[] sections, params string[] roles) =>
        new() { WindowsName = @"CONTOSO\me", Upn = "me@contoso.com", Level = 4, InDirectory = true, Roles = new HashSet<string>(roles, StringComparer.OrdinalIgnoreCase),
                SectionKeys = Granted.Sections(roles, sections) };

    /// <summary>The same, the sections granted with the lists that name people (the box ticked on the grant).</summary>
    static Viewer VN(string[] sections, bool previews = false) =>
        new() { WindowsName = @"CONTOSO\me", Upn = "me@contoso.com", Level = 4, InDirectory = true, Roles = new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                SectionKeys = Granted.Sections([], sections), NamedSectionKeys = new HashSet<string>(sections, StringComparer.OrdinalIgnoreCase), PreviewsAll = previews };

    static List<string> Paths(Viewer v, bool privacy = false, IReadOnlySet<string>? hidden = null) =>
        Nav.For(v, privacy, hidden: hidden).SelectMany(g => g.Pages).Select(p => p.Path).ToList();

    [Theory]
    [InlineData(People, "My people's usage")]
    [InlineData(Agents, "My people's agents")]
    public void Both_lists_are_Leadership_pages_that_name_people_without_a_role(string path, string title)
    {
        var section = Nav.SectionOf(path);
        Assert.NotNull(section);
        Assert.Equal("Leadership", section!.Persona);
        Assert.Equal(Sections.Leadership, section.Key);
        var page = Assert.Single(section.Pages, p => p.Path == path);
        Assert.Equal(title, page.Title);
        Assert.Null(page.Role);
        Assert.True(page.Named);
        Assert.False(page.Admin);
        Assert.False(page.WholeOrg);
        Assert.False(page.InPrivacy);
    }

    [Fact]
    public void They_are_listed_for_whoever_has_Leadership_with_the_lists_that_name_people_and_for_nobody_else()
    {
        var leader = Paths(VN([Sections.Leadership]));
        Assert.Contains(People, leader);
        Assert.Contains(Agents, leader);
        /* Leadership granted without the lists that name people: the section, and neither list. */
        var unnamed = Paths(V([Sections.Leadership]));
        Assert.Contains("/leadership", unnamed);
        Assert.DoesNotContain(People, unnamed);
        Assert.DoesNotContain(Agents, unnamed);
        /* A role does not stand in for the tick, and neither does another section granted with it. */
        Assert.DoesNotContain(People, Paths(V([Sections.Leadership], Roles.Licensing, Roles.AdhocReporting, Roles.Organization)));
        Assert.DoesNotContain(People, Paths(new Viewer { WindowsName = @"CONTOSO\me", Upn = "me@contoso.com", Level = 4, InDirectory = true, Roles = new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            SectionKeys = Granted.Sections([], [Sections.Leadership, Sections.Licensing]), NamedSectionKeys = new HashSet<string>([Sections.Licensing], StringComparer.OrdinalIgnoreCase) }));
        /* Another section does not open them, and nothing granted opens nothing. */
        var other = Paths(VN([Sections.Licensing]));
        Assert.DoesNotContain(People, other);
        Assert.DoesNotContain(Agents, other);
        Assert.Empty(Paths(V([])));
        Assert.False(Nav.SectionOpen(People, VN([Sections.Licensing])));
        Assert.True(Nav.SectionOpen(People, VN([Sections.Leadership])));
        Assert.True(Nav.NamesWithoutRole(Sections.Leadership));
        Assert.False(Nav.NamesWithoutRole(Sections.Licensing));
        /* Outside the dashboard's levels: not listed. */
        var outside = new Viewer { WindowsName = @"CONTOSO\out", Upn = "out@contoso.com", Level = null, InDirectory = false, Roles = new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                                   SectionKeys = Granted.Sections([], [Sections.Leadership]), NamedSectionKeys = new HashSet<string>([Sections.Leadership], StringComparer.OrdinalIgnoreCase) };
        Assert.DoesNotContain(People, Paths(outside));
    }

    [Fact]
    public void The_tick_on_a_grant_is_what_gives_a_section_with_its_named_lists()
    {
        ViewerService.GrantRow Grant(string sections, bool named) => new("me@contoso.com", "User", Roles.Sections, null, false, null, sections, named);
        Assert.Equal([Sections.Leadership], AccessRules.Resolve([Grant(Sections.Leadership, true)]).NamedSections);
        Assert.Empty(AccessRules.Resolve([Grant(Sections.Leadership, false)]).NamedSections);
        /* Two grants: only the sections of the one ticked. */
        var both = AccessRules.Resolve([Grant(Sections.Leadership, false), Grant(Sections.Licensing, true)]);
        Assert.Equal([Sections.Licensing], both.NamedSections);
        Assert.Contains(Sections.Leadership, both.Sections);
        /* A role granted the older way opens its own section's named lists as it did, and gives Leadership nothing. */
        Assert.Empty(Granted.Access([Roles.Licensing, Roles.Admin, Roles.Organization, Roles.AdhocReporting]).NamedSections);
        /* The tick still gives the roles it always gave. */
        Assert.Contains(Roles.Licensing, both.Roles);

        /* The page says no for itself too, and says what is needed; the sign-in carries the tick to the viewer. */
        var page = Source("Pages", "InsightsPage.cs");
        Assert.Contains("if (!shared && NamesPeople && RequiredRole is null && !Viewer.NamesIn(Nav.SectionOf(Request.Path)?.Key))", page);
        Assert.Contains("NamedSectionKeys = access.NamedSections,", Source("Infrastructure", "Viewer.cs"));
        /* Subscribing is refused the same way, by the access the sender will find. */
        Assert.Contains("if (report.Named && !later.NamesIn(Nav.SectionOf(report.Path)?.Key))", Source("Pages", "Subscriptions.cs"));
    }

    [Fact]
    public void Privacy_mode_takes_them_out_of_the_menu_and_the_page_refuses_them()
    {
        var v = VN([Sections.Leadership]);
        var hiddenNames = Paths(v, privacy: true);
        Assert.DoesNotContain(People, hiddenNames);
        Assert.DoesNotContain(Agents, hiddenNames);
        /* The section's other pages, which name nobody, stay. */
        Assert.Contains("/leadership", hiddenNames);
        /* The page itself: a list that names people is refused in privacy mode, role or not. */
        var page = Source("Pages", "InsightsPage.cs");
        Assert.Contains("(RequiredRole is not null || NamesPeople) && PrivacyMode && !AllowedInPrivacyMode", page);
        var models = Source("Pages", "Leadership", "MyPeople.cs");
        Assert.Equal(2, Count(models, "public override bool NamesPeople => true;"));
        Assert.DoesNotContain("AllowedInPrivacyMode", models);
    }

    [Fact]
    public void An_administrator_can_turn_them_off_or_mark_them_beta()
    {
        var v = VN([Sections.Leadership]);
        var off = new HashSet<string>([People], StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain(People, Paths(v, hidden: off));
        Assert.Contains(Agents, Paths(v, hidden: off));
        Assert.True(HiddenReports.IsOff(off, People, v));
        /* Beta: closed to a person without the Preview grant, as any report in beta. */
        var none = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var beta = new HashSet<string>([Agents], StringComparer.OrdinalIgnoreCase);
        Assert.True(HiddenReports.Is(HiddenReports.ForViewer(none, beta, v), Agents));
        var previewer = VN([Sections.Leadership], previews: true);
        Assert.False(HiddenReports.Is(HiddenReports.ForViewer(none, beta, previewer), Agents));
    }

    [Fact]
    public void The_people_listed_are_the_viewers_own_never_someone_named_in_the_address()
    {
        var adhoc = Source("Pages", "Adhoc", "Adhoc.cs");
        /* The own-organization branch comes before anything of the address is read as a scope. */
        var own = adhoc.IndexOf("if (OwnOrganization) return await OwnScopeAsync();", StringComparison.Ordinal);
        var parse = adhoc.IndexOf("Scope = AdhocScope.Parse(Request.Query);", StringComparison.Ordinal);
        Assert.True(own > 0 && own < parse, "the viewer's own organization is decided before the address is read as a scope");
        Assert.Equal(1, Count(adhoc, "AdhocScope.Parse(Request.Query)"));

        var start = adhoc.IndexOf("async Task<(string Sql, Dapper.DynamicParameters Args, string Label)?> OwnScopeAsync()", StringComparison.Ordinal);
        var scope = adhoc[start..adhoc.IndexOf("string OwnQuery(bool dates)", start, StringComparison.Ordinal)];
        Assert.Contains("if (OrgRoot is not { } me)", scope);
        Assert.Contains("FROM dash.OrgClosure WHERE AncestorUpn = @me AND Depth > 0", scope);
        Assert.Contains("Scope = new AdhocScope(AdhocScope.ByManager, me, false, null, null,", scope);
        /* The viewer is the manager, and is not in their own list: only the people under them. */
        Assert.Contains("mgr = me, self = 0", scope);
        Assert.Contains("PeopleSql(ManagerFill)", scope);
        /* Only the two dates are read from the address there: no manager, line of business, group or scope. */
        Assert.Equal(2, Count(scope, "Request.Query["));
        Assert.Contains("Request.Query[\"from\"]", scope);
        Assert.Contains("Request.Query[\"to\"]", scope);
        foreach (var key in new[] { "manager", "scope", "lob", "group", "self" })
            Assert.DoesNotContain($"Request.Query[\"{key}\"]", scope);

        /* The Leadership pages are the own-organization ones, with no name box to look anyone up. */
        var models = Source("Pages", "Leadership", "MyPeople.cs");
        Assert.Equal(2, Count(models, "protected override bool OwnOrganization => true;"));
        /* My people's agents has no name box; My people's usage's offers only the viewer's own people, for Who can see your organization. */
        Assert.Equal(1, Count(models, "public override CopilotInsights.Data.LookupKind Lookup => CopilotInsights.Data.LookupKind.None;"));
        Assert.Equal(1, Count(models, "public override CopilotInsights.Data.LookupKind Lookup => CopilotInsights.Data.LookupKind.OwnPeople;"));
        Assert.Equal(2, Count(models, "public override string? RequiredRole => null;"));
        Assert.Contains("public sealed partial class MyPeopleModel(PageServices s) : Adhoc.UserUsageModel(s)", models);
        Assert.Contains("public sealed class MyAgentsModel(PageServices s) : Adhoc.AgentUsageModel(s)", models);
        /* The own-organization form offers no manager, line of business or group. */
        var form = adhoc[adhoc.IndexOf("string OwnForm()", StringComparison.Ordinal)..adhoc.IndexOf("string Form(Dictionary<string, string> lobs", StringComparison.Ordinal)];
        foreach (var box in new[] { "\"manager\"", "\"lob\"", "\"group\"", "\"scope\"" })
            Assert.DoesNotContain(box, form);
    }

    [Fact]
    public void The_ad_hoc_pages_they_are_built_on_still_need_their_role()
    {
        var adhoc = Source("Pages", "Adhoc", "Adhoc.cs");
        Assert.Contains("public override string? RequiredRole => Roles.AdhocReporting;", adhoc);
        Assert.Contains("protected virtual bool OwnOrganization => false;", adhoc);
        foreach (var path in new[] { "/adhoc/user-usage", "/adhoc/agent-usage" })
        {
            var page = Assert.Single(Nav.SectionOf(path)!.Pages, p => p.Path == path);
            Assert.Equal(Roles.AdhocReporting, page.Role);
            /* A report with a role is not one to subscribe to: the ad hoc pages stay out of email. */
            Assert.Null(Subscriptions.Report(path));
        }
        /* Someone with Leadership only is not offered the ad hoc pages. */
        var leader = Paths(V([Sections.Leadership]));
        Assert.DoesNotContain("/adhoc/user-usage", leader);
        Assert.DoesNotContain("/adhoc/agent-usage", leader);
        /* An agent's own page is linked from the Leadership list only for someone who has the Agents section. */
        Assert.Contains("var detail = !OwnOrganization || Viewer.Sees(Sections.Agents);", Source("Pages", "Adhoc", "AgentUsage.cs"));
    }

    [Fact]
    public void The_time_range_is_the_standard_periods_or_dates_of_the_viewers_own()
    {
        Assert.Equal([7, 14, 30, 90, 180, 365, 730, ReportContext.AllData], ReportContext.DayChoices);
        Assert.Equal("All data", ReportContext.ChoiceLabel(ReportContext.AllData));
        var adhoc = Source("Pages", "Adhoc", "Adhoc.cs");
        var form = adhoc[adhoc.IndexOf("string OwnForm()", StringComparison.Ordinal)..adhoc.IndexOf("string Form(Dictionary<string, string> lobs", StringComparison.Ordinal)];
        Assert.Contains("ReportContext.DayChoices.Select(d => (d.ToString(CultureInfo.InvariantCulture), ReportContext.ChoiceLabel(d)))", form);
        Assert.Contains("Select(\"d\", \"Period\", periods, _ownDates ? \"\" : Ctx.Choice.ToString(CultureInfo.InvariantCulture), tipBeside: true)", form);
        Assert.Contains("Input(\"from\", \"From\",", form);
        Assert.Contains("Input(\"to\", \"To\",", form);
        Assert.Contains("Clear the dates and use the period", form);
        /* Dates of the viewer's own win over the period; without them the period is used; All data has no dates. */
        Assert.Contains("_ownDates ? from : Period.From, _ownDates ? to : Period.To", adhoc);
        var models = Source("Pages", "Leadership", "MyPeople.cs");
        Assert.Contains("c.Choice == ReportContext.AllData ? (null, null) : (c.Start, c.End)", models);
        Assert.Equal(2, Count(models, "protected override (DateTime? From, DateTime? To) Period => MyPeople.Period(Ctx);"));
        Assert.Equal(2, Count(models, "public override bool UsesPeriod => true;"));
        /* Each box has its help. */
        var tips = Source("Infrastructure", "FieldTips.cs");
        foreach (var key in new[] { "/leadership/my-people|d", "/leadership/my-people|from", "/leadership/my-people|to", "/leadership/my-people|usage", "/leadership/my-people|license",
                                    "/leadership/my-agents|d", "/leadership/my-agents|from", "/leadership/my-agents|to", "/leadership/my-agents|type" })
            Assert.Contains($"[\"{key}\"]", tips);
    }

    [Fact]
    public void Both_can_be_subscribed_to_and_the_email_keeps_the_filters_but_not_dates()
    {
        Assert.Equal("My people's usage", Subscriptions.Report(People)?.Title);
        Assert.Equal("My people's agents", Subscriptions.Report(Agents)?.Title);
        KeyValuePair<string, string> Q(string k, string v) => new(k, v);
        Assert.Equal("usage=none&license=licensed", Subscriptions.KeepQuery([Q("d", "90"), Q("from", "2026-01-01"), Q("to", "2026-03-31"), Q("usage", "none"), Q("license", "licensed"), Q("p", "3"), Q("sort", "Person")]));
        Assert.Equal("rel=owned&type=all", Subscriptions.KeepQuery([Q("rel", "owned"), Q("type", "all"), Q("handler", "csv"), Q("from", "2026-01-01")]));
        Assert.Null(Subscriptions.KeepQuery([Q("from", "2026-01-01"), Q("to", "2026-03-31")]));
        /* Every standard period can be the one an email covers. */
        foreach (var days in ReportContext.DayChoices)
            Assert.NotEmpty(Subscriptions.Allowed(days));
    }

    [Fact]
    public void The_email_carries_the_whole_list_built_fresh_for_the_person()
    {
        var page = Source("Pages", "InsightsPage.cs");
        /* A list is not taken from the shared cache of a page: it is built for the person it goes to. */
        Assert.Contains("if (EmailsList) await BuildAsync(); else await BuildCachedAsync();", page);
        Assert.Contains("internal Table? ListForEmail => EmailsList ? CsvTable : null;", page);
        var sender = Source("Infrastructure", "SubscriptionSender.cs");
        /* Asked for as the CSV export is, so the list is whole and not one page of it. */
        Assert.Contains("if (model.EmailsList) http.Request.QueryString = new QueryString(http.Request.QueryString.Value + \"&handler=csv\");", sender);
        /* The same checks as any subscription come first: the sender refuses before it builds. */
        Assert.True(sender.IndexOf("if (Subscriptions.Report(s.Path) is not { } report)", StringComparison.Ordinal) < sender.IndexOf("if (model.EmailsList)", StringComparison.Ordinal));
        var models = Source("Pages", "Leadership", "MyPeople.cs");
        Assert.Equal(2, Count(models, "public override bool EmailsList => true;"));
        Assert.Equal(2, Count(models, "public override IReadOnlyList<string> EmailColumns => ["));
    }

    [Fact]
    public void The_attached_file_is_the_list_as_it_is_zipped_when_large_and_left_out_when_too_large()
    {
        var small = System.Text.Encoding.UTF8.GetBytes("Person,Interactions\r\nAvery Morgan,12\r\n");
        var asIs = ReportEmail.ListFile("my-people.csv", small);
        Assert.Equal("my-people.csv", asIs?.Name);
        Assert.Equal(small, asIs?.Data);

        /* Over a megabyte: a zip that holds the CSV under its own name. */
        var line = System.Text.Encoding.UTF8.GetBytes("Avery Morgan,Finance,Yes,120,14,9,2026-11-30\r\n");
        var large = Enumerable.Repeat(line, ReportEmail.ZipOver / line.Length + 2000).SelectMany(b => b).ToArray();
        Assert.True(large.Length > ReportEmail.ZipOver);
        var zipped = ReportEmail.ListFile("my-people.csv", large);
        Assert.Equal("my-people.zip", zipped?.Name);
        Assert.True(zipped!.Value.Data.Length < large.Length);
        using (var zip = new System.IO.Compression.ZipArchive(new MemoryStream(zipped.Value.Data), System.IO.Compression.ZipArchiveMode.Read))
        {
            var entry = Assert.Single(zip.Entries);
            Assert.Equal("my-people.csv", entry.Name);
            Assert.Equal(large.Length, entry.Length);
        }

        /* What will not go through mail even zipped is not attached: the email says where the list is. */
        var noise = new byte[ReportEmail.ListFileBytes + 1024 * 1024];
        new Random(7).NextBytes(noise);
        Assert.Null(ReportEmail.ListFile("my-people.csv", noise));
    }

    [Fact]
    public void A_very_large_organization_is_read_the_way_the_ad_hoc_pages_read_one()
    {
        var adhoc = Source("Pages", "Adhoc", "Adhoc.cs");
        /* One read of the closure by its key fills the people; no row-by-row walk of the hierarchy. */
        Assert.Contains("const string ManagerFill = \"INSERT INTO #people (Upn, UserKey) SELECT c.DescendantUpn, c.DescendantKey FROM dash.OrgClosure AS c WHERE c.AncestorUpn = @mgr AND (@self = 1 OR c.Depth > 0)\\nOPTION (RECOMPILE);\";", adhoc);
        Assert.Contains("IX_people_Key", adhoc);
        Assert.Equal(2, Count(adhoc, "(PeopleSql("));
        /* The Leadership pages add no query of their own: they are the ad hoc pages' models. The panel Who can see your
           organization, in its own file, reads only the grants, through Delegation, after the list is built. */
        var models = Source("Pages", "Leadership", "MyPeople.cs");
        Assert.DoesNotContain("SELECT", models);
        Assert.DoesNotContain("BuildAsync", models);
        var panel = Source("Pages", "Leadership", "WhoCanSee.cs");
        Assert.DoesNotContain("SELECT", panel);
        Assert.DoesNotContain("Db.Query", panel);
        Assert.Contains("await base.BuildAsync();", panel);
    }

    [Fact]
    public void The_menu_says_what_they_are_and_the_guide_lists_them()
    {
        Assert.NotNull(Guidance.For(People));
        Assert.NotNull(Guidance.For(Agents));
        foreach (var path in new[] { People, Agents })
        {
            var page = Subscriptions.Report(path)!;
            Assert.Contains("Names your own people.", NavText.Tip(page));
        }
    }

    static int Count(string text, string part)
    {
        var n = 0;
        for (var i = text.IndexOf(part, StringComparison.Ordinal); i >= 0; i = text.IndexOf(part, i + part.Length, StringComparison.Ordinal)) n++;
        return n;
    }
}
