using Graduation.Application.Batches;
using Graduation.Infrastructure.Batches;

namespace Graduation.Web;

public sealed record BatchRules(bool RequireSequentialWindows);

internal static class BatchServices
{
    public static void AddBatchManagement(this IServiceCollection services, string? sql, bool requireSequentialWindows)
    {
        services.AddSingleton(new BatchRules(requireSequentialWindows));
        services.AddSingleton<IBatchStore>(new SqlBatchStore(sql, requireSequentialWindows));
    }
}
