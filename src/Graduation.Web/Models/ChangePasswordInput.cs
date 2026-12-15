using System.ComponentModel.DataAnnotations;
using Graduation.Application.Authentication;

namespace Graduation.Web.Models;

public sealed class ChangePasswordInput
{
    [Required(ErrorMessage = "请输入旧密码。")]
    [StringLength(AccountPasswords.MaximumLength, MinimumLength = AccountPasswords.MinimumLength, ErrorMessage = "旧" + AccountPasswords.LengthError)]
    public string? CurrentPassword { get; set; }

    [Required(ErrorMessage = "请输入新密码。")]
    [StringLength(AccountPasswords.MaximumLength, MinimumLength = AccountPasswords.MinimumLength, ErrorMessage = "新" + AccountPasswords.LengthError)]
    public string? NewPassword { get; set; }

    [Required(ErrorMessage = "请再次输入新密码。")]
    [Compare(nameof(NewPassword), ErrorMessage = "两次输入的新密码不一致。")]
    public string? ConfirmPassword { get; set; }
}
