using Graduation.Application.Authentication;
using Graduation.Application.Roles;
using Graduation.Web.Authentication;
using Graduation.Web.Roles;
using Microsoft.AspNetCore.Mvc;

namespace Graduation.Web.Controllers;

[Route("roles")]
public sealed class RolesController(IRoleStore store) : Controller
{
    private const string Manage = "role.manage";
    private const string Grant = "role.grant";
    private SessionKey Actor => CookieSessionEvents.ReadKey(User)!.Value;

    [HttpGet("")]
    public async Task<IActionResult> Index(string? q, int page = 1, int pageSize = 20, CancellationToken cancellationToken = default)
    {
        var permissions = HttpContext.Features.Get<AccountSession>()!.Permissions;
        var canManage = permissions.Contains(Manage);
        var canGrant = permissions.Contains(Grant);
        if (!canManage && !canGrant)
            return Forbid();

        var search = q?.Trim() ?? "";
        if (!ModelState.IsValid || search.Length > 64 || page < 1 || pageSize is not (10 or 20 or 50))
            return ShowError(400, "请输入不超过 64 个字符的搜索词，并选择有效的页码和每页条数。", "/roles", "返回角色列表");

        try
        {
            var roles = await store.ListAsync(Actor, search, page, pageSize, cancellationToken);
            return View(new RolesIndex(roles, search, pageSize, canManage, canGrant));
        }
        catch (RoleOperationException error)
        {
            return OperationError(error, "/roles");
        }
    }

    [HttpGet("new"), RequiresPermission(Manage)]
    public IActionResult New() => View("Editor", new RoleEditor(null, new RoleInput(), null));

    [HttpPost(""), RequiresPermission(Manage)]
    public Task<IActionResult> Create([FromForm] RoleInput input, CancellationToken cancellationToken) =>
        SaveRoleAsync(null, input, cancellationToken);

    [HttpGet("{id:long}/edit"), RequiresPermission(Manage)]
    public async Task<IActionResult> Edit([FromRoute] long id, CancellationToken cancellationToken)
    {
        try
        {
            var detail = await store.ReadAsync(Actor, id, includePermissions: false, cancellationToken);
            var input = new RoleInput
            {
                Name = detail.Role.Name,
                Enabled = detail.Role.Enabled,
                Version = Convert.ToHexString(detail.Version)
            };
            return View("Editor", new RoleEditor(id, input, detail.AssignedAccounts));
        }
        catch (RoleOperationException error)
        {
            return OperationError(error, "/roles");
        }
    }

    [HttpPost("{id:long}/edit"), RequiresPermission(Manage)]
    public Task<IActionResult> Edit([FromRoute] long id, [FromForm] RoleInput input, CancellationToken cancellationToken) =>
        SaveRoleAsync(id, input, cancellationToken);

    [HttpGet("{id:long}/permissions"), RequiresPermission(Grant)]
    public async Task<IActionResult> Permissions([FromRoute] long id, CancellationToken cancellationToken)
    {
        try
        {
            return View(await store.ReadAsync(Actor, id, includePermissions: true, cancellationToken));
        }
        catch (RoleOperationException error)
        {
            return OperationError(error, "/roles");
        }
    }

    [HttpPost("{id:long}/permissions"), RequiresPermission(Grant)]
    public async Task<IActionResult> SavePermissions([FromRoute] long id, [FromForm] string? version,
        [FromForm] string[] permissions, CancellationToken cancellationToken)
    {
        var returnUrl = $"/roles/{id}/permissions";
        var parsedVersion = ParseVersion(version);
        if (!ModelState.IsValid || parsedVersion is null)
            return ShowError(400, "角色版本无效，请刷新后重新选择权限。", returnUrl);

        try
        {
            await store.SavePermissionsAsync(Actor, id, parsedVersion, permissions, cancellationToken);
            return SeeOther(returnUrl);
        }
        catch (RoleOperationException error)
        {
            return OperationError(error, returnUrl);
        }
    }

    private async Task<IActionResult> SaveRoleAsync(long? id, RoleInput input, CancellationToken cancellationToken)
    {
        var name = input.Name?.Trim() ?? "";
        var version = ParseVersion(input.Version);
        var editing = id is not null;
        var returnUrl = editing ? $"/roles/{id}/edit" : "/roles/new";
        if (name.Length is < 1 or > 64)
            ModelState.AddModelError(nameof(input.Name), "请输入 1 至 64 个字符的角色名称。");
        if (editing && version is null)
            return ShowError(400, "角色版本无效，请刷新后重新提交。", returnUrl);
        if (editing && input.Enabled is null)
            ModelState.AddModelError(nameof(input.Enabled), "请选择角色状态。");

        if (!ModelState.IsValid)
            return EditorError(400, id, input);

        try
        {
            await store.SaveAsync(Actor, name, id, input.Enabled, version, cancellationToken);
            return SeeOther("/roles");
        }
        catch (RoleOperationException error) when (error.Failure == RoleFailure.Duplicate)
        {
            ModelState.AddModelError(nameof(input.Name), "角色名称已存在。");
            return EditorError(409, id, input);
        }
        catch (RoleOperationException error)
        {
            return OperationError(error, returnUrl);
        }
    }

    private IActionResult EditorError(int status, long? id, RoleInput input)
    {
        Response.StatusCode = status;
        return View("Editor", new RoleEditor(id, input, null));
    }

    private IActionResult OperationError(RoleOperationException error, string returnUrl) => error.Failure switch
    {
        RoleFailure.Forbidden => Forbid(),
        RoleFailure.Missing => ShowError(404, "找不到该角色。", "/roles", "返回角色列表"),
        RoleFailure.Stale => ShowError(409, "角色已被其他操作修改，请刷新后重新提交。", returnUrl),
        RoleFailure.LastGrantAccess => ShowError(409, "此操作会移除最后一个可用的角色授权入口。", returnUrl),
        RoleFailure.Invalid => ShowError(400, "提交含无效字段或不存在的权限点，请刷新后再试。", returnUrl),
        _ => ShowError(503, "暂时无法确认操作结果，请刷新页面查看当前状态。", returnUrl)
    };

    private ViewResult ShowError(int status, string message, string returnUrl, string linkText = "刷新页面")
    {
        Response.StatusCode = status;
        return View("Error", new RoleError(message, returnUrl, linkText));
    }

    private IActionResult SeeOther(string location)
    {
        Response.Headers.Location = location;
        return StatusCode(StatusCodes.Status303SeeOther);
    }

    private static byte[]? ParseVersion(string? version)
    {
        var bytes = new byte[8];
        return version?.Length == 16 &&
            Convert.FromHexString(version.AsSpan(), bytes, out _, out _) == System.Buffers.OperationStatus.Done
            ? bytes : null;
    }
}
