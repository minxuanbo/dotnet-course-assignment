
using Graduation.Domain;

namespace Graduation.Application.Authentication;

public readonly record struct SessionKey(long UserId, int Version);

public sealed record LoginAccount(
    Account Account, string PasswordHash, bool Enabled, bool MustChangePassword, int SessionVersion);

public sealed record AccountSession(string DisplayName, bool MustChangePassword, IReadOnlySet<string> Permissions);

public interface IAccountAuthStore
{
    Task<LoginAccount?> FindLoginAsync(string login, CancellationToken cancellationToken);
    Task<AccountSession?> ReadSessionAsync(SessionKey key, CancellationToken cancellationToken);
    Task RevokeSessionsAsync(SessionKey key, CancellationToken cancellationToken);
    Task<LoginAccount?> GetOwnPasswordAsync(SessionKey key, CancellationToken cancellationToken);
    Task<bool> ChangeOwnPasswordAsync(SessionKey key, string passwordHash, CancellationToken cancellationToken);
}

public sealed class AuthenticationUnavailableException : Exception
{
    public AuthenticationUnavailableException() : base("认证所需的数据库服务暂不可用。") { }
}
