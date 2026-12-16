using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Graduation.Application.Batches;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Graduation.Web.Models;

public sealed class BatchForm
{
    private const string InputFormat = "yyyy-MM-dd'T'HH:mm";
    private static readonly TimeSpan BeijingOffset = TimeSpan.FromHours(8);

    [Display(Name = "学年起始年")]
    [Required(ErrorMessage = "请输入学年起始年。")]
    [Range(1, 9998, ErrorMessage = "学年起始年必须为 1 至 9998 之间的整数。")]
    public short? SchoolYear { get; set; }

    [Display(Name = "志愿数 L")]
    [Required(ErrorMessage = "请输入志愿数 L。")]
    [Range(1, int.MaxValue, ErrorMessage = "志愿数 L 必须为正整数。")]
    public int? WishLimit { get; set; }

    [Display(Name = "报名开始")]
    public string? RegStart { get; set; }

    [Display(Name = "报名结束")]
    public string? RegEnd { get; set; }

    [Display(Name = "审核开始")]
    public string? ReviewStart { get; set; }

    [Display(Name = "审核结束")]
    public string? ReviewEnd { get; set; }

    public bool ConfirmZero { get; set; }
    public string? Version { get; set; }
    public long? Id { get; set; }

    public BatchSettings? ReadSettings(ModelStateDictionary errors, bool requireSequentialWindows)
    {
        var regStart = ReadTime(RegStart, nameof(RegStart), errors);
        var regEnd = ReadTime(RegEnd, nameof(RegEnd), errors);
        var reviewStart = ReadTime(ReviewStart, nameof(ReviewStart), errors);
        var reviewEnd = ReadTime(ReviewEnd, nameof(ReviewEnd), errors);
        if (regStart >= regEnd)
            errors.AddModelError(nameof(RegEnd), "报名结束须晚于报名开始。");
        if (requireSequentialWindows && reviewStart < regEnd)
            errors.AddModelError(nameof(ReviewStart), "审核开始不得早于报名结束。");
        if (reviewStart >= reviewEnd)
            errors.AddModelError(nameof(ReviewEnd), "审核结束须晚于审核开始。");
        if (WishLimit is 1 && !ConfirmZero)
            errors.AddModelError(nameof(ConfirmZero), "设置为 1 时学生可报 0 份，请确认后保存。");

        return errors.IsValid
            ? new BatchSettings(SchoolYear!.Value, regStart!.Value, regEnd!.Value, reviewStart!.Value,
                reviewEnd!.Value, WishLimit!.Value, ConfirmZero)
            : null;
    }

    public static BatchForm From(Batch batch) => new()
    {
        Id = batch.Id,
        Version = Convert.ToHexString(batch.Version),
        SchoolYear = batch.Settings.SchoolYear,
        WishLimit = batch.Settings.WishLimit,
        RegStart = Beijing(batch.Settings.RegStart, InputFormat),
        RegEnd = Beijing(batch.Settings.RegEnd, InputFormat),
        ReviewStart = Beijing(batch.Settings.ReviewStart, InputFormat),
        ReviewEnd = Beijing(batch.Settings.ReviewEnd, InputFormat)
    };

    public static string Beijing(DateTime utc, string format = "yyyy-MM-dd HH:mm") =>
        utc.Add(BeijingOffset).ToString(format, CultureInfo.InvariantCulture);

    private static DateTime? ReadTime(string? value, string field, ModelStateDictionary errors)
    {
        if (DateTime.TryParseExact(value, InputFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var local)
            && local.Ticks >= BeijingOffset.Ticks)
            return local.Subtract(BeijingOffset);

        errors.AddModelError(field, "请输入有效的北京时间。");
        return null;
    }
}
