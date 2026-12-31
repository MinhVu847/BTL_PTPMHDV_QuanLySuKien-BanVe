using Dapper;
using EventTicketing.Shared.Data;
using EventTicketing.Shared.Paging;
using Payments.Api.Models;

namespace Payments.Api.Repositories;

/// <summary>Toàn bộ câu SQL của schema payments.</summary>
public class PaymentsRepository : BaseRepository
{
    private const string PaymentSelect =
        "SELECT p.id, p.order_id, p.user_id, p.amount, p.method, p.status, p.provider_ref, p.paid_at, p.created_at";

    private const string InvoiceSelect =
        @"SELECT i.id, i.payment_id, i.order_id, p.user_id, i.invoice_no, i.amount, i.issued_at, i.version";

    private static readonly Dictionary<string, string> PaymentSort = new(StringComparer.OrdinalIgnoreCase)
    {
        ["createdAt"] = "p.created_at",
        ["amount"] = "p.amount",
        ["status"] = "p.status",
        ["paidAt"] = "p.paid_at",
    };

    private static readonly Dictionary<string, string> InvoiceSort = new(StringComparer.OrdinalIgnoreCase)
    {
        ["issuedAt"] = "i.issued_at",
        ["amount"] = "i.amount",
        ["invoiceNo"] = "i.invoice_no",
    };

    private static readonly Dictionary<string, string> AuditSort = new(StringComparer.OrdinalIgnoreCase)
    {
        ["createdAt"] = "created_at",
        ["action"] = "action",
        ["entity"] = "entity",
    };

    public PaymentsRepository(IDbConnectionFactory db) : base(db) { }

    // ==================== Thanh toán ====================
    public Task<PaymentDto?> GetPaymentAsync(long id, CancellationToken ct = default) =>
        QueryFirstOrDefaultAsync<PaymentDto>($"{PaymentSelect} FROM payments.payments p WHERE p.id = @Id", new { Id = id }, ct);

    public Task<PaymentDto?> GetPaymentByOrderAsync(long orderId, CancellationToken ct = default) =>
        QueryFirstOrDefaultAsync<PaymentDto>($"{PaymentSelect} FROM payments.payments p WHERE p.order_id = @OrderId", new { OrderId = orderId }, ct);

    public Task<long> InsertPendingPaymentAsync(long orderId, long userId, decimal amount, CancellationToken ct = default) =>
        ExecuteScalarAsync<long>(@"INSERT INTO payments.payments (order_id, user_id, amount, method, status, created_by)
                                   OUTPUT INSERTED.id VALUES (@OrderId, @UserId, @Amount, N'MOCK', N'PENDING', @UserId)",
            new { OrderId = orderId, UserId = userId, Amount = amount }, ct)!;

    /// <summary>
    /// Chuyển PENDING hoặc FAILED sang trạng thái mới. Chỉ một lần gọi thắng được (điều kiện nằm trong WHERE),
    /// nên bấm thanh toán hai lần cùng lúc cũng không tạo hai kết quả.
    /// </summary>
    public async Task<bool> MarkPaymentAsync(long id, string newStatus, string? providerRef, DateTime? paidAt, long? by, CancellationToken ct = default) =>
        await ExecuteAsync(@"UPDATE payments.payments
                             SET status = @Status, provider_ref = @Ref, paid_at = @PaidAt,
                                 updated_at = SYSUTCDATETIME(), updated_by = @By
                             WHERE id = @Id AND status IN (N'PENDING', N'FAILED')",
            new { Id = id, Status = newStatus, Ref = providerRef, PaidAt = paidAt, By = by }, ct) > 0;

    /// <summary>Đơn hết hạn hoặc bị huỷ: xoá giao dịch chưa thu tiền. Giao dịch đã thành công không bao giờ bị xoá.</summary>
    public Task<int> DeleteUnpaidByOrderAsync(long orderId, CancellationToken ct = default) =>
        ExecuteAsync("DELETE FROM payments.payments WHERE order_id = @OrderId AND status IN (N'PENDING', N'FAILED')",
            new { OrderId = orderId }, ct);

    public Task<PagedResult<PaymentDto>> ListPaymentsAsync(PaymentListQuery q, CancellationToken ct = default) =>
        QueryPagedAsync<PaymentDto>(
            PaymentSelect,
            @"FROM payments.payments p
              WHERE (@UserId IS NULL OR p.user_id = @UserId)
                AND (@OrderId IS NULL OR p.order_id = @OrderId)
                AND (@Status IS NULL OR p.status = @Status)
                AND (@Q IS NULL OR p.provider_ref LIKE @Q)",
            new
            {
                q.UserId,
                q.OrderId,
                Status = string.IsNullOrWhiteSpace(q.Status) ? null : q.Status.Trim().ToUpperInvariant(),
                Q = SqlHelper.LikePattern(q.Q)
            },
            q, PaymentSort, "p.id DESC", ct);

    // ==================== Hoá đơn ====================
    public Task<InvoiceDto?> GetInvoiceAsync(long id, CancellationToken ct = default) =>
        QueryFirstOrDefaultAsync<InvoiceDto>(
            $"{InvoiceSelect} FROM payments.invoices i JOIN payments.payments p ON p.id = i.payment_id WHERE i.id = @Id",
            new { Id = id }, ct);

    public Task<bool> InvoiceExistsForOrderAsync(long orderId, CancellationToken ct = default) =>
        ExecuteScalarAsync<int>("SELECT COUNT(1) FROM payments.invoices WHERE order_id = @OrderId", new { OrderId = orderId }, ct)
            .ContinueWith(t => t.Result > 0, ct);

    /// <summary>Tạo hoá đơn, số hoá đơn dạng INV-năm-số thứ tự 6 chữ số (lấy từ id nên không bao giờ trùng).</summary>
    public Task<long> InsertInvoiceAsync(long paymentId, long orderId, decimal amount, CancellationToken ct = default) =>
        ExecuteScalarAsync<long>(@"
            DECLARE @id BIGINT;
            INSERT INTO payments.invoices (payment_id, order_id, invoice_no, amount, issued_at, version)
            VALUES (@PaymentId, @OrderId, @Temp, @Amount, SYSUTCDATETIME(), 1);
            SET @id = SCOPE_IDENTITY();
            UPDATE payments.invoices
            SET invoice_no = N'INV-' + CAST(YEAR(SYSUTCDATETIME()) AS NVARCHAR(4)) + N'-' + RIGHT(N'000000' + CAST(@id AS NVARCHAR(20)), 6)
            WHERE id = @id;
            SELECT @id;",
            new { PaymentId = paymentId, OrderId = orderId, Amount = amount, Temp = "TMP-" + Guid.NewGuid().ToString("N")[..20] }, ct)!;

    public Task<PagedResult<InvoiceDto>> ListInvoicesAsync(long? userId, PagedRequest q, CancellationToken ct = default) =>
        QueryPagedAsync<InvoiceDto>(
            InvoiceSelect,
            @"FROM payments.invoices i JOIN payments.payments p ON p.id = i.payment_id
              WHERE (@UserId IS NULL OR p.user_id = @UserId) AND (@Q IS NULL OR i.invoice_no LIKE @Q)",
            new { UserId = userId, Q = SqlHelper.LikePattern(q.Q) }, q, InvoiceSort, "i.id DESC", ct);

    // ==================== Hoàn tiền ====================
    public Task<decimal> SumRefundedAsync(long paymentId, CancellationToken ct = default) =>
        ExecuteScalarAsync<decimal>("SELECT ISNULL(SUM(amount), 0) FROM payments.refunds WHERE payment_id = @Id AND status = N'DONE'",
            new { Id = paymentId }, ct)!;

    /// <summary>Kiểm tra đã hoàn cho yêu cầu này chưa (để nhận trùng message vẫn chỉ hoàn một lần).</summary>
    public async Task<bool> RefundExistsAsync(long paymentId, long? ticketCancellationId, CancellationToken ct = default) =>
        await ExecuteScalarAsync<int>(
            @"SELECT COUNT(1) FROM payments.refunds
              WHERE payment_id = @PaymentId
                AND ((@CancelId IS NULL AND ticket_cancellation_id IS NULL) OR ticket_cancellation_id = @CancelId)",
            new { PaymentId = paymentId, CancelId = ticketCancellationId }, ct) > 0;

    /// <summary>Thanh toán giả lập nên hoàn tiền xong ngay: tạo dòng hoàn tiền DONE và đổi payment sang REFUNDED.</summary>
    public Task<long> InsertRefundDoneAsync(long paymentId, long? ticketCancellationId, decimal amount, string? reason, CancellationToken ct = default) =>
        InTransactionAsync(async (conn, tx) =>
        {
            var id = await conn.ExecuteScalarAsync<long>(
                @"INSERT INTO payments.refunds (payment_id, ticket_cancellation_id, amount, status, reason, processed_at)
                  OUTPUT INSERTED.id VALUES (@PaymentId, @CancelId, @Amount, N'DONE', @Reason, SYSUTCDATETIME())",
                new { PaymentId = paymentId, CancelId = ticketCancellationId, Amount = amount, Reason = reason }, tx);
            await conn.ExecuteAsync(
                @"UPDATE payments.payments SET status = N'REFUNDED', updated_at = SYSUTCDATETIME()
                  WHERE id = @Id AND status IN (N'SUCCEEDED', N'REFUNDED')", new { Id = paymentId }, tx);
            return id;
        }, ct);

    // ==================== Nhật ký ====================
    public Task<PagedResult<AuditLogDto>> ListAuditLogsAsync(PagedRequest q, CancellationToken ct = default) =>
        QueryPagedAsync<AuditLogDto>(
            "SELECT id, actor_id, action, entity, entity_id, old_value, new_value, ip_address, created_at",
            "FROM payments.audit_logs WHERE (@Q IS NULL OR action LIKE @Q OR entity LIKE @Q OR entity_id LIKE @Q)",
            new { Q = SqlHelper.LikePattern(q.Q) }, q, AuditSort, "id DESC", ct);
}
