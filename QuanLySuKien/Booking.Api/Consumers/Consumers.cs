using Booking.Api.Repositories;
using Booking.Api.Services;
using EventTicketing.Shared.Contracts;
using MassTransit;

namespace Booking.Api.Consumers;

// Mỗi consumer nhận một loại message từ RabbitMQ. Lỗi thì MassTransit tự thử lại 3 lần.

/// <summary>Catalog tạo hoặc sửa loại vé: tạo hoặc cập nhật kho vé của Booking.</summary>
public class TicketTypeChangedConsumer : IConsumer<TicketTypeChanged>
{
    private readonly BookingRepository _repo;
    private readonly ILogger<TicketTypeChangedConsumer> _logger;

    public TicketTypeChangedConsumer(BookingRepository repo, ILogger<TicketTypeChangedConsumer> logger)
    {
        _repo = repo; _logger = logger;
    }

    public async Task Consume(ConsumeContext<TicketTypeChanged> context)
    {
        var m = context.Message;
        var result = await _repo.UpsertInventoryAsync(m, context.CancellationToken);
        if (result == "rejected")
            _logger.LogWarning("Từ chối đổi tổng vé của loại vé {Id}: thấp hơn số vé đã bán", m.TicketTypeId);
        else
            _logger.LogInformation("Kho vé {Id}: {Result}", m.TicketTypeId, result);
    }
}

/// <summary>Sự kiện đổi trạng thái (mở bán, đóng bán, huỷ): cập nhật trạng thái trong kho vé.</summary>
public class EventChangedConsumer : IConsumer<EventChanged>
{
    private readonly BookingRepository _repo;

    public EventChangedConsumer(BookingRepository repo) => _repo = repo;

    public Task Consume(ConsumeContext<EventChanged> context) =>
        _repo.UpdateEventStatusAsync(context.Message.EventId, context.Message.Status, context.CancellationToken);
}

/// <summary>Sự kiện bị huỷ: ngừng bán và huỷ các đơn đang giữ chỗ.</summary>
public class EventCancelledConsumer : IConsumer<EventCancelled>
{
    private readonly BookingRepository _repo;
    private readonly OrderService _orders;

    public EventCancelledConsumer(BookingRepository repo, OrderService orders)
    {
        _repo = repo; _orders = orders;
    }

    public async Task Consume(ConsumeContext<EventCancelled> context)
    {
        var id = context.Message.EventId;
        await _repo.UpdateEventStatusAsync(id, "CANCELLED", context.CancellationToken);
        await _orders.CancelPendingOfEventAsync(id, context.CancellationToken);
    }
}

/// <summary>Payments báo thanh toán thành công: xác nhận đơn.</summary>
public class PaymentSucceededConsumer : IConsumer<PaymentSucceeded>
{
    private readonly OrderService _orders;

    public PaymentSucceededConsumer(OrderService orders) => _orders = orders;

    public Task Consume(ConsumeContext<PaymentSucceeded> context) =>
        _orders.ConfirmPaidAsync(context.Message, context.CancellationToken);
}

/// <summary>Thanh toán thất bại: đơn vẫn giữ chỗ đến hết 10 phút để người dùng thử lại.</summary>
public class PaymentFailedConsumer : IConsumer<PaymentFailed>
{
    private readonly ILogger<PaymentFailedConsumer> _logger;

    public PaymentFailedConsumer(ILogger<PaymentFailedConsumer> logger) => _logger = logger;

    public Task Consume(ConsumeContext<PaymentFailed> context)
    {
        _logger.LogInformation("Thanh toán đơn {OrderId} thất bại: {Reason}", context.Message.OrderId, context.Message.Reason);
        return Task.CompletedTask;
    }
}

/// <summary>Ticketing báo vé bị huỷ: trả vé về kho và yêu cầu hoàn tiền.</summary>
public class TicketCancelledConsumer : IConsumer<TicketCancelled>
{
    private readonly OrderService _orders;

    public TicketCancelledConsumer(OrderService orders) => _orders = orders;

    public Task Consume(ConsumeContext<TicketCancelled> context) =>
        _orders.ApplyTicketCancelledAsync(context.Message, context.CancellationToken);
}
