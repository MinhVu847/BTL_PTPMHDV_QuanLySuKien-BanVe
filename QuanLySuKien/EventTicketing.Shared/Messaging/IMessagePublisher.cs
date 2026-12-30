using Microsoft.Extensions.Logging;

namespace EventTicketing.Shared.Messaging;

/// <summary>Gửi message sang service khác qua RabbitMQ. Ở task 4.3 sẽ thay bản gửi thật (MassTransit).</summary>
public interface IMessagePublisher
{
    Task PublishAsync<T>(T message, CancellationToken ct = default) where T : class;
}

/// <summary>Bản tạm: chỉ ghi message ra log, chưa gửi đi đâu.</summary>
public sealed class LoggingMessagePublisher : IMessagePublisher
{
    private readonly ILogger<LoggingMessagePublisher> _logger;

    public LoggingMessagePublisher(ILogger<LoggingMessagePublisher> logger)
    {
        _logger = logger;
    }

    public Task PublishAsync<T>(T message, CancellationToken ct = default) where T : class
    {
        _logger.LogInformation("[MESSAGE chưa gửi thật] {Type}: {@Message}", typeof(T).Name, message);
        return Task.CompletedTask;
    }
}
