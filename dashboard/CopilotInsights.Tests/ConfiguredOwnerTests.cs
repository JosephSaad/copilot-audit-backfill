using CopilotInsights.Tests.Review2412A;
using Governance.Web.Infrastructure;
using Xunit;

namespace CopilotInsights.Tests;

/// <summary>
/// The way back into the Workbench: an administrator through the site's configuration is let in whatever the directory
/// knows of the account, and holds Platform Owner as a recorded, audited role. Nobody else gains anything by it.
/// </summary>
public class ConfiguredOwnerTests
{
    static readonly string Loader = Source.Read("Workbench", "Principal.cs");

    [Fact]
    public void Only_the_sites_configuration_opens_the_exception()
    {
        /* The same rule Check access explains: Insights:BootstrapAdmins by account or group, or the Entra app role. A grant
           of Admin on a page is not it. */
        Assert.Contains("var configured = viewers.AdminByConfiguration(http.User, viewer.Upn, viewer.WindowsName);", Loader);
        /* Used for the two things only: the person, and the role. */
        Assert.Equal(3, Count(Loader, "configured "));
        Assert.Contains("if (!configured || string.IsNullOrWhiteSpace(viewer.WindowsName))", Loader);
        Assert.Contains("if (configured && create", Loader);
    }

    [Fact]
    public void An_account_the_directory_does_not_know_still_gets_no_person_without_it()
    {
        var at = Loader.IndexOf("if (!configured || string.IsNullOrWhiteSpace(viewer.WindowsName))", StringComparison.Ordinal);
        var refusal = Loader.IndexOf("no Workbench person.\", viewer.Name);", at, StringComparison.Ordinal);
        var fallback = Loader.IndexOf("upn = viewer.WindowsName.Trim();", at, StringComparison.Ordinal);
        Assert.True(at > 0 && refusal > at && fallback > refusal);
        Assert.Contains("return;", Loader[refusal..fallback]);
        /* A person recorded under a sign-in name has no mail address made of it. */
        Assert.Contains("CASE WHEN @upn LIKE N'%@%' THEN @upn END", Loader);
    }

    [Fact]
    public void The_role_is_recorded_once_with_its_audit_row_and_never_from_a_menu()
    {
        var sql = PrincipalLoader.ConfiguredOwnerSql;
        Assert.Equal(2, Count(sql, "IF NOT EXISTS (SELECT 1 FROM sec.RoleAssignment"));
        Assert.Contains("WITH (UPDLOCK, HOLDLOCK)", sql);
        Assert.Equal(1, Count(sql, "INSERT sec.RoleAssignment"));
        Assert.Contains("VALUES (@PersonId, @role, @scope, NULL, @today, 'WORKBENCH', @review, @PersonId);", sql);
        Assert.Equal(1, Count(sql, "INSERT aud.AuditLog"));
        Assert.Contains("'role.assign', 'Person'", sql);
        Assert.DoesNotContain("UPDATE", sql);
        Assert.DoesNotContain("DELETE", sql);
        /* The one role, for the whole tenant, given to the person signed in: never a test persona, never on a read. */
        Assert.Contains("role = Governance.Domain.Roles.PlatformOwner, scope = ScopeTypes.Tenant", Loader);
        var give = Loader.IndexOf("if (configured && create", StringComparison.Ordinal);
        Assert.True(give < Loader.IndexOf("// Act as a synthetic test persona", StringComparison.Ordinal));
        Assert.True(give > Loader.IndexOf("if (!person.AccountEnabled)", StringComparison.Ordinal));
        Assert.Contains("LoadAsync(ctx, me, create: false);", Source.Read("Workbench", "WorkbenchNav.cs"));
        Assert.True(PrincipalLoader.ConfiguredOwnerDetail.Length <= 2000);
    }

    [Fact]
    public void The_roles_page_says_so()
    {
        Assert.Contains("holds Platform Owner. Ended here, the role is given again", Source.Read("Pages", "Workbench", "Admin", "Roles.cshtml"));
    }

    static int Count(string text, string part)
    {
        var n = 0;
        for (var i = text.IndexOf(part, StringComparison.Ordinal); i >= 0; i = text.IndexOf(part, i + part.Length, StringComparison.Ordinal)) n++;
        return n;
    }
}
