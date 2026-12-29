using Microsoft.AspNetCore.Builder;
using Serilog;
using Serilog.Events;

namespace EventTicketing.Shared.Logging;

public static class SerilogExtensions
{
    /// <summary>Gọi ngay đầu Program.cs: builder.UseSharedSerilog("identity");</summary>
    public static WebApplicationBuilder UseSharedSerilog(this WebApplicationBuilder builder, string serviceName)
    {
        builder.Host.UseSerilog((context, services, config) => config
            .MinimumLevel.Information()
            .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning)
            .MinimumLevel.Override("Microsoft.Hosting.Lifetime", LogEventLevel.Information)
            .Enrich.FromLogContext()
            .Enrich.WithProperty("Service", serviceName)
            .WriteTo.Console(outputTemplate:
                "[{Timestamp:HH:mm:ss} {Level:u3}] {Service} {CorrelationId} {Message:lj}{NewLine}{Exception}")
            .WriteTo.File(
                path: $"logs/{serviceName}-.log",
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 14,
                outputTemplate:
                "{Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{Level:u3}] {Service} {CorrelationId} {Message:lj}{NewLine}{Exception}"));

        return builder;
    }
}
