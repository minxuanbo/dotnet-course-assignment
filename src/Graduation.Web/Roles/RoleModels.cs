using Graduation.Application.Roles;

namespace Graduation.Web.Roles;

public sealed record RolesIndex(RolePage Result, string Search, int PageSize, bool CanManage, bool CanGrant);

public sealed class RoleInput
{
    public string? Name { get; set; }
    public bool? Enabled { get; set; }
    public string? Version { get; set; }
}

public sealed record RoleEditor(long? Id, RoleInput Input, int? AssignedAccounts);

public sealed record RoleError(string Message, string ReturnUrl, string LinkText);
