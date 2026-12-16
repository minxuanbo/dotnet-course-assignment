using Graduation.Application.Authentication;
using Graduation.Application.Favorites;
using Graduation.Web.Authentication;
using Microsoft.AspNetCore.Mvc;

namespace Graduation.Web.Controllers;

[RequiresPermission("favorite.manage")]
public sealed class FavoritesController(IFavoriteStore store) : Controller
{
    private SessionKey Actor => CookieSessionEvents.ReadKey(User)!.Value;

    [HttpGet("/me/favorites")]
    public async Task<IActionResult> Index([FromQuery] FavoriteFilter filter, CancellationToken token)
    {
        if (!ModelState.IsValid || !filter.IsValid)
            return BadRequest("请检查收藏筛选条件和分页。");
        try
        {
            return View(await store.MineAsync(Actor, filter, token));
        }
        catch (FavoriteException error)
        {
            return Failure(error);
        }
    }

    [HttpPost("/topics/{id:long}/favorite")]
    public Task<IActionResult> Add([FromRoute] long id, [FromForm] string? returnTo, CancellationToken token)
        => ChangeAsync(id, returnTo, true, token);

    [HttpPost("/topics/{id:long}/unfavorite")]
    public Task<IActionResult> Remove([FromRoute] long id, [FromForm] string? returnTo, CancellationToken token)
        => ChangeAsync(id, returnTo, false, token);

    private async Task<IActionResult> ChangeAsync(long id, string? returnTo, bool favorite, CancellationToken token)
    {
        if (id <= 0)
            return BadRequest("请选择有效的课题。");
        try
        {
            if (favorite)
                await store.AddAsync(Actor, id, token);
            else
                await store.RemoveAsync(Actor, id, token);
            TempData["FavoriteMessage"] = favorite ? "已收藏课题。" : "已取消收藏。";
            Response.Headers.Location = returnTo == "favorites"
                ? "/me/favorites"
                : $"/topics/{id}{Request.QueryString}";
            return StatusCode(StatusCodes.Status303SeeOther);
        }
        catch (FavoriteException error)
        {
            return Failure(error);
        }
    }

    private IActionResult Failure(FavoriteException error) => error.Failure switch
    {
        FavoriteFailure.Forbidden => Forbid(),
        FavoriteFailure.Invalid => BadRequest("请检查收藏筛选条件和分页。"),
        FavoriteFailure.TopicUnavailable => StatusCode(StatusCodes.Status409Conflict, "课题不存在或已撤回。"),
        _ => StatusCode(StatusCodes.Status503ServiceUnavailable, "收藏服务暂不可用，请稍后刷新重试。")
    };
}
