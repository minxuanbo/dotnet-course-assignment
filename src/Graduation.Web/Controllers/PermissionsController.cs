using Graduation.Application.Authentication;
using Graduation.Application.Roles;
using Graduation.Web.Authentication;
using Graduation.Web.Roles;
using Microsoft.AspNetCore.Mvc;

namespace Graduation.Web.Controllers;

[Route("permissions"), RequiresPermission("permission.manage")]
public sealed class PermissionsController(IPermissionCatalog catalog) : Controller
{
    private SessionKey Actor => CookieSessionEvents.ReadKey(User)!.Value;

    [HttpGet("")]
    public async Task<IActionResult> Index(string? q, int page = 1, int pageSize = 20, CancellationToken cancellationToken = default)
    {
        var search = q?.Trim() ?? "";
        if (!ModelState.IsValid || search.Length > 80 || page < 1 || pageSize is not (10 or 20 or 50))
            return BadRequest("请检查搜索词、页码和每页条数。");

        try
        {
            var entries = await catalog.ListAsync(Actor, cancellationToken);
            var matches = entries.Where(p => p.Code.Contains(search, StringComparison.OrdinalIgnoreCase)
                || p.Label.Contains(search, StringComparison.OrdinalIgnoreCase)).ToArray();
            page = Math.Min(page, 1 + (matches.Length - 1) / pageSize);
            return View(new PermissionIndex(matches.Skip((page - 1) * pageSize).Take(pageSize).ToArray(),
                matches.Length, search, page, pageSize));
        }
        catch (RoleOperationException error) { return ReadError(error); }
    }

    [HttpGet("new")]
    public IActionResult New() => View("Editor", new PermissionInput { Enabled = true });

    [HttpGet("{code}/edit")]
    public async Task<IActionResult> Edit([FromRoute] string code, CancellationToken cancellationToken)
    {
        try
        {
            var entries = await catalog.ListAsync(Actor, cancellationToken);
            var item = entries.SingleOrDefault(p => p.Code == code);
            if (item is null) return NotFound("找不到该权限点。");
            return View("Editor", new PermissionInput
            {
                Code = code, Label = item.Label, Enabled = item.Enabled,
                Version = Convert.ToHexString(item.Version), RoleCount = item.RoleCount
            });
        }
        catch (RoleOperationException error) { return ReadError(error); }
    }

    private IActionResult ReadError(RoleOperationException error) =>
        error.Failure == RoleFailure.Forbidden ? Forbid() : StatusCode(503, "暂时无法读取权限点，请刷新重试。");

    [HttpPost("")]
    [HttpPost("{code}/edit")]
    public async Task<IActionResult> Save([FromRoute] string? code, [FromForm] PermissionInput input, CancellationToken cancellationToken)
    {
        byte[]? version = null;
        if (code is not null)
        {
            if (code != input.Code || input.Version?.Length != 16 || !input.Version.All(Uri.IsHexDigit))
                return BadRequest("权限码或版本无效，请刷新后重新提交。");
            version = Convert.FromHexString(input.Version);
        }

        if (!ModelState.IsValid)
            return EditorError(400, input);
        try
        {
            await catalog.SaveAsync(Actor, input.Code!, input.Label!.Trim(), input.Enabled!.Value, version, cancellationToken);
            Response.Headers.Location = "/permissions?q=" + input.Code;
            return StatusCode(303);
        }
        catch (RoleOperationException error)
        {
            if (error.Failure == RoleFailure.Forbidden) return Forbid();
            var (status, message) = error.Failure switch
            {
                RoleFailure.Duplicate => (409, "权限码已存在。"),
                RoleFailure.Stale => (409, "权限点已修改，请刷新后重试。"),
                RoleFailure.LastGrantAccess => (409, "必须保留可用的角色授权和权限点维护入口。"),
                RoleFailure.Invalid => (400, "请检查权限码、说明和状态。"),
                _ => (503, "暂时无法确认保存结果，请刷新后核对。")
            };
            ModelState.AddModelError(error.Failure == RoleFailure.Duplicate ? nameof(input.Code) : "", message);
            return EditorError(status, input);
        }
    }

    private IActionResult EditorError(int status, PermissionInput input)
    {
        Response.StatusCode = status;
        return View("Editor", input);
    }
}
