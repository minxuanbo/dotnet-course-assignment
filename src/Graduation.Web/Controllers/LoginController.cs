
using Graduation.Application.Authentication;
using Graduation.Web.Authentication;
using Graduation.Web.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Graduation.Web.Controllers;

[AllowAnonymous]
[Route("login")]
public sealed class LoginController(PasswordSignIn signIn, LoginRateLimit rateLimit) : Controller
{
    private const string InvalidCredentials = "账号或密码不正确。";

    [HttpGet]
    public IActionResult Index(string? returnUrl)
    {
        if (User.Identity?.IsAuthenticated == true)
            return Redirect("/workspace");
        return View(new LoginInput { ReturnUrl = Url.IsLocalUrl(returnUrl) ? returnUrl : null });
    }

    [HttpPost]
    public async Task<IActionResult> Submit([FromForm] LoginInput input, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
            return LoginError(StatusCodes.Status400BadRequest, input);

        var login = input.Account!.Trim();
        var source = HttpContext.Connection.RemoteIpAddress?.MapToIPv6().ToString() ?? "unknown";
        if (rateLimit.IsBlocked(login, source))
            return LoginError(StatusCodes.Status429TooManyRequests, input, InvalidCredentials);

        SignedInAccount? signedIn;
        try
        {
            signedIn = await signIn.SignInAsync(login, input.Password!, cancellationToken);
        }
        catch (AuthenticationUnavailableException)
        {
            return LoginError(StatusCodes.Status503ServiceUnavailable, input, "登录服务暂不可用，请稍后重试。");
        }

        if (signedIn is null)
        {
            rateLimit.RecordFailure(login, source);
            return LoginError(StatusCodes.Status401Unauthorized, input, InvalidCredentials);
        }

        rateLimit.RecordSuccess(login);
        await HttpContext.SignInAsync(CookieSessionEvents.CreateTicket(signedIn.Key));
        Response.Headers.Location = signedIn.MustChangePassword
            ? CookieSessionEvents.PasswordPath
            : Url.IsLocalUrl(input.ReturnUrl) ? input.ReturnUrl : "/workspace";
        return StatusCode(StatusCodes.Status303SeeOther);
    }

    private IActionResult LoginError(int status, LoginInput input, string? message = null)
    {
        if (message is not null)
            ModelState.AddModelError(string.Empty, message);
        input.Password = null;
        Response.StatusCode = status;
        return View("Index", input);
    }
}
