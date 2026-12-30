using MassTransit;
using Microsoft.Extensions.Logging;

namespace EventTicketing.Shared.Messaging;

/// <summary>Gửi message thật qua RabbitMQ (MassTransit).</summary>
public sealed class MassTransitMessagePublisher : IMessagePublisher
{
    private readonly IPublishEndpoint _endpoint;
    private readonly ILogger<MassTransitMessagePublisher> _logger;

    public MassTransitMessagePublisher(IPublishEndpoint endpoint, ILogger<MassTransitMessagePublisher> logger)
    {
        _endpoint = endpoint;
        _logger = logger;
    }

    public async Task PublishAsync<T>(T message, CancellationToken ct = default) where T : class
    {
        try
        {
            await _endpoint.Publish(message, ct);
            _logger.LogInformation("Đã gửi message {Type}: {@Message}", typeof(T).Name, message);
        }
        catch (Exception ex)
        {
            // Dữ liệu đã lưu vào DB rồi nên không báo lỗi cho người dùng; chỉ ghi log để xử lý.
            // (Muốn chắc chắn không mất message cần mẫu Outbox, ngoài phạm vi bài này.)
            _logger.LogError(ex, "KHÔNG gửi được message {Type}: {@Message}", typeof(T).Name, message);
        }
    }
}
