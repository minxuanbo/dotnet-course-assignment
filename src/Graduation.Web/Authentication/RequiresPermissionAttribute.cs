
using Graduation.Application.Authentication;
using Microsoft.AspNetCore.Authorization;

namespace Graduation.Web.Authentication;

public sealed class RequiresPermissionAttribute(string code) : AuthorizeAttribute, IAuthorizationRequirementData
{
    public IEnumerable<IAuthorizationRequirement> GetRequirements() => [new PermissionRequirement(code)];
}

public sealed record PermissionRequirement(string Code) : IAuthorizationRequirement;

public sealed class PermissionHandler : AuthorizationHandler<PermissionRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        if (context.Resource is HttpContext http
            && http.Features.Get<AccountSession>()?.Permissions.Contains(requirement.Code) == true)
            context.Succeed(requirement);

        return Task.CompletedTask;
    }
}
