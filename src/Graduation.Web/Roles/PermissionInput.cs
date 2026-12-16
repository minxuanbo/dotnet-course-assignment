using System.ComponentModel.DataAnnotations;
using Graduation.Application.Roles;

namespace Graduation.Web.Roles;

public sealed record PermissionIndex(PermissionEntry[] Items, int Total, string Search, int Page, int PageSize);

public sealed class PermissionInput
{
    [Required(ErrorMessage = "请填写权限码。")]
    [RegularExpression(@"[a-z][a-z0-9._-]{0,63}", ErrorMessage = "权限码须以小写字母开头，仅含小写字母、数字、点、下划线或短横线，最多 64 个字符。")]
    public string? Code { get; set; }

    [Required(ErrorMessage = "请填写说明。"), StringLength(80, ErrorMessage = "说明不能超过 80 个字符。")]
    public string? Label { get; set; }

    [Required(ErrorMessage = "请选择启用或停用。")]
    public bool? Enabled { get; set; }
    public string? Version { get; set; }
    public int? RoleCount { get; init; }
}
