using Graduation.Application.Topics;
using Graduation.Web.Authentication;
using Microsoft.AspNetCore.Mvc;

namespace Graduation.Web.Controllers;

[Route("topics")]
public sealed class DiscoveryController(ITopicStore store) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index([FromQuery] TopicFilter filter, CancellationToken token)
    {
        if (!ModelState.IsValid || filter.Year is < 1 or > 9998 || filter.MajorId <= 0 || filter.TeacherId <= 0
            || filter.Q?.Length > 2000 || filter.Status?.Length > 8 || filter.Page < 1 || filter.PageSize is not (10 or 20 or 50))
            return BadRequest("请检查课题筛选条件和分页。");

        try
        {
            return View(await store.BrowseAsync(CookieSessionEvents.ReadKey(User)!.Value, filter, token));
        }
        catch (TopicException error)
        {
            return Failure(error);
        }
    }

    [HttpGet("{id:long}")]
    public async Task<IActionResult> Details(long id, CancellationToken token)
    {
        try
        {
            return View(await store.DetailsAsync(CookieSessionEvents.ReadKey(User)!.Value, id, token));
        }
        catch (TopicException error)
        {
            return Failure(error);
        }
    }

    private IActionResult Failure(TopicException error) => error.Failure == TopicFailure.Forbidden
        ? Forbid() : StatusCode(StatusCodes.Status503ServiceUnavailable, "课题服务暂不可用，请稍后刷新重试。");
}
