using Dapper;
using Microsoft.Data.SqlClient;

namespace CopilotInsights.Infrastructure;

/// <summary>The release this build is. The changelog's newest entry carries the same number; a test holds them together.</summary>
public static class InsightsRelease
{
    public const string Version = "3.9.19";
}

/// <summary>One web server's site as it last reported itself (dash.WebNode).</summary>
public sealed record WebNode(string MachineName, string SitePath, string Version, DateTime StartedUtc, DateTime LastSeenUtc);

/// <summary>
/// Which release each web server is running, live. Every site writes a row for itself to dash.WebNode, at most once a
/// minute, whenever it answers a page or the load balancer's probe: its machine name, its folder, its version and when
/// it started. Admin › Health › Web servers reads them, so a server missed in a rolling upgrade shows as on an older
/// version, and one that stopped answering shows as not seen. Best effort: a database without the table, or one that
/// cannot be reached, is skipped, and nothing a visitor asked for waits on it.
/// </summary>
public static class WebNodes
{
    public static readonly TimeSpan Every = TimeSpan.FromSeconds(60);
    /// <summary>A server not seen for this long is shown as not answering.</summary>
    public static readonly TimeSpan Quiet = TimeSpan.FromMinutes(10);
    public const string Header = "X-Insights-Version";

    static readonly DateTime Started = DateTime.UtcNow;
    static long _next;

    /// <summary>Whether a beat is due at <paramref name="now"/>, taking the turn when it is: one caller in a minute gets true.</summary>
    public static bool Due(DateTime now)
    {
        var next = Interlocked.Read(ref _next);
        return now.Ticks >= next && Interlocked.CompareExchange(ref _next, now.Add(Every).Ticks, next) == next;
    }

    const string Sql = @"
IF OBJECT_ID(N'dash.WebNode', N'U') IS NOT NULL
BEGIN
    UPDATE dash.WebNode SET Version = @version, StartedUtc = @started, LastSeenUtc = SYSUTCDATETIME(), ProcessId = @pid
    WHERE MachineName = @machine AND SitePath = @path;
    IF @@ROWCOUNT = 0
        INSERT INTO dash.WebNode (MachineName, SitePath, Version, StartedUtc, LastSeenUtc, ProcessId)
        VALUES (@machine, @path, @version, @started, SYSUTCDATETIME(), @pid);
    DELETE FROM dash.WebNode WHERE LastSeenUtc < DATEADD(DAY, -30, SYSUTCDATETIME());
END";

    /// <summary>Reports this site to every tenant's database when a minute has passed since it last did; returns at once.</summary>
    public static void Beat(TenantAccessor tenants, ILogger log)
    {
        if (!Due(DateTime.UtcNow)) return;
        var targets = tenants.All.Select(t => t.ConnectionString).Distinct().ToList();
        _ = Task.Run(async () =>
        {
            foreach (var target in targets)
            {
                try
                {
                    var cs = new SqlConnectionStringBuilder(target) { ConnectTimeout = 5 }.ConnectionString;
                    await using var c = new SqlConnection(cs);
                    await c.ExecuteAsync(new CommandDefinition(Sql, new
                    {
                        machine = Cut(Environment.MachineName, 128), path = Cut(AppContext.BaseDirectory.TrimEnd('\\', '/'), 260),
                        version = InsightsRelease.Version, started = Started, pid = Environment.ProcessId,
                    }, commandTimeout: 5));
                }
                catch (Exception ex)   // best effort: whatever went wrong, the next beat tries again
                {
                    log.LogDebug(ex, "This web server could not report its version");
                }
            }
        });
    }

    static string Cut(string s, int n) => s.Length <= n ? s : s[..n];

    /// <summary>The servers that reported themselves, the newest first; empty where the table is not installed.</summary>
    public static async Task<IReadOnlyList<WebNode>> ReadAsync(Db db)
    {
        if (await db.ScalarAsync<int>("SELECT CASE WHEN OBJECT_ID(N'dash.WebNode', N'U') IS NULL THEN 0 ELSE 1 END;") != 1) return [];
        return await db.QueryAsync<WebNode>("SELECT MachineName, SitePath, Version, StartedUtc, LastSeenUtc FROM dash.WebNode ORDER BY LastSeenUtc DESC, MachineName;");
    }

    /// <summary>
    /// A server's state against the release this server runs: Current, Other version (it runs another release: the one
    /// a rolling upgrade missed, or the one already upgraded), or Not seen (no report for <see cref="Quiet"/>: stopped,
    /// out of the load balancer, or serving nobody). Pure, for the tests.
    /// </summary>
    public static string State(WebNode n, string version, DateTime nowUtc) =>
        nowUtc - n.LastSeenUtc > Quiet ? "Not seen"
        : string.Equals(n.Version, version, StringComparison.OrdinalIgnoreCase) ? "Current"
        : "Other version";
}
