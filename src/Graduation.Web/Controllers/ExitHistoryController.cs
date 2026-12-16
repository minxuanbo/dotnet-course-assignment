using Graduation.Application.Applications;
using Graduation.Application.Authentication;
using Graduation.Web.Authentication;
using Microsoft.AspNetCore.Mvc;

namespace Graduation.Web.Controllers;

public sealed class ExitHistoryController(IApplicationStore store) : Controller
{
    [HttpGet("/exit-history")]
    [RequiresPermission("exit.read")]
    public async Task<IActionResult> Index([FromQuery] ExitHistoryFilter filter, CancellationToken token)
    {
        if (!ModelState.IsValid || !filter.IsValid)
            return BadRequest("请检查退出记录筛选条件和分页。");
        var topic = string.IsNullOrWhiteSpace(filter.Topic) ? null : filter.Topic.Trim();
        var handler = string.IsNullOrWhiteSpace(filter.Handler) ? null : filter.Handler.Trim();
        filter = filter with { Topic = topic, Handler = handler };
        try
        {
            return View(await store.ExitHistoryAsync(CookieSessionEvents.ReadKey(User)!.Value, filter, token));
        }
        catch (RegistrationException error)
        {
            return error.Failure switch
            {
                ApplicationFailure.Forbidden => Forbid(),
                ApplicationFailure.Invalid => BadRequest("请检查退出记录筛选条件和分页。"),
                _ => StatusCode(503, "退出记录暂不可用，请稍后刷新重试。")
            };
        }
    }
}
