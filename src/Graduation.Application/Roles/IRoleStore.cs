using Graduation.Application.Authentication;

namespace Graduation.Application.Roles;

public interface IRoleStore
{
    Task<RolePage> ListAsync(SessionKey actor, string search, int page, int pageSize, CancellationToken cancellationToken);
    Task<RoleDetails> ReadAsync(SessionKey actor, long id, bool includePermissions, CancellationToken cancellationToken);
    Task SaveAsync(SessionKey actor, string name, long? id, bool? enabled, byte[]? version, CancellationToken cancellationToken);
    Task SavePermissionsAsync(SessionKey actor, long id, byte[] version, string[] permissions, CancellationToken cancellationToken);
}

public sealed record RoleEntry(long Id, string Name, bool Enabled);
public sealed record RolePage(int Total, int Page, IReadOnlyList<RoleEntry> Roles);
public sealed record RolePermission(string Code, string Label, bool Selected);
public sealed record RoleDetails(RoleEntry Role, byte[] Version, int AssignedAccounts, IReadOnlyList<RolePermission> Permissions);

public enum RoleFailure
{
    Forbidden, Missing, Stale, Duplicate, LastGrantAccess, Invalid, Unavailable
}

public sealed class RoleOperationException(RoleFailure failure) : Exception
{
    public RoleFailure Failure { get; } = failure;
}
