namespace FeeLedger.Core.Abstractions;

/// <summary>Single source of "now" (always UTC) so time rules are testable.</summary>
public interface IClock { DateTimeOffset UtcNow { get; } }

public sealed class SystemClock : IClock { public DateTimeOffset UtcNow => DateTimeOffset.UtcNow; }

/// <summary>
/// Cache-aside store. NEVER authoritative: implementations must swallow infrastructure failures
/// (treat as miss) and callers must never use it for balances, receipt counters or locking.
/// </summary>
public interface ICacheStore
{
    Task<T?> GetAsync<T>(string key, CancellationToken ct = default) where T : class;
    Task SetAsync<T>(string key, T value, TimeSpan ttl, CancellationToken ct = default) where T : class;
    Task RemoveAsync(IEnumerable<string> keys, CancellationToken ct = default);
    Task<bool> PingAsync(CancellationToken ct = default);
}

public static class CacheKeys
{
    public const string Branches = "fl:branches:v1";
    public const string Programs = "fl:programs:v1";
    public static string Collection(long branchId, DateOnly date) => $"fl:coll:{branchId}:{date:yyyy-MM-dd}";
    public static string BranchDue(long branchId) => $"fl:due:{branchId}";
}
