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
        try { return View(await store.ReadAsync(Actor, year, (long)(page - 1) * pageSize, pageSize, token)); }
        catch (ResultReleaseException error) { return Failure(error.Failure, publishing: false); }
    }

    [HttpPost("/results/{id:long}/mode")]
    public async Task<IActionResult> Mode(long id, string? version, string? resultMode, CancellationToken token)
    {
        if (id <= 0 || !ReadVersion(version, out var bytes) || !ResultModes.IsValid(resultMode)) return BadRequest("请提交有效的显示模式和版本。");
        try { await store.SetModeAsync(Actor, id, bytes, resultMode!, token); return Saved(); }
        catch (ResultReleaseException error) { return Failure(error.Failure, publishing: false); }
    }

    [HttpPost("/results/{id:long}/publish")]
    public async Task<IActionResult> Publish(long id, string? version, CancellationToken token)
    {
        if (id <= 0 || !ReadVersion(version, out var bytes)) return BadRequest("请刷新批次后再公布。");
        try { await store.PublishAsync(Actor, id, bytes, token); return Saved(); }
        catch (ResultReleaseException error) { return Failure(error.Failure, publishing: true); }
    }

    private IActionResult Saved() { Response.Headers.Location = "/results"; return StatusCode(303); }
    private static bool ReadVersion(string? value, out byte[] version)
    {
        try { version = Convert.FromHexString(value ?? ""); return version.Length == 8; }
        catch (FormatException) { version = []; return false; }
    }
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
