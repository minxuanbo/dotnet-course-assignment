using Graduation.Application.Roles;
using Graduation.Infrastructure.Roles;

namespace Graduation.Web;

internal static class RoleManagementServices
{
    public static IServiceCollection AddRoleManagement(this IServiceCollection services, string? sql) =>
        services.AddSingleton<IRoleStore>(_ => new SqlRoleStore(sql));
}
