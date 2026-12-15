
using System.Threading.RateLimiting;

namespace Graduation.Web.Authentication;

public sealed class LoginRateLimit : IDisposable
{
    private readonly PartitionedRateLimiter<string> accounts = CreateLimiter(5);
    private readonly PartitionedRateLimiter<string> sources = CreateLimiter(30);

    public bool Allow(string login, string source)
    {
        using var sourceLease = sources.AttemptAcquire(source);
        if (!sourceLease.IsAcquired)
            return false;

        using var accountLease = accounts.AttemptAcquire(login.ToUpperInvariant());
        return accountLease.IsAcquired;
    }

    public void Dispose()
    {
        accounts.Dispose();
        sources.Dispose();
    }

    private static PartitionedRateLimiter<string> CreateLimiter(int permits) =>
        PartitionedRateLimiter.Create<string, string>(key => RateLimitPartition.GetFixedWindowLimiter(key,
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = permits,
                Window = TimeSpan.FromMinutes(5),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
}
