
using Graduation.Domain;
using Microsoft.AspNetCore.Identity;

namespace Graduation.Application.Authentication;

public static class AccountPasswords
{
    public const int MinimumLength = 10;
    public const int MaximumLength = 128;

    public const string LengthError = "密码长度应为 10–128 个字符。";

    private static readonly PasswordHasher<Account> Hasher = new();
    private static readonly Account UnknownAccount = new(0, "");
    private static readonly string UnknownHash = Hasher.HashPassword(UnknownAccount, Guid.NewGuid().ToString());

    public static bool HasValidLength(string password) => password.Length is >= MinimumLength and <= MaximumLength;

    public static string Hash(Account account, string password)
    {
        if (!HasValidLength(password))
            throw new ArgumentException(LengthError, nameof(password));
        return Hasher.HashPassword(account, password);
    }

    public static bool Verify(LoginAccount? account, string password)
    {
        if (!HasValidLength(password))
            return false;

        var result = Hasher.VerifyHashedPassword(account?.Account ?? UnknownAccount, account?.PasswordHash ?? UnknownHash, password);
        return account is not null && result != PasswordVerificationResult.Failed;
    }
}
