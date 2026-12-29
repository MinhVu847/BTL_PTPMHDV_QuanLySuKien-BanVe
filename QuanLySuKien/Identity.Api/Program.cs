using EventTicketing.Shared.Data;
using EventTicketing.Shared.Extensions;
using EventTicketing.Shared.Logging;
using EventTicketing.Shared.Web;
using Dapper;
var builder = WebApplication.CreateBuilder(args);

builder.UseSharedSerilog("identity");
builder.Services.AddSharedInfrastructure(builder.Configuration, "auth");

// Add services to the container.

builder.Services.AddControllers();
// Learn more about configuring Swagger/OpenAPI at https://aka.ms/aspnetcore/swashbuckle
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddHealthChecks();

var app = builder.Build();

app.UseSharedMiddleware();// Add this line

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();

app.UseAuthorization();

app.MapControllers();

app.MapHealthChecks("/health");

app.Run();
