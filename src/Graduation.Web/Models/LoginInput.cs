using System.ComponentModel.DataAnnotations;

namespace Graduation.Web.Models;

public sealed class LoginInput
{
    [Required(ErrorMessage = "请输入账号。")]
    public string? Account { get; set; }

    [Required(ErrorMessage = "请输入密码。")]
    public string? Password { get; set; }
}
