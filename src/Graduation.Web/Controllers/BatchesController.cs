using Graduation.Application.Authentication;
using Graduation.Application.Batches;
using Graduation.Web.Authentication;
using Graduation.Web.Models;
using Microsoft.AspNetCore.Mvc;

namespace Graduation.Web.Controllers;

[Route("batches")]
[RequiresPermission("batch.manage")]
public sealed class BatchesController(IBatchStore store, BatchRules rules) : Controller
{
    private SessionKey Actor => CookieSessionEvents.ReadKey(User)!.Value;

    [HttpGet]
    public async Task<IActionResult> Index(short? year, int page = 1, int pageSize = 20)
    {
        if (!ModelState.IsValid || year is < 1 or > 9998 || page < 1 || pageSize is not (10 or 20 or 50))
            return BadRequest("请检查学年和分页条件。");

        try
        {
            var batches = await store.ReadAsync(Actor, null, year, (long)(page - 1) * pageSize,
                pageSize, HttpContext.RequestAborted);
            return View(new BatchList(batches, year, page, pageSize));
        }
        catch (BatchException error)
        {
            return Failure(error);
        }
    }

    [HttpGet("new")]
    public IActionResult New() => View("Form", new BatchForm());

    [HttpGet("{id:long}/edit")]
    public async Task<IActionResult> Edit(long id)
    {
        try
        {
            var result = await store.ReadAsync(Actor, id, null, 0, 1, HttpContext.RequestAborted);
            if (result.Batches.Count == 0)
                return NotFound();
            var batch = result.Batches[0];
            if (rules.RequireSequentialWindows && batch.Settings.ReviewStart < batch.Settings.RegEnd)
                ModelState.AddModelError(nameof(BatchForm.ReviewStart), "当前审核开始时间早于报名结束，请核对并调整。");
            return View("Form", BatchForm.From(batch));
        }
        catch (BatchException error)
        {
            return Failure(error);
        }
    }

    [HttpPost]
    public Task<IActionResult> Create(BatchForm form) => SaveAsync(null, form);

    [HttpPost("{id:long}/edit")]
    public Task<IActionResult> Update(long id, BatchForm form) => SaveAsync(id, form);

    [HttpPost("{id:long}/open")]
    public Task<IActionResult> Open(long id, string? version) => SetRegistrationAsync(id, version, true);

    [HttpPost("{id:long}/close")]
    public Task<IActionResult> Close(long id, string? version) => SetRegistrationAsync(id, version, false);

    [HttpPost("{id:long}/delete")]
    public async Task<IActionResult> Delete(long id, [FromForm] string? version, [FromForm] bool confirmed)
    {
        var rv = ReadVersion(version);
        if (!confirmed || rv is null)
            return BadRequest("请刷新批次列表并确认删除。");

        try
        {
            await store.DeleteAsync(Actor, id, rv, HttpContext.RequestAborted);
            return Saved("已删除批次。");
        }
        catch (BatchException error)
        {
            return Failure(error);
        }
    }

    private async Task<IActionResult> SaveAsync(long? id, BatchForm form)
    {
        form.Id = id;
        var version = ReadVersion(form.Version);
        if (id.HasValue && version is null)
            ModelState.AddModelError(string.Empty, "缺少有效版本，请重新打开批次。");

        var settings = form.ReadSettings(ModelState, rules.RequireSequentialWindows);
        if (settings is null)
            return FormError(form, StatusCodes.Status400BadRequest);

        try
        {
            var affected = await store.SaveAsync(Actor, id, version, settings, HttpContext.RequestAborted);
            if (affected > 0)
            {
                ModelState.AddModelError(nameof(form.WishLimit), $"有 {affected} 名学生的待审份数超过新上限，请调整志愿数。");
                return FormError(form, StatusCodes.Status409Conflict);
            }
            return Saved("已保存批次。");
        }
        catch (BatchException error) when (error.Failure == BatchFailure.DuplicateYear)
        {
            ModelState.AddModelError(nameof(form.SchoolYear), "该学年已有批次。");
            return FormError(form, StatusCodes.Status409Conflict);
        }
        catch (BatchException error) when (error.Failure == BatchFailure.Stale)
        {
            ModelState.AddModelError(string.Empty, "批次已被修改，请重新打开并核对当前设置。");
            return FormError(form, StatusCodes.Status409Conflict);
        }
        catch (BatchException error)
        {
            return Failure(error);
        }
    }

    private async Task<IActionResult> SetRegistrationAsync(long id, string? value, bool open)
    {
        var version = ReadVersion(value);
        if (version is null)
            return BadRequest("缺少有效版本，请刷新批次列表。");

        try
        {
            await store.SetRegistrationAsync(Actor, id, version, open, HttpContext.RequestAborted);
            return Saved(open ? "已打开报名开关。" : "已关闭报名开关。");
        }
        catch (BatchException error)
        {
            return Failure(error);
        }
    }

    private IActionResult Saved(string message)
    {
        TempData["BatchMessage"] = message;
        Response.Headers.Location = Url.Action(nameof(Index));
        return StatusCode(StatusCodes.Status303SeeOther);
    }

    private IActionResult FormError(BatchForm form, int status)
    {
        Response.StatusCode = status;
        return View("Form", form);
    }

    private IActionResult Failure(BatchException error) => error.Failure switch
    {
        BatchFailure.Forbidden => Forbid(),
        BatchFailure.Missing => NotFound(),
        BatchFailure.Invalid => BadRequest("批次设置无效，请核对后重试。"),
        BatchFailure.ReviewOrder => BadRequest("审核开始不得早于报名结束，请先编辑批次并调整时间。"),
        BatchFailure.Stale => StatusCode(StatusCodes.Status409Conflict, "批次已被修改，请刷新批次列表。"),
        BatchFailure.NotClosed => Conflict("批次必须关闭报名后才能删除。"),
        BatchFailure.InUse => Conflict("批次已有课题或报名记录，不能删除。"),
        _ => StatusCode(StatusCodes.Status503ServiceUnavailable, "批次服务暂不可用，请刷新批次列表后重试。")
    };

    private static byte[]? ReadVersion(string? value)
    {
        if (value?.Length != 16)
            return null;

        try { return Convert.FromHexString(value); }
        catch (FormatException) { return null; }
    }
}
