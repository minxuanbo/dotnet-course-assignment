
using System.ComponentModel.DataAnnotations;
using Graduation.Application.Authentication;

namespace Graduation.Web.Models;

public sealed class LoginInput
{
    [Required(ErrorMessage = "请输入账号。")]
    [StringLength(64, ErrorMessage = "账号不能超过 64 个字符。")]
    public string? Account { get; set; }

    [Required(ErrorMessage = "请输入密码。")]
    [StringLength(AccountPasswords.MaximumLength, ErrorMessage = "密码不能超过 128 个字符。")]
    public string? Password { get; set; }

    public string? ReturnUrl { get; set; }
}
