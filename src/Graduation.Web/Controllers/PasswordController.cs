
using Graduation.Application.Authentication;
using Graduation.Web.Authentication;
using Graduation.Web.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;

namespace Graduation.Web.Controllers;

[AllowDuringPasswordChange]
[RequiresPermission("account.self")]
public sealed class PasswordController(IAccountAuthStore store) : Controller
{
    [HttpGet(CookieSessionEvents.PasswordPath)]
    public IActionResult Index() => View();

    [HttpPost(CookieSessionEvents.PasswordPath)]
    public async Task<IActionResult> Submit([FromForm] ChangePasswordInput input, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
            return InvalidForm();

        if (CookieSessionEvents.ReadKey(User) is not { } key)
            return Unauthorized();

        var account = await store.GetOwnPasswordAsync(key, cancellationToken);
        if (account is null)
            return await ReturnToLoginAsync();

        if (!AccountPasswords.Verify(account, input.CurrentPassword!))
        {
            ModelState.AddModelError(nameof(input.CurrentPassword), "旧密码不正确。");
            return InvalidForm();
        }

        if (string.Equals(input.NewPassword, input.CurrentPassword, StringComparison.Ordinal))
        {
            ModelState.AddModelError(nameof(input.NewPassword), "新密码须与旧密码不同。");
            return InvalidForm();
        }

        var hash = AccountPasswords.Hash(account.Account, input.NewPassword!);
        // A successful update and a stale session both require a fresh sign-in.
        await store.ChangeOwnPasswordAsync(key, hash, cancellationToken);
        return await ReturnToLoginAsync();
    }

    private IActionResult InvalidForm()
    {
        Response.StatusCode = StatusCodes.Status400BadRequest;
        return View("Index");
    }

    private async Task<IActionResult> ReturnToLoginAsync()
    {
        await HttpContext.SignOutAsync();
        Response.Headers.Location = "/login";
        return StatusCode(StatusCodes.Status303SeeOther);
    }
}
