
using Graduation.Application.Applications;
using Graduation.Application.Authentication;
using Graduation.Application.Batches;
using Graduation.Application.Favorites;
using Graduation.Application.Topics;
using Graduation.Application.Users;
using Graduation.Web.Authentication;
using Graduation.Web.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;

namespace Graduation.Web.Controllers;

public sealed class WorkspaceController(ILogger<WorkspaceController> logger) : Controller
{
    [HttpGet("/workspace")]
    public async Task<IActionResult> Index(
        [FromServices] ITopicStore topics, [FromServices] IApplicationStore applications,
        [FromServices] IFavoriteStore favorites, [FromServices] IBatchStore batches,
        [FromServices] IUserStore users, CancellationToken token)
    {
        var actor = CookieSessionEvents.ReadKey(User)!.Value;
        var grants = HttpContext.Features.Get<AccountSession>()!.Permissions;
        var overview = new WorkspaceOverview();

        // Use the same scoped lists as the destination pages. One unavailable panel
        // must not prevent the user from reaching the rest of the workspace.
        async Task<T?> Read<T>(string title, string url, string icon, Func<Task<T>> load, Func<T, int> total)
            where T : class
        {
            T? result = null;
            try { result = await load(); }
            catch (Exception ex) when (ex is TopicException or RegistrationException or FavoriteException
                                            or BatchException or UserOperationException)
            {
                logger.LogWarning("Workspace list unavailable: {Path} ({Failure})", url, ex.GetType().Name);
            }
            overview.Links.Add(new(title, url, icon, result is null ? null : total(result)));
            return result;
        }

        if (grants.Contains("topic.catalog") || grants.Contains("topic.participating"))
            overview.Catalog = await Read("课题目录", "/topics", "book",
                () => topics.BrowseAsync(actor, new(PageSize: 10), token), x => x.Total);
        if (grants.Contains("application.mine"))
        {
            var mine = await Read("我的报名", "/me/applications", "file",
                () => applications.MineAsync(actor, new(PageSize: 10), token), x => x.Total);
            overview.Allowance = mine?.Batches.Where(b => b.Open).MaxBy(b => b.Year);
        }
        if (grants.Contains("favorite.manage"))
            await Read("我的收藏", "/me/favorites", "star",
                () => favorites.MineAsync(actor, new(PageSize: 10), token), x => x.Total);
        if (grants.Contains("invite.respond"))
            overview.Inbox = await Read("收到的邀请", "/me/invitations", "mail",
                () => topics.InboxAsync(actor, new(PageSize: 10), token), x => x.Total);
        if (grants.Contains("result.advisees"))
            await Read("我指导的学生", "/me/advisees", "people",
                () => applications.AdviseesAsync(actor, new(PageSize: 10), token), x => x.Total);
        if (grants.Contains("batch.manage"))
        {
            var page = await Read("批次管理", "/batches", "calendar",
                () => batches.ReadAsync(actor, null, null, 0, 10, token), x => x.Total);
            overview.Batch = page?.Batches.FirstOrDefault(b => b.RegistrationState == BatchWindowState.Active)
                ?? page?.Batches.FirstOrDefault();
        }
        if (grants.Contains("user.read"))
            await Read("用户管理", "/users", "people",
                () => users.ListAsync(actor, "", null, 1, 10, token), x => x.Total);
        return View(overview);
    }

    [HttpPost("/logout")]
    [AllowDuringPasswordChange]
    public async Task<IActionResult> Logout([FromServices] IAccountAuthStore store, CancellationToken cancellationToken)
    {
        var key = CookieSessionEvents.ReadKey(User);
        if (key is null)
            return Unauthorized();

        await store.RevokeSessionsAsync(key.Value, cancellationToken);
        await HttpContext.SignOutAsync();
        Response.Headers.Location = "/login";
        return StatusCode(StatusCodes.Status303SeeOther);
    }
}
