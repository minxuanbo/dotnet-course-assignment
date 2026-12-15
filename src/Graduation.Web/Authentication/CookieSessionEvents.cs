
using System.Globalization;
using System.Security.Claims;
using Graduation.Application.Authentication;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace Graduation.Web.Authentication;

public sealed class CookieSessionEvents(IAccountAuthStore store) : CookieAuthenticationEvents
{
    public const string PasswordPath = "/account/password";
    private const string SessionVersion = "session_version";

    public static ClaimsPrincipal CreateTicket(SessionKey key) =>
        new(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, key.UserId.ToString(CultureInfo.InvariantCulture)),
            new Claim(SessionVersion, key.Version.ToString(CultureInfo.InvariantCulture))
        ], CookieAuthenticationDefaults.AuthenticationScheme));

    public static SessionKey? ReadKey(ClaimsPrincipal principal) =>
        long.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), CultureInfo.InvariantCulture, out var id)
        && int.TryParse(principal.FindFirstValue(SessionVersion), CultureInfo.InvariantCulture, out var version)
        && id > 0 && version > 0
            ? new SessionKey(id, version)
            : null;

    public override async Task ValidatePrincipal(CookieValidatePrincipalContext context)
    {
        var key = context.Principal is { } principal ? ReadKey(principal) : null;
        var session = key is { } value ? await store.ReadSessionAsync(value, context.HttpContext.RequestAborted) : null;
        if (session is null)
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync();
            return;
        }

        context.HttpContext.Features.Set(session);
        // Start the idle window at the last authenticated request.
        context.ShouldRenew = true;
    }

    public override Task RedirectToLogin(RedirectContext<CookieAuthenticationOptions> context)
    {
        if (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method))
            context.Response.Redirect(context.RedirectUri);
        else
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    }

    public override Task RedirectToAccessDenied(RedirectContext<CookieAuthenticationOptions> context)
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    }
}
