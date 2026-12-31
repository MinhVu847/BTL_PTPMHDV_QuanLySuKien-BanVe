using System.Threading.RateLimiting;
using EventTicketing.Shared.Extensions;
using EventTicketing.Shared.Logging;
using Identity.Api.Endpoints;
using Identity.Api.Repositories;
using Identity.Api.Services;
using Microsoft.AspNetCore.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

// Đồ dùng chung (task 3.1) và JWT + phân quyền theo màn hình, hành động
builder.UseSharedSerilog("identity");
builder.Services.AddSharedInfrastructure(builder.Configuration, "auth");
builder.Services.AddSharedJwtAuth(builder.Configuration);

// Các lớp của Identity
builder.Services.AddScoped<IdentityRepository>();
builder.Services.AddSingleton<TokenService>();
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<AccountService>();
builder.Services.AddScoped<RoleService>();
builder.Services.AddSharedMassTransit(builder.Configuration, "identity");

// Swagger / OpenAPI
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// Giới hạn tốc độ cho API đăng nhập, đăng ký, quên mật khẩu: 20 lần mỗi phút cho mỗi địa chỉ IP
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("auth", httpContext => RateLimitPartition.GetFixedWindowLimiter(
        httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 20,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        }));
});

var app = builder.Build();

app.UseSharedMiddleware();   // correlation id, log request, bắt lỗi thành ProblemDetails

// Bật Swagger UI ở môi trường Development (lấy từ code cũ)
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", () => Results.Ok(new { status = "Healthy", service = "identity" }));
app.MapIdentityEndpoints();

app.Run();
