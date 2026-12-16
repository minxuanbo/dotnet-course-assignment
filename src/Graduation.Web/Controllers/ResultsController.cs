using Graduation.Application.Results;
using Graduation.Web.Authentication;
using Microsoft.AspNetCore.Mvc;

namespace Graduation.Web.Controllers;

[RequiresPermission("result.publish")]
public sealed class ResultsController(IResultReleaseStore store) : Controller
{
    private Graduation.Application.Authentication.SessionKey Actor => CookieSessionEvents.ReadKey(User)!.Value;

    [HttpGet("/results")]
    public async Task<IActionResult> Index(short? year, int page = 1, int pageSize = 20, CancellationToken token = default)
    {
        if (!ModelState.IsValid || year is < 1 or > 9998 || page < 1 || pageSize is not (10 or 20 or 50)) return BadRequest();
        try
        {
            var result = await store.ReadAsync(Actor, year, (long)(page - 1) * pageSize, pageSize, token);
            return View(result with { Page = page, PageSize = pageSize });
        }
        catch (ResultReleaseException error) { return Failure(error.Failure, publishing: false); }
    }

    [HttpPost("/results/{id:long}/mode")]
    public async Task<IActionResult> Mode(long id, string? version, string? resultMode, [FromQuery] short? year,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken token = default)
    {
        if (id <= 0 || !ValidQuery(year, page, pageSize) || RowVersion.ParseHex(version) is not { } bytes
            || !ResultModes.IsValid(resultMode)) return BadRequest("请提交有效的显示模式和版本。");
        try { await store.SetModeAsync(Actor, id, bytes, resultMode!, token); return Saved(year, page, pageSize); }
        catch (ResultReleaseException error) { return Failure(error.Failure, publishing: false); }
    }

    [HttpPost("/results/{id:long}/publish")]
    public async Task<IActionResult> Publish(long id, string? version, [FromQuery] short? year,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken token = default)
    {
        if (id <= 0 || !ValidQuery(year, page, pageSize) || RowVersion.ParseHex(version) is not { } bytes)
            return BadRequest("请刷新批次后再公布。");
        try { await store.PublishAsync(Actor, id, bytes, token); return Saved(year, page, pageSize); }
        catch (ResultReleaseException error) { return Failure(error.Failure, publishing: true); }
    }

    private IActionResult Saved(short? year, int page, int pageSize)
    {
        Response.Headers.Location = Url.Action(nameof(Index), new
        {
            year,
            page = page > 1 ? page : (int?)null,
            pageSize = pageSize == 20 ? (int?)null : pageSize
        });
        return StatusCode(StatusCodes.Status303SeeOther);
    }

    private static bool ValidQuery(short? year, int page, int pageSize) =>
        year is null or >= 1 and <= 9998 && page >= 1 && pageSize is 10 or 20 or 50;

    private IActionResult Failure(ResultReleaseFailure failure, bool publishing = false) => failure switch
    {
        ResultReleaseFailure.Forbidden => Forbid(),
        ResultReleaseFailure.Missing => NotFound(),
        ResultReleaseFailure.InvalidMode => BadRequest("显示模式无效。"),
        ResultReleaseFailure.Stale => Conflict("批次已被修改，请刷新后重试。"),
        ResultReleaseFailure.TooEarly => Conflict("审核尚未结束，不能公布。"),
        ResultReleaseFailure.NotEligible => Conflict("仅“审核结束后公布”模式可执行统一公布。"),
        ResultReleaseFailure.Published => Conflict(publishing ? "结果已公布，不能重复公布。" : "结果已公布，不能再修改显示模式。"),
        _ => StatusCode(503, "结果公布服务暂不可用，请稍后重试。")
    };
}
