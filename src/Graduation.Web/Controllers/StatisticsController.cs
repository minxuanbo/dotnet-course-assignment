using Graduation.Application.Statistics;
using Graduation.Web.Authentication;
using Microsoft.AspNetCore.Mvc;

namespace Graduation.Web.Controllers;

[Route("statistics")]
[RequiresPermission("statistics.read")]
public sealed class StatisticsController(IStatisticsStore store) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(short? year, string? q, int page = 1, int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        var search = q?.Trim() ?? "";
        if (!ModelState.IsValid || year is < 1 or > 9998 || search.Length > 80
            || page < 1 || pageSize is not (10 or 20 or 50))
            return BadRequest("请选择有效学年、搜索词和分页条件。");

        try
        {
            return View(await store.ReadAsync(CookieSessionEvents.ReadKey(User)!.Value, year, search, page,
                pageSize, cancellationToken));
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
    public async Task<IActionResult> Export(short? year, string? q, CancellationToken cancellationToken)
    {
        var search = q?.Trim() ?? "";
        if (!ModelState.IsValid || year is null or < 1 or > 9998 || search.Length > 80)
            return BadRequest("请选择有效学年和搜索词。");

        try
        {
            var page = await store.ReadAsync(CookieSessionEvents.ReadKey(User)!.Value, year, search, 1,
                int.MaxValue, cancellationToken);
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
