using Graduation.Application.Applications;

namespace Graduation.Web.Controllers;

internal static class ApplicationHttpStatus
{
    public static int For(ApplicationFailure failure) => failure switch
    {
        ApplicationFailure.Invalid => StatusCodes.Status400BadRequest,
        ApplicationFailure.Unavailable => StatusCodes.Status503ServiceUnavailable,
        ApplicationFailure.Forbidden => StatusCodes.Status403Forbidden,
        _ => StatusCodes.Status409Conflict
    };
}
