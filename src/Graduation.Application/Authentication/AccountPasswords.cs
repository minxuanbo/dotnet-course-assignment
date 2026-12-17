
using Graduation.Domain;
using Microsoft.AspNetCore.Identity;

namespace Graduation.Application.Authentication;

public static class AccountPasswords
{
    public const int MinimumLength = 8;
    public const int MaximumLength = 128;

    private static readonly PasswordHasher<Account> Hasher = new();
    private static readonly Account UnknownAccount = new(0, "");
    private static readonly string UnknownHash = Hasher.HashPassword(UnknownAccount, Guid.NewGuid().ToString());

    public static bool HasValidLength(string password) => password.Length is >= MinimumLength and <= MaximumLength;

    public static string Hash(Account account, string password)
    {
        if (!HasValidLength(password))
            throw new ArgumentException($"密码长度应为 {MinimumLength} 至 {MaximumLength} 个字符。", nameof(password));
        return Hasher.HashPassword(account, password);
    }

    public static bool Verify(LoginAccount? account, string password)
    {
        // Check a short initial password against a hash even for unknown accounts.
        var initialLength = password.Length == 6;
        if (!HasValidLength(password) && !initialLength)
            return false;

        var result = Hasher.VerifyHashedPassword(account?.Account ?? UnknownAccount, account?.PasswordHash ?? UnknownHash, password);
        return account is not null && result != PasswordVerificationResult.Failed
            && (!initialLength || account.MustChangePassword);
    }
}
