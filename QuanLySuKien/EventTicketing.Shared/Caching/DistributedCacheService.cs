using System.Text.Json;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging;

namespace EventTicketing.Shared.Caching;

public sealed class DistributedCacheService : ICacheService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly IDistributedCache _cache;
    private readonly ILogger<DistributedCacheService> _logger;

    public DistributedCacheService(IDistributedCache cache, ILogger<DistributedCacheService> logger)
    {
        _cache = cache;
        _logger = logger;
    }

    public async Task<T> GetOrCreateAsync<T>(string key, Func<Task<T>> factory, TimeSpan ttl, CancellationToken ct = default)
    {
        try
        {
            var bytes = await _cache.GetAsync(key, ct);
            if (bytes is not null)
            {
                var cached = JsonSerializer.Deserialize<T>(bytes, Json);
                if (cached is not null) return cached;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Không đọc được cache {Key}, lấy từ database", key);
        }

        var value = await factory();

        // Không lưu kết quả rỗng (ví dụ "không tìm thấy").
        if (value is not null)
        {
            try
            {
                await _cache.SetAsync(key, JsonSerializer.SerializeToUtf8Bytes(value, Json),
                    new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = ttl }, ct);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Không ghi được cache {Key}", key);
            }
        }
        return value;
    }

    public async Task<string> GetVersionAsync(string scope, CancellationToken ct = default)
    {
        try
        {
            return await _cache.GetStringAsync($"ver:{scope}", ct) ?? "0";
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Không đọc được version cache {Scope}", scope);
            return "0";
        }
    }

    public async Task BumpVersionAsync(string scope, CancellationToken ct = default)
    {
        try
        {
            await _cache.SetStringAsync($"ver:{scope}", Guid.NewGuid().ToString("N")[..8],
                new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromDays(30) }, ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Không tăng được version cache {Scope}", scope);
        }
    }
}
