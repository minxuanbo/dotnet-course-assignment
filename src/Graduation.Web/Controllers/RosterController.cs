using Graduation.Application.Applications;
using Graduation.Application.Authentication;
using Graduation.Web.Authentication;
using Microsoft.AspNetCore.Mvc;

namespace Graduation.Web.Controllers;

[Route("topics/{topicId:long}/applications")]
public sealed class RosterController(IApplicationStore store) : Controller
{
    private SessionKey Actor => CookieSessionEvents.ReadKey(User)!.Value;

    [HttpGet]
    [RequiresPermission("roster.read")]
    public async Task<IActionResult> Index([FromRoute] long topicId, [FromQuery] ApplicationFilter filter,
        CancellationToken token)
    {
        if (!ModelState.IsValid || !filter.IsValid || filter.Year != null)
            return BadRequest("请检查名单筛选条件和分页。");
        try
        {
            return View(await store.RosterAsync(Actor, topicId, filter, token));
        }
        catch (RegistrationException error)
        {
            return Failure(error.Failure);
        }
    }

    [HttpPost("{applicationId:long}/approve")]
    [RequiresPermission("review.approve")]
    public Task<IActionResult> Approve([FromRoute] long topicId, [FromRoute] long applicationId,
        [FromForm] string? version, [FromForm] bool confirmed, [FromQuery] ApplicationFilter filter, CancellationToken token)
    {
        if (!confirmed)
            return Task.FromResult<IActionResult>(BadRequest("请确认通过后再提交，其他待审报名将失效。"));
        return ReviewAsync(topicId, filter, version, rv => store.ApproveAsync(Actor, topicId, applicationId, rv, token));
    }

    [HttpPost("{applicationId:long}/exit")]
    [RequiresPermission("exit.record")]
    public Task<IActionResult> Exit([FromRoute] long topicId, [FromRoute] long applicationId,
        [FromForm] string? version, [FromForm] bool confirmed, [FromForm] string? reason,
        [FromQuery] ApplicationFilter filter, CancellationToken token)
    {
        var value = reason?.ReplaceLineEndings("\n").Trim();
        if (!confirmed || string.IsNullOrEmpty(value) || value.Length > 500)
            return Task.FromResult<IActionResult>(BadRequest("请填写 1 至 500 字的退出理由，并确认已与学生线下沟通。"));
        return ReviewAsync(topicId, filter, version,
            rv => store.RecordExitAsync(Actor, topicId, applicationId, rv, confirmed, value, token),
            "已办理退出，释放 1 个名额。");
    }

    [HttpPost("{applicationId:long}/reject")]
    [RequiresPermission("review.reject")]
    public Task<IActionResult> Reject([FromRoute] long topicId, [FromRoute] long applicationId,
        [FromForm] string? version, [FromForm] string? reason, [FromQuery] ApplicationFilter filter, CancellationToken token)
    {
        var value = reason?.ReplaceLineEndings("\n").Trim();
        if (value?.Length > 500)
            return Task.FromResult<IActionResult>(BadRequest("不通过理由不能超过 500 字。"));
        return ReviewAsync(topicId, filter, version, rv => store.RejectAsync(Actor, topicId, applicationId, rv, value, token));
    }

    private async Task<IActionResult> ReviewAsync(long topicId, ApplicationFilter filter, string? version,
        Func<byte[], Task> submit, string message = "审核结果已保存。")
    {
        var rv = new byte[8];
        if (!ModelState.IsValid || !filter.IsValid || filter.Year != null || version?.Length != 16 ||
            Convert.FromHexString(version.AsSpan(), rv, out _, out _) != System.Buffers.OperationStatus.Done)
            return BadRequest("版本或筛选条件无效，请刷新名单。");
        try
        {
            await submit(rv);
            TempData["ReviewMessage"] = message;
            Response.Headers.Location = Url.Action(nameof(Index), new { topicId, filter.Q, filter.State, filter.Page, filter.PageSize });
            return StatusCode(303);
        }
        catch (RegistrationException error)
        {
            return Failure(error.Failure);
        }
    }

    private IActionResult Failure(ApplicationFailure failure)
    {
        if (failure == ApplicationFailure.Forbidden) return Forbid();
        Response.StatusCode = failure switch
        {
            ApplicationFailure.Invalid => 400,
            ApplicationFailure.Unavailable => 503,
            _ => 409
        };
        return View("Error", failure);
    }
}
