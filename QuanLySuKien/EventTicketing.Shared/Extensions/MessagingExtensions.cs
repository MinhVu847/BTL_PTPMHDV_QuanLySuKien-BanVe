using EventTicketing.Shared.Messaging;
using MassTransit;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace EventTicketing.Shared.Extensions;

public static class MessagingExtensions
{
    /// <summary>
    /// Nối service vào RabbitMQ. Cấu hình lấy từ mục "RabbitMq" trong appsettings.json.
    /// serviceName dùng làm tiền tố tên hàng đợi (ví dụ "booking").
    /// configure: nơi đăng ký các consumer: x => x.AddConsumer&lt;XxxConsumer&gt;()
    /// </summary>
    public static IServiceCollection AddSharedMassTransit(this IServiceCollection services, IConfiguration config,
        string serviceName, Action<IBusRegistrationConfigurator>? configure = null)
    {
        var rabbit = config.GetSection("RabbitMq");

        services.AddMassTransit(x =>
        {
            configure?.Invoke(x);

            x.UsingRabbitMq((context, cfg) =>
            {
                cfg.Host(rabbit["Host"] ?? "localhost",
                    (ushort)(rabbit.GetValue<int?>("Port") ?? 5672),
                    rabbit["VirtualHost"] ?? "/",
                    h =>
                    {
                        h.Username(rabbit["Username"] ?? "guest");
                        h.Password(rabbit["Password"] ?? "guest");
                    });

                // Lỗi thì thử lại 3 lần, cách nhau tăng dần. Vẫn lỗi thì vào hàng đợi *_error.
                cfg.UseMessageRetry(r => r.Exponential(3,
                    TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(2)));

                cfg.ConfigureEndpoints(context, new KebabCaseEndpointNameFormatter(serviceName, false));
            });
        });

        services.AddScoped<IMessagePublisher, MassTransitMessagePublisher>();
        return services;
    }
}
