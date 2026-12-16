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
    public Task<IActionResult> Index([FromRoute] long id, string? q, int page = 1, int pageSize = 20,
        CancellationToken token = default) =>
        ListAsync(id, false, q, page, pageSize, token);

    [HttpGet("candidates")]
    public Task<IActionResult> Candidates([FromRoute] long id, string? q, int page = 1, int pageSize = 20,
        CancellationToken token = default) =>
        ListAsync(id, true, q, page, pageSize, token);

    private async Task<IActionResult> ListAsync(long id, bool candidates, string? q, int page, int pageSize, CancellationToken token)
    {
        var search = q?.Trim() ?? "";
        if (search.Length > 80 || page < 1 || pageSize is not (10 or 20 or 50))
            return BadRequest("请将工号或姓名缩短至 80 字以内，并检查页码和每页条数。");

        var query = new InvitationQuery(id, candidates, search, page, pageSize);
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
    public async Task<IActionResult> Send([FromRoute] long id, [FromForm] long inviteeId,
        [FromQuery] bool candidates, [FromQuery] string? q, [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20, CancellationToken token = default)
    {
        var search = q?.Trim() ?? "";
        if (inviteeId <= 0 || search.Length > 80 || page < 1 || pageSize is not (10 or 20 or 50))
            return BadRequest("请重新选择被邀教师。");

        try
        {
            await store.SendInvitationAsync(Actor, id, inviteeId, token);
            Response.Headers.Location = Url.Action(candidates ? nameof(Candidates) : nameof(Index), new
            {
                id,
                q = search.Length == 0 ? null : search,
                page = page > 1 ? page : (int?)null,
                pageSize = pageSize == 20 ? (int?)null : pageSize
            });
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
        [FromForm] string? version, [FromForm] bool confirmed, [FromQuery] string? q,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken token = default)
    {
        var search = q?.Trim() ?? "";
        if (!ModelState.IsValid || !confirmed || search.Length > 80 || page < 1 || pageSize is not (10 or 20 or 50)
            || ReadVersion(version) is not { } bytes)
            return BadRequest("请确认移除并刷新邀请进度后重试。");

        try
        {
            await store.RemoveJointAsync(Actor, invitationId, bytes, token);
            Response.Headers.Location = Url.Action(nameof(Index), new
            {
                id,
                q = search.Length == 0 ? null : search,
                page = page > 1 ? page : (int?)null,
                pageSize = pageSize == 20 ? (int?)null : pageSize
            });
            return StatusCode(StatusCodes.Status303SeeOther);
        }
        catch (TopicException error)
        {
            return Failure(error);
        }
    }

    private static byte[]? ReadVersion(string? value) => RowVersion.ParseHex(value);

    private IActionResult Failure(TopicException error)
    {
        if (error.Failure == TopicFailure.Forbidden)
            return Forbid();
        Response.StatusCode = error.Failure == TopicFailure.Unavailable ? 503 : 409;
        return View("Error", error.Failure);
    }
}
