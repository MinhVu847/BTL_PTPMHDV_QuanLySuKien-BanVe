using EventTicketing.Shared.Caching;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace EventTicketing.Shared.Extensions;

public static class CacheExtensions
{
    /// <summary>
    /// Bật cache Redis. Cần ConnectionStrings:Redis, ví dụ "localhost:6379,abortConnect=false,connectTimeout=1000".
    /// Không có cấu hình thì dùng cache trong bộ nhớ (để chạy thử khi chưa bật Redis).
    /// </summary>
    public static IServiceCollection AddSharedCache(this IServiceCollection services, IConfiguration config)
    {
        var redis = config.GetConnectionString("Redis");
        if (string.IsNullOrWhiteSpace(redis))
        {
            services.AddDistributedMemoryCache();
        }
        else
        {
            services.AddStackExchangeRedisCache(o =>
            {
                o.Configuration = redis;
                o.InstanceName = "eventticket:";
            });
        }
        services.AddSingleton<ICacheService, DistributedCacheService>();
        return services;
    }
}
