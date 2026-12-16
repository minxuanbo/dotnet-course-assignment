using Graduation.Application.Applications;
using Graduation.Application.Authentication;
using Graduation.Web.Authentication;
using Microsoft.AspNetCore.Mvc;

namespace Graduation.Web.Controllers;

[Route("admissions")]
public sealed class AdmissionsController(IApplicationStore store) : Controller
{
    private SessionKey Actor => CookieSessionEvents.ReadKey(User)!.Value;

    [HttpGet("")]
    [RequiresPermission("admission.correct")]
    public async Task<IActionResult> Index([FromQuery] AdmissionCorrectionFilter filter, CancellationToken token)
    {
        if (!ModelState.IsValid || !filter.IsValid)
            return BadRequest("请检查录取更正筛选条件、页码和每页条数。");
        try
        {
            return View(await store.AdmissionCorrectionsAsync(Actor, filter, token));
        }
        catch (RegistrationException error)
        {
            return Failure(error.Failure);
        }
    }

    [HttpPost("{id:long}/correct")]
    [RequiresPermission("admission.correct")]
    public async Task<IActionResult> Correct([FromRoute] long id, [FromForm] string? version,
        [FromForm] bool confirmed, [FromForm] string? reason, [FromQuery] AdmissionCorrectionFilter filter,
        CancellationToken token)
    {
        var value = reason?.ReplaceLineEndings("\n").Trim();
        var rv = new byte[8];
        if (!ModelState.IsValid || !filter.IsValid || id <= 0 || !confirmed || string.IsNullOrEmpty(value)
            || value.Length > 500 || version?.Length != 16
            || Convert.FromHexString(version.AsSpan(), rv, out _, out _) != System.Buffers.OperationStatus.Done)
            return BadRequest("请填写 1 至 500 字的更正理由，并确认已核对当前有效录取。");
        try
        {
            await store.CorrectAdmissionAsync(Actor, id, rv, confirmed, value, token);
            TempData["AdmissionCorrectionMessage"] = "录取已更正，释放 1 个名额；原通过记录保留，该生仍不能再次报名。";
            Response.Headers.Location = Url.Action(nameof(Index),
                new { status = filter.Status, q = filter.Q, page = filter.Page, pageSize = filter.PageSize });
            return StatusCode(303);
        }
        catch (RegistrationException error)
        {
            return Failure(error.Failure);
        }
    }

    private IActionResult Failure(ApplicationFailure failure)
    {
        if (failure == ApplicationFailure.Forbidden) return Forbid();
        Response.StatusCode = failure switch
        {
            ApplicationFailure.Invalid => 400,
            ApplicationFailure.Unavailable => 503,
            _ => 409
        };
        return View("Error", failure);
    }
}
