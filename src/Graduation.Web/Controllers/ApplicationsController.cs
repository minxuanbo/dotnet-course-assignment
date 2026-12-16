using Graduation.Application.Applications;
using Graduation.Application.Authentication;
using Graduation.Web.Authentication;
using Microsoft.AspNetCore.Mvc;

namespace Graduation.Web.Controllers;

public sealed class ApplicationsController(IApplicationStore store, ApplicationPdfs pdfs) : Controller
{
    private SessionKey Actor => CookieSessionEvents.ReadKey(User)!.Value;

    [HttpGet("/me/result")]
    [RequiresPermission("result.mine")]
    public async Task<IActionResult> Result(CancellationToken token)
    {
        try
        {
            return View(await store.ResultAsync(Actor, token));
        }
        catch (RegistrationException error)
        {
            return error.Failure == ApplicationFailure.Forbidden
                ? Forbid() : StatusCode(503, "暂时无法查询毕设归属，请稍后刷新重试。");
        }
    }

    [HttpGet("/me/applications")]
    [RequiresPermission("application.mine")]
    public async Task<IActionResult> Index([FromQuery] ApplicationFilter filter, CancellationToken token)
    {
        if (!ModelState.IsValid || !filter.IsValid)
            return BadRequest("请检查报名筛选条件和分页。");
        try
        {
            return View(await store.MineAsync(Actor, filter, token));
        }
        catch (RegistrationException error)
        {
            return error.Failure == ApplicationFailure.Forbidden
                ? Forbid() : StatusCode(503, "报名服务暂不可用，请稍后刷新重试。");
        }
    }

    [HttpPost("/me/applications/{id:long}/statement")]
    [RequiresPermission("application.submit")]
    public Task<IActionResult> EditStatement([FromRoute] long id, [FromForm] byte[]? version,
        [FromForm] string? statement, CancellationToken token)
    {
        if (id <= 0 || version?.Length != 8 || !ModelState.IsValid)
            return Task.FromResult<IActionResult>(BadRequest("请刷新我的报名后再修改陈述。"));
        return SaveStatement(id, statement, version, token);
    }

    [HttpGet("/applications/{id:long}/pdf")]
    public async Task<IActionResult> Pdf([FromRoute] long id, CancellationToken token)
    {
        if (id <= 0) return BadRequest("请选择有效的报名记录。");
        try
        {
            var key = await store.PdfKeyAsync(Actor, id, token);
            if (key is null) return NotFound();
            return File(pdfs.Open(key.Value), "application/pdf", $"application-{id}.pdf");
        }
        catch (RegistrationException error)
        {
            return error.Failure == ApplicationFailure.Forbidden
                ? Forbid() : StatusCode(503, "附件服务暂不可用，请稍后刷新重试。");
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return NotFound();
        }
    }

    [HttpPost("/me/applications/{id:long}/withdraw")]
    [RequiresPermission("application.withdraw")]
    public async Task<IActionResult> Withdraw([FromRoute] long id, [FromForm] byte[]? version,
        [FromForm] bool confirmed, CancellationToken token)
    {
        if (!confirmed || id <= 0 || version?.Length != 8 || !ModelState.IsValid)
        {
            Response.StatusCode = 400;
            return View();
        }
        try
        {
            await store.WithdrawAsync(Actor, id, version, token);
            return BackToList("报名已撤回，不能再次报名该课题。", Request.QueryString);
        }
        catch (RegistrationException error)
        {
            if (error.Failure == ApplicationFailure.Forbidden) return Forbid();
            Response.StatusCode = error.Failure == ApplicationFailure.Changed ? 409 : 503;
            return View();
        }
    }

    private IActionResult BackToList(string message, QueryString query = default)
    {
        var canRead = HttpContext.Features.Get<AccountSession>()!.Permissions.Contains("application.mine");
        if (canRead) TempData["ApplicationMessage"] = message;
        Response.Headers.Location = canRead ? "/me/applications" + query : "/workspace";
        return StatusCode(303);
    }

    [HttpPost("/topics/{id:long}/applications")]
    [RequiresPermission("application.submit")]
    public Task<IActionResult> Submit([FromRoute] long id, [FromForm] string? statement, CancellationToken token)
        => SaveStatement(id, statement, null, token);

    private async Task<IActionResult> SaveStatement(long id, string? statement, byte[]? version, CancellationToken token)
    {
        var value = statement?.ReplaceLineEndings("\n").Trim();
        var files = Request.HasFormContentType ? (await Request.ReadFormAsync(token)).Files : null;
        var pdf = files is { Count: 1 } ? files[0] : null;
        if (pdf is { Length: 0, FileName: "" }) pdf = null;
        if (files?.Count > 1 || pdf != null && !await ApplicationPdfs.IsValidAsync(pdf, token))
        {
            ViewData["PdfError"] = "请重新选择一个不超过 5 MB 的 PDF 文件。";
            Response.StatusCode = 400;
        }
        else if (string.IsNullOrEmpty(value) || value.Length > 2000)
        {
            ViewData["Error"] = string.IsNullOrEmpty(value) ? "请填写个人陈述。" : "个人陈述不能超过 2000 字。";
            Response.StatusCode = 400;
        }
        else
        {
            try
            {
                async Task<Guid?> Commit(Guid? pdfKey)
                {
                    if (version is not null)
                        return await store.EditStatementAsync(Actor, id, version, value, pdfKey, token);
                    await store.SubmitAsync(Actor, id, value, pdfKey, token);
                    return null;
                }
                if (pdf is null) await Commit(null);
                else await pdfs.SaveAsync(pdf, key => Commit(key), token);
                return version is not null
                    ? BackToList("个人陈述已更新。", Request.QueryString)
                    : BackToList("报名已提交，等待审核。");
            }
            catch (RegistrationException error)
            {
                if (error.Failure == ApplicationFailure.Forbidden) return Forbid();
                Response.StatusCode = error.Failure switch
                {
                    ApplicationFailure.Invalid => 400,
                    ApplicationFailure.Unavailable => 503,
                    _ => 409
                };
                ViewData["Conflict"] = error.Failure switch
                {
                    ApplicationFailure.Invalid => "请填写不超过 2000 字的个人陈述。",
                    ApplicationFailure.Topic => "课题未发布或已撤回。",
                    ApplicationFailure.Closed => "当前未开放报名，请核对报名时间。",
                    ApplicationFailure.Changed => "报名状态或陈述已变化，请刷新我的报名后再试。",
                    ApplicationFailure.Admitted => "已有通过记录，不能再次报名。",
                    ApplicationFailure.Duplicate => "已报过该课题，不能重复报名。",
                    ApplicationFailure.Limit => "本批次待审志愿已达上限。",
                    ApplicationFailure.Full => "课题名额已满。",
                    ApplicationFailure.Unpublished => "结果尚未公布，暂不能再次报名。",
                    ApplicationFailure.TopicClosed => "本题已提前停止受理，不能提交新报名。",
                    _ => "暂时无法确认提交结果，请先刷新我的报名，再决定是否重试。"
                };
            }
        }
        ViewData["Statement"] = statement;
        ViewData["Version"] = version;
        return View("Submit", id);
    }
}
