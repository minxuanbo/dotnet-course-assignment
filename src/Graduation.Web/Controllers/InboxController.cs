using Graduation.Application.Authentication;
using Graduation.Application.Topics;
using Graduation.Web.Authentication;
using Microsoft.AspNetCore.Mvc;

namespace Graduation.Web.Controllers;

[Route("me/invitations")]
[RequiresPermission("invite.respond")]
public sealed class InboxController(ITopicStore store) : Controller
{
    private SessionKey Actor => CookieSessionEvents.ReadKey(User)!.Value;

    [HttpGet]
    public async Task<IActionResult> Index([FromQuery] InboxQuery query, CancellationToken token)
    {
        if (!ModelState.IsValid || !query.IsValid)
            return BadRequest("请检查收件箱分页和筛选条件，题名或发起人最多 120 字。");
        try
        {
            return View(await store.InboxAsync(Actor, query, token));
        }
        catch (TopicException error)
        {
            return Failure(error);
        }
    }

    [HttpPost("{id:long}/accept")]
    public Task<IActionResult> Accept([FromRoute] long id, [FromForm] string? version,
        [FromQuery] InboxQuery query, CancellationToken token) =>
        RespondAsync(query, id, version, true, token);

    [HttpPost("{id:long}/decline")]
    public Task<IActionResult> Decline([FromRoute] long id, [FromForm] string? version,
        [FromQuery] InboxQuery query, CancellationToken token) =>
        RespondAsync(query, id, version, false, token);

    [HttpPost("{id:long}/leave")]
    public async Task<IActionResult> Leave([FromRoute] long id, [FromForm] string? version,
        [FromForm] bool confirmed, [FromQuery] InboxQuery query, CancellationToken token)
    {
        var bytes = new byte[8];
        if (!ModelState.IsValid || !query.IsValid || !confirmed || version?.Length != 16 ||
            Convert.FromHexString(version.AsSpan(), bytes, out _, out _) != System.Buffers.OperationStatus.Done)
            return BadRequest("请确认退出并刷新收件箱后重试。");

        try
        {
            await store.LeaveJointAsync(Actor, id, bytes, token);
            Response.Headers.Location = Url.Action(nameof(Index), new { q = query.Search, page = query.Page, pageSize = query.PageSize });
            return StatusCode(StatusCodes.Status303SeeOther);
        }
        catch (TopicException error)
        {
            return Failure(error);
        }
    }

    private async Task<IActionResult> RespondAsync(InboxQuery query, long id, string? version, bool accept,
        CancellationToken token)
    {
        var bytes = new byte[8];
        if (!ModelState.IsValid || !query.IsValid || version?.Length != 16 ||
            Convert.FromHexString(version.AsSpan(), bytes, out _, out _) != System.Buffers.OperationStatus.Done)
            return BadRequest("邀请版本或筛选条件无效，请刷新收件箱后重试。");

        try
        {
            await store.RespondAsync(Actor, id, bytes, accept, token);
            Response.Headers.Location = Url.Action(nameof(Index), new { q = query.Search, page = query.Page, pageSize = query.PageSize });
            return StatusCode(StatusCodes.Status303SeeOther);
        }
        catch (TopicException error)
        {
            return Failure(error);
        }
    }

    private IActionResult Failure(TopicException error)
    {
        if (error.Failure == TopicFailure.Forbidden)
            return Forbid();
        Response.StatusCode = error.Failure == TopicFailure.Unavailable ? 503 : 409;
        return View("Error", error.Failure);
    }
}
