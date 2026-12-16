using Graduation.Application.Batches;
using Graduation.Infrastructure.Batches;

namespace Graduation.Web;

internal static class BatchServices
{
    public static void AddBatchManagement(this IServiceCollection services, string? sql)
    {
        services.AddSingleton<IBatchStore>(new SqlBatchStore(sql));
    }
}
