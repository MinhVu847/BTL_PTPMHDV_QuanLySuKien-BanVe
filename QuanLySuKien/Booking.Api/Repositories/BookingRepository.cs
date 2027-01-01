using Booking.Api.Models;
using Dapper;
using EventTicketing.Shared.Contracts;
using EventTicketing.Shared.Data;
using EventTicketing.Shared.Paging;

namespace Booking.Api.Repositories;

/// <summary>Toàn bộ câu SQL của schema booking.</summary>
public class BookingRepository : BaseRepository
{
    private const string OrderSelect = @"SELECT o.id, o.user_id, o.event_id, o.ticket_type_id, o.quantity, o.cancelled_qty,
        o.unit_price, o.total_amount, o.buyer_name, o.buyer_email, o.status, o.hold_expires_at, o.created_at";

    private static readonly Dictionary<string, string> OrderSort = new(StringComparer.OrdinalIgnoreCase)
    {
        ["createdAt"] = "o.created_at",
        ["totalAmount"] = "o.total_amount",
        ["status"] = "o.status",
        ["quantity"] = "o.quantity",
    };

    private static readonly Dictionary<string, string> AuditSort = new(StringComparer.OrdinalIgnoreCase)
    {
        ["createdAt"] = "created_at",
        ["action"] = "action",
        ["entity"] = "entity",
    };

    public BookingRepository(IDbConnectionFactory db) : base(db) { }

    // ==================== Kho vé ====================
    public Task<InventoryDto?> GetInventoryAsync(long ticketTypeId, CancellationToken ct = default) =>
        QueryFirstOrDefaultAsync<InventoryDto>(
            @"SELECT ticket_type_id, event_id, event_status, price, sale_start, sale_end, total_qty, available_qty
              FROM booking.ticket_inventories WHERE ticket_type_id = @Id", new { Id = ticketTypeId }, ct);

    /// <summary>
    /// Giữ chỗ và tạo đơn trong MỘT transaction.
    /// Chống bán quá số vé: lệnh UPDATE chỉ thành công khi còn đủ vé (available_qty >= số mua),
    /// SQL Server khoá dòng nên hai người mua cùng lúc không thể làm số vé âm.
    /// Trả về null nếu không giữ được (hết vé, chưa mở bán...).
    /// </summary>
    public Task<OrderDto?> CreateOrderAsync(long userId, string buyerEmail, long ticketTypeId, int quantity,
        string buyerName, DateTime holdExpiresAt, CancellationToken ct = default) =>
        InTransactionAsync<OrderDto?>(async (conn, tx) =>
        {
            var reserved = await conn.QueryFirstOrDefaultAsync<ReservedRow>(
                @"UPDATE booking.ticket_inventories
                  SET available_qty = available_qty - @Qty, updated_at = SYSUTCDATETIME()
                  OUTPUT INSERTED.event_id, INSERTED.price
                  WHERE ticket_type_id = @Id AND available_qty >= @Qty AND event_status = N'OPEN'
                    AND sale_start <= SYSUTCDATETIME() AND sale_end > SYSUTCDATETIME()",
                new { Id = ticketTypeId, Qty = quantity }, tx);
            if (reserved is null) return null;

            var isFree = reserved.Price == 0;
            var orderId = await conn.ExecuteScalarAsync<long>(
                @"INSERT INTO booking.orders (user_id, event_id, ticket_type_id, quantity, unit_price, total_amount,
                                              buyer_name, buyer_email, status, hold_expires_at, created_by)
                  OUTPUT INSERTED.id
                  VALUES (@UserId, @EventId, @TicketTypeId, @Qty, @Price, @Total, @BuyerName, @BuyerEmail,
                          @Status, @Hold, @UserId)",
                new
                {
                    UserId = userId, reserved.EventId, TicketTypeId = ticketTypeId, Qty = quantity,
                    reserved.Price, Total = reserved.Price * quantity, BuyerName = buyerName, BuyerEmail = buyerEmail,
                    Status = isFree ? "CONFIRMED" : "PENDING", Hold = holdExpiresAt
                }, tx);

            return await conn.QueryFirstAsync<OrderDto>($"{OrderSelect} FROM booking.orders o WHERE o.id = @Id",
                new { Id = orderId }, tx);
        }, ct);

    /// <summary>
    /// Đổi đơn PENDING sang EXPIRED hoặc CANCELLED và trả vé về kho. Trả về false nếu đơn không còn PENDING
    /// (đã xử lý rồi), nên gọi lặp lại vẫn an toàn.
    /// </summary>
    public Task<bool> ReleaseOrderAsync(long orderId, string newStatus, bool onlyIfExpired, CancellationToken ct = default) =>
        InTransactionAsync(async (conn, tx) =>
        {
            var released = await conn.QueryFirstOrDefaultAsync<ReleasedRow>(
                @"UPDATE booking.orders SET status = @New, updated_at = SYSUTCDATETIME()
                  OUTPUT INSERTED.ticket_type_id, INSERTED.quantity
                  WHERE id = @Id AND status = N'PENDING' AND (@OnlyExpired = 0 OR hold_expires_at <= SYSUTCDATETIME())",
                new { Id = orderId, New = newStatus, OnlyExpired = onlyIfExpired ? 1 : 0 }, tx);
            if (released is null) return false;

            await conn.ExecuteAsync(
                @"UPDATE booking.ticket_inventories SET available_qty = available_qty + @Qty, updated_at = SYSUTCDATETIME()
                  WHERE ticket_type_id = @Id", new { Id = released.TicketTypeId, Qty = released.Quantity }, tx);
            return true;
        }, ct);

    public async Task<bool> ConfirmOrderAsync(long orderId, CancellationToken ct = default) =>
        await ExecuteAsync(@"UPDATE booking.orders SET status = N'CONFIRMED', updated_at = SYSUTCDATETIME()
                             WHERE id = @Id AND status = N'PENDING'", new { Id = orderId }, ct) > 0;

    public Task<IReadOnlyList<long>> GetExpiredPendingIdsAsync(int limit, CancellationToken ct = default) =>
        QueryAsync<long>(@"SELECT TOP (@Limit) id FROM booking.orders
                           WHERE status = N'PENDING' AND hold_expires_at <= SYSUTCDATETIME() ORDER BY hold_expires_at",
            new { Limit = limit }, ct);

    public Task<IReadOnlyList<long>> GetPendingIdsByEventAsync(long eventId, CancellationToken ct = default) =>
        QueryAsync<long>("SELECT id FROM booking.orders WHERE event_id = @EventId AND status = N'PENDING'",
            new { EventId = eventId }, ct);

    public Task<int> CountActivePendingAsync(long userId, CancellationToken ct = default) =>
        ExecuteScalarAsync<int>(@"SELECT COUNT(1) FROM booking.orders
                                  WHERE user_id = @UserId AND status = N'PENDING' AND hold_expires_at > SYSUTCDATETIME()",
            new { UserId = userId }, ct);

    // ==================== Đơn hàng ====================
    public Task<OrderDto?> GetOrderAsync(long id, CancellationToken ct = default) =>
        QueryFirstOrDefaultAsync<OrderDto>($"{OrderSelect} FROM booking.orders o WHERE o.id = @Id", new { Id = id }, ct);

    public Task<PagedResult<OrderDto>> ListOrdersAsync(OrderListQuery q, CancellationToken ct = default) =>
        QueryPagedAsync<OrderDto>(
            OrderSelect,
            @"FROM booking.orders o
              WHERE (@UserId IS NULL OR o.user_id = @UserId)
                AND (@EventId IS NULL OR o.event_id = @EventId)
                AND (@Status IS NULL OR o.status = @Status)
                AND (@Q IS NULL OR o.buyer_name LIKE @Q OR o.buyer_email LIKE @Q)",
            new
            {
                q.UserId,
                q.EventId,
                Status = string.IsNullOrWhiteSpace(q.Status) ? null : q.Status.Trim().ToUpperInvariant(),
                Q = SqlHelper.LikePattern(q.Q)
            },
            q, OrderSort, "o.id DESC", ct);

    // ==================== Đồng bộ từ Catalog (qua RabbitMQ) ====================
    /// <summary>Trả về: inserted, updated, deleted hoặc rejected (giảm tổng vé xuống thấp hơn số đã bán).</summary>
    public Task<string> UpsertInventoryAsync(TicketTypeChanged m, CancellationToken ct = default) =>
        InTransactionAsync(async (conn, tx) =>
        {
            if (m.IsDeleted)
            {
                await conn.ExecuteAsync(
                    "UPDATE booking.ticket_inventories SET available_qty = 0, updated_at = SYSUTCDATETIME() WHERE ticket_type_id = @Id",
                    new { Id = m.TicketTypeId }, tx);
                return "deleted";
            }

            var p = new
            {
                Id = m.TicketTypeId, m.EventId, m.EventStatus, m.Price, m.SaleStart, m.SaleEnd, Total = m.QuantityTotal
            };

            // Đổi tổng vé thì số vé còn lại đổi theo; không cho giảm tổng vé xuống thấp hơn số đã bán.
            var updated = await conn.ExecuteAsync(
                @"UPDATE booking.ticket_inventories
                  SET event_id = @EventId, event_status = @EventStatus, price = @Price,
                      sale_start = @SaleStart, sale_end = @SaleEnd,
                      available_qty = available_qty + (@Total - total_qty), total_qty = @Total,
                      updated_at = SYSUTCDATETIME()
                  WHERE ticket_type_id = @Id AND available_qty + (@Total - total_qty) >= 0", p, tx);
            if (updated > 0) return "updated";

            var exists = await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(1) FROM booking.ticket_inventories WHERE ticket_type_id = @Id", p, tx);
            if (exists > 0) return "rejected";

            await conn.ExecuteAsync(
                @"INSERT INTO booking.ticket_inventories
                    (ticket_type_id, event_id, event_status, price, sale_start, sale_end, total_qty, available_qty)
                  VALUES (@Id, @EventId, @EventStatus, @Price, @SaleStart, @SaleEnd, @Total, @Total)", p, tx);
            return "inserted";
        }, ct);

    public Task<int> UpdateEventStatusAsync(long eventId, string status, CancellationToken ct = default) =>
        ExecuteAsync("UPDATE booking.ticket_inventories SET event_status = @Status, updated_at = SYSUTCDATETIME() WHERE event_id = @EventId",
            new { EventId = eventId, Status = status }, ct);

    // ==================== Huỷ vé ====================
    private class OrderLockRow
    {
        public long Id { get; set; }
        public long TicketTypeId { get; set; }
        public int Quantity { get; set; }
        public int CancelledQty { get; set; }
        public string BuyerEmail { get; set; } = "";
    }

    /// <summary>
    /// Ghi nhận một vé bị huỷ, trong MỘT transaction: tạo dòng ticket_cancellations, tăng cancelled_qty,
    /// trả 1 vé về kho. Khoá dòng đơn hàng nên hai message cùng lúc không làm lệch số lượng.
    /// Nhận trùng message (cùng ticketId) thì không làm gì và trả Duplicate = true.
    /// Trả về null nếu đơn không tồn tại hoặc đã huỷ hết vé.
    /// </summary>
    public Task<CancellationApplied?> ApplyTicketCancellationAsync(long orderId, long ticketId, int refundPercent,
        decimal refundAmount, string reason, long? requestedBy, CancellationToken ct = default) =>
        InTransactionAsync<CancellationApplied?>(async (conn, tx) =>
        {
            var order = await conn.QueryFirstOrDefaultAsync<OrderLockRow>(
                @"SELECT id, ticket_type_id, quantity, cancelled_qty, buyer_email
                  FROM booking.orders WITH (UPDLOCK, ROWLOCK) WHERE id = @OrderId", new { OrderId = orderId }, tx);
            if (order is null || order.CancelledQty >= order.Quantity) return null;

            var existing = await conn.ExecuteScalarAsync<long?>(
                "SELECT id FROM booking.ticket_cancellations WHERE ticket_id = @TicketId", new { TicketId = ticketId }, tx);
            if (existing is not null)
                return new CancellationApplied { CancellationId = existing.Value, BuyerEmail = order.BuyerEmail, Duplicate = true };

            var id = await conn.ExecuteScalarAsync<long>(
                @"INSERT INTO booking.ticket_cancellations (order_id, ticket_id, refund_percent, refund_amount, reason, requested_by)
                  OUTPUT INSERTED.id VALUES (@OrderId, @TicketId, @Percent, @Amount, @Reason, @By)",
                new { OrderId = orderId, TicketId = ticketId, Percent = refundPercent, Amount = refundAmount, Reason = reason, By = requestedBy }, tx);

            await conn.ExecuteAsync(
                @"UPDATE booking.orders
                  SET cancelled_qty = cancelled_qty + 1,
                      status = CASE WHEN cancelled_qty + 1 >= quantity THEN N'CANCELLED' ELSE status END,
                      updated_at = SYSUTCDATETIME()
                  WHERE id = @OrderId", new { OrderId = orderId }, tx);

            await conn.ExecuteAsync(
                @"UPDATE booking.ticket_inventories SET available_qty = available_qty + 1, updated_at = SYSUTCDATETIME()
                  WHERE ticket_type_id = @TypeId AND available_qty < total_qty", new { TypeId = order.TicketTypeId }, tx);

            return new CancellationApplied { CancellationId = id, BuyerEmail = order.BuyerEmail, Duplicate = false };
        }, ct);

    // ==================== Nhật ký ====================
    public Task<PagedResult<AuditLogDto>> ListAuditLogsAsync(PagedRequest q, CancellationToken ct = default) =>
        QueryPagedAsync<AuditLogDto>(
            "SELECT id, actor_id, action, entity, entity_id, old_value, new_value, ip_address, created_at",
            "FROM booking.audit_logs WHERE (@Q IS NULL OR action LIKE @Q OR entity LIKE @Q OR entity_id LIKE @Q)",
            new { Q = SqlHelper.LikePattern(q.Q) }, q, AuditSort, "id DESC", ct);
}

public class CancellationApplied
{
    public long CancellationId { get; set; }
    public string BuyerEmail { get; set; } = "";
    public bool Duplicate { get; set; }
}
