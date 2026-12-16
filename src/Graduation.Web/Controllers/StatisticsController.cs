using Graduation.Application.Statistics;
using Graduation.Web.Authentication;
using Microsoft.AspNetCore.Mvc;

namespace Graduation.Web.Controllers;

[Route("statistics")]
[RequiresPermission("statistics.read")]
public sealed class StatisticsController(IStatisticsStore store) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(short? year, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid || year is < 1 or > 9998)
            return BadRequest("请选择有效学年。");

        try
        {
            return View(await store.ReadAsync(CookieSessionEvents.ReadKey(User)!.Value, year, cancellationToken));
        }
        catch (StatisticsException error)
        {
            return error.Failure switch
            {
                StatisticsFailure.Forbidden => Forbid(),
                StatisticsFailure.Missing => NotFound("找不到该学年批次。"),
                StatisticsFailure.Invalid => BadRequest("请选择有效学年。"),
                _ => StatusCode(StatusCodes.Status503ServiceUnavailable, "统计服务暂不可用，请稍后刷新重试。")
            };
        }
    }

    [HttpGet("export")]
    public async Task<IActionResult> Export(short? year, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid || year is null or < 1 or > 9998)
            return BadRequest("请选择有效学年。");

        try
        {
            var page = await store.ReadAsync(CookieSessionEvents.ReadKey(User)!.Value, year, cancellationToken);
            var result = page.Result ?? throw new StatisticsException(StatisticsFailure.Missing);
            return File(RosterWorkbook.Create(result.Unmatched),
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                $"unmatched-roster-{year}.xlsx");
        }
        catch (StatisticsException error)
        {
            return error.Failure switch
            {
                StatisticsFailure.Forbidden => Forbid(),
                StatisticsFailure.Missing => NotFound("找不到该学年批次。"),
                StatisticsFailure.Invalid => BadRequest("请选择有效学年。"),
                _ => StatusCode(StatusCodes.Status503ServiceUnavailable, "统计服务暂不可用，请稍后刷新重试。")
            };
        }
    }
}
