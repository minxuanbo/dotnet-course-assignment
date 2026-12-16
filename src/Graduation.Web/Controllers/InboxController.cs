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
    public async Task<IActionResult> Index(string? q, int page, int pageSize, CancellationToken token)
    {
        var search = q?.Trim() ?? "";
        if (search.Length > 120)
            return BadRequest("请将题名或发起人缩短至 120 字以内后重试。");

        var query = new InboxQuery(search, Math.Max(1, page), pageSize is 10 or 50 ? pageSize : 20);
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
    public Task<IActionResult> Accept([FromRoute] long id, [FromForm] string? version, CancellationToken token) =>
        RespondAsync(id, version, true, token);

    [HttpPost("{id:long}/decline")]
    public Task<IActionResult> Decline([FromRoute] long id, [FromForm] string? version, CancellationToken token) =>
        RespondAsync(id, version, false, token);

    private async Task<IActionResult> RespondAsync(long id, string? version, bool accept, CancellationToken token)
    {
        var bytes = new byte[8];
        if (version?.Length != 16 ||
            Convert.FromHexString(version.AsSpan(), bytes, out _, out _) != System.Buffers.OperationStatus.Done)
            return BadRequest("邀请版本无效，请刷新收件箱后重试。");

        try
        {
            await store.RespondAsync(Actor, id, bytes, accept, token);
            Response.Headers.Location = Url.Action(nameof(Index)) + Request.QueryString;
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
