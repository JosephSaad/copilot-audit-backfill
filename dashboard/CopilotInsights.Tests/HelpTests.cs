using System.Text.RegularExpressions;
using CopilotInsights.Infrastructure;
using CopilotInsights.Pages;
using Microsoft.AspNetCore.Http;
using Xunit;
using GrantRow = CopilotInsights.Infrastructure.ViewerService.GrantRow;

namespace CopilotInsights.Tests;

/// <summary>
/// Help: the guides as articles, each for the people it is for. An article that is not open to a person is not
/// listed, not found by a search, not linked to and not opened by its address; a section's list of reports holds only
/// the reports in their menu. Also the guides' Markdown as HTML (nothing a guide holds is sent as markup), the Admin
/// gear at the top right, and the sign-out that asks for the account again.
/// </summary>
public class HelpTests
{
    static GrantRow Role(string role, bool wide = false, string? pages = null) => new("me@contoso.com", "User", role, pages, wide, null);

    static GrantRow Section(string keys, bool wide = false, bool named = false) => new("me@contoso.com", "User", Roles.Sections, null, wide, null, keys, named);

    static Viewer V(int? level, params GrantRow[] grants)
    {
        var a = AccessRules.Resolve(grants);
        return new()
        {
            WindowsName = @"CONTOSO\me", Upn = "me@contoso.com", Level = level, InDirectory = true, Roles = a.Roles, AdminPaths = a.Paths,
            SectionKeys = a.Sections, OrgWideSections = a.OrgWideSections, NamedSectionKeys = a.NamedSections, OrgWideRoles = a.OrgWideRoles,
        };
    }

    static NavGroup Seats() => new(Sections.SeatManagement, "Each line of business's Copilot license holders and their use", [new NavPage("Copilot seats", "/workbench/Registry/Seats")]);

    /// <summary>The menu a person is shown, as the pages build it, and what Help reads from it.</summary>
    static (IReadOnlyList<NavGroup> Menu, HelpReader Reader) Shown(Viewer v, bool seats = false)
    {
        var menu = AdminMenu.Arrange(SiteMenu.Order([.. Nav.For(v), .. seats ? new[] { Seats() } : []])).Groups;
        return (menu, HelpReader.From(v, menu));
    }

    static string Source(params string[] path)
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine([d.FullName, .. path]))) return File.ReadAllText(Path.Combine([d.FullName, .. path]));
        throw new FileNotFoundException(string.Join('/', path));
    }

    static string Folder(params string[] path)
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine([d.FullName, .. path, "DASHBOARD.md"]))) return Path.Combine([d.FullName, .. path]);
        throw new DirectoryNotFoundException(string.Join('/', path));
    }

    static HashSet<string> Set(params string[] values) => new(values, StringComparer.OrdinalIgnoreCase);

    static readonly HelpReader Nobody = new(Set(), Set(), false, false, false);

    /// <summary>A small set of guides with every kind of article.</summary>
    static HelpLibrary Small() => HelpLibrary.From(
    [
        ("HOW-TO.md", "# How to\n\nIntro.\n\n## Download a list\n\nSelect **Download CSV**. See [the install](DASHBOARD.md#installing-it-on-iis) and [Adoption](DASHBOARD.md#what-each-persona-gets) and [ops](OPERATIONS.md).\n"),
        ("DASHBOARD.md", "# The dashboard\n\nAbout it.\n\n## What each persona gets\n\nThe table.\n\n| Persona | Page | What it answers | Grain | Named people |\n|---|---|---|---|---|\n" +
            "| Adoption | Funnel and trend | The funnel zebra | Scope | No |\n| | Not started | Named quagga list | Person | **Adoption** |\n| Security | Security signals | Jailbreak okapi | Day | No |\n" +
            "| Admin | Health, Access | Setup | n/a | n/a |\n\n## Governance Workbench pages\n\nSeat wombat pages.\n\n## Forecasts and recommendations\n\nForecast narwhal.\n\n" +
            "## Installing it on IIS\n\nRun the installer axolotl.\n\n### Prerequisites\n\nA server pangolin.\n\n## Periods\n\nPeriods for all.\n"),
        ("OPERATIONS.md", "# Operations\n\n## Every day\n\n**Check Health.** Open Admin › Health capybara.\n"),
        ("DEPLOYMENT.md", "# Deploying\n\n## The app registration\n\nSecret tapir steps.\n"),
        ("SOMETHING-NEW.md", "# A guide nobody gave a rule\n\n## Its part\n\nUnruled ocelot.\n"),
    ]);

    [Fact]
    public void An_article_is_open_only_to_the_people_it_is_for()
    {
        var lib = Small();
        HelpArticle A(string doc, string slug) => lib.Articles.Single(a => a.Doc == doc && a.Slug == slug);
        var adoption = Nobody with { Sections = Set("Adoption") };
        var seats = Nobody with { Seats = true };
        var limited = Nobody with { AnyAdmin = true };
        var full = Nobody with { AnyAdmin = true, FullAdmin = true };

        /* Everyday articles: everyone. */
        Assert.Equal(HelpFor.Everyone, A("how-to", "download-a-list").For);
        Assert.Equal(HelpFor.Everyone, A("dashboard", "periods").For);
        /* A section's reports: the people with the section, and nobody else, an administrator included. */
        Assert.True(HelpLibrary.Open(A("dashboard", "reports-adoption"), adoption));
        Assert.False(HelpLibrary.Open(A("dashboard", "reports-security"), adoption));
        Assert.False(HelpLibrary.Open(A("dashboard", "reports-adoption"), Nobody));
        Assert.False(HelpLibrary.Open(A("dashboard", "reports-adoption"), full));
        Assert.False(HelpLibrary.Open(A("dashboard", "forecasts-and-recommendations"), adoption));
        Assert.True(HelpLibrary.Open(A("dashboard", "forecasts-and-recommendations"), Nobody with { Sections = Set("Licensing") }));
        /* Seat management: those with it. */
        Assert.True(HelpLibrary.Open(A("dashboard", "governance-workbench-pages"), seats));
        Assert.False(HelpLibrary.Open(A("dashboard", "governance-workbench-pages"), adoption));
        /* Admin pages and running the dashboard: any administrator. Installing: full administrators. */
        Assert.Equal(HelpFor.AnyAdmin, A("dashboard", "reports-admin").For);
        Assert.Equal(HelpFor.AnyAdmin, A("operations", "every-day").For);
        Assert.True(HelpLibrary.Open(A("operations", "every-day"), limited));
        Assert.False(HelpLibrary.Open(A("operations", "every-day"), adoption));
        Assert.Equal(HelpFor.FullAdmin, A("dashboard", "installing-it-on-iis").For);
        Assert.Equal(HelpFor.FullAdmin, A("dashboard", "prerequisites").For);   // a part under it is for the same people
        Assert.Equal(HelpFor.FullAdmin, A("deployment", "the-app-registration").For);
        Assert.False(HelpLibrary.Open(A("deployment", "the-app-registration"), limited));
        Assert.True(HelpLibrary.Open(A("deployment", "the-app-registration"), full));
        /* A guide nobody gave a rule is for full administrators, never for everyone. */
        Assert.All(lib.Articles.Where(a => a.Doc == "something-new"), a => Assert.Equal(HelpFor.FullAdmin, a.For));
    }

    [Fact]
    public void An_article_not_open_to_a_person_is_not_listed_found_linked_or_opened()
    {
        var lib = Small();
        var adoption = Nobody with { Sections = Set("Adoption"), Reports = Set(HelpReader.Report("Adoption", "Funnel and trend")) };
        var full = Nobody with { AnyAdmin = true, FullAdmin = true };

        /* Listed. */
        var listed = lib.For(adoption).SelectMany(g => g.Articles).ToList();
        Assert.All(listed, a => Assert.True(HelpLibrary.Open(a, adoption)));
        Assert.DoesNotContain(lib.For(adoption), g => g.Key is "operations" or "deployment" or "something-new");
        Assert.Equal(["how-to", "dashboard"], lib.For(Nobody).Select(g => g.Key));
        /* Opened by its address. */
        Assert.NotNull(lib.Find("dashboard", "reports-adoption", adoption));
        Assert.Null(lib.Find("dashboard", "reports-security", adoption));
        Assert.Null(lib.Find("dashboard", "installing-it-on-iis", adoption));
        Assert.Null(lib.Find("deployment", "the-app-registration", adoption));
        Assert.Null(lib.Find("operations", "every-day", Nobody));
        Assert.Null(lib.Find("dashboard", "no-such", full));
        /* Found by a search: a word only a closed article has finds nothing. */
        foreach (var word in new[] { "okapi", "wombat", "narwhal", "axolotl", "pangolin", "capybara", "tapir", "ocelot" })
            Assert.Empty(lib.Search(adoption, word));
        Assert.Single(lib.Search(adoption, "zebra"));
        Assert.Single(lib.Search(Nobody with { AnyAdmin = true }, "capybara"));
        Assert.Empty(lib.Mentions(adoption, "Admin › Health"));
        Assert.Single(lib.Mentions(Nobody with { AnyAdmin = true }, "Admin › Health"));
        /* Linked: a link to a closed article is its text, one to an open article is a link, a file is never a link. */
        var from = lib.Articles.Single(a => a.Slug == "download-a-list");
        var html = Markdown.Html(lib.Lines(from, adoption), lib.Links(from, adoption));
        Assert.DoesNotContain("installing-it-on-iis", html);
        Assert.DoesNotContain("/help/operations", html);
        Assert.Contains("the install", html);
        Assert.Contains("href=\"/help/dashboard/what-each-persona-gets\"", html);
        var all = Markdown.Html(lib.Lines(from, full), lib.Links(from, full));
        Assert.Contains("href=\"/help/dashboard/installing-it-on-iis\"", all);
        Assert.Contains("href=\"/help/operations\"", all);
        Assert.Null(lib.Links(from, adoption)("../tools/Install.ps1"));
        Assert.Null(lib.Links(from, adoption)("javascript:alert(1)"));
        Assert.Null(lib.Links(from, adoption)("/admin/access"));
    }

    [Fact]
    public void A_sections_list_of_reports_holds_only_the_reports_in_the_persons_menu()
    {
        var lib = Small();
        var article = lib.Articles.Single(a => a.Slug == "reports-adoption");
        Assert.True(article.ListsReports);
        Assert.Equal(["Funnel and trend", "Not started"], HelpLibrary.Listed(article));
        var counts = Nobody with { Sections = Set("Adoption"), Reports = Set(HelpReader.Report("Adoption", "Funnel and trend")) };
        var shown = string.Join("\n", lib.Lines(article, counts));
        Assert.Contains("zebra", shown);
        Assert.DoesNotContain("quagga", shown);   // the list that names people is not in this person's menu
        Assert.Empty(lib.Search(counts, "quagga"));
        var named = counts with { Reports = Set(HelpReader.Report("Adoption", "Funnel and trend"), HelpReader.Report("Adoption", "Not started")) };
        Assert.Contains("quagga", string.Join("\n", lib.Lines(article, named)));
        Assert.Single(lib.Search(named, "quagga"));
        /* Another section's report of the same name opens nothing here. */
        var other = counts with { Reports = Set(HelpReader.Report("Security", "Not started")) };
        Assert.DoesNotContain("quagga", string.Join("\n", lib.Lines(article, other)));
    }

    [Fact]
    public void The_guides_are_built_in_whole_and_every_one_has_its_readers_named()
    {
        var lib = HelpLibrary.Current;
        var files = Directory.GetFiles(Folder("docs"), "*.md").Select(HelpLibrary.KeyOf).Append("runbook").Order(StringComparer.Ordinal).ToList();
        Assert.Equal(files, HelpLibrary.Embedded().Select(f => HelpLibrary.KeyOf(f.File)).Order(StringComparer.Ordinal));
        /* Each guide is named in the list that says who reads it: none is left to the default. */
        Assert.Equal(files, HelpLibrary.Docs.Select(d => d.Key).Order(StringComparer.Ordinal));
        Assert.Equal(files, lib.Guides.Select(g => g.Key).Order(StringComparer.Ordinal));
        Assert.True(lib.Articles.Count > 300, $"{lib.Articles.Count} articles");
        Assert.Equal(lib.Articles.Count, lib.Articles.Select(a => a.Address).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        /* Only the everyday guide and the dashboard's are read by people who administer nothing; the seat guide by those with seats. */
        Assert.Equal(["dashboard", "how-to", "security-coverage"], lib.Articles.Where(a => a.For is HelpFor.Everyone or HelpFor.Sections).Select(a => a.Doc).Distinct().Order(StringComparer.Ordinal));
        Assert.Equal(["dashboard", "how-to"], lib.Articles.Where(a => a.For == HelpFor.Everyone).Select(a => a.Doc).Distinct().Order(StringComparer.Ordinal));
        /* A guide for the people with a section names the section, and every part of it is theirs alone. */
        Assert.Equal(HelpLibrary.Docs.Where(d => d.For == HelpFor.Sections).Select(d => d.Key).Order(StringComparer.Ordinal), HelpLibrary.DocSections.Keys.Order(StringComparer.Ordinal));
        Assert.Contains(lib.Articles, a => a.Doc == "security-coverage");
        Assert.All(lib.Articles.Where(a => a.Doc == "security-coverage"), a => { Assert.Equal(HelpFor.Sections, a.For); Assert.Equal(["Security"], a.Sections); });
        Assert.All(HelpLibrary.DocSections.Values.SelectMany(s => s), s => Assert.Contains(Nav.Groups, g => g.Key is not null && g.Persona == s));
        Assert.Equal(["dashboard", "governance-user-guide"], lib.Articles.Where(a => a.For == HelpFor.Seats).Select(a => a.Doc).Distinct().Order(StringComparer.Ordinal));
        /* Every heading given readers of its own is still a heading: a renamed one would fall back to its guide's readers. */
        foreach (var rule in HelpLibrary.Rules)
            Assert.True(lib.Articles.Any(a => a.Doc == rule.Doc && a.For == rule.For && (a.Title.StartsWith(rule.Heading.TrimEnd(':'), StringComparison.OrdinalIgnoreCase)
                || (a.Under ?? "").StartsWith(rule.Heading.TrimEnd(':'), StringComparison.OrdinalIgnoreCase))), $"{rule.Doc}: {rule.Heading}");
        /* The parts of the dashboard's guide that are setup are closed to everyone but administrators. */
        foreach (var slug in new[] { "prerequisites", "run-the-installer", "several-web-servers", "enrolling-the-first-administrator", "running-it", "the-data-api", "trying-it-on-a-demo-database" })
            Assert.Equal(HelpFor.FullAdmin, lib.Articles.Single(a => a.Doc == "dashboard" && a.Slug == slug).For);
        Assert.Equal(HelpFor.AnyAdmin, lib.Articles.Single(a => a.Doc == "dashboard" && a.Slug == "data-sources").For);
        /* A link to a heading with nothing of its own under it opens the first part under it, for those who may read that. */
        var how = lib.Articles.First(a => a.Doc == "how-to");
        Assert.Equal("/help/dashboard/prerequisites", lib.Links(how, new(Set(), Set(), false, true, true))("DASHBOARD.md#installing-it-on-iis"));
        Assert.Null(lib.Links(how, Nobody)("DASHBOARD.md#installing-it-on-iis"));
        Assert.Equal("prerequisites", lib.Find("dashboard", "installing-it-on-iis", new(Set(), Set(), false, true, true))?.Slug);
        Assert.Null(lib.Find("dashboard", "installing-it-on-iis", new(Set(), Set(), false, true, false)));
        Assert.All(lib.Articles.Where(a => a.Doc == "operations"), a => Assert.Equal(HelpFor.AnyAdmin, a.For));
        Assert.All(lib.Articles.Where(a => a.Doc is "deployment" or "schema" or "scripts" or "entra-sign-in" or "runbook" or "build-from-source"), a => Assert.Equal(HelpFor.FullAdmin, a.For));
        Assert.All(lib.Articles.Where(a => a.Doc == "how-to"), a => Assert.Equal(HelpFor.Everyone, a.For));
    }

    [Fact]
    public void Every_report_section_has_its_article_listing_its_reports()
    {
        var lib = HelpLibrary.Current;
        foreach (var g in Nav.Groups.Where(g => g.Key is not null))
        {
            var article = Assert.Single(lib.Articles, a => a.ListsReports && a.Sections.SequenceEqual([g.Persona]));
            Assert.Equal(HelpFor.Sections, article.For);
            /* Every report it lists is one of the section's by name, so the person's menu decides each row; and it lists them all. */
            var titles = g.Pages.Select(p => p.Title).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var listed = HelpLibrary.Listed(article);
            Assert.True(listed.All(titles.Contains), $"{g.Persona} lists: {string.Join("; ", listed.Where(t => !titles.Contains(t)))}");
            Assert.True(titles.All(t => listed.Contains(t, StringComparer.OrdinalIgnoreCase)), $"{g.Persona} lacks: {string.Join("; ", titles.Where(t => !listed.Contains(t, StringComparer.OrdinalIgnoreCase)))}");
        }
        /* The table itself is in no article everyone reads. */
        Assert.DoesNotContain(lib.Articles.Where(a => a.For == HelpFor.Everyone), a => a.Lines.Any(l => l.StartsWith("| Leadership |", StringComparison.Ordinal) || l.StartsWith("| Persona | Page |", StringComparison.Ordinal)));
    }

    [Fact]
    public void Whoever_the_person_is_Help_shows_them_only_what_their_menu_opens()
    {
        var lib = HelpLibrary.Current;
        var keys = Sections.Keys.ToArray();
        var adminPages = new[] { "/admin/health", "/admin/access", "/admin/profiles" };
        var rnd = new Random(20260412);
        for (var i = 0; i < 300; i++)
        {
            var grants = new List<GrantRow>();
            var mine = keys.Where(_ => rnd.Next(4) == 0).ToList();
            if (mine.Count > 0) grants.Add(Section(string.Join(",", mine), rnd.Next(2) == 0, rnd.Next(2) == 0));
            if (rnd.Next(6) == 0) grants.Add(Role(Roles.Organization));
            var admin = rnd.Next(8);   // 0: full, 1: some Admin pages, else none
            if (admin == 0) grants.Add(Role(Roles.Admin));
            if (admin == 1) grants.Add(Role(Roles.Admin, pages: adminPages[rnd.Next(adminPages.Length)]));
            var v = V(rnd.Next(1, 7), [.. grants]);
            var seats = rnd.Next(5) == 0;
            var (menu, reader) = Shown(v, seats);

            Assert.Equal(v.IsAdmin, reader.FullAdmin);
            Assert.Equal(v.AnyAdmin, reader.AnyAdmin);
            Assert.Equal(seats, reader.Seats);
            var sections = menu.Where(g => g.Key is not null).Select(g => g.Persona).ToHashSet(StringComparer.OrdinalIgnoreCase);
            Assert.True(sections.SetEquals(reader.Sections));

            var open = lib.For(reader).SelectMany(g => g.Articles).ToList();
            foreach (var a in open)
            {
                Assert.True(a.For switch
                {
                    HelpFor.Everyone => true,
                    HelpFor.Sections => a.Sections.Any(sections.Contains),
                    HelpFor.Seats => seats,
                    HelpFor.AnyAdmin => v.AnyAdmin,
                    _ => v.IsAdmin,
                }, $"{a.Address} shown to viewer {i}");
                Assert.Same(a, lib.Find(a.Doc, a.Slug, reader));
                /* A list of a section's reports names only reports in the menu's own section. */
                if (a.ListsReports)
                {
                    var pages = menu.Single(g => g.Persona.Equals(a.Sections[0], StringComparison.OrdinalIgnoreCase)).Pages.Select(p => p.Title).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    Assert.All(lib.Lines(a, reader).Skip(2), l => Assert.Contains(Markdown.Plain(Markdown.Cells(l)[0]), pages));
                }
            }
            var closed = lib.Articles.Except(open).ToList();
            Assert.All(closed, a => Assert.Null(lib.Find(a.Doc, a.Slug, reader)));
            /* Searches and mentions come from the open articles alone. */
            foreach (var q in new[] { "install", "access", "license", "seat", "schema table", "export", "adoption", "administrator" })
                Assert.All(lib.Search(reader, q), h => Assert.Contains(h.Article, open));
            Assert.All(lib.Mentions(reader, "Admin › Access"), h => Assert.Contains(h.Article, open));
            /* No link out of an open article goes to a closed one. */
            if (i % 30 == 0)
            {
                var allowed = open.Select(a => a.Address).Concat(lib.For(reader).Select(g => $"{HelpLibrary.Address}/{g.Key}")).ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var a in open.Where(a => a.Doc is "how-to" or "dashboard" or "governance-user-guide" or "operations" or "security-coverage"))
                    foreach (Match m in Regex.Matches(Markdown.Html(lib.Lines(a, reader), lib.Links(a, reader)), "href=\"(/help[^\"#]*)"))
                        Assert.Contains(m.Groups[1].Value, allowed);
            }
            /* Someone who administers nothing reads nothing of setup or running. */
            if (!v.AnyAdmin)
                Assert.DoesNotContain(open, a => a.Doc is not ("how-to" or "dashboard" or "governance-user-guide" or "security-coverage"));
        }
    }

    [Fact]
    public void A_person_with_nothing_but_entry_reads_the_everyday_articles_and_no_more()
    {
        var lib = HelpLibrary.Current;
        var (menu, reader) = Shown(V(3));
        Assert.DoesNotContain(menu, g => g.Key is not null);
        var open = lib.For(reader).SelectMany(g => g.Articles).ToList();
        Assert.NotEmpty(open);
        Assert.All(open, a => Assert.Equal(HelpFor.Everyone, a.For));
        Assert.Contains(open, a => a.Doc == "how-to" && a.Slug == "ask-for-access");
        Assert.DoesNotContain(open, a => a.Slug.StartsWith("reports-", StringComparison.Ordinal));
        /* The everyday guide answers an everyday question first. */
        Assert.Equal("how-to", lib.Search(reader, "How do I export a list?")[0].Article.Doc);
        Assert.Equal("how-to", lib.Search(reader, "change the period")[0].Article.Doc);
        Assert.Equal("how-to", lib.Search(reader, "email me a report")[0].Article.Doc);
        Assert.Equal(["export", "list"], HelpLibrary.Words("How do I export a list?"));
        Assert.Empty(HelpLibrary.Words("how do I"));
        Assert.Empty(lib.Search(reader, "  "));
    }

    [Fact]
    public void What_a_search_shows_of_an_article_is_whole_sentences_never_cut_with_an_ellipsis()
    {
        var text = "The first sentence is here to fill the line with enough words to run well past the limit that a short line stays under. "
            + "A list can be downloaded as CSV from the button above it, e.g. the people on a page, with every row and not only the page shown. "
            + "The last sentence says something else at some length, so that there is a reason to stop before it and leave it out.";
        Assert.Equal("A list can be downloaded as CSV from the button above it, e.g. the people on a page, with every row and not only the page shown.",
            HelpLibrary.Snippet(text, ["downloaded"]));
        /* No word found in the line: from its start. A short line: as it is. */
        Assert.StartsWith("The first sentence", HelpLibrary.Snippet(text, ["quagga"]));
        Assert.EndsWith("stays under.", HelpLibrary.Snippet(text, ["quagga"]));
        Assert.Equal("Short. And whole.", HelpLibrary.Snippet("Short. And whole.", ["whole"]));

        /* On the guides as built: nothing a search shows of them is cut. Labels are shown whole, here too. */
        var lib = HelpLibrary.Current;
        var full = Nobody with { AnyAdmin = true, FullAdmin = true, Seats = true };
        foreach (var q in new[] { "export a list", "access", "install", "refresh", "seat", "period", "sign in" })
            Assert.All(lib.Search(full, q), h => Assert.DoesNotContain('…', h.Snippet));

        /* A guide's table scrolls sideways in the wrapper every wide table has, so a phone does not cut its columns. */
        Assert.Contains("<div class=\"table-wrap doctable\"><table class=\"doc\">", Source("dashboard", "CopilotInsights", "Infrastructure", "Markdown.cs").Replace("\\\"", "\""));
    }

    [Fact]
    public void Nothing_a_guide_holds_is_sent_as_markup()
    {
        var html = Markdown.Html(
        [
            "## A <b>heading</b>", "", "Text with <script>alert(1)</script> and <img src=x onerror=alert(1)> and `<code-tag>` and **bold <i>x</i>**.", "",
            "[bad](javascript:alert(1)) [worse](https://example.com/\"onmouseover=\"alert(1)) [fine](https://example.com/a?b=1&c=2)", "",
            "| A <u>cell</u> | B |", "|---|---|", "| `x\\|y` | <a href=\"javascript:1\">z</a> |", "",
            "```html", "<script>alert(2)</script>", "```", "", "- item <em>one</em>", "- item two", "", "> quoted <s>text</s>",
        ], url => url.StartsWith("https://", StringComparison.Ordinal) ? url : null);
        /* The only tags are the renderer's own. */
        var tags = Regex.Matches(html, "</?([a-zA-Z0-9]+)").Select(m => m.Groups[1].Value).Distinct().Order(StringComparer.Ordinal).ToList();
        Assert.Equal(["a", "b", "blockquote", "code", "div", "h2", "li", "p", "pre", "table", "tbody", "td", "th", "thead", "tr", "ul"], tags);
        Assert.DoesNotContain("<script", html);
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", html);
        Assert.Contains("<code>&lt;code-tag&gt;</code>", html);
        Assert.Contains("<code>x|y</code>", html);
        /* A link nobody answered for is its text; one that is kept cannot break out of its attribute. */
        Assert.Equal(2, Regex.Matches(html, "<a ").Count);
        Assert.All(Regex.Matches(html, "<a [^>]*>").Select(m => m.Value), a => Assert.Matches("^<a href=\"https://example\\.com/[^\"]*\" target=\"_blank\" rel=\"noopener noreferrer\">$", a));
        Assert.DoesNotContain("\"onmouseover=\"", html);
        /* Without anyone to answer for links, there are none. */
        Assert.DoesNotContain("<a ", Markdown.Html(["[x](https://example.com) and [y](OTHER.md#part)"]));
    }

    [Fact]
    public void The_guides_shapes_are_drawn()
    {
        var html = Markdown.Html(
        [
            "### Third level", "", "**Lead words.** Then the *rest* of it,", "on two lines.", "",
            "1. First", "   - inside one", "   - inside two", "2. Second", "", "After the list.", "",
            "| Name | What |", "|---|---|", "| `a` | one |", "| b |", "", "---",
        ], shift: 1);
        Assert.Contains("<h4 id=\"third-level\">Third level</h4>", html);
        Assert.Contains("<p id=\"lead-words\"><b>Lead words.</b> Then the <i>rest</i> of it, on two lines.</p>", html);
        Assert.Contains("<ol><li>First<ul><li>inside one</li><li>inside two</li></ul></li><li>Second</li></ol>", html);
        Assert.Contains("<p>After the list.</p>", html);
        Assert.Contains("<thead><tr><th>Name</th><th>What</th></tr></thead>", html);
        Assert.Contains("<tr><td><code>a</code></td><td>one</td></tr><tr><td>b</td><td></td></tr>", html);
        Assert.EndsWith("<hr />", html);
        Assert.Equal("what-each-persona-gets", Markdown.Slug("What each persona gets"));
        Assert.Equal("beta-reports-and-success-stories-316", Markdown.Slug("Beta reports and success stories (3.1.6)"));
        Assert.Equal(["a\\|b", "", "c"], Markdown.Cells("| a\\|b | | c |"));
        /* Every guide is drawn whole, with no tag left open. */
        foreach (var a in HelpLibrary.Current.Articles)
        {
            var drawn = Markdown.Html(a.Lines);
            foreach (var tag in new[] { "ul", "ol", "table", "pre", "blockquote", "p", "li", "tr" })
                Assert.True(Regex.Matches(drawn, $"<{tag}[ >]").Count == Regex.Matches(drawn, $"</{tag}>").Count, $"{a.Address}: <{tag}>");
        }
    }

    [Fact]
    public void No_guide_shows_its_Markdown_as_text()
    {
        /* A table whose divider has two dashes a column (|--:| right-aligns it). */
        var table = Markdown.Html(["| # | Name |", "|--:|---|", "| 1 | one |"]);
        Assert.Contains("<th>#</th><th>Name</th>", table);
        Assert.Contains("<tr><td>1</td><td>one</td></tr>", table);
        /* Bold and italic that wrap onto the item's next line. */
        var list = Markdown.Html(["1. Assign it in **Enterprise", "   applications > Users**.", "2. Choose *Build or", "   register* then."]);
        Assert.Contains("<li>Assign it in <b>Enterprise applications &gt; Users</b>.</li><li>Choose <i>Build or register</i> then.</li>", list);
        /* A quote holding a code block and paragraphs of its own. */
        var quote = Markdown.Html(["> **Check first.** Run this:", ">", "> ```powershell", "> Get-Thing |", ">     Select-Object Name", "> ```", ">", "> Then go on."]);
        Assert.Equal("<blockquote><p id=\"check-first\"><b>Check first.</b> Run this:</p><pre class=\"code\"><code>Get-Thing |\n    Select-Object Name</code></pre><p>Then go on.</p></blockquote>", quote);
        /* No article leaves a mark as text: outside code, no bold marks, backticks, table divider or fence. */
        foreach (var a in HelpLibrary.Current.Articles)
        {
            var text = Regex.Replace(Regex.Replace(Markdown.Html(a.Lines), "<(pre|code)[^>]*>.*?</\\1>", "", RegexOptions.Singleline), "<[^>]+>", "\n");
            foreach (var mark in new[] { "**", "`", "|---", "|--:", "](" })
                Assert.False(text.Contains(mark, StringComparison.Ordinal), $"{a.Address} shows {mark} as text");
        }
    }

    [Fact]
    public void Help_is_a_page_of_its_own_that_reads_the_persons_menu()
    {
        var page = Source("dashboard", "CopilotInsights", "Pages", "Help.cs");
        Assert.Contains("var menu = await SiteMenu.ForAsync(HttpContext, this);", page);
        Assert.Contains("var reader = HelpReader.From(Viewer, menu.Groups);", page);
        Assert.Contains("if (library.Find(doc, slug, reader) is not { } article) { Missing(); return; }", page);
        Assert.Contains("Response.StatusCode = StatusCodes.Status404NotFound;", page);
        Assert.Contains("public override bool OpenToAdmins => true;", page);
        Assert.DoesNotContain("AdminOnly", page);
        /* The report it describes is one in the person's menu, and so are the reports a search offers. */
        Assert.Contains("var about = PageAt(Viewer, menu.Groups, Request.Query[\"for\"].ToString());", page);
        var reports = Nav.For(V(2, Section(Sections.Adoption)));
        Assert.Equal("Funnel and trend", HelpModel.PageAt(V(2, Section(Sections.Adoption)), reports, "/adoption")?.Page.Title);
        Assert.Null(HelpModel.PageAt(V(2, Section(Sections.Adoption)), reports, "/licensing"));
        Assert.Null(HelpModel.PageAt(V(2, Section(Sections.Adoption)), reports, "/admin/access"));
        Assert.Null(HelpModel.PageAt(V(2, Role(Roles.Admin, pages: "/admin/health")), [], "/admin/access"));   // an Admin page their role does not cover
        Assert.Equal("/admin/health", HelpModel.PageAt(V(2, Role(Roles.Admin, pages: "/admin/health")), [], "/admin/health")?.Page.Path);
        Assert.Equal("/admin/access", HelpModel.PageAt(V(2, Role(Roles.Admin)), [], "/admin/access/")?.Page.Path);
        Assert.Null(HelpModel.PageAt(V(2, Role(Roles.Admin)), [], "https://example.com/"));
        Assert.Contains("var reports = menu.SelectMany(g => g.Pages.Select(p => (g, p)))", page);
        Assert.Contains("@page \"/help/{doc?}/{slug?}\"", Source("dashboard", "CopilotInsights", "Pages", "Help.cshtml"));
        /* The guides are built in from docs/, so an article is never a second copy. */
        var targets = Source("dashboard", "CopilotInsights", "Directory.Build.targets");
        Assert.Contains("<EmbeddedResource Include=\"$(MSBuildThisFileDirectory)..\\..\\docs\\*.md\" LogicalName=\"Help.%(Filename).md\" />", targets);
        /* Not in the project file, which a server that builds from its own package feed keeps edited. */
        Assert.DoesNotContain("EmbeddedResource", Source("dashboard", "CopilotInsights", "CopilotInsights.csproj"));
        /* The question mark: for whoever the dashboard lets in, before the gear, working without script. */
        var layout = Source("dashboard", "CopilotInsights", "Pages", "Shared", "_Layout.cshtml");
        var help = layout.IndexOf("<details class=\"pop help", StringComparison.Ordinal);
        var gear = layout.IndexOf("<details class=\"pop gear", StringComparison.Ordinal);
        Assert.True(help > 0 && help < gear);
        Assert.Contains("@if (viewer.Admitted || viewer.AnyAdmin)", layout[..help]);
        Assert.Contains("var helpPage = menu.Groups.Where(g => g.Persona != AdminMenu.Persona).SelectMany(g => g.Pages).FirstOrDefault(", layout);
        Assert.Contains("<form method=\"get\" action=\"/help\" role=\"search\">", layout);
        Assert.Contains("<a href=\"/help?for=@Uri.EscapeDataString(path)\">More about this report</a>", layout);
    }

    [Fact]
    public void Admin_is_a_gear_at_the_top_right_and_no_longer_a_section_of_the_list()
    {
        var layout = Source("dashboard", "CopilotInsights", "Pages", "Shared", "_Layout.cshtml");
        var who = layout.IndexOf("<div class=\"who\">", StringComparison.Ordinal);
        var side = layout.IndexOf("<nav class=\"side\"", StringComparison.Ordinal);
        var gear = layout.IndexOf("<details class=\"pop gear", StringComparison.Ordinal);
        Assert.True(who > 0 && who < gear && gear < side);
        var panel = layout[gear..layout.IndexOf("</details>", gear, StringComparison.Ordinal)];
        /* Only for those with an Admin page; its links are the menu's own Admin entries, and Data sources for administrators. */
        Assert.Contains("@if (menu.Admin.Count > 0 || viewer.AnyAdmin)", layout[who..gear]);
        Assert.Contains("@foreach (var x in menu.Admin)", panel);
        Assert.Contains("<summary aria-label=\"Admin pages\">", panel);
        Assert.Contains("@if (viewer.AnyAdmin)", panel);
        Assert.Contains("href=\"/sources\">Data sources</a>", panel);
        Assert.DoesNotContain("href=\"/sources\"", layout[side..]);
        /* In the list, Admin's part shows only while a report is being looked for, and the phone's button never names it. */
        var css = Source("dashboard", "CopilotInsights", "wwwroot", "site.css");
        Assert.Contains("nav.side:not(.finding) .zone[data-zone=\"Admin\"] { display: none; }", css);
        Assert.Contains("var at = groups.Where(g => g.Persona != AdminMenu.Persona)", layout);
        Assert.Contains("@media print { details.pop { display: none; } }", css);
        /* The panels close on Escape, on a click outside, and when the other opens. */
        var js = Source("dashboard", "CopilotInsights", "wwwroot", "site.js");
        Assert.Contains("querySelectorAll('details.pop')", js);
        var pops = js.IndexOf("querySelectorAll('details.pop')", StringComparison.Ordinal);
        Assert.DoesNotMatch("[^\\x00-\\x7F]", js[pops..js.IndexOf("---- The navigation", pops, StringComparison.Ordinal)]);
    }

    [Fact]
    public void Signing_out_asks_for_the_account_again_at_the_next_sign_in()
    {
        var ctx = new DefaultHttpContext();
        Assert.False(EntraSignIn.AsksAgain(ctx.Request));
        ctx.Request.Headers.Cookie = $"{EntraSignIn.SignedOutCookie}=1";
        Assert.True(EntraSignIn.AsksAgain(ctx.Request));
        /* The mark is the site's own: not read by script, HTTPS only, and for the site's path under a virtual directory. */
        var cookie = EntraSignIn.Cookie(ctx.Request);
        Assert.True(cookie.HttpOnly && cookie.Secure && cookie.IsEssential);
        Assert.Equal(SameSiteMode.Lax, cookie.SameSite);
        Assert.Equal("/", cookie.Path);
        ctx.Request.PathBase = "/CopilotDashboard";
        Assert.Equal("/CopilotDashboard", EntraSignIn.Cookie(ctx.Request).Path);

        var code = Source("dashboard", "CopilotInsights", "Infrastructure", "EntraSignIn.cs");
        Assert.Contains("if (AsksAgain(c.Request)) c.ProtocolMessage.Prompt = \"login\";", code);
        Assert.Contains("c.Response.Cookies.Delete(SignedOutCookie, Cookie(c.Request));", code);   // gone once a sign-in succeeds
        Assert.Contains("ctx.Response.Cookies.Append(SignedOutCookie, \"1\", mark);", code);
        Assert.Contains("RedirectUri = (ctx.Request.PathBase.Value ?? \"\") + SignedOutPath", code);
        /* The page a sign-out ends on is open without a sign-in, shows nothing of the dashboard, and exists only with Entra sign-in. */
        var model = Source("dashboard", "CopilotInsights", "Pages", "SignedOut.cs");
        Assert.Contains("[AllowAnonymous]", model);
        Assert.Contains("Infrastructure.SignIn.Entra, StringComparison.OrdinalIgnoreCase) ? NotFound()", model);
        var view = Source("dashboard", "CopilotInsights", "Pages", "SignedOut.cshtml");
        Assert.Contains("@page \"/signed-out\"", view);
        Assert.Contains("Layout = null;", view);
        /* Sign out is offered with Entra sign-in only: Windows sign-in has nothing to sign out of. */
        var layout = Source("dashboard", "CopilotInsights", "Pages", "Shared", "_Layout.cshtml");
        Assert.Contains("@if (viewer.SignedInWith == CopilotInsights.Infrastructure.SignIn.Entra)", layout);
        Assert.Contains("&& !ctx.Request.Path.StartsWithSegments(EntraSignIn.SignOutPath))", Source("dashboard", "CopilotInsights", "Program.cs"));
    }
}
