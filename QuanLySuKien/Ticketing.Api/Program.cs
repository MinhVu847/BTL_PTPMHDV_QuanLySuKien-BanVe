using EventTicketing.Shared.Extensions;
using EventTicketing.Shared.Logging;
using QuestPDF.Infrastructure;
using Ticketing.Api.Consumers;
using Ticketing.Api.Endpoints;
using Ticketing.Api.Repositories;
using Ticketing.Api.Services;

var builder = WebApplication.CreateBuilder(args);

// Giấy phép miễn phí của QuestPDF (dùng cho học tập và đồ án)
QuestPDF.Settings.License = LicenseType.Community;

// Đồ dùng chung: log, kết nối DB, audit, JWT + phân quyền
builder.UseSharedSerilog("ticketing");
builder.Services.AddSharedInfrastructure(builder.Configuration, "ticketing");
builder.Services.AddSharedJwtAuth(builder.Configuration);
builder.Services.AddSharedCache(builder.Configuration);   // Redis cho báo cáo

// RabbitMQ: Ticketing nhận OrderConfirmed từ Booking
builder.Services.AddSharedMassTransit(builder.Configuration, "ticketing", x =>
{
    x.AddConsumer<OrderConfirmedConsumer>();
    x.AddConsumer<EventChangedConsumer>();
    x.AddConsumer<EventCancelledConsumer>();
    x.AddConsumer<RefundCompletedConsumer>();
    x.AddConsumer<PasswordResetRequestedConsumer>();
});

// Các lớp của Ticketing
builder.Services.AddMemoryCache();
builder.Services.AddScoped<TicketingRepository>();
builder.Services.AddScoped<TicketService>();
builder.Services.AddScoped<NotificationRepository>();
builder.Services.AddScoped<NotificationService>();
builder.Services.AddScoped<WebhookService>();
builder.Services.AddScoped<EventCancellationService>();
builder.Services.AddScoped<ReportRepository>();
builder.Services.AddScoped<ReportService>();

// Gửi email qua SMTP (Mailpit khi phát triển) và các việc chạy nền
builder.Services.Configure<SmtpOptions>(builder.Configuration.GetSection("Smtp"));
builder.Services.AddSingleton<EmailSender>();
builder.Services.AddHttpClient("webhooks", c => c.Timeout = TimeSpan.FromSeconds(10));
builder.Services.AddHostedService<NotificationDispatcher>();
builder.Services.AddHostedService<WebhookDispatcher>();
builder.Services.AddHttpClient<CatalogClient>(c =>
    c.BaseAddress = new Uri(builder.Configuration["Services:Catalog"] ?? "http://localhost:5002"));

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseSharedMiddleware();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", () => Results.Ok(new { status = "Healthy", service = "ticketing" }));
app.MapTicketingEndpoints();
app.MapNotificationEndpoints();
app.MapReportEndpoints();

app.Run();
