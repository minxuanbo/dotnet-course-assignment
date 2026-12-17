using System.ComponentModel.DataAnnotations;
using Graduation.Application.Authentication;

namespace Graduation.Web.Models;

public sealed class ChangePasswordInput
{
    [Required(ErrorMessage = "请输入旧密码。")]
    [MaxLength(AccountPasswords.MaximumLength, ErrorMessage = "旧密码不能超过 {1} 个字符。")]
    public string? CurrentPassword { get; set; }

    [Required(ErrorMessage = "请输入新密码。")]
    [MinLength(AccountPasswords.MinimumLength, ErrorMessage = "新密码至少需要 {1} 个字符。")]
    [MaxLength(AccountPasswords.MaximumLength, ErrorMessage = "新密码不能超过 {1} 个字符。")]
    public string? NewPassword { get; set; }

    [Required(ErrorMessage = "请再次输入新密码。")]
    [Compare(nameof(NewPassword), ErrorMessage = "两次输入的新密码不一致。")]
    public string? ConfirmPassword { get; set; }
}
