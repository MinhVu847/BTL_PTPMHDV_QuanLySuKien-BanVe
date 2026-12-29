using EventTicketing.Shared.Auditing;
using EventTicketing.Shared.Data;
using EventTicketing.Shared.Logging;
using EventTicketing.Shared.Security;
using EventTicketing.Shared.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog;

namespace EventTicketing.Shared.Extensions;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Đăng ký toàn bộ đồ dùng chung. Gọi trong Program.cs của mỗi service:
    ///   builder.Services.AddSharedInfrastructure(builder.Configuration, "auth");
    /// schema: auth, catalog, booking, payments hoặc ticketing.
    /// </summary>
    public static IServiceCollection AddSharedInfrastructure(
        this IServiceCollection services, IConfiguration config, string schema)
    {
        DapperSetup.Init();

        var connectionString = config.GetConnectionString("Default")
            ?? throw new InvalidOperationException(
                "Thiếu ConnectionStrings:Default trong appsettings.json (hoặc biến môi trường).");

        services.AddSingleton<IDbConnectionFactory>(new SqlConnectionFactory(connectionString));
        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUser, CurrentUser>();
        services.AddScoped<IAuditLogger>(sp => new AuditLogger(
            schema,
            sp.GetRequiredService<IDbConnectionFactory>(),
            sp.GetRequiredService<ICurrentUser>(),
            sp.GetRequiredService<ILogger<AuditLogger>>()));

        return services;
    }

    /// <summary>
    /// Gắn các middleware chung, gọi gần đầu pipeline (trước UseAuthentication):
    /// mã correlation, log mỗi request, bắt lỗi thành ProblemDetails.
    /// </summary>
    public static IApplicationBuilder UseSharedMiddleware(this IApplicationBuilder app)
    {
        app.UseMiddleware<CorrelationIdMiddleware>();
        app.UseSerilogRequestLogging();
        app.UseMiddleware<ExceptionHandlingMiddleware>();
        return app;
    }
}
