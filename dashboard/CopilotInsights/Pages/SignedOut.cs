using CopilotInsights.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;

namespace CopilotInsights.Pages;

/// <summary>
/// Where a sign-out ends, with Entra sign-in: a page that says so and offers the way back in. Open without a sign-in,
/// and it shows nothing of the dashboard. With Windows sign-in there is nothing to sign out of, so there is no such
/// page; someone still signed in is sent to the start page rather than told otherwise.
/// </summary>
[AllowAnonymous]
public sealed class SignedOutModel(IOptions<InsightsOptions> options) : PageModel
{
    public IActionResult OnGet() =>
        !string.Equals(options.Value.Authentication?.Trim(), Infrastructure.SignIn.Entra, StringComparison.OrdinalIgnoreCase) ? NotFound()
        : User.Identity?.IsAuthenticated == true ? LocalRedirect("~/")
        : Page();
}
