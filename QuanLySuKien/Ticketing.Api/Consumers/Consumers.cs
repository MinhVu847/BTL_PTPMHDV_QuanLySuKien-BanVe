using EventTicketing.Shared.Contracts;
using MassTransit;
using Ticketing.Api.Repositories;
using Ticketing.Api.Services;

namespace Ticketing.Api.Consumers;

/// <summary>Đơn đã xác nhận (đã thanh toán hoặc vé miễn phí): phát hành vé, gửi email, báo webhook.</summary>
public class OrderConfirmedConsumer : IConsumer<OrderConfirmed>
{
    private readonly TicketService _tickets;
    public OrderConfirmedConsumer(TicketService tickets) => _tickets = tickets;
    public Task Consume(ConsumeContext<OrderConfirmed> context) =>
        _tickets.IssueAsync(context.Message, context.CancellationToken);
}

/// <summary>Sự kiện tạo mới hoặc đổi thông tin: ghi vào bảng tổng hợp (nguồn của nhắc lịch và báo cáo).</summary>
public class EventChangedConsumer : IConsumer<EventChanged>
{
    private readonly NotificationRepository _repo;
    public EventChangedConsumer(NotificationRepository repo) => _repo = repo;
    public async Task Consume(ConsumeContext<EventChanged> context)
    {
        var m = context.Message;
        await _repo.UpsertEventSummaryAsync(m.EventId, m.ManagerId, m.Title, m.StartTime, m.Status, context.CancellationToken);
    }
}

/// <summary>Sự kiện bị huỷ: đổi trạng thái trong bảng tổng hợp, huỷ mọi vé còn hiệu lực và hoàn 100%.</summary>
public class EventCancelledConsumer : IConsumer<EventCancelled>
{
    private readonly NotificationRepository _repo;
    private readonly EventCancellationService _cancellation;

    public EventCancelledConsumer(NotificationRepository repo, EventCancellationService cancellation)
    {
        _repo = repo; _cancellation = cancellation;
    }

    public async Task Consume(ConsumeContext<EventCancelled> context)
    {
        await _repo.SetEventStatusAsync(context.Message.EventId, "CANCELLED", context.CancellationToken);
        await _cancellation.CancelAllTicketsAsync(context.Message, context.CancellationToken);
    }
}

/// <summary>Payments đã hoàn tiền: báo cho người mua.</summary>
public class RefundCompletedConsumer : IConsumer<RefundCompleted>
{
    private readonly NotificationService _notify;
    public RefundCompletedConsumer(NotificationService notify) => _notify = notify;
    public Task Consume(ConsumeContext<RefundCompleted> context) =>
        _notify.NotifyRefundAsync(context.Message, context.CancellationToken);
}

/// <summary>Identity báo có yêu cầu quên mật khẩu: gửi email chứa liên kết.</summary>
public class PasswordResetRequestedConsumer : IConsumer<PasswordResetRequested>
{
    private readonly NotificationService _notify;
    public PasswordResetRequestedConsumer(NotificationService notify) => _notify = notify;
    public Task Consume(ConsumeContext<PasswordResetRequested> context) =>
        _notify.NotifyPasswordResetAsync(context.Message, context.CancellationToken);
}
