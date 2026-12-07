using Microsoft.Data.SqlClient;
using Xunit;

namespace CopilotInsights.Tests;

/// <summary>
/// An admin change of AI Insights runs in one transaction on its own database. Some changes read the Workbench's
/// database inside it (Reports shown and Access ask what the Workbench is used for, an answer kept for 30 seconds).
/// That second connection joined the transaction, which may not span two databases: the change failed with a
/// reference whenever the page had been open longer than the answer was kept. A Workbench connection never joins a
/// caller's transaction.
/// </summary>
public class AdminChangeAcrossDatabasesTests
{
    static string Repo(params string[] path)
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine([d.FullName, .. path]))) return File.ReadAllText(Path.Combine([d.FullName, .. path]));
        throw new FileNotFoundException(string.Join('/', path));
    }

    static string WorkbenchDb => Repo("governance", "src", "Governance.Application", "Data", "Db.cs");

    [Theory]
    [InlineData("Server=sql01;Database=Workbench;Integrated Security=true;Encrypt=true;TrustServerCertificate=true")]
    [InlineData("Server=sql01;Database=Workbench;Integrated Security=true;Enlist=true")]
    [InlineData("Data Source=sql01,1433;Initial Catalog=Workbench;User ID=app_web;Password=x;Application Name=Workbench")]
    public void A_Workbench_connection_never_joins_a_callers_transaction(string configured)
    {
        var before = new SqlConnectionStringBuilder(configured);
        var after = new SqlConnectionStringBuilder(Governance.Application.Data.Db.Standalone(configured));
        Assert.False(after.Enlist);
        // Everything else is as it was configured.
        foreach (string key in before.Keys)
            if (!key.Equals("Enlist", StringComparison.OrdinalIgnoreCase)) Assert.Equal(before[key], after[key]);
    }

    [Fact]
    public void Every_Workbench_connection_is_opened_that_way()
    {
        // One place opens them: the user's, the system's and a transaction's connection all come from OpenAsync.
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(WorkbenchDb, @"new SqlConnection\("));
        Assert.Contains("new SqlConnection(_standalone ??= Standalone(_options.ConnectionString))", WorkbenchDb);
        Assert.Contains("=> OpenAsync(principal.PersonId, principal.IsCentral, ct);", WorkbenchDb);
        Assert.Contains("=> OpenAsync(principal.PersonId, true, ct);", WorkbenchDb);
        Assert.Contains("await using var conn = await OpenSystemAsync(ct);", WorkbenchDb);
    }

    [Fact]
    public void The_Workbenchs_own_changes_keep_their_own_transaction()
    {
        // Not an ambient one, so leaving the caller's does not loosen them.
        Assert.Contains("(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct)", WorkbenchDb);
        Assert.Contains("await tx.CommitAsync(ct);", WorkbenchDb);
        foreach (var file in Directory.EnumerateFiles(Path.GetDirectoryName(Find("governance", "src", "Governance.Application", "Data", "Db.cs"))!, "*.cs", SearchOption.AllDirectories))
            Assert.DoesNotContain("TransactionScope", File.ReadAllText(file));
    }

    static string Find(params string[] path)
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine([d.FullName, .. path]))) return Path.Combine([d.FullName, .. path]);
        throw new FileNotFoundException(string.Join('/', path));
    }

    [Fact]
    public void An_admin_change_and_its_audit_row_still_commit_together()
    {
        var page = Repo("dashboard", "CopilotInsights", "Pages", "InsightsPage.cs");
        var audited = page[page.IndexOf("async Task<string> AuditedAsync(", StringComparison.Ordinal)..];
        audited = audited[..audited.IndexOf("catch (ArgumentException ex)", StringComparison.Ordinal)];
        Assert.Contains("TransactionScopeOption.Required", audited);
        var change = audited.IndexOf("var done = await change();", StringComparison.Ordinal);
        var row = audited.IndexOf("await S.Audit.WriteAsync(Viewer, kind, Request.Path, null, done", StringComparison.Ordinal);
        var commit = audited.IndexOf("scope.Complete();", StringComparison.Ordinal);
        Assert.True(change > 0 && row > change && commit > row);
    }

    static int Count(string text, string part) => (text.Length - text.Replace(part, "").Length) / part.Length;

    static string Access => Repo("dashboard", "CopilotInsights", "Pages", "Admin", "Admin.cs");

    /* A new top of the organization rebuilds the org chart. The refresh procedure commits as it goes and fails inside a
       caller's transaction, so the save always failed: the setting is saved first, and the rebuild follows it. */
    [Fact]
    public void A_new_top_is_saved_first_and_the_org_chart_rebuilt_after()
    {
        var handler = Access[Access.IndexOf("public Task<IActionResult> OnPostSettingsAsync(", StringComparison.Ordinal)..];
        handler = handler[..handler.IndexOf("public Task<IActionResult> OnPostLimitAsync(", StringComparison.Ordinal)];
        Assert.Contains("return AdminChangeThenAsync(async () =>", handler);
        var after = handler.IndexOf("() => !newTop ? null : new Follow(", StringComparison.Ordinal);
        Assert.True(after > 0);
        Assert.DoesNotContain("usp_RefreshDashboard", handler[..handler.IndexOf("/* A new top moves everyone's level", StringComparison.Ordinal)]);
        Assert.Contains("UPDATE dash.Setting SET Value = @v", handler[..after]);
        Assert.Contains("newTop = changed.Any(kv => kv.Key == \"OrgTopUpn\");", handler[..after]);
        Assert.Contains("EXEC dash.usp_RefreshDashboard @SinceUtc = @today;", handler[after..]);
        Assert.Contains("The new top is saved, but the org chart was not rebuilt for it.", handler[after..]);
    }

    [Fact]
    public void What_follows_a_change_runs_only_once_it_is_saved_and_only_for_who_may_change_it()
    {
        var page = Repo("dashboard", "CopilotInsights", "Pages", "InsightsPage.cs");
        var then = page[page.IndexOf("protected async Task<IActionResult> AdminChangeThenAsync(", StringComparison.Ordinal)..];
        then = then[..then.IndexOf("bool _notChanged;", StringComparison.Ordinal)];
        var denied = then.IndexOf("if (!MayChangeAdmin)", StringComparison.Ordinal);
        var change = then.IndexOf("await AuditedAsync(\"Admin\", true, change)", StringComparison.Ordinal);
        var gate = then.IndexOf("if (_notChanged || then() is not { } follow) return Back(done);", StringComparison.Ordinal);
        var work = then.IndexOf("await follow.Work()", StringComparison.Ordinal);
        Assert.True(denied > 0 && change > denied && gate > change && work > gate);
        Assert.Contains("\"admin change refused\"", then[denied..change]);
        Assert.Contains("return StatusCode(403);", then[denied..change]);
        // Its failure leaves the change saved and says what was left undone, with a reference; either way it is audited.
        Assert.Contains("said = Failure(ex, follow.IfItFails);", then);
        Assert.Contains("await S.Audit.WriteAsync(Viewer, \"Admin\", Request.Path, null, said);", then);
        // A change refused and a change that failed both count as not saved.
        var audited = page[page.IndexOf("async Task<string> AuditedAsync(", StringComparison.Ordinal)..];
        audited = audited[..audited.IndexOf("protected async Task<IActionResult> RoleChangeAsync(", StringComparison.Ordinal)];
        Assert.Equal(2, Count(audited, "_notChanged = true;"));
        Assert.True(audited.IndexOf("catch (ArgumentException ex)", StringComparison.Ordinal) < audited.IndexOf("_notChanged = true;", StringComparison.Ordinal));
    }

    [Fact]
    public void No_other_change_runs_the_refresh_inside_its_transaction()
    {
        var root = Path.GetDirectoryName(Find("dashboard", "CopilotInsights", "Pages", "InsightsPage.cs"))!;
        var callers = Directory.EnumerateFiles(Path.GetDirectoryName(root)!, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
            .Where(f => File.ReadAllText(f).Contains("EXEC dash.usp_RefreshDashboard", StringComparison.Ordinal))
            .Select(Path.GetFileName).ToList();
        Assert.Equal(["Admin.cs"], callers);
        Assert.Equal(2, Count(Access, "EXEC dash.usp_RefreshDashboard"));
        // Health's refresh was never in one.
        Assert.Contains("OnPostRefreshAsync(int days) => AdminChangeAsync(false, async () =>", Access);
    }

    [Fact]
    public void Who_may_make_an_admin_change_is_as_it_was()
    {
        var page = Repo("dashboard", "CopilotInsights", "Pages", "InsightsPage.cs");
        var change = page[page.IndexOf("protected async Task<IActionResult> AdminChangeAsync(bool transactional", StringComparison.Ordinal)..];
        change = change[..change.IndexOf("return Back(", StringComparison.Ordinal)];
        Assert.Contains("if (!MayChangeAdmin)", change);
        Assert.Contains("\"admin change refused\"", change);
        Assert.Contains("return StatusCode(403);", change);
    }
}
