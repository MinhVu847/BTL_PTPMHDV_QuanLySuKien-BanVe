using EventTicketing.Shared.Extensions;
using EventTicketing.Shared.Logging;
using Payments.Api.Consumers;
using Payments.Api.Endpoints;
using Payments.Api.Repositories;
using Payments.Api.Services;

var builder = WebApplication.CreateBuilder(args);

// Đồ dùng chung: log, kết nối DB, audit, JWT + phân quyền
builder.UseSharedSerilog("payments");
builder.Services.AddSharedInfrastructure(builder.Configuration, "payments");
builder.Services.AddSharedJwtAuth(builder.Configuration);

// RabbitMQ: Payments nhận message từ Booking
builder.Services.AddSharedMassTransit(builder.Configuration, "payments", x =>
{
    x.AddConsumer<OrderCreatedConsumer>();
    x.AddConsumer<OrderExpiredConsumer>();
    x.AddConsumer<OrderConfirmedConsumer>();
    x.AddConsumer<RefundRequestedConsumer>();
});

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddHealthChecks();

// Các lớp của Payments
builder.Services.AddScoped<PaymentsRepository>();
builder.Services.AddScoped<PaymentService>();

var app = builder.Build();
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseSharedMiddleware();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", () => Results.Ok(new { status = "Healthy", service = "payments" }));
app.MapPaymentsEndpoints();

app.Run();
