using System.Reflection;
using System.Text.RegularExpressions;
using CopilotInsights.Data;
using CopilotInsights.Pages;
using CopilotInsights.Pages.Adhoc;
using Xunit;

namespace CopilotInsights.Tests;

/// <summary>
/// A box that takes a person offers names as three letters are typed, from the page's own lookup. A page that draws
/// the box without saying whose names it may offer answered "not found" to every search, so nothing was offered: the
/// Manager box of Ad hoc reporting (Agent usage and User usage) did.
/// </summary>
public class NameBoxLookupTests
{
    static string Root()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "dashboard", "CopilotInsights", "Pages"))) return Path.Combine(d.FullName, "dashboard", "CopilotInsights");
        throw new DirectoryNotFoundException("dashboard/CopilotInsights");
    }

    /// <summary>The class that says whose names the page's box offers, or InsightsPage when none does.</summary>
    static Type SaysWhose(Type page) => page.GetProperty(nameof(InsightsPage.Lookup))!.GetMethod!.DeclaringType!;

    [Theory]
    [InlineData(typeof(AgentUsageModel))]
    [InlineData(typeof(UserUsageModel))]
    public void The_Manager_box_of_ad_hoc_reporting_offers_names(Type page)
    {
        Assert.Equal(typeof(AdhocPage), SaysWhose(page));
        var adhoc = File.ReadAllText(Path.Combine(Root(), "Pages", "Adhoc", "Adhoc.cs"));
        Assert.Contains("public override CopilotInsights.Data.LookupKind Lookup => CopilotInsights.Data.LookupKind.AnyManager;", adhoc);
        Assert.Contains("PersonBox(\"manager\", \"Manager\", Scope.Manager", adhoc);
    }

    [Fact]
    public void Every_page_that_draws_a_name_box_says_whose_names_it_offers()
    {
        var pages = typeof(InsightsPage).Assembly.GetTypes().Where(t => typeof(InsightsPage).IsAssignableFrom(t)).ToLookup(t => t.Name);
        var checkedBoxes = 0;
        foreach (var file in Directory.EnumerateFiles(Path.Combine(Root(), "Pages"), "*.cs", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(file);
            if (Path.GetFileName(file) == "InsightsPage.cs") continue;
            foreach (Match box in Regex.Matches(text, @"\bPersonBox\("))
            {
                // The page the box is drawn in: the last page declared above it (a row's class in between is not one).
                var name = Regex.Matches(text[..box.Index], @"\b(?:sealed|abstract|partial|public)\s+class\s+([A-Z]\w+)").Select(m => m.Groups[1].Value).LastOrDefault(pages.Contains);
                Assert.True(name is not null && pages.Contains(name), $"{Path.GetFileName(file)}: the class that draws a name box was not found.");
                // Two pages may share a name in different folders: the one in this file's namespace.
                var space = Regex.Match(text, @"\bnamespace\s+([\w.]+)").Groups[1].Value;
                foreach (var type in pages[name!].Where(t => t.Namespace == space))
                {
                    // An abstract page's box is drawn by the pages built on it.
                    var drawn = type.IsAbstract ? typeof(InsightsPage).Assembly.GetTypes().Where(t => !t.IsAbstract && type.IsAssignableFrom(t)).ToList() : [type];
                    foreach (var t in drawn)
                        Assert.True(SaysWhose(t) != typeof(InsightsPage), $"{t.Name} draws a name box ({Path.GetFileName(file)}) but offers no names: override Lookup.");
                    checkedBoxes++;
                }
            }
        }
        Assert.True(checkedBoxes >= 8, $"Only {checkedBoxes} name boxes were found.");
    }

    [Fact]
    public void Ad_hoc_reporting_offers_whom_its_page_takes_and_nobody_else()
    {
        var lookup = File.ReadAllText(Path.Combine(Root(), "Data", "PersonLookup.cs"));
        var any = lookup[lookup.IndexOf("LookupKind.AnyManager => await", StringComparison.Ordinal)..];
        any = any[..any.IndexOf("args),", StringComparison.Ordinal)];
        // People with someone reporting to them, from the directory the page checks a typed sign-in against.
        Assert.Contains("FROM dash.Person AS p", any);
        Assert.Contains("WHERE p.PeopleBelow > 0 AND", any);
        Assert.Contains($"SELECT TOP ({{Most}})", any);
        var adhoc = File.ReadAllText(Path.Combine(Root(), "Pages", "Adhoc", "Adhoc.cs"));
        Assert.Contains("FROM dash.Person WHERE Upn = @m;", adhoc);
        // The page is still for its role only, and the search runs the page's own checks first and is audited.
        Assert.Contains("public override string? RequiredRole => Roles.AdhocReporting;", adhoc);
        var page = File.ReadAllText(Path.Combine(Root(), "Pages", "InsightsPage.cs"));
        var handler = page[page.IndexOf("public async Task<IActionResult> OnGetPeopleAsync", StringComparison.Ordinal)..];
        handler = handler[..handler.IndexOf("protected string PersonBox", StringComparison.Ordinal)];
        Assert.True(handler.IndexOf("await PrepareAsync()", StringComparison.Ordinal) < handler.IndexOf("PersonLookup.FindAsync", StringComparison.Ordinal));
        Assert.Contains("await S.Audit.WriteAsync(Viewer, \"Lookup\"", handler);
    }

    [Fact]
    public void A_manager_is_offered_with_the_size_of_their_team()
    {
        Assert.True(PersonLookup.OffersManagers(LookupKind.Managers));
        Assert.True(PersonLookup.OffersManagers(LookupKind.AnyManager));
        Assert.False(PersonLookup.OffersManagers(LookupKind.People));
        Assert.False(PersonLookup.OffersManagers(LookupKind.Directory));
        Assert.False(PersonLookup.OffersManagers(LookupKind.None));
    }

    [Fact]
    public void The_other_pages_offer_whom_they_did()
    {
        var types = typeof(InsightsPage).Assembly.GetTypes();
        Assert.Equal(typeof(CopilotInsights.Pages.Admin.AdminPage), SaysWhose(types.Single(t => t.FullName == "CopilotInsights.Pages.Admin.AccessModel")));
        var lookup = File.ReadAllText(Path.Combine(Root(), "Data", "PersonLookup.cs"));
        Assert.Contains("FROM bi.DimUser AS du {c.Scope(\"du.UserKey\")}", lookup);
        Assert.Contains("FROM dash.Person AS p {c.PersonScope(\"p.Upn\")}", lookup);
        Assert.Contains("WHERE p.PeopleBelow > 0 AND p.PeopleBelow + 1 >= @minGroup AND", lookup);
    }
}
