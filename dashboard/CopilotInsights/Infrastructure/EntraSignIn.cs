using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Identity.Abstractions;
using Microsoft.Identity.Web;

namespace CopilotInsights.Infrastructure;

/// <summary>
/// Sign-in through Microsoft Entra ID (Insights:Authentication = Entra): OpenID Connect with the authorization code and
/// PKCE for the pages, kept in a cookie; and, for the data API, a bearer token issued for the app's own API. Windows sign-in
/// stays the default and is untouched by any of this. Who the person is, and what they may see, is settled afterwards
/// exactly as for a Windows sign-in (<see cref="ViewerService"/>).
/// </summary>
public static class EntraSignIn
{
    /// <summary>The scheme a request is signed in with: a bearer token's, else the cookie's.</summary>
    public const string Scheme = "Insights";
    /// <summary>The scheme that asks for sign-in: 401 for the data API and for a bearer token, Entra ID's page for everything else.</summary>
    public const string ChallengeScheme = "InsightsChallenge";
    public const string SignOutPath = "/signout";
    /// <summary>Where a sign-out ends: a page that says so, open without a sign-in, with the way back in.</summary>
    public const string SignedOutPath = "/signed-out";
    /// <summary>
    /// Set at sign-out and kept until a sign-in succeeds: while this browser has it, Entra ID is asked to make the person
    /// sign in again (prompt=login). Without it Entra ID's own session, or the device's, signs them straight back in.
    /// It says nothing about who signed out.
    /// </summary>
    public const string SignedOutCookie = "CopilotInsights.SignedOut";

    public static void Configure(IServiceCollection services, InsightsOptions options, bool workbench = false)
    {
        var e = options.Entra;
        if (string.IsNullOrWhiteSpace(e.TenantId) || string.IsNullOrWhiteSpace(e.ClientId))
            throw new InvalidOperationException("Insights:Authentication is Entra, but Insights:Entra:TenantId and Insights:Entra:ClientId are not both set. See docs/ENTRA-SIGN-IN.md.");

        var auth = services.AddAuthentication(o =>
        {
            o.DefaultScheme = Scheme;
            o.DefaultChallengeScheme = ChallengeScheme;
            o.DefaultForbidScheme = CookieAuthenticationDefaults.AuthenticationScheme;
        });
        auth.AddPolicyScheme(Scheme, "Entra ID", p => p.ForwardDefaultSelector = ctx =>
            IsBearer(ctx.Request) ? JwtBearerDefaults.AuthenticationScheme : CookieAuthenticationDefaults.AuthenticationScheme);
        auth.AddPolicyScheme(ChallengeScheme, "Entra ID sign-in", p => p.ForwardDefaultSelector = ctx =>
            IsBearer(ctx.Request) || ctx.Request.Path.StartsWithSegments("/api") ? JwtBearerDefaults.AuthenticationScheme : OpenIdConnectDefaults.AuthenticationScheme);

        var web = auth.AddMicrosoftIdentityWebApp(mi =>
            {
                Identity(mi, e);
                mi.CallbackPath = string.IsNullOrWhiteSpace(e.CallbackPath) ? "/signin-oidc" : e.CallbackPath;
                mi.SignedOutCallbackPath = "/signout-callback-oidc";
                mi.ResponseType = "code";
                mi.UsePkce = true;
                mi.SaveTokens = false;   // the pages call nothing as the person: nothing to keep
                mi.ClientCredentials = [Credential(e)];
            },
            cookie =>
            {
                cookie.Cookie.Name = "CopilotInsights.Auth";
                cookie.Cookie.HttpOnly = true;
                cookie.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                cookie.Cookie.SameSite = SameSiteMode.Lax;
                cookie.ExpireTimeSpan = TimeSpan.FromHours(8);
                cookie.SlidingExpiration = true;
            },
            OpenIdConnectDefaults.AuthenticationScheme, CookieAuthenticationDefaults.AuthenticationScheme);
        /* After a sign-out the next sign-in from this browser asks for the person's account again, whichever page starts
           it. The handlers Microsoft.Identity.Web set are kept and run first. */
        services.Configure<OpenIdConnectOptions>(OpenIdConnectDefaults.AuthenticationScheme, o =>
        {
            o.Events ??= new OpenIdConnectEvents();
            var redirect = o.Events.OnRedirectToIdentityProvider;
            o.Events.OnRedirectToIdentityProvider = async c =>
            {
                if (redirect is not null) await redirect(c);
                if (AsksAgain(c.Request)) c.ProtocolMessage.Prompt = "login";
            };
            var received = o.Events.OnTicketReceived;
            o.Events.OnTicketReceived = async c =>
            {
                if (received is not null) await received(c);
                c.Response.Cookies.Delete(SignedOutCookie, Cookie(c.Request));
            };
        });
        /* The Governance Workbench's inventory read (Operations › Sync and freshness) calls the Power Platform API as the
           operator: their token is asked for when they run it (more consent on first use), and kept in this server's
           memory. Nothing else calls anything as the person. */
        if (workbench) web.EnableTokenAcquisitionToCallDownstreamApi([]).AddInMemoryTokenCaches();

        auth.AddMicrosoftIdentityWebApi(jwt =>
            {
                var audience = string.IsNullOrWhiteSpace(e.ApiAudience) ? $"api://{e.ClientId!.Trim()}" : e.ApiAudience.Trim();
                jwt.TokenValidationParameters.ValidAudiences = [audience, e.ClientId!.Trim()];
            },
            mi => Identity(mi, e), JwtBearerDefaults.AuthenticationScheme);
    }

    static void Identity(MicrosoftIdentityOptions mi, EntraOptions e)
    {
        mi.Instance = string.IsNullOrWhiteSpace(e.Instance) ? "https://login.microsoftonline.com/" : e.Instance.Trim();
        mi.TenantId = e.TenantId!.Trim();
        mi.ClientId = e.ClientId!.Trim();
    }

    /// <summary>How the app proves itself when it redeems the sign-in's code: no secret at all with a managed identity.</summary>
    public static CredentialDescription Credential(EntraOptions e) => e.ClientCredential.Trim().ToLowerInvariant() switch
    {
        "managedidentity" => new CredentialDescription
        {
            SourceType = CredentialSource.SignedAssertionFromManagedIdentity,
            ManagedIdentityClientId = string.IsNullOrWhiteSpace(e.ManagedIdentityClientId) ? null : e.ManagedIdentityClientId.Trim(),
        },
        "secret" => new CredentialDescription
        {
            SourceType = CredentialSource.ClientSecret,
            ClientSecret = string.IsNullOrWhiteSpace(e.ClientSecret) ? throw new InvalidOperationException("Insights:Entra:ClientSecret is not set.") : e.ClientSecret,
        },
        _ => new CredentialDescription
        {
            SourceType = CredentialSource.StoreWithThumbprint,
            CertificateStorePath = "LocalMachine/My",
            CertificateThumbprint = string.IsNullOrWhiteSpace(e.CertificateThumbprint) ? throw new InvalidOperationException("Insights:Entra:CertificateThumbprint is not set.") : e.CertificateThumbprint.Replace(" ", "").Trim(),
        },
    };

    static bool IsBearer(HttpRequest r) => r.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether this browser signed out and has not signed in since: its next sign-in asks for the account again.</summary>
    public static bool AsksAgain(HttpRequest r) => r.Cookies.ContainsKey(SignedOutCookie);

    /// <summary>The sign-out mark's cookie: this site's only, not read by script, over HTTPS, for the site's own path.</summary>
    public static CookieOptions Cookie(HttpRequest r) => new()
    {
        HttpOnly = true, Secure = true, SameSite = SameSiteMode.Lax, IsEssential = true, Path = r.PathBase.HasValue ? r.PathBase.Value : "/",
    };

    /// <summary>
    /// Signs the person out of the dashboard and of Entra ID, and on to the page that says so. The start page would send
    /// them to Entra ID at once, which signs them back in without asking while it still knows them: so the browser is
    /// marked, and its next sign-in asks for the account again.
    /// </summary>
    public static IResult SignOut(HttpContext ctx)
    {
        var mark = Cookie(ctx.Request);
        mark.MaxAge = TimeSpan.FromDays(30);
        ctx.Response.Cookies.Append(SignedOutCookie, "1", mark);
        return Results.SignOut(new AuthenticationProperties { RedirectUri = (ctx.Request.PathBase.Value ?? "") + SignedOutPath },
            [CookieAuthenticationDefaults.AuthenticationScheme, OpenIdConnectDefaults.AuthenticationScheme]);
    }
}
