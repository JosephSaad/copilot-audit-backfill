using Xunit;

namespace CopilotInsights.Tests;

/// <summary>
/// Found by the adversarial review of 3.9.13: only a full administrator turns grants to groups only on or off; widening
/// a profile counts a DOMAIN\name AD does not confirm is a group as a person; Content signals' resource counts open no
/// list of interactions, whose number would differ.
/// </summary>
public class Release3914Tests
{
    static string Repo()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "dashboard", "CopilotInsights", "Pages"))) return d.FullName;
        throw new DirectoryNotFoundException("dashboard/CopilotInsights");
    }

    static string Source(params string[] path) => File.ReadAllText(Path.Combine([Repo(), "dashboard", "CopilotInsights", .. path])).Replace("\r\n", "\n");

    [Fact]
    public void Only_a_full_administrator_changes_grants_to_groups_only()
    {
        var admin = Source("Pages", "Admin", "Admin.cs");
        var handler = admin[admin.IndexOf("public Task<IActionResult> OnPostGroupsOnlyAsync", StringComparison.Ordinal)..];
        /* The first thing the handler does: an Admin role limited to Access is what the setting constrains. */
        Assert.StartsWith("public Task<IActionResult> OnPostGroupsOnlyAsync(int GroupGrantsOnly) => AdminChangeAsync(async () =>\n    {\n" +
            "        if (!Viewer.IsAdmin) throw new ArgumentException(", handler);
        Assert.Contains("new HtmlString(Viewer.IsAdmin ? Form(\"groupsonly\",", admin);
        Assert.Contains("Only a full administrator changes this.", admin);
    }

    [Fact]
    public void Widening_a_profile_counts_names_AD_does_not_confirm_are_groups_as_people()
    {
        var profiles = Source("Pages", "Admin", "Profiles.cs");
        Assert.DoesNotContain("WHERE ProfileId = @pid AND PrincipalType = 'User'", profiles);
        Assert.Contains(".Count(h => !string.Equals(h.Type, \"Group\", StringComparison.OrdinalIgnoreCase) || (h.Principal.Contains('\\\\') && !GroupGrants.AdGroup(h.Principal)));", profiles);
    }

    [Fact]
    public void Content_signals_resource_counts_open_no_list_of_interactions()
    {
        var page = Source("Pages", "Security", "SignalPages.cs");
        var content = page[..page.IndexOf("public sealed class AgentsModel", StringComparison.Ordinal)];
        foreach (var kpi in new[] { "Kpis.Add(new(\"Injected resources\"", "Kpis.Add(new(\"Blocked resources\"" })
        {
            var at = content.IndexOf(kpi, StringComparison.Ordinal);
            Assert.True(at >= 0, kpi);
            var line = content[at..content.IndexOf(";\n", at, StringComparison.Ordinal)];
            Assert.DoesNotContain("Href:", line);
        }
    }
}
