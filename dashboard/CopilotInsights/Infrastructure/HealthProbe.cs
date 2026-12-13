using Dapper;
using Microsoft.Data.SqlClient;

namespace CopilotInsights.Infrastructure;

/// <summary>
/// /healthz, for a load balancer: 200 when this web server answers and reaches its database, 503 when it cannot. No sign-in,
/// and nothing in the answer but that and the release this server runs (the X-Insights-Version header; with ?v=1, a
/// small JSON answer holding the same): no data, no names, no server or database names, no error text. Under IIS with
/// Windows authentication, the installer lets this one address answer without sign-in. Admin › Health stays the page for
/// people.
/// </summary>
public static class HealthProbe
{
    public const string Path = "/healthz";

    /// <summary>The answer's body: the plain word a load balancer matches, or with ?v=1 the status and the version as JSON.</summary>
    public static (string Body, string Type) Body(bool ok, bool detail) =>
        detail ? ($"{{\"status\":\"{(ok ? "ok" : "unavailable")}\",\"version\":\"{InsightsRelease.Version}\"}}", "application/json")
               : (ok ? "ok" : "unavailable", "text/plain");

    public static async Task<IResult> AnswerAsync(HttpContext http, TenantAccessor tenants, ILoggerFactory logs)
    {
        http.Response.Headers[WebNodes.Header] = InsightsRelease.Version;
        var detail = http.Request.Query.ContainsKey("v");
        try
        {
            /* The first tenant's database, within five seconds. Not every tenant's: one tenant's database down would take
               every web server out of the load balancer, and the others with it. Admin › Health shows each. */
            var cs = new SqlConnectionStringBuilder(tenants.All.First().ConnectionString) { ConnectTimeout = 5 }.ConnectionString;
            await using var c = new SqlConnection(cs);
            await c.ExecuteScalarAsync<int>(new CommandDefinition("SELECT 1;", commandTimeout: 5));
            WebNodes.Beat(tenants, logs.CreateLogger(typeof(WebNodes)));
            var (body, type) = Body(true, detail);
            return Results.Text(body, type);
        }
        catch (Exception ex) when (ex is SqlException or InvalidOperationException or TimeoutException)
        {
            Incident.Note(logs.CreateLogger(typeof(HealthProbe)), ex, "The health probe could not reach a database");
            var (body, type) = Body(false, detail);
            return Results.Text(body, type, statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }
}
