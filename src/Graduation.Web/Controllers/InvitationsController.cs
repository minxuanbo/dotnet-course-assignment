using Graduation.Application.Authentication;
using Graduation.Application.Topics;
using Graduation.Web.Authentication;
using Microsoft.AspNetCore.Mvc;

namespace Graduation.Web.Controllers;

[Route("topics/{id:long}")]
[RequiresPermission("invite.send")]
public sealed class InvitationsController(ITopicStore store) : Controller
{
    private SessionKey Actor => CookieSessionEvents.ReadKey(User)!.Value;

    [HttpGet("invitations")]
    public Task<IActionResult> Index([FromRoute] long id, string? q, int page, int pageSize, CancellationToken token) =>
        ListAsync(id, false, q, page, pageSize, token);

    [HttpGet("candidates")]
    public Task<IActionResult> Candidates([FromRoute] long id, string? q, int page, int pageSize, CancellationToken token) =>
        ListAsync(id, true, q, page, pageSize, token);

    private async Task<IActionResult> ListAsync(long id, bool candidates, string? q, int page, int pageSize, CancellationToken token)
    {
        var search = q?.Trim() ?? "";
        if (search.Length > 80)
            return BadRequest("请将工号或姓名缩短至 80 字以内后重试。");

        var query = new InvitationQuery(id, candidates, search, Math.Max(1, page), pageSize is 10 or 50 ? pageSize : 20);
        try
        {
            return View("Index", await store.InvitationsAsync(Actor, query, token));
        }
        catch (TopicException error)
        {
            return Failure(error);
        }
    }

    [HttpPost("invitations")]
    public async Task<IActionResult> Send([FromRoute] long id, [FromForm] long inviteeId, CancellationToken token)
    {
        if (inviteeId <= 0)
            return BadRequest("请重新选择被邀教师。");

        try
        {
            await store.SendInvitationAsync(Actor, id, inviteeId, token);
            Response.Headers.Location = Url.Action(nameof(Index), new { id });
            return StatusCode(StatusCodes.Status303SeeOther);
        }
        catch (TopicException error)
        {
            return Failure(error);
        }
    }

    [HttpPost("invitations/{invitationId:long}/transfer")]
    public async Task<IActionResult> Transfer([FromRoute] long id, [FromRoute] long invitationId,
        [FromForm] string? invitationVersion, [FromForm] string? topicVersion,
        [FromForm] bool confirmed, CancellationToken token)
    {
        if (!ModelState.IsValid || !confirmed || ReadVersion(invitationVersion) is not { } invitationRv
            || ReadVersion(topicVersion) is not { } topicRv)
            return BadRequest("请确认移交，并刷新页面获取有效版本。");
        try
        {
            await store.TransferLeadAsync(Actor, id, invitationId, invitationRv, topicRv, token);
            Response.Headers.Location = Url.Action(nameof(DiscoveryController.Details), "Discovery", new { id });
            return StatusCode(StatusCodes.Status303SeeOther);
        }
        catch (TopicException error) when (error.Failure == TopicFailure.LeadTransferChanged)
        {
            return Conflict("课题或联指状态已变化，请刷新后重新确认移交。");
        }
        catch (TopicException error)
        {
            return Failure(error);
        }
    }

    [HttpPost("invitations/{invitationId:long}/remove")]
    public async Task<IActionResult> RemoveJoint([FromRoute] long id, [FromRoute] long invitationId,
        [FromForm] string? version, [FromForm] bool confirmed, CancellationToken token)
    {
        if (!ModelState.IsValid || !confirmed || ReadVersion(version) is not { } bytes)
            return BadRequest("请确认移除并刷新邀请进度后重试。");

        try
        {
            await store.RemoveJointAsync(Actor, invitationId, bytes, token);
            Response.Headers.Location = Url.Action(nameof(Index), new { id });
            return StatusCode(StatusCodes.Status303SeeOther);
        }
        catch (TopicException error)
        {
            return Failure(error);
        }
    }

    private static byte[]? ReadVersion(string? value)
    {
        var bytes = new byte[8];
        return value?.Length == 16 &&
            Convert.FromHexString(value.AsSpan(), bytes, out _, out _) == System.Buffers.OperationStatus.Done
            ? bytes : null;
    }

    private IActionResult Failure(TopicException error)
    {
        if (error.Failure == TopicFailure.Forbidden)
            return Forbid();
        Response.StatusCode = error.Failure == TopicFailure.Unavailable ? 503 : 409;
        return View("Error", error.Failure);
    }
}
