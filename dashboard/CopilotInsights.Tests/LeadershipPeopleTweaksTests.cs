using System.Reflection;
using System.Runtime.CompilerServices;
using CopilotInsights.Data;
using CopilotInsights.Infrastructure;
using CopilotInsights.Pages;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Xunit;

namespace CopilotInsights.Tests;

/// <summary>
/// The Leadership lists of a manager's own people, as changed together: the user usage cards in their order, My people's
/// agents listing only the agents the people created or own (Ad hoc Agent usage unchanged), the time range as a period
/// or dates of one's own, and Person details, one of the viewer's own people, opened from My people's usage. Person
/// details names people without a role, so what keeps it safe is checked here: the same gate as the two lists, the
/// viewer's own reporting line in SQL, the same refusal for everyone else, and none of Person record's compliance items.
/// </summary>
public class LeadershipPeopleTweaksTests
{
    const string Person = "/leadership/person", People = "/leadership/my-people", Agents = "/leadership/my-agents";

    static string Root()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "dashboard", "CopilotInsights", "Pages"))) return Path.Combine(d.FullName, "dashboard", "CopilotInsights");
        throw new DirectoryNotFoundException("dashboard/CopilotInsights");
    }

    /// <summary>A source file, its lines ended with LF whatever the checkout gives them.</summary>
    static string Source(params string[] path) => File.ReadAllText(Path.Combine([Root(), .. path])).Replace("\r\n", "\n");

    static Viewer V(string[] sections, params string[] roles) =>
        new() { WindowsName = @"CONTOSO\me", Upn = "me@contoso.com", Level = 4, InDirectory = true, Roles = new HashSet<string>(roles, StringComparer.OrdinalIgnoreCase),
                SectionKeys = Granted.Sections(roles, sections) };

    /// <summary>The sections granted with the lists that name people (the box ticked on the grant), and these roles.</summary>
    static Viewer VN(string[] sections, params string[] roles) =>
        new() { WindowsName = @"CONTOSO\me", Upn = "me@contoso.com", Level = 4, InDirectory = true, Roles = new HashSet<string>(roles, StringComparer.OrdinalIgnoreCase),
                SectionKeys = Granted.Sections(roles, sections), NamedSectionKeys = new HashSet<string>(sections, StringComparer.OrdinalIgnoreCase) };

    static List<string> Paths(Viewer v, bool privacy = false, IReadOnlySet<string>? hidden = null) =>
        Nav.For(v, privacy, hidden: hidden).SelectMany(g => g.Pages).Select(p => p.Path).ToList();

    /// <summary>A page model with nothing run: enough to read what its overrides say, and, with an address, its own boxes.</summary>
    static T Model<T>(string? query = null) where T : PageModel
    {
        var m = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
        var http = new DefaultHttpContext();
        if (query is not null) http.Request.QueryString = new QueryString(query);
        m.PageContext = new PageContext { HttpContext = http };
        return m;
    }

    /// <summary>A property of the page, its own or a base page's (a private one too).</summary>
    static object? Get(object o, string name)
    {
        for (var t = o.GetType(); t is not null; t = t.BaseType)
            if (t.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly) is { } p) return p.GetValue(o);
        throw new MissingMemberException(o.GetType().Name, name);
    }

    static string Call(object o, string name) =>
        (string)o.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(o, null)!;

    static int Count(string text, string part)
    {
        var n = 0;
        for (var i = text.IndexOf(part, StringComparison.Ordinal); i >= 0; i = text.IndexOf(part, i + part.Length, StringComparison.Ordinal)) n++;
        return n;
    }

    /* ---- The user usage cards ---------------------------------------------------------------------- */

    [Fact]
    public void The_user_usage_cards_put_licensed_no_use_third_and_no_use_fifth()
    {
        var page = Source("Pages", "Adhoc", "UserUsage.cs");
        string[] order = ["People", "Used Copilot", "Licensed, no use", "Licensed today", "No use", "Interactions", "Sessions"];
        var at = order.Select(label => page.IndexOf($"Kpis.Add(new(\"{label}\"", StringComparison.Ordinal)).ToList();
        Assert.All(at, i => Assert.True(i > 0));
        Assert.Equal(at.OrderBy(i => i), at);
        Assert.Equal(7, Count(page, "Kpis.Add(new("));
        /* One list of cards for Ad hoc User usage and My people's usage. */
        Assert.DoesNotContain("Kpis", Source("Pages", "Leadership", "MyPeople.cs"));
    }

    /* ---- My people's agents: the Agents choice of Ad hoc Agent usage, created, owned or used by default ---- */

    [Fact]
    public void My_peoples_agents_offers_the_agents_choice_with_created_owned_or_used_first()
    {
        var mine = Model<CopilotInsights.Pages.Leadership.MyAgentsModel>("?type=all");
        Assert.Equal(false, Get(mine, "OwnedOnly"));
        Assert.Equal("either", Get(mine, "Rel"));
        var boxes = Call(mine, "OwnBoxes");
        Assert.Contains("name=\"rel\"", boxes);
        Assert.Contains("<option value=\"either\" selected>Created, owned or used</option>", boxes);
        Assert.Contains("name=\"type\"", boxes);
        Assert.Contains("rel", (IReadOnlyList<string>)Get(mine, "OwnKeys")!);
        /* Each choice in the address is taken, as on Ad hoc Agent usage; anything else is the default. */
        foreach (var rel in new[] { "owned", "used", "both", "idle" })
            Assert.Equal(rel, Get(Model<CopilotInsights.Pages.Leadership.MyAgentsModel>($"?rel={rel}"), "Rel"));
        Assert.Equal("either", Get(Model<CopilotInsights.Pages.Leadership.MyAgentsModel>("?rel=nonsense"), "Rel"));
        Assert.DoesNotContain("OwnedOnly", Source("Pages", "Leadership", "MyPeople.cs"));
    }

    [Fact]
    public void Ad_hoc_agent_usage_keeps_its_five_relationships_and_six_cards()
    {
        var adhoc = Model<CopilotInsights.Pages.Adhoc.AgentUsageModel>("?rel=used");
        Assert.Equal(false, Get(adhoc, "OwnedOnly"));
        Assert.Equal("used", Get(adhoc, "Rel"));
        Assert.Equal("either", Get(Model<CopilotInsights.Pages.Adhoc.AgentUsageModel>("?rel=nonsense"), "Rel"));
        var boxes = Call(adhoc, "OwnBoxes");
        Assert.Contains("name=\"rel\"", boxes);
        foreach (var (value, text) in new[] { ("either", "Created, owned or used"), ("owned", "Created or owned"), ("used", "Used"), ("both", "Created or owned, and used"), ("idle", "Created or owned, not used") })
            Assert.Contains($"<option value=\"{value}\"{(value == "used" ? " selected" : "")}>{text}</option>", boxes);
        Assert.Contains("rel", (IReadOnlyList<string>)Get(adhoc, "OwnKeys")!);

        var page = Source("Pages", "Adhoc", "AgentUsage.cs");
        Assert.Contains("protected virtual bool OwnedOnly => false;", page);
        var others = page[page.IndexOf("        else\n        {\n            Kpis.Add(new(\"Agents\"", StringComparison.Ordinal)..];
        others = others[..others.IndexOf("var owners", StringComparison.Ordinal)];
        foreach (var card in new[] { "Agents", "Created or owned", "Used", "Created or owned, and used", "Created or owned, not used", "Interactions" })
            Assert.Contains($"Kpis.Add(new(\"{card}\"", others);
        /* The agents only used are left out of the Leadership list in SQL, not hidden after. */
        Assert.Contains("{(OwnedOnly ? \"\" : UsedOnlySql)}", page);
        /* The column that would say Yes on every row is left out of the Leadership list and its email. */
        Assert.Contains("if (OwnedOnly) cells.RemoveAt(6);", page);
        /* My people's agents lists agents only used too: its email says which are the people's own. */
        Assert.Contains("\"Created or owned in your organization\"", Source("Pages", "Leadership", "MyPeople.cs"));
        var tips = Source("Infrastructure", "FieldTips.cs");
        Assert.Contains("[\"/leadership/my-agents|rel\"]", tips);
        Assert.Contains("[\"/adhoc/agent-usage|rel\"]", tips);
    }

    /* ---- The time range: a period or dates of one's own ------------------------------------------- */

    [Fact]
    public void The_period_form_offers_a_period_or_two_dates()
    {
        var adhoc = Source("Pages", "Adhoc", "Adhoc.cs");
        var form = adhoc[adhoc.IndexOf("string OwnForm()", StringComparison.Ordinal)..adhoc.IndexOf("string Form(Dictionary<string, string> lobs", StringComparison.Ordinal)];
        /* "or", as plain text, between the Period box and the dates. */
        var d = form.IndexOf("Select(\"d\", \"Period\"", StringComparison.Ordinal);
        var or = form.IndexOf("\"<span class=\\\"or\\\">or</span>\"", StringComparison.Ordinal);
        var from = form.IndexOf("Input(\"from\", \"From\"", StringComparison.Ordinal);
        Assert.True(d > 0 && d < or && or < from, "Period, then or, then From");
        Assert.Contains("form.admin > .or {", Source("wwwroot", "site.css"));
        /* An empty first choice, shown while the viewer's own dates are in force. */
        Assert.Equal("Your own dates", CopilotInsights.Pages.Adhoc.AdhocPage.OwnDatesChoice);
        Assert.Contains(".Prepend((\"\", OwnDatesChoice))", form);
        Assert.Contains("_ownDates ? \"\" : Ctx.Choice.ToString(CultureInfo.InvariantCulture)", form);
        Assert.Contains("data-period-or", form);
        /* The help says it, and the Period box's own tip too. */
        Assert.Contains("the Period box shows \" + OwnDatesChoice", adhoc);
        Assert.Contains("the period then shows Your own dates.", FieldTips.Fixed["/leadership/my-people|d"]);
    }

    [Fact]
    public void Script_keeps_the_two_apart_and_without_it_dates_win_and_an_empty_period_is_the_default()
    {
        var js = Source("wwwroot", "site.js");
        var block = js[js.IndexOf("document.querySelectorAll('form[data-period-or]')", StringComparison.Ordinal)..];
        block = block[..block.IndexOf("});\n",block.IndexOf("d.addEventListener('change'", StringComparison.Ordinal), StringComparison.Ordinal)];
        Assert.Contains("if (from.value && to.value) d.value = '';", block);
        Assert.Contains("if (d.value) { from.value = ''; to.value = ''; }", block);
        Assert.All(block, c => Assert.True(c < 128, "site.js stays ASCII"));
        /* Without script: given dates are used in place of the period. */
        var adhoc = Source("Pages", "Adhoc", "Adhoc.cs");
        Assert.Contains("_ownDates = from is not null || to is not null;", adhoc);
        Assert.Contains("_ownDates ? from : Period.From, _ownDates ? to : Period.To", adhoc);
        /* An empty d is not a number: the default period, as for no d at all. */
        Assert.False(int.TryParse("", out _));
        Assert.Contains("int.TryParse(request.Query[\"d\"], out var dq) ? dq : null", Source("Infrastructure", "ReportContext.cs"));
        /* Links, the CSV and Email me this report carry a period that is always one of the choices, or the address as it was. */
        Assert.Contains("string OwnQuery(bool dates) => \"d=\" + Ctx.Choice.ToString(CultureInfo.InvariantCulture)", adhoc);
        Assert.Contains("/subscriptions?add={Uri.EscapeDataString(path)}&d={c.Choice}{keep}", Source("Pages", "Shared", "_Report.cshtml"));
        KeyValuePair<string, string> Q(string k, string v) => new(k, v);
        Assert.Equal("usage=none", Subscriptions.KeepQuery([Q("d", ""), Q("from", "2026-01-01"), Q("to", "2026-03-31"), Q("usage", "none")]));
    }

    /* ---- Person details ---------------------------------------------------------------------------- */

    [Fact]
    public void Person_details_is_a_Leadership_page_that_names_people_without_a_role()
    {
        var section = Nav.SectionOf(Person);
        Assert.NotNull(section);
        Assert.Equal("Leadership", section!.Persona);
        Assert.Equal(Sections.Leadership, section.Key);
        var page = Assert.Single(section.Pages, p => p.Path == Person);
        Assert.Equal("Person details", page.Title);
        Assert.Null(page.Role);
        Assert.True(page.Named);
        Assert.False(page.InPrivacy);
        Assert.False(page.WholeOrg);
        Assert.Single(Nav.SectionsOf(Person));
        Assert.Equal(Person, CopilotInsights.Pages.Leadership.PersonDetailsModel.PagePath);
        Assert.Equal("@page \"/leadership/person\"", Source("Pages", "Leadership", "PersonDetails.cshtml").Split('\n')[0].TrimEnd('\r'));

        var m = Model<CopilotInsights.Pages.Leadership.PersonDetailsModel>();
        Assert.Null(m.RequiredRole);
        Assert.True(m.NamesPeople);
        Assert.False(m.AllowedInPrivacyMode);
        Assert.Equal(LookupKind.None, m.Lookup);
        Assert.Equal("Leadership", m.Persona);
        Assert.NotNull(Guidance.For(Person));
        Assert.Contains("Names your own people.", NavText.Tip(page));
    }

    [Fact]
    public void Person_details_needs_Leadership_with_the_named_people_tick_administrators_too()
    {
        Assert.Contains(Person, Paths(VN([Sections.Leadership])));
        Assert.DoesNotContain(Person, Paths(V([Sections.Leadership])));
        Assert.DoesNotContain(Person, Paths(VN([Sections.Licensing])));
        Assert.DoesNotContain(Person, Paths(V([Sections.Leadership], Roles.Compliance, Roles.AdhocReporting, Roles.Organization)));
        /* An administrator is held to the same tick. */
        Assert.DoesNotContain(Person, Paths(V([Sections.Leadership], Roles.Admin)));
        Assert.Contains(Person, Paths(VN([Sections.Leadership], Roles.Admin)));
        /* The page refuses for itself as the two lists do. */
        Assert.Contains("if (!shared && NamesPeople && RequiredRole is null && !Viewer.NamesIn(Nav.SectionOf(Request.Path)?.Key))", Source("Pages", "InsightsPage.cs"));
    }

    [Fact]
    public void Person_details_is_closed_in_privacy_mode_and_can_be_turned_off_or_put_in_beta()
    {
        var v = VN([Sections.Leadership]);
        Assert.DoesNotContain(Person, Paths(v, privacy: true));
        Assert.Contains("(RequiredRole is not null || NamesPeople) && PrivacyMode && !AllowedInPrivacyMode", Source("Pages", "InsightsPage.cs"));
        Assert.Contains("public override bool AllowedInPrivacyMode => false;", Source("Pages", "Leadership", "PersonDetails.cs"));

        var off = new HashSet<string>([Person], StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain(Person, Paths(v, hidden: off));
        Assert.Contains(People, Paths(v, hidden: off));
        Assert.True(HiddenReports.IsOff(off, Person, v));
        Assert.Contains(HiddenReports.Choices.SelectMany(g => g.Pages), p => p.Path == Person);
        var beta = new HashSet<string>([Person], StringComparer.OrdinalIgnoreCase);
        Assert.True(HiddenReports.Is(HiddenReports.ForViewer(new HashSet<string>(), beta, v), Person));
        /* My people's usage links a name only while the page is open to the viewer. */
        Assert.Contains("CopilotInsights.Pages.HiddenReports.IsOff(HiddenReports, PersonDetailsModel.PagePath, Viewer) ? name", Source("Pages", "Leadership", "MyPeople.cs"));
    }

    [Fact]
    public void Person_details_has_no_name_box_and_reads_the_viewer_from_the_session()
    {
        var page = Source("Pages", "Leadership", "PersonDetails.cs");
        Assert.Contains("protected override Panel? WhoseRecord(string? upn) => null;", page);
        Assert.DoesNotContain("PersonBox(", page);
        Assert.Contains("public override CopilotInsights.Data.LookupKind Lookup => CopilotInsights.Data.LookupKind.None;", page);
        /* The viewer is the signed-in account, or the leader of a view shared with them (InsightsPage checks the grant
           on every request); the address gives only the person. */
        Assert.Contains("OrgRoot is not { } orgRoot ? null", page);
        /* The address gives the person here; the dates the list was shown with are read by Person record, which it is
           built on, and nothing else. */
        Assert.Equal(1, Count(page, "Request.Query["));
        Assert.Contains("Request.Query[\"upn\"]", page);
        var record = Source("Pages", "PeopleReports.cs");
        Assert.Contains("Request.Query[\"from\"]", record);
        Assert.Contains("Request.Query[\"to\"]", record);
        foreach (var key in new[] { "me", "manager", "viewer", "org" })
            Assert.DoesNotContain($"Request.Query[\"{key}\"]", page);
        /* The record's own page reads the person once, from the address, and nothing else of it. */
        var person = Source("Pages", "PeopleReports.cs");
        Assert.Contains("var upn = Request.Query[\"upn\"].FirstOrDefault()?.Trim();", person);
    }

    [Fact]
    public void Person_details_checks_the_reporting_line_in_SQL_below_the_viewer()
    {
        var page = Source("Pages", "Leadership", "PersonDetails.cs");
        var who = page[page.IndexOf("WhoQuery(string upn)", StringComparison.Ordinal)..page.IndexOf("NotFoundAsync(string upn)", StringComparison.Ordinal)];
        Assert.Contains("WHERE du.UserPrincipalName = @upn", who);
        Assert.Contains("AND EXISTS (SELECT 1 FROM dash.OrgClosure AS c WHERE c.AncestorUpn = @orgRoot AND c.DescendantUpn = du.UserPrincipalName AND c.Depth > 0)", who);
        Assert.Contains("new { upn, orgRoot }", who);
        /* The root is the viewer, or the leader of a view shared with them and checked on this request: never the address. */
        Assert.Contains("OrgRoot is not { } orgRoot ? null", who);
        Assert.Contains("protected string? OrgRoot => ViewingFor?.LeaderUpn ?? Viewer.Upn;", Source("Pages", "InsightsPage.cs"));
        /* Not the viewer's scope of the dashboard (which a team or whole-organization grant could widen): only their line. */
        Assert.DoesNotContain("Ctx.Scope(", page);
        /* The base runs that query for the person, or says the page's not-found line. */
        var person = Source("Pages", "PeopleReports.cs");
        Assert.Contains("{q.FromWhere};\", Ctx.Args(q.Args))).FirstOrDefault();", person);
        Assert.Contains("if (who is null) { Notice = await NotFoundAsync(upn); return; }", person);
    }

    [Fact]
    public void Person_details_refuses_outsiders_unknown_sign_ins_and_the_viewer_the_same_way()
    {
        var page = Source("Pages", "Leadership", "PersonDetails.cs");
        var missing = page[page.IndexOf("NotFoundAsync(string upn)", StringComparison.Ordinal)..page.IndexOf("public static string Refusal", StringComparison.Ordinal)];
        /* Only one of the viewer's own people (Depth > 0: not the viewer) is told anything else. */
        Assert.Contains("SELECT COUNT(*) FROM dash.OrgClosure WHERE AncestorUpn = @orgRoot AND DescendantUpn = @upn AND Depth > 0;", missing);
        Assert.Contains("return ViewingFor is { } shared ? Refusal(upn, shared.Leader) : Refusal(upn);", missing);
        /* One sentence for all of them, the same but for the sign-in typed, saying nothing of whether it exists. */
        var outsider = CopilotInsights.Pages.Leadership.PersonDetailsModel.Refusal("peer@contoso.com");
        var unknown = CopilotInsights.Pages.Leadership.PersonDetailsModel.Refusal("nobody@contoso.com");
        var self = CopilotInsights.Pages.Leadership.PersonDetailsModel.Refusal("me@contoso.com");
        Assert.Equal(outsider.Replace("peer@contoso.com", "X"), unknown.Replace("nobody@contoso.com", "X"));
        Assert.Equal(outsider.Replace("peer@contoso.com", "X"), self.Replace("me@contoso.com", "X"));
        Assert.Contains("does not report to you in the directory", outsider);
        foreach (var word in new[] { "exist", "not found", "no Copilot records", "unknown" })
            Assert.DoesNotContain(word, outsider, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Person_details_leaves_out_the_compliance_items_and_Person_record_keeps_them()
    {
        Assert.Equal(false, Get(Model<CopilotInsights.Pages.Leadership.PersonDetailsModel>(), "ComplianceItems"));
        Assert.Equal(true, Get(Model<CopilotInsights.Pages.Compliance.PersonModel>(), "ComplianceItems"));
        Assert.Contains("protected override bool ComplianceItems => false;", Source("Pages", "Leadership", "PersonDetails.cs"));

        var person = Source("Pages", "PeopleReports.cs");
        var body = person[person.IndexOf("var sorts = new Dictionary<string, string>", StringComparison.Ordinal)..person.IndexOf("namespace CopilotInsights.Pages.Workforce", StringComparison.Ordinal)];
        /* The sorts of the compliance columns, only with them. */
        var always = body[..body.IndexOf("if (ComplianceItems)", StringComparison.Ordinal)];
        foreach (var sort in new[] { "[\"signals\"]", "[\"labeled\"]", "[\"resources\"]", "[\"record\"]" })
        {
            Assert.DoesNotContain(sort, always);
            Assert.Contains($"sorts{sort} =", body);
        }
        /* The card, only with them. */
        Assert.Contains("if (ComplianceItems)\n                Kpis.Add(new(\"With a security signal\"", body);
        /* The table without them: the four columns, and no other. */
        var plain = body[body.IndexOf(": new Table", StringComparison.Ordinal)..];
        plain = plain[..plain.IndexOf("};", StringComparison.Ordinal)];
        Assert.Contains("Headers = [\"When (UTC)\", \"App\", \"Agent\", \"Searched the web\"]", plain);
        foreach (var col in new[] { "Security signals", "Touched labeled content", "Resources read", "Record id", "signals", "labeled", "resources", "record" })
            Assert.DoesNotContain(col, plain);
        Assert.Contains(": [r.CreatedUtc, AppCell(r.App, r.AppKey), AgentCell(r.Agent, r.AgentKey), r.UsedWebSearch ? \"Yes\" : \"\"]);", body);
        /* Person record as it was: its columns, its sorts. */
        Assert.Contains("Headers = [\"When (UTC)\", \"App\", \"Agent\", \"Searched the web\", \"Security signals\", \"Touched labeled content\", \"Resources read\", \"Record id\"]", body);
        Assert.Contains("[\"new\", \"app\", \"agent\", \"web\", \"signals\", \"labeled\", \"resources\", \"record\"]", body);
    }

    [Fact]
    public void Person_record_still_needs_its_role_and_keeps_its_box()
    {
        var m = Model<CopilotInsights.Pages.Compliance.PersonModel>();
        Assert.Equal(Roles.Compliance, m.RequiredRole);
        Assert.True(m.AllowedInPrivacyMode);
        Assert.Equal(LookupKind.People, m.Lookup);
        Assert.False(m.NamesPeople);
        var page = Source("Pages", "PeopleReports.cs");
        Assert.Contains("public override string? RequiredRole => Viewer?.Has(Roles.AdhocReporting) == true && !Viewer.Has(Roles.Compliance) ? Roles.AdhocReporting : Roles.Compliance;", page);
        Assert.Contains("PersonBox(\"upn\", \"Person\", upn, 36,", page);
        Assert.Contains("$\"FROM bi.DimUser AS du {Ctx.Scope(\"du.UserKey\")} WHERE du.UserPrincipalName = @upn\"", page);
        foreach (var path in new[] { "/compliance/person" })
            Assert.All(Nav.SectionsOf(path), g => Assert.NotNull(g.Pages.Single(p => p.Path == path).Role));
        Assert.Equal(Roles.Compliance, Nav.SectionOf("/compliance/person")!.Pages.Single(p => p.Path == "/compliance/person").Role);
    }

    [Fact]
    public void Every_look_and_download_is_audited_with_whose_details_and_it_is_not_sent_by_email()
    {
        var page = Source("Pages", "InsightsPage.cs");
        /* The address, with upn=, is kept with each View and Export row, as for Person record. */
        Assert.Contains("await S.Audit.WriteAsync(Viewer, \"View\", Request.Path, AuditScope, $\"days={Ctx.Days}{Request.QueryString}\");", page);
        Assert.Contains("await S.Audit.WriteAsync(Viewer, \"Export\", Request.Path, AuditScope, $\"{CsvTable.Rows.Count} rows{Request.QueryString}\");", page);
        /* The scope is the viewer's own, or the leader's organization of a view shared with them. */
        Assert.Contains("protected string AuditScope => ViewingFor is { } g ? Delegation.AuditScope(g) : Ctx.ScopeLabel;", page);
        var details = Source("Pages", "Leadership", "PersonDetails.cs");
        foreach (var handler in new[] { "OnGetAsync", "OnGetCsvAsync", "OnGetPeopleAsync" })
            Assert.DoesNotContain(handler, details);
        Assert.Null(Subscriptions.Report(Person));
        Assert.Null(Subscriptions.Report(Person + "/"));
        Assert.NotNull(Subscriptions.Report(People));
        Assert.NotNull(Subscriptions.Report(Agents));
    }

    [Fact]
    public void A_name_on_my_peoples_usage_opens_person_details_and_stays_text_in_the_CSV()
    {
        Assert.Contains("protected new virtual object? PersonCell(string? name, string? upn) =>", Source("Pages", "Adhoc", "UserUsage.cs"));
        Assert.Contains("object?[] cells = [PersonCell(r.Name, r.Upn), r.Upn,", Source("Pages", "Adhoc", "UserUsage.cs"));
        Assert.Contains("t.Rows.Add(cells);", Source("Pages", "Adhoc", "UserUsage.cs"));
        var mine = Source("Pages", "Leadership", "MyPeople.cs");
        Assert.Contains(": new Link(name ?? upn, Ctx.Url(PersonDetailsModel.PagePath, extra: \"upn=\" + Uri.EscapeDataString(upn) + OwnDatesQuery + ForQuery));", mine);
        /* Only My people's usage overrides it, to Person details; Ad hoc User usage opens Person record. */
        Assert.Equal(1, Count(mine, "PersonCell"));
        var t = new Table { Headers = ["Person", "Sign-in"] };
        t.Rows.Add([new Link("Avery Morgan", "/leadership/person?d=30&upn=avery%40contoso.com"), "avery@contoso.com"]);
        var csv = t.ToCsv();
        Assert.Contains("Avery Morgan", csv);
        Assert.DoesNotContain("/leadership/person", csv);
    }

    /// <summary>
    /// A list shown with dates of the viewer's own opens Person details on the same days: the link carries them and the
    /// page reads the person's figures, trend and interactions between them. Person record follows them too, for Ad hoc
    /// reporting's User usage, whose names open it.
    /// </summary>
    [Fact]
    public void Person_details_and_person_record_follow_the_lists_own_dates()
    {
        /* The link: the dates only while they are in force. */
        Assert.Contains("protected string OwnDatesQuery => OwnQuery(true)[(\"d=\" + Ctx.Choice.ToString(CultureInfo.InvariantCulture)).Length..] +", Source("Pages", "Adhoc", "Adhoc.cs"));
        /* All data reads to the latest record on the list: the link says so, so the details read the same days. */
        Assert.Contains("(!_ownDates && Scope.From is null && Scope.To is null ? \"&dates=\" + Compliance.PersonModel.AllDates : \"\");", Source("Pages", "Adhoc", "Adhoc.cs"));
        Assert.Contains("(dates && _ownDates && Scope.From is { } f ? \"&from=\"", Source("Pages", "Adhoc", "Adhoc.cs"));

        /* The page: from and to in the address, one of them enough; neither, the period. */
        Assert.Null(Get(Model<CopilotInsights.Pages.Leadership.PersonDetailsModel>("?upn=a%40contoso.com&d=30"), "OwnDates"));
        Assert.Equal(((DateTime?)new DateTime(2026, 10, 1), (DateTime?)new DateTime(2026, 10, 31)),
            (((DateTime?, DateTime?)?)Get(Model<CopilotInsights.Pages.Leadership.PersonDetailsModel>("?upn=a%40contoso.com&from=2026-10-01&to=2026-10-31"), "OwnDates"))!.Value);
        Assert.Equal(((DateTime?)new DateTime(2026, 10, 1), (DateTime?)null),
            (((DateTime?, DateTime?)?)Get(Model<CopilotInsights.Pages.Leadership.PersonDetailsModel>("?upn=a%40contoso.com&from=2026-10-01"), "OwnDates"))!.Value);
        Assert.Null(Get(Model<CopilotInsights.Pages.Leadership.PersonDetailsModel>("?upn=a%40contoso.com&from=yesterday"), "OwnDates"));
        /* Person record reads them the same way: one page, Person details built on it. */
        Assert.Equal(((DateTime?)new DateTime(2026, 10, 1), (DateTime?)new DateTime(2026, 10, 31)),
            (((DateTime?, DateTime?)?)Get(Model<CopilotInsights.Pages.Compliance.PersonModel>("?upn=a%40contoso.com&from=2026-10-01&to=2026-10-31"), "OwnDates"))!.Value);
        Assert.Null(Get(Model<CopilotInsights.Pages.Compliance.PersonModel>("?upn=a%40contoso.com&d=30"), "OwnDates"));
        /* A list shown with no dates: every day, both ends open, not the period. */
        Assert.Equal(((DateTime?)null, (DateTime?)null),
            (((DateTime?, DateTime?)?)Get(Model<CopilotInsights.Pages.Compliance.PersonModel>("?upn=a%40contoso.com&d=0&dates=all"), "OwnDates"))!.Value);
        Assert.Null(Get(Model<CopilotInsights.Pages.Compliance.PersonModel>("?upn=a%40contoso.com&d=0&dates=some"), "OwnDates"));

        var record = Source("Pages", "PeopleReports.cs");
        Assert.Contains("protected (DateTime? From, DateTime? To)? OwnDates =>", record);
        Assert.DoesNotContain("OwnDates", Source("Pages", "Leadership", "PersonDetails.cs"));
        /* Both queries read between the same keys, and the dates replace the period's: the keys the list itself
           reads between for those dates (a blank one open, a To before the From taken as the From), so the person's
           figures are their row's. Nothing about the person (when they were first loaded, say) narrows them. */
        Assert.Contains("var asked = new Adhoc.AdhocScope(\"\", null, false, null, null, od.From, od.To);", record);
        Assert.Contains("ownKeys = asked.Keys();", record);
        Assert.Contains("if (own is not null) { p.Add(\"k0\", ownKeys.From); p.Add(\"k1\", ownKeys.To); }", record);
        Assert.Equal(2, Count(record, "Keys());") + Count(record, "Keys(), timeout: 300);"));
        Assert.DoesNotContain("FirstSeenUtc.Date", record);
        var keys = new CopilotInsights.Pages.Adhoc.AdhocScope("", null, false, null, null, new DateTime(2026, 10, 1), new DateTime(2026, 10, 20));
        Assert.Equal((20261001, 20261020), keys.Keys());
        Assert.Equal((20261001, 20261001), (keys with { To = new DateTime(2026, 9, 1) }).Keys());
        Assert.Equal((19000101, 20261020), (keys with { From = null }).Keys());
        Assert.Equal((20261001, 99991231), (keys with { To = null }).Keys());
        Assert.Contains("Showing your own dates, {E(covered)}, in place of the period", record);
    }

    /// <summary>The trend's points for dates of one's own: days up to 30 of them, whole weeks beyond, as for a period.</summary>
    [Fact]
    public void The_trends_points_for_a_range_of_days()
    {
        var october = ReportContext.Buckets(new(2026, 10, 1), new(2026, 10, 31), 31, new(2026, 12, 1));
        Assert.All(october, b => Assert.StartsWith("w/e ", b.Label));
        Assert.True(october[0].Partial);                                   // the week ending 2 October starts in September
        Assert.Contains(october, b => !b.Partial);
        var week = ReportContext.Buckets(new(2026, 10, 1), new(2026, 10, 7), 7, new(2026, 10, 5));
        Assert.Equal(7, week.Count);
        Assert.Equal(["1 Oct", "7 Oct"], [week[0].Label, week[6].Label]);
        Assert.Equal(2, week.Count(b => b.Partial));                       // the days after the last drawn day
    }
}
