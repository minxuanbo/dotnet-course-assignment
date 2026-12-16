using Graduation.Application.Authentication;

namespace Graduation.Application.Roles;

public sealed record PermissionEntry(string Code, string Label, bool Enabled, byte[] Version, int RoleCount);

public interface IPermissionCatalog
{
    Task<IReadOnlyList<PermissionEntry>> ListAsync(SessionKey actor, CancellationToken cancellationToken);
    Task SaveAsync(SessionKey actor, string code, string label, bool enabled, byte[]? version, CancellationToken cancellationToken);
}
