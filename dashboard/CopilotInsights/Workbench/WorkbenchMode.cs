using Governance.Application;
using Governance.Application.Data;
using Microsoft.Extensions.Caching.Memory;

namespace Governance.Web.Infrastructure;

/// <summary>
/// What the Workbench is used for on this request (<see cref="WorkbenchScope"/>): read from ref.Setting Workbench.Scope and
/// kept 30 seconds on each web server, so a change on the Settings page reaches every server within half a minute (and
/// this one at once: the page forgets it).
/// </summary>
public sealed class WorkbenchMode(Db db, IMemoryCache cache, ILogger<WorkbenchMode> log)
{
    const string CacheKey = "workbench-scope";

    public static void Forget(IMemoryCache cache) => cache.Remove(CacheKey);

    /// <summary>For a page of AI Insights that names the Workbench's pages: seats only where the Workbench is not set up, since nothing of it shows.</summary>
    public static async Task<bool> SeatsOnlyAsync(HttpContext ctx) =>
        !ctx.RequestServices.GetRequiredService<WorkbenchState>().On || await ctx.RequestServices.GetRequiredService<WorkbenchMode>().SeatsOnlyAsync();

    /// <summary>Copilot seats per line of business only. A database that cannot be read counts as seats only: fewer pages, never more.</summary>
    public async Task<bool> SeatsOnlyAsync()
    {
        if (cache.TryGetValue(CacheKey, out bool known)) return known;
        bool seats;
        try
        {
            await using var c = await db.OpenSystemAsync();
            seats = WorkbenchScope.SeatsOnly(await Dapper.SqlMapper.ExecuteScalarAsync<string?>(c, WorkbenchScope.Sql));
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "The Workbench scope could not be read; the Workbench shows Copilot seats only.");
            return true;   // not kept: the next request reads again
        }
        cache.Set(CacheKey, seats, TimeSpan.FromSeconds(30));
        return seats;
    }
}

public sealed record SeatReadRequirement : Microsoft.AspNetCore.Authorization.IAuthorizationRequirement;

/// <summary>
/// <see cref="Policies.SeatRead"/>: the Operator page role as before; with seats only (decided for the request by
/// <see cref="WorkbenchScopeMiddleware"/>), also AI Insights administrators and the Platform Owner.
/// </summary>
public sealed class SeatReadHandler(IHttpContextAccessor http) : Microsoft.AspNetCore.Authorization.AuthorizationHandler<SeatReadRequirement>
{
    public static bool Allows(WebPrincipal p, bool seatsOnly) => p.IsAuthenticated
        && (p.AppRoles.Contains(Governance.Domain.AppRoles.Operator)
            || (seatsOnly && (p.AppRoles.Contains(Governance.Domain.AppRoles.Admin) || p.HasCentral(Governance.Domain.Roles.PlatformOwner))));

    protected override Task HandleRequirementAsync(Microsoft.AspNetCore.Authorization.AuthorizationHandlerContext context, SeatReadRequirement requirement)
    {
        var ctx = http.HttpContext;
        if (ctx?.RequestServices.GetService<WebPrincipal>() is { } p && Allows(p, ctx.Items[WorkbenchScopeMiddleware.ItemKey] is true))
            context.Succeed(requirement);
        return Task.CompletedTask;
    }
}

/// <summary>
/// After the Workbench person is loaded: with seats only, a Workbench address outside <see cref="WorkbenchScope.SeatPages"/>
/// sends a page visit to the seats per line of business, and refuses anything else (a form post, a download) as not found.
/// </summary>
public sealed class WorkbenchScopeMiddleware(RequestDelegate next)
{
    /// <summary>The request's answer, for the pages (<see cref="GovPage.SeatsOnly"/>).</summary>
    public const string ItemKey = "workbench-seats-only";

    public async Task InvokeAsync(HttpContext http, WorkbenchMode mode)
    {
        var seats = await mode.SeatsOnlyAsync();
        http.Items[ItemKey] = seats;
        if (!WorkbenchScope.PageOpen(http.Request.Path.Value, seats))
        {
            if (HttpMethods.IsGet(http.Request.Method) || HttpMethods.IsHead(http.Request.Method))
                http.Response.Redirect(http.Request.PathBase + WorkbenchScope.Home);
            else
                http.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }
        await next(http);
    }
}

public sealed record SeatReportRequirement : Microsoft.AspNetCore.Authorization.IAuthorizationRequirement;

/// <summary>
/// Who opens the seat reports, and for which lines of business. Auditors, central roles, AI Insights administrators and
/// the Platform Owner read every line of business. A line-of-business role that can see its seats (seat admin, business
/// or shared-service owner, delegated approver, finance partner: seats.view in that line) reads the same reports for its
/// own lines only, each page keeping the rows about them (<see cref="Scope"/>). Hierarchy audit, Hierarchy mapping and,
/// with seats only, Seat management roles and Sync and freshness are the Platform Owner's alone.
/// </summary>
public static class SeatReportAccess
{
    static readonly IReadOnlySet<int> None = new HashSet<int>();

    /// <summary>Every line of business: auditors, central roles, AI Insights administrators and the Platform Owner.</summary>
    public static bool SeesAll(WebPrincipal p) => p.IsAuthenticated
        && (p.AppRoles.Contains(Governance.Domain.AppRoles.Auditor) || p.AppRoles.Contains(Governance.Domain.AppRoles.Central) || p.AppRoles.Contains(Governance.Domain.AppRoles.Admin)
            || p.HasCentral(Governance.Domain.Roles.PlatformOwner));

    /// <summary>The lines of business a line-of-business role lets this person see the seats of, as Copilot seats opens them.</summary>
    public static IReadOnlySet<int> Lobs(WebPrincipal p) =>
        p.IsAuthenticated && p.SeesRegistry ? p.FundingOwnersWith(Governance.Application.Queries.SeatAccess.View).ToHashSet() : None;

    /// <summary>Whether the seat reports open at all: every line of business, or some of them.</summary>
    public static bool CanOpen(WebPrincipal p) => SeesAll(p) || Lobs(p).Count > 0;

    /// <summary>The lines of business whose rows a seat report keeps for this person, or null for every row.</summary>
    public static IReadOnlySet<int>? Scope(WebPrincipal p) => SeesAll(p) ? null : Lobs(p);

    /// <summary>The Platform Owner: Hierarchy audit, Hierarchy mapping and, with seats only, Seat management roles and Sync and freshness.</summary>
    public static bool IsPlatformOwner(WebPrincipal p) => p.IsAuthenticated && p.HasCentral(Governance.Domain.Roles.PlatformOwner);
}

/// <summary><see cref="Policies.SeatReports"/>: whoever the seat reports open to (<see cref="SeatReportAccess.CanOpen"/>); each page then keeps their rows.</summary>
public sealed class SeatReportHandler(IHttpContextAccessor http) : Microsoft.AspNetCore.Authorization.AuthorizationHandler<SeatReportRequirement>
{
    public static bool Allows(WebPrincipal p) => SeatReportAccess.CanOpen(p);

    protected override Task HandleRequirementAsync(Microsoft.AspNetCore.Authorization.AuthorizationHandlerContext context, SeatReportRequirement requirement)
    {
        if (http.HttpContext?.RequestServices.GetService<WebPrincipal>() is { } p && Allows(p)) context.Succeed(requirement);
        return Task.CompletedTask;
    }
}
