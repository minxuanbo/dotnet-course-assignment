using Graduation.Web.Models;
using Microsoft.AspNetCore.Mvc;

namespace Graduation.Web.Controllers;

[Route("login")]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class LoginController : Controller
{
    [HttpGet]
    public IActionResult Index() => View(new LoginInput());

    [HttpPost]
    [ValidateAntiForgeryToken]
    public IActionResult Submit([FromForm] LoginInput input)
    {
        if (!ModelState.IsValid)
        {
            Response.StatusCode = StatusCodes.Status400BadRequest;
            return View("Index", input);
        }

        ModelState.AddModelError(string.Empty, "登录服务暂不可用，请稍后重试。");
        Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        return View("Index", input);
    }
}
