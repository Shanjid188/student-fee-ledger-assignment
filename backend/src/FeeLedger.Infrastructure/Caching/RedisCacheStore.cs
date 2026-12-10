using System.Text.Json;
using FeeLedger.Core.Abstractions;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace FeeLedger.Infrastructure.Caching;

/// <summary>Redis cache-aside store. Fail-open: any Redis failure is logged and treated as a miss / no-op.</summary>
public sealed class RedisCacheStore(IConnectionMultiplexer redis, ILogger<RedisCacheStore> log) : ICacheStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<T?> GetAsync<T>(string key, CancellationToken ct = default) where T : class
    {
        if (!redis.IsConnected) return null;      // fail fast: no per-request timeout wait while Redis is down
        try
        {
            var v = await redis.GetDatabase().StringGetAsync(key);
            return v.IsNullOrEmpty ? null : JsonSerializer.Deserialize<T>((string)v!, Json);
        }
        catch (Exception ex) { log.LogWarning(ex, "Redis GET failed for {Key}; treating as cache miss", key); return null; }
    }

    public async Task SetAsync<T>(string key, T value, TimeSpan ttl, CancellationToken ct = default) where T : class
    {
        if (!redis.IsConnected) return;
        try { await redis.GetDatabase().StringSetAsync(key, JsonSerializer.Serialize(value, Json), ttl); }
        catch (Exception ex) { log.LogWarning(ex, "Redis SET failed for {Key}; ignoring", key); }
    }

    public async Task RemoveAsync(IEnumerable<string> keys, CancellationToken ct = default)
    {
        if (!redis.IsConnected) return;           // entries expire via short TTLs
        try
        {
            var arr = keys.Select(k => (RedisKey)k).ToArray();
            if (arr.Length > 0) await redis.GetDatabase().KeyDeleteAsync(arr);
        }
        catch (Exception ex) { log.LogWarning(ex, "Redis DEL failed; entries will expire via TTL"); }
    }

    public async Task<bool> PingAsync(CancellationToken ct = default)
    {
        try { await redis.GetDatabase().PingAsync(); return true; }
        catch { return false; }
    }
}
