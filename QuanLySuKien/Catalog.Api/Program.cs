using Catalog.Api.Endpoints;
using Catalog.Api.Repositories;
using Catalog.Api.Services;
using EventTicketing.Shared.Extensions;
using EventTicketing.Shared.Logging;

var builder = WebApplication.CreateBuilder(args);

// Đồ dùng chung: log, kết nối DB, audit, JWT + phân quyền, cache Redis
builder.UseSharedSerilog("catalog");
builder.Services.AddSharedInfrastructure(builder.Configuration, "catalog");
builder.Services.AddSharedJwtAuth(builder.Configuration);
builder.Services.AddSharedCache(builder.Configuration);

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// RabbitMQ thật (MassTransit). Catalog chỉ gửi message, không nhận message nào.
builder.Services.AddSharedMassTransit(builder.Configuration, "catalog");

// Các lớp của Catalog
builder.Services.AddScoped<CatalogRepository>();
builder.Services.AddScoped<VenueService>();
builder.Services.AddScoped<EventService>();
builder.Services.AddScoped<TicketTypeService>();
builder.Services.AddScoped<ImportExportRepository>();
builder.Services.AddScoped<ImportExportService>();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseSharedMiddleware();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", () => Results.Ok(new { status = "Healthy", service = "catalog" }));
app.MapCatalogEndpoints();
app.MapImportExportEndpoints();

app.Run();
