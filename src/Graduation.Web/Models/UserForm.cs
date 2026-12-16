using System.ComponentModel.DataAnnotations;
using Graduation.Application.Users;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Graduation.Web.Models;

public sealed class UserForm : IValidatableObject
{
    [Required(ErrorMessage = "请输入登录名。")]
    public string? Login { get; init; }
    [Required(ErrorMessage = "请输入姓名。")]
    public string? DisplayName { get; init; }
    public string? StudentNo { get; init; }
    public long? MajorId { get; init; }
    public string? EmployeeNo { get; init; }
    public long? RoleId { get; init; }

    [BindNever]
    public UserOptions? Options { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if (Login?.Trim().Length > 64) yield return new("登录名最多 64 个字符。", [nameof(Login)]);
        if (DisplayName?.Trim().Length > 80) yield return new("姓名最多 80 个字符。", [nameof(DisplayName)]);
        if (StudentNo?.Trim().Length > 32) yield return new("学号最多 32 个字符。", [nameof(StudentNo)]);
        if (EmployeeNo?.Trim().Length > 32) yield return new("工号最多 32 个字符。", [nameof(EmployeeNo)]);
        if (StudentNo != null && MajorId == null) yield return new("请为学生选择专业。", [nameof(MajorId)]);
        if (MajorId != null && StudentNo == null) yield return new("请填写学号。", [nameof(StudentNo)]);
    }
}
