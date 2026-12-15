
using Graduation.Web.Authentication;
using Microsoft.AspNetCore.Mvc;

namespace Graduation.Web.Controllers;

[AllowDuringPasswordChange]
[RequiresPermission("account.self")]
public sealed class PasswordController : Controller
{
    [HttpGet(CookieSessionEvents.PasswordPath)]
    public IActionResult Index() => View();
}
