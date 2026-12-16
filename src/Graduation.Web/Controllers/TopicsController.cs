using Graduation.Application.Authentication;
using Graduation.Application.Topics;
using Graduation.Web.Authentication;
using Graduation.Web.Models;
using Microsoft.AspNetCore.Mvc;

namespace Graduation.Web.Controllers;

[Route("topics")]
public sealed class TopicsController(ITopicStore store) : Controller
{
    private SessionKey Actor => CookieSessionEvents.ReadKey(User)!.Value;

    [HttpGet("{id:long}/edit")]
    [RequiresPermission("topic.edit")]
    public async Task<IActionResult> Edit([FromRoute] long id, CancellationToken token)
    {
        try
        {
            var topic = await store.ReadEditAsync(Actor, id, token);
            return View(nameof(New), new TopicForm
            {
                Original = topic, Version = Convert.ToHexString(topic.Version), Title = topic.Title,
                Summary = topic.Summary, Requirements = topic.Requirements, Quota = topic.Quota.ToString(),
                MajorIds = topic.Selected
            });
        }
        catch (TopicException error)
        {
            return Failure(error);
        }
    }

    [HttpPost("{id:long}/edit")]
    [RequiresPermission("topic.edit")]
    public async Task<IActionResult> Edit([FromRoute] long id, [FromForm] TopicForm form, CancellationToken token)
    {
        if (ReadVersion(form.Version) is not { } version)
            return BadRequest("版本无效，请刷新课题。");
        try
        {
            if (form.ReadTopic(ModelState) is { } input)
            {
                try
                {
                    await store.EditAsync(Actor, id, version, input, token);
                    return BackToDetails(id);
                }
                catch (TopicException error) when (error.Failure == TopicFailure.InvalidMajors)
                {
                    ModelState.AddModelError(nameof(form.MajorIds), "所选专业不存在，请重新选择。");
                }
            }
            form.Original = await store.ReadEditAsync(Actor, id, token);
            Response.StatusCode = 400;
            return View(nameof(New), form);
        }
        catch (TopicException error)
        {
            return Failure(error);
        }
    }

    [HttpPost("{id:long}/withdraw")]
    [RequiresPermission("topic.withdraw")]
    public async Task<IActionResult> Withdraw([FromRoute] long id, [FromForm] string? version,
        [FromForm] string? reason, [FromForm] bool confirmed, CancellationToken token)
    {
        if (ReadVersion(version) is not { } rv)
            return BadRequest("版本无效，请刷新课题。");
        var value = reason?.ReplaceLineEndings("\n").Trim();
        try
        {
            if (!confirmed || value is not { Length: >= 1 and <= 500 })
            {
                var details = await store.DetailsAsync(Actor, id, token);
                if (details.LeadVersion is null) return Forbid();
                if (details.Topic.Approved != 0 || !rv.SequenceEqual(details.LeadVersion))
                    return Failure(new TopicException(TopicFailure.Changed));
                ViewData["Reason"] = reason;
                ModelState.AddModelError("Reason", value is not { Length: >= 1 and <= 500 }
                    ? "请输入 1–500 个字符的撤回原因。" : "请确认撤回课题。");
                Response.StatusCode = 400;
                return View("~/Views/Discovery/Details.cshtml", details);
            }
            await store.WithdrawAsync(Actor, id, rv, value, token);
            return BackToDetails(id);
        }
        catch (TopicException error)
        {
            return Failure(error);
        }
    }

    [HttpPost("{id:long}/close")]
    [RequiresPermission("topic.edit")]
    public async Task<IActionResult> Close([FromRoute] long id, [FromForm] string? version,
        [FromForm] bool confirmed, CancellationToken token)
    {
        if (ReadVersion(version) is not { } rv)
            return BadRequest("版本无效，请刷新课题。");
        if (!confirmed)
            return BadRequest("请确认提前停止本题报名。");
        try
        {
            await store.CloseAsync(Actor, id, rv, token);
            return BackToDetails(id);
        }
        catch (TopicException error) when (error.Failure == TopicFailure.Changed)
        {
            return Conflict("课题已撤回、已关闭或已变更，请刷新详情。");
        }
        catch (TopicException error)
        {
            return Failure(error);
        }
    }

    private static byte[]? ReadVersion(string? version)
    {
        var bytes = new byte[8];
        return version?.Length == 16 &&
            Convert.FromHexString(version.AsSpan(), bytes, out _, out _) == System.Buffers.OperationStatus.Done
            ? bytes : null;
    }

    private IActionResult BackToDetails(long id)
    {
        Response.Headers.Location = Url.Action(nameof(DiscoveryController.Details), "Discovery", new { id });
        return StatusCode(303);
    }

    [RequiresPermission("topic.publish")]
    [HttpGet("{id:long}/publication")]
    public async Task<IActionResult> Confirmation(long id, CancellationToken token)
    {
        try
        {
            return View(await store.ReadPublicationAsync(Actor, id, token));
        }
        catch (TopicException error)
        {
            return Failure(error);
        }
    }

    private IActionResult Failure(TopicException error) => error.Failure switch
    {
        TopicFailure.Forbidden => Forbid(),
        TopicFailure.Changed => Conflict("课题已变更、已撤回或已有录取，请刷新详情。"),
        TopicFailure.InvalidFields => BadRequest("请核对课题信息和名额。"),
        _ => StatusCode(StatusCodes.Status503ServiceUnavailable, "课题服务暂不可用，请先核对课题状态再重试。")
    };

    [RequiresPermission("topic.publish")]
    [HttpGet("new")]
    public Task<IActionResult> New(CancellationToken token) => FormAsync(new TopicForm(), token);

    private async Task<IActionResult> FormAsync(TopicForm form, CancellationToken token)
    {
        try
        {
            form.Options = await store.OptionsAsync(Actor, token);
            if (!ModelState.IsValid)
                Response.StatusCode = StatusCodes.Status400BadRequest;
            return View(nameof(New), form);
        }
        catch (TopicException error)
        {
            return Failure(error);
        }
    }

    [RequiresPermission("topic.publish")]
    [HttpPost]
    public async Task<IActionResult> Publish([FromForm] TopicForm form, CancellationToken token)
    {
        if (form.BatchId is null or <= 0)
            ModelState.AddModelError(nameof(form.BatchId), "请选择批次。");
        var topic = form.ReadTopic(ModelState);
        if (topic is null)
            return await FormAsync(form, token);

        try
        {
            var id = await store.PublishAsync(Actor, form.BatchId!.Value, topic, token);
            Response.Headers.Location = Url.Action(nameof(Confirmation), new { id });
            return StatusCode(StatusCodes.Status303SeeOther);
        }
        catch (TopicException error) when (error.Failure is TopicFailure.InvalidBatch or TopicFailure.InvalidMajors)
        {
            if (error.Failure == TopicFailure.InvalidBatch)
                ModelState.AddModelError(nameof(form.BatchId), "批次不存在，请重新选择。");
            else
                ModelState.AddModelError(nameof(form.MajorIds), "所选专业不存在，请重新选择。");
            return await FormAsync(form, token);
        }
        catch (TopicException error)
        {
            return Failure(error);
        }
    }
}
