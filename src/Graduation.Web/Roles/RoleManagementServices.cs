using Graduation.Application.Roles;
using Graduation.Infrastructure.Roles;

namespace Graduation.Web;

internal static class RoleManagementServices
{
    public static IServiceCollection AddRoleManagement(this IServiceCollection services, string? sql) =>
        services.AddSingleton(_ => new SqlRoleStore(sql))
            .AddSingleton<IRoleStore>(sp => sp.GetRequiredService<SqlRoleStore>())
            .AddSingleton<IPermissionCatalog>(sp => sp.GetRequiredService<SqlRoleStore>());
}
