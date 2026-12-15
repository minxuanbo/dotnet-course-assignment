
using Graduation.Application.Authentication;
using Graduation.Web.Authentication;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;

namespace Graduation.Web.Controllers;

public sealed class WorkspaceController : Controller
{
    [HttpGet("/workspace")]
    public IActionResult Index() => View();

    [HttpPost("/logout")]
    [AllowDuringPasswordChange]
    public async Task<IActionResult> Logout([FromServices] IAccountAuthStore store, CancellationToken cancellationToken)
    {
        var key = CookieSessionEvents.ReadKey(User);
        if (key is null)
            return Unauthorized();

        await store.RevokeSessionsAsync(key.Value, cancellationToken);
        await HttpContext.SignOutAsync();
        Response.Headers.Location = "/login";
        return StatusCode(StatusCodes.Status303SeeOther);
    }
}
