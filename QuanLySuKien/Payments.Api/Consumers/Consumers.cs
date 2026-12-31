using EventTicketing.Shared.Contracts;
using MassTransit;
using Payments.Api.Services;

namespace Payments.Api.Consumers;

/// <summary>Booking tạo đơn có phí: tạo giao dịch chờ thanh toán.</summary>
public class OrderCreatedConsumer : IConsumer<OrderCreated>
{
    private readonly PaymentService _payments;
    public OrderCreatedConsumer(PaymentService payments) => _payments = payments;
    public Task Consume(ConsumeContext<OrderCreated> context) =>
        _payments.CreatePendingAsync(context.Message, context.CancellationToken);
}

/// <summary>Đơn hết hạn hoặc bị huỷ: bỏ giao dịch chưa thu tiền.</summary>
public class OrderExpiredConsumer : IConsumer<OrderExpired>
{
    private readonly PaymentService _payments;
    public OrderExpiredConsumer(PaymentService payments) => _payments = payments;
    public Task Consume(ConsumeContext<OrderExpired> context) =>
        _payments.CancelUnpaidAsync(context.Message.OrderId, context.CancellationToken);
}

/// <summary>Đơn đã xác nhận: phát hành hoá đơn.</summary>
public class OrderConfirmedConsumer : IConsumer<OrderConfirmed>
{
    private readonly PaymentService _payments;
    public OrderConfirmedConsumer(PaymentService payments) => _payments = payments;
    public Task Consume(ConsumeContext<OrderConfirmed> context) =>
        _payments.IssueInvoiceAsync(context.Message, context.CancellationToken);
}

/// <summary>Booking yêu cầu hoàn tiền (huỷ vé hoặc thanh toán đến muộn).</summary>
public class RefundRequestedConsumer : IConsumer<RefundRequested>
{
    private readonly PaymentService _payments;
    public RefundRequestedConsumer(PaymentService payments) => _payments = payments;
    public Task Consume(ConsumeContext<RefundRequested> context) =>
        _payments.RefundAsync(context.Message, context.CancellationToken);
}
