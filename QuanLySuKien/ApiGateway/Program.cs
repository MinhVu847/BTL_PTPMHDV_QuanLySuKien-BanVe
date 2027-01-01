using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

// ApiGateway: cửa vào duy nhất của hệ thống. Frontend và Postman chỉ gọi cổng 5000,
// gateway chuyển tiếp tới 5 service theo tiền tố /api/{tên-service}.
var builder = WebApplication.CreateBuilder(args);

var config = builder.Configuration;

// Giới hạn kích thước body: file nhập Excel/CSV tối đa 2 MB, để dư lên 5 MB
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 5 * 1024 * 1024);

// ---------- Chuyển tiếp (YARP) ----------
builder.Services.AddReverseProxy().LoadFromConfig(config.GetSection("ReverseProxy"));

// ---------- CORS: chỉ cho phép các địa chỉ frontend khai báo trong appsettings ----------
var origins = config.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? Array.Empty<string>();
builder.Services.AddCors(o => o.AddPolicy("frontend", p => p
    .WithOrigins(origins)
    .AllowAnyHeader()
    .AllowAnyMethod()
    .WithExposedHeaders("Content-Disposition", "X-Job-Id", "X-Correlation-Id", "Retry-After")));

// ---------- Giới hạn tốc độ theo địa chỉ IP ----------
var perMinute = config.GetValue("RateLimit:PerMinute", 200);
var authPerMinute = config.GetValue("RateLimit:AuthPerMinute", 30);

static string ClientKey(HttpContext ctx) => ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown";

builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.OnRejected = async (context, ct) =>
    {
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
            context.HttpContext.Response.Headers.RetryAfter = ((int)retryAfter.TotalSeconds).ToString();
        context.HttpContext.Response.ContentType = "application/problem+json";
        await context.HttpContext.Response.WriteAsync(
            "{\"title\":\"Quá nhiều yêu cầu\",\"status\":429,\"detail\":\"Bạn gửi yêu cầu quá nhanh, hãy thử lại sau ít giây.\"}", ct);
    };

    // Chính sách chung cho mọi API
    o.AddPolicy("default", ctx => RateLimitPartition.GetFixedWindowLimiter(ClientKey(ctx),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = perMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));

    // Chặt hơn cho đăng nhập, đăng ký, quên mật khẩu (chống dò mật khẩu)
    o.AddPolicy("auth", ctx => RateLimitPartition.GetFixedWindowLimiter(ClientKey(ctx),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = authPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});

builder.Services.AddHttpClient("health", c => c.Timeout = TimeSpan.FromSeconds(2));

var app = builder.Build();

// ---------- Mã theo dõi xuyên service + header bảo mật ----------
app.Use(async (ctx, next) =>
{
    var id = ctx.Request.Headers["X-Correlation-Id"].FirstOrDefault();
    if (string.IsNullOrWhiteSpace(id) || id.Length > 64) id = Guid.NewGuid().ToString("N");
    ctx.Request.Headers["X-Correlation-Id"] = id;   // chuyển tiếp xuống các service

    ctx.Response.OnStarting(() =>
    {
        var h = ctx.Response.Headers;
        h["X-Correlation-Id"] = id;
        h["X-Content-Type-Options"] = "nosniff";
        h["X-Frame-Options"] = "DENY";
        h["Referrer-Policy"] = "no-referrer";
        return Task.CompletedTask;
    });
    await next();
});

app.UseCors("frontend");
app.UseRateLimiter();

// ---------- Kiểm tra sức khoẻ ----------
app.MapGet("/health", () => Results.Ok(new { status = "Healthy", service = "gateway" }));

// Hỏi từng service (đọc địa chỉ từ cấu hình ReverseProxy nên không phải khai báo hai lần)
app.MapGet("/health/all", async (IHttpClientFactory factory, IConfiguration cfg, CancellationToken ct) =>
{
    var client = factory.CreateClient("health");
    var checks = cfg.GetSection("ReverseProxy:Clusters").GetChildren().Select(async c =>
    {
        var address = c["Destinations:d1:Address"]?.TrimEnd('/');
        try
        {
            using var res = await client.GetAsync($"{address}/health", ct);
            return new { service = c.Key, address, status = res.IsSuccessStatusCode ? "Up" : "Down" };
        }
        catch (Exception)
        {
            return new { service = c.Key, address, status = "Down" };
        }
    }).ToList();

    var results = await Task.WhenAll(checks);
    var allUp = results.All(r => r.status == "Up");
    return Results.Json(new { status = allUp ? "Healthy" : "Degraded", services = results },
        statusCode: allUp ? 200 : 503);
});

app.MapReverseProxy();

app.Run();
