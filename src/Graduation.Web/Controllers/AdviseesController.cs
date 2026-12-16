using Graduation.Application.Applications;
using Graduation.Web.Authentication;
using Microsoft.AspNetCore.Mvc;

namespace Graduation.Web.Controllers;

public sealed class AdviseesController(IApplicationStore store) : Controller
{
    [HttpGet("/me/advisees")]
    [RequiresPermission("result.advisees")]
    public async Task<IActionResult> Index([FromQuery] AdviseeFilter filter, CancellationToken token)
    {
        if (!ModelState.IsValid || !filter.IsValid)
            return BadRequest("请检查指导名单筛选条件和分页。");
        try
        {
            return View(await store.AdviseesAsync(CookieSessionEvents.ReadKey(User)!.Value, filter, token));
        }
        catch (RegistrationException error)
        {
            return error.Failure == ApplicationFailure.Forbidden
                ? Forbid() : StatusCode(503, "指导名单暂不可用，请稍后刷新重试。");
        }
    }
}
