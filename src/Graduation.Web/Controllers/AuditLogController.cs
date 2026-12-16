using Graduation.Application.Audit;
using Graduation.Application.Authentication;
using Graduation.Web.Authentication;
using Microsoft.AspNetCore.Mvc;

namespace Graduation.Web.Controllers;

public sealed class AuditLogController(IAuditLogStore store) : Controller
{
    [HttpGet("/audit-log")]
    [RequiresPermission("audit.read")]
    public async Task<IActionResult> Index([FromQuery(Name = "op")] string? op, [FromQuery] DateTime? from,
        [FromQuery] DateTime? to, [FromQuery(Name = "action")] string? action,
        [FromQuery(Name = "obj")] string? obj, int page = 1, int pageSize = 20, CancellationToken token = default)
    {
        var filter = new AuditLogFilter(op, from, to, action, obj, page, pageSize);
        if (!ModelState.IsValid || !filter.IsValid)
            return BadRequest("请检查操作日志筛选条件和分页。");
        filter = filter with
        {
            Operator = string.IsNullOrWhiteSpace(filter.Operator) ? null : filter.Operator.Trim(),
            Action = string.IsNullOrWhiteSpace(filter.Action) ? null : filter.Action.Trim(),
            Object = string.IsNullOrWhiteSpace(filter.Object) ? null : filter.Object.Trim()
        };
        try
        {
            return View(await store.ListAsync(CookieSessionEvents.ReadKey(User)!.Value, filter, token));
        }
        catch (AuditLogException error)
        {
            return error.Failure switch
            {
                AuditLogFailure.Forbidden => Forbid(),
                AuditLogFailure.Invalid => BadRequest("请检查操作日志筛选条件和分页。"),
                _ => StatusCode(503, "操作日志暂不可用，请稍后刷新重试。")
            };
        }
    }
}
