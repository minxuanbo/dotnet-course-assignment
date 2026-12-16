
namespace Graduation.Web.Authentication;

public sealed class LoginRateLimit
{
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(5);
    private readonly object gate = new();
    private readonly Dictionary<string, FailureWindow> accounts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, FailureWindow> sources = new(StringComparer.Ordinal);

    public bool IsBlocked(string login, string source)
    {
        var now = DateTimeOffset.UtcNow;
        lock (gate)
        {
            RemoveExpired(accounts, now);
            RemoveExpired(sources, now);
            return Count(accounts, Key(login), now) >= 5 || Count(sources, source, now) >= 30;
        }
    }

    public void RecordFailure(string login, string source)
    {
        var now = DateTimeOffset.UtcNow;
        lock (gate)
        {
            RemoveExpired(accounts, now);
            RemoveExpired(sources, now);
            Increment(accounts, Key(login), now);
            Increment(sources, source, now);
        }
    }

    public void RecordSuccess(string login)
    {
        lock (gate)
            accounts.Remove(Key(login));
    }

    private static string Key(string login) => login.Trim().ToUpperInvariant();

    private static int Count(Dictionary<string, FailureWindow> windows, string key, DateTimeOffset now) =>
        windows.TryGetValue(key, out var window) && window.ExpiresAt > now ? window.Count : 0;

    private static void Increment(Dictionary<string, FailureWindow> windows, string key, DateTimeOffset now)
    {
        if (!windows.TryGetValue(key, out var window) || window.ExpiresAt <= now)
            window = new FailureWindow(now.Add(Window), 0);
        windows[key] = window with { Count = window.Count + 1 };
    }

    private static void RemoveExpired(Dictionary<string, FailureWindow> windows, DateTimeOffset now)
    {
        foreach (var key in windows.Where(item => item.Value.ExpiresAt <= now).Select(item => item.Key).ToArray())
            windows.Remove(key);
    }

    private sealed record FailureWindow(DateTimeOffset ExpiresAt, int Count);
}
