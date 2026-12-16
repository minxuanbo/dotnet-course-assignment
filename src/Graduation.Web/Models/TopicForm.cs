using System.Globalization;
using Graduation.Application.Topics;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Graduation.Web.Models;

public sealed class TopicForm
{
    [BindNever]
    public TopicOptions Options { get; set; } = new([], []);

    public long? BatchId { get; set; }
    public string? Title { get; set; }
    public string? Summary { get; set; }
    public string? Requirements { get; set; }
    public string? Quota { get; set; }
    public long[] MajorIds { get; set; } = [];

    public PublishTopic? ReadTopic(ModelStateDictionary errors)
    {
        var title = Title?.Trim();
        var summary = Summary?.Trim();
        var requirements = Requirements?.Trim();
        if (BatchId is null or <= 0)
            errors.AddModelError(nameof(BatchId), "请选择批次。");
        if (title is not { Length: >= 1 and <= 120 })
            errors.AddModelError(nameof(Title), "请输入 1–120 个字符的题目名称。");
        if (summary is not { Length: >= 1 and <= 2000 })
            errors.AddModelError(nameof(Summary), "请输入 1–2000 个字符的简介。");
        if (requirements is not { Length: >= 1 and <= 1000 })
            errors.AddModelError(nameof(Requirements), "请输入 1–1000 个字符的要求。");
        if (!int.TryParse(Quota?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var quota) || quota <= 0)
            errors.AddModelError(nameof(Quota), "请输入不超过 2147483647 的正整数名额。");
        if (MajorIds.Length == 0 || MajorIds.Any(id => id <= 0))
            errors.AddModelError(nameof(MajorIds), "请选择至少一个有效专业。");

        return errors.IsValid ? new PublishTopic(BatchId!.Value, title!, summary!, requirements!, quota, MajorIds) : null;
    }
}
