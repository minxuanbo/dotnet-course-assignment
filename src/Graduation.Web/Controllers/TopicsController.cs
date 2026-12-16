using Graduation.Application.Authentication;
using Graduation.Application.Topics;
using Graduation.Web.Authentication;
using Graduation.Web.Models;
using Microsoft.AspNetCore.Mvc;

namespace Graduation.Web.Controllers;

[Route("topics")]
[RequiresPermission("topic.publish")]
public sealed class TopicsController(ITopicStore store) : Controller
{
    private SessionKey Actor => CookieSessionEvents.ReadKey(User)!.Value;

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
        TopicFailure.InvalidFields => BadRequest("请核对课题信息和名额。"),
        _ => StatusCode(StatusCodes.Status503ServiceUnavailable, "课题服务暂不可用，请先核对发布结果再重试。")
    };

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

    [HttpPost]
    public async Task<IActionResult> Publish([FromForm] TopicForm form, CancellationToken token)
    {
        var topic = form.ReadTopic(ModelState);
        if (topic is null)
            return await FormAsync(form, token);

        try
        {
            var id = await store.PublishAsync(Actor, topic, token);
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
