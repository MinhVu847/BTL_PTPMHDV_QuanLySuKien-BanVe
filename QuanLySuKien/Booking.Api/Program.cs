using System.Threading.RateLimiting;
using Booking.Api.Consumers;
using Booking.Api.Endpoints;
using Booking.Api.Repositories;
using Booking.Api.Services;
using EventTicketing.Shared.Extensions;
using EventTicketing.Shared.Logging;
using Microsoft.AspNetCore.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

// Đồ dùng chung: log, kết nối DB, audit, JWT + phân quyền
builder.UseSharedSerilog("booking");
builder.Services.AddSharedInfrastructure(builder.Configuration, "booking");
builder.Services.AddSharedJwtAuth(builder.Configuration);

// RabbitMQ: Booking nhận message từ Catalog và Payments
builder.Services.AddSharedMassTransit(builder.Configuration, "booking", x =>
{
    x.AddConsumer<TicketTypeChangedConsumer>();
    x.AddConsumer<EventChangedConsumer>();
    x.AddConsumer<EventCancelledConsumer>();
    x.AddConsumer<PaymentSucceededConsumer>();
    x.AddConsumer<PaymentFailedConsumer>();
    x.AddConsumer<TicketCancelledConsumer>();
});

// Các lớp của Booking
builder.Services.AddScoped<BookingRepository>();
builder.Services.AddScoped<OrderService>();
builder.Services.AddHttpClient<CatalogClient>(c =>
    c.BaseAddress = new Uri(builder.Configuration["Services:Catalog"] ?? "http://localhost:5002"));
builder.Services.AddHostedService<ExpiredOrderReleaser>();

// Giới hạn tốc độ đặt vé: mỗi người tối đa N lần mỗi phút (mặc định 10)
var perMinute = builder.Configuration.GetValue<int?>("RateLimit:OrdersPerMinute") ?? 10;
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("booking", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.User.FindFirst("sub")?.Value ?? ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = perMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddHealthChecks();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseSharedMiddleware();
app.UseAuthentication();
app.UseRateLimiter();      // sau UseAuthentication để biết người dùng là ai
app.UseAuthorization();

app.MapGet("/health", () => Results.Ok(new { status = "Healthy", service = "booking" }));
app.MapBookingEndpoints();

app.MapHealthChecks("/health"); // <-- kiểm tra hoạt động có tốt k

app.Run();
