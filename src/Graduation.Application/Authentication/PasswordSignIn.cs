
namespace Graduation.Application.Authentication;

public sealed record SignedInAccount(SessionKey Key, bool MustChangePassword);

public sealed class PasswordSignIn(IAccountAuthStore store)
{
    public async Task<SignedInAccount?> SignInAsync(string login, string password, CancellationToken cancellationToken)
    {
        var account = await store.FindLoginAsync(login, cancellationToken);
        if (!AccountPasswords.Verify(account, password) || account is not { Enabled: true })
            return null;

        return new SignedInAccount(new SessionKey(account.Account.Id, account.SessionVersion), account.MustChangePassword);
    }
}
