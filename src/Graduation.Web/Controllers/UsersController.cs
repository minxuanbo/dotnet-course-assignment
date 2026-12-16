using System.Security.Cryptography;
using Graduation.Application.Authentication;
using Graduation.Web.Models;
using Graduation.Application.Users;
using Graduation.Web.Authentication;
using Microsoft.AspNetCore.Mvc;

namespace Graduation.Web.Controllers;

[Route("users")]
public sealed class UsersController(IUserStore store) : Controller
{
    private SessionKey Actor => CookieSessionEvents.ReadKey(User)!.Value;

    [HttpGet(""), RequiresPermission("user.read")]
    public async Task<IActionResult> Index(string? q, bool? enabled, int page = 1, int pageSize = 20, CancellationToken ct = default)
    {
        var search = q?.Trim() ?? "";
        if (!ModelState.IsValid || search.Length > 80 || page < 1 || pageSize is not (10 or 20 or 50))
            return Error(400, "请输入不超过 80 个字符的搜索词，检查状态、页码和每页条数。");
        try
        {
            return View(await store.ListAsync(Actor, search, enabled, page, pageSize, ct));
        }
        catch (UserOperationException ex) { return Failure(ex); }
    }

    [HttpGet("{id:long}/roles"), RequiresPermission("user.grant")]
    public async Task<IActionResult> Roles([FromRoute] long id, CancellationToken ct)
    {
        try { return View(await store.RolesAsync(Actor, id, ct)); }
        catch (UserOperationException ex) { return Failure(ex); }
    }

    [HttpPost("{id:long}/roles"), RequiresPermission("user.grant")]
    public async Task<IActionResult> SaveRoles([FromRoute] long id, [FromForm] string? version,
        [FromForm] long[] roleIds, [FromQuery] string? returnUrl, CancellationToken ct)
    {
        if (!ModelState.IsValid || ParseVersion(version) is not { } bytes)
            return Error(400, "请刷新授权页，核对角色后重新提交。");
        try
        {
            await store.SaveRolesAsync(Actor, id, bytes, roleIds, ct);
            Response.Headers.Location = Url.Action(nameof(Roles), new { id, returnUrl });
            return StatusCode(StatusCodes.Status303SeeOther);
        }
        catch (UserOperationException ex) { return Failure(ex); }
    }

    [HttpGet("new"), RequiresPermission("user.create")]
    public Task<IActionResult> New(CancellationToken ct) => Editor(new UserForm(), ct);

    [HttpPost(""), RequiresPermission("user.create")]
    public async Task<IActionResult> Create([FromForm] UserForm form, CancellationToken ct)
    {
        if (form.RoleId.HasValue && !HttpContext.Features.Get<AccountSession>()!.Permissions.Contains("user.grant"))
            return Forbid();
        if (!ModelState.IsValid)
            return await Editor(form, ct, 400);

        var user = new NewUser(form.Login!.Trim(), form.DisplayName!.Trim(), form.StudentNo?.Trim(),
            form.MajorId, form.EmployeeNo?.Trim(), form.RoleId);
        var password = TemporaryPassword();
        try
        {
            await store.CreateAsync(Actor, user, AccountPasswords.Hash(new(0, user.Login), password), ct);
            return View("Issued", password);
        }
        catch (UserOperationException ex)
        {
            var error = ex.Failure switch
            {
                UserFailure.Login => (nameof(form.Login), "登录名已存在。"),
                UserFailure.Student => (nameof(form.StudentNo), "学号已存在。"),
                UserFailure.Employee => (nameof(form.EmployeeNo), "工号已存在。"),
                UserFailure.Role => (nameof(form.RoleId), "角色已不可用，请重新选择。"),
                UserFailure.Invalid => (nameof(form.MajorId), "请选择有效的专业。"),
                _ => default
            };
            if (error.Item1 is null) return Failure(ex);
            ModelState.AddModelError(error.Item1, error.Item2);
            return await Editor(form, ct, ex.Failure == UserFailure.Invalid ? 400 : 409);
        }
    }

    private async Task<IActionResult> Editor(UserForm form, CancellationToken ct, int status = 200)
    {
        try
        {
            form.Options = await store.OptionsAsync(Actor, ct);
            Response.StatusCode = status;
            return View("New", form);
        }
        catch (UserOperationException ex) { return Failure(ex); }
    }

    private static string TemporaryPassword() => Convert.ToHexString(RandomNumberGenerator.GetBytes(12));

    [HttpPost("{id:long}/disable"), RequiresPermission("user.disable")]
    public Task<IActionResult> Disable([FromRoute] long id, [FromForm] string? version, [FromForm] bool confirmed,
        CancellationToken ct, [FromQuery] string? q, [FromQuery] bool? enabled,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20) =>
        Change(id, version, "disable", confirmed, ct, q, enabled, page, pageSize);

    [HttpPost("{id:long}/enable"), RequiresPermission("user.enable")]
    public Task<IActionResult> Enable([FromRoute] long id, [FromForm] string? version, CancellationToken ct,
        [FromQuery] string? q, [FromQuery] bool? enabled, [FromQuery] int page = 1, [FromQuery] int pageSize = 20) =>
        Change(id, version, "enable", true, ct, q, enabled, page, pageSize);

    [HttpPost("{id:long}/reset"), RequiresPermission("user.reset")]
    public Task<IActionResult> Reset([FromRoute] long id, [FromForm] string? version, [FromForm] bool confirmed, CancellationToken ct) =>
        Change(id, version, "reset", confirmed, ct, null, null, 1, 20);

    private static byte[]? ParseVersion(string? version) => RowVersion.ParseHex(version);

    private async Task<IActionResult> Change(long id, string? version, string action, bool confirmed, CancellationToken ct,
        string? q, bool? enabled, int page, int pageSize)
    {
        var search = q?.Trim() ?? "";
        if (search.Length > 80 || page < 1 || pageSize is not (10 or 20 or 50))
            return Error(400, "请输入不超过 80 个字符的搜索词，检查状态、页码和每页条数。");
        if (!confirmed || !ModelState.IsValid || ParseVersion(version) is not { } bytes)
            return Error(400, "请刷新列表，核对目标账号并确认操作。");
        try
        {
            var password = action == "reset" ? TemporaryPassword() : null;
            var hash = password == null ? null : AccountPasswords.Hash(new(id, ""), password);
            await store.ChangeAsync(Actor, id, bytes, action, hash, ct);
            if (password != null)
                return View("Issued", password);
            Response.Headers.Location = Url.Action(nameof(Index), new
            {
                q = search.Length == 0 ? null : search,
                enabled,
                page = page > 1 ? page : (int?)null,
                pageSize = pageSize == 20 ? (int?)null : pageSize
            });
            return StatusCode(StatusCodes.Status303SeeOther);
        }
        catch (UserOperationException ex) { return Failure(ex); }
    }

    private IActionResult Failure(UserOperationException ex) => ex.Failure switch
    {
        UserFailure.Forbidden => Forbid(),
        UserFailure.Role => Error(409, "请先为该用户分配含本人改密权限的有效角色。"),
        UserFailure.LastGrant => Error(409, "不能移除最后一个可维护角色授权的账号。"),
        UserFailure.Stale => Error(409, "账号状态已变化，请刷新后重新确认。"),
        UserFailure.Invalid => Error(400, "提交内容无效，请检查后重试。"),
        _ => Error(503, "暂时无法确认操作结果，请刷新列表核对账号状态。")
    };

    private ViewResult Error(int status, string message)
    {
        Response.StatusCode = status;
        return View("Error", message);
    }
}
