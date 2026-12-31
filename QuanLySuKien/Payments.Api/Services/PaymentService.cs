using EventTicketing.Shared.Auditing;
using EventTicketing.Shared.Contracts;
using EventTicketing.Shared.Messaging;
using EventTicketing.Shared.Paging;
using EventTicketing.Shared.Security;
using EventTicketing.Shared.Web;
using Payments.Api.Models;
using Payments.Api.Repositories;

namespace Payments.Api.Services;

public class PaymentService
{
    private readonly PaymentsRepository _repo;
    private readonly IAuditLogger _audit;
    private readonly ICurrentUser _current;
    private readonly IMessagePublisher _bus;
    private readonly ILogger<PaymentService> _logger;

    public PaymentService(PaymentsRepository repo, IAuditLogger audit, ICurrentUser current,
        IMessagePublisher bus, ILogger<PaymentService> logger)
    {
        _repo = repo; _audit = audit; _current = current; _bus = bus; _logger = logger;
    }

    // ==================== API cho người dùng ====================
    /// <summary>
    /// Thanh toán giả lập. Gọi lại khi đã thành công thì trả về kết quả cũ, không tạo giao dịch thứ hai.
    /// Thanh toán thất bại thì được thử lại cho đến khi đơn hết hạn giữ chỗ.
    /// </summary>
    public async Task<PaymentDto> PayAsync(long orderId, PayRequest r, CancellationToken ct)
    {
        var userId = _current.RequireUserId();

        var outcome = r.Outcome?.Trim().ToLowerInvariant();
        if (outcome is not ("success" or "fail"))
            throw new BadRequestApiException("outcome phải là \"success\" hoặc \"fail\".",
                new Dictionary<string, string[]> { ["outcome"] = new[] { "Chỉ nhận success hoặc fail." } });

        var payment = await _repo.GetPaymentByOrderAsync(orderId, ct)
            ?? throw new ConflictApiException("Đơn chưa sẵn sàng thanh toán hoặc đã hết hạn giữ chỗ. Nếu vừa đặt vé, hãy thử lại sau vài giây.");

        if (payment.UserId != userId) throw new NotFoundApiException("Không tìm thấy giao dịch của đơn này.");
        if (payment.Status == "SUCCEEDED") return payment;     // gọi lặp: trả kết quả cũ
        if (payment.Status == "REFUNDED") throw new ConflictApiException("Giao dịch này đã được hoàn tiền.");

        if (outcome == "success")
        {
            var providerRef = $"MOCK-{orderId}-{Guid.NewGuid():N}";
            var paidAt = DateTime.UtcNow;
            if (!await _repo.MarkPaymentAsync(payment.Id, "SUCCEEDED", providerRef, paidAt, userId, ct))
                return await ResolveRaceAsync(orderId, ct);

            await _audit.LogAsync("PAYMENT_SUCCEEDED", "payments", payment.Id, null, new { orderId, payment.Amount, providerRef }, ct: ct);
            await _bus.PublishAsync(new PaymentSucceeded(orderId, payment.Id, payment.Amount, providerRef, paidAt), ct);
        }
        else
        {
            if (!await _repo.MarkPaymentAsync(payment.Id, "FAILED", null, null, userId, ct))
                return await ResolveRaceAsync(orderId, ct);

            await _audit.LogAsync("PAYMENT_FAILED", "payments", payment.Id, null, new { orderId }, ct: ct);
            await _bus.PublishAsync(new PaymentFailed(orderId, payment.Id, "Thanh toán giả lập: người dùng chọn thất bại"), ct);
        }

        return (await _repo.GetPaymentAsync(payment.Id, ct))!;
    }

    public Task<PagedResult<PaymentDto>> ListMineAsync(PaymentListQuery q, CancellationToken ct)
    {
        q.UserId = _current.RequireUserId();
        return _repo.ListPaymentsAsync(q, ct);
    }

    public Task<PagedResult<PaymentDto>> ListAllAsync(PaymentListQuery q, CancellationToken ct) => _repo.ListPaymentsAsync(q, ct);

    public async Task<PaymentDto> GetAsync(long id, CancellationToken ct)
    {
        var p = await _repo.GetPaymentAsync(id, ct) ?? throw new NotFoundApiException("Không tìm thấy giao dịch.");
        if (!_current.IsAdmin && p.UserId != _current.UserId) throw new NotFoundApiException("Không tìm thấy giao dịch.");
        return p;
    }

    public Task<PagedResult<InvoiceDto>> ListInvoicesMineAsync(PagedRequest q, CancellationToken ct) =>
        _repo.ListInvoicesAsync(_current.RequireUserId(), q, ct);

    public async Task<InvoiceDto> GetInvoiceAsync(long id, CancellationToken ct)
    {
        var i = await _repo.GetInvoiceAsync(id, ct) ?? throw new NotFoundApiException("Không tìm thấy hoá đơn.");
        if (!_current.IsAdmin && i.UserId != _current.UserId) throw new NotFoundApiException("Không tìm thấy hoá đơn.");
        return i;
    }

    // ==================== Được Consumer (RabbitMQ) gọi ====================
    /// <summary>Booking tạo đơn có phí: tạo sẵn giao dịch PENDING. Nhận trùng message vẫn chỉ tạo một dòng.</summary>
    public async Task CreatePendingAsync(OrderCreated m, CancellationToken ct)
    {
        if (m.Amount <= 0) return;   // đơn miễn phí không có thanh toán
        if (await _repo.GetPaymentByOrderAsync(m.OrderId, ct) is not null) return;

        var id = await _repo.InsertPendingPaymentAsync(m.OrderId, m.UserId, m.Amount, ct);
        await _audit.LogAsync("PAYMENT_CREATED", "payments", id, null, new { m.OrderId, m.Amount }, m.UserId, ct);
    }

    /// <summary>Đơn hết hạn hoặc bị huỷ: bỏ giao dịch chưa thu tiền.</summary>
    public async Task CancelUnpaidAsync(long orderId, CancellationToken ct)
    {
        var n = await _repo.DeleteUnpaidByOrderAsync(orderId, ct);
        if (n > 0) await _audit.LogAsync("PAYMENT_DISCARDED", "payments", orderId, null, new { orderId }, ct: ct);
    }

    /// <summary>Đơn có phí đã xác nhận: phát hành hoá đơn (chỉ một hoá đơn cho mỗi đơn).</summary>
    public async Task IssueInvoiceAsync(OrderConfirmed m, CancellationToken ct)
    {
        if (m.IsFree) return;
        if (await _repo.InvoiceExistsForOrderAsync(m.OrderId, ct)) return;

        var payment = await _repo.GetPaymentByOrderAsync(m.OrderId, ct);
        if (payment is null || payment.Status is not ("SUCCEEDED" or "REFUNDED"))
            throw new InvalidOperationException($"Đơn {m.OrderId} đã xác nhận nhưng chưa có thanh toán thành công.");   // MassTransit sẽ thử lại

        var id = await _repo.InsertInvoiceAsync(payment.Id, m.OrderId, payment.Amount, ct);
        await _audit.LogAsync("INVOICE_ISSUED", "invoices", id, null, new { m.OrderId, payment.Amount }, ct: ct);
    }

    /// <summary>Yêu cầu hoàn tiền: hoàn ngay (giả lập), rồi báo Ticketing gửi email xác nhận.</summary>
    public async Task RefundAsync(RefundRequested m, CancellationToken ct)
    {
        if (m.Amount <= 0) return;

        var payment = await _repo.GetPaymentByOrderAsync(m.OrderId, ct)
            ?? throw new InvalidOperationException($"Không có thanh toán cho đơn {m.OrderId} để hoàn tiền.");
        if (payment.Status is not ("SUCCEEDED" or "REFUNDED"))
            throw new InvalidOperationException($"Thanh toán của đơn {m.OrderId} đang ở trạng thái {payment.Status}, không hoàn được.");

        long? cancelId = m.TicketCancellationId > 0 ? m.TicketCancellationId : null;
        if (await _repo.RefundExistsAsync(payment.Id, cancelId, ct)) return;   // đã hoàn rồi

        var refunded = await _repo.SumRefundedAsync(payment.Id, ct);
        if (refunded + m.Amount > payment.Amount)
        {
            _logger.LogError("Hoàn tiền vượt số đã thu: đơn {OrderId}, đã hoàn {Refunded}, yêu cầu {Amount}, đã thu {Paid}",
                m.OrderId, refunded, m.Amount, payment.Amount);
            return;   // không thử lại vì lần sau vẫn vượt
        }

        var id = await _repo.InsertRefundDoneAsync(payment.Id, cancelId, m.Amount, m.Reason, ct);
        await _audit.LogAsync("REFUND_DONE", "refunds", id, null, new { m.OrderId, m.Amount, m.Reason }, ct: ct);
        await _bus.PublishAsync(new RefundCompleted(m.OrderId, payment.UserId, m.BuyerEmail, m.Amount), ct);
    }

    // ==================== Nội bộ ====================
    /// <summary>Hai yêu cầu thanh toán chạy cùng lúc: bên thua đọc lại kết quả của bên thắng.</summary>
    private async Task<PaymentDto> ResolveRaceAsync(long orderId, CancellationToken ct)
    {
        var p = await _repo.GetPaymentByOrderAsync(orderId, ct)
            ?? throw new ConflictApiException("Giao dịch không còn tồn tại (đơn có thể đã hết hạn).");
        if (p.Status == "SUCCEEDED") return p;
        throw new ConflictApiException("Trạng thái giao dịch vừa thay đổi, hãy tải lại.");
    }
}
