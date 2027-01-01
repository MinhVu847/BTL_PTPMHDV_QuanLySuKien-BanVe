using Booking.Api.Models;
using Booking.Api.Repositories;
using EventTicketing.Shared.Auditing;
using EventTicketing.Shared.Contracts;
using EventTicketing.Shared.Messaging;
using EventTicketing.Shared.Paging;
using EventTicketing.Shared.Security;
using EventTicketing.Shared.Web;

namespace Booking.Api.Services;

public class OrderService
{
    private const int HoldMinutes = 10;        // giữ chỗ tối đa 10 phút
    private const int MaxPerOrder = 5;         // tối đa 5 vé một đơn
    private const int MaxPendingOrders = 3;    // mỗi người chỉ giữ chỗ tối đa 3 đơn chưa thanh toán (chống găm vé)

    private readonly BookingRepository _repo;
    private readonly IAuditLogger _audit;
    private readonly ICurrentUser _current;
    private readonly IMessagePublisher _bus;
    private readonly CatalogClient _catalog;
    private readonly ILogger<OrderService> _logger;

    public OrderService(BookingRepository repo, IAuditLogger audit, ICurrentUser current,
        IMessagePublisher bus, CatalogClient catalog, ILogger<OrderService> logger)
    {
        _repo = repo; _audit = audit; _current = current; _bus = bus; _catalog = catalog; _logger = logger;
    }

    // ==================== Đặt vé ====================
    public async Task<OrderDto> CreateAsync(CreateOrderRequest r, CancellationToken ct)
    {
        var userId = _current.RequireUserId();

        var errors = new ValidationErrors();
        if (r.TicketTypeId <= 0) errors.Add("ticketTypeId", "Chưa chọn loại vé.");
        if (r.Quantity < 1 || r.Quantity > MaxPerOrder) errors.Add("quantity", $"Mỗi đơn từ 1 đến {MaxPerOrder} vé.");
        errors.Required("buyerName", r.BuyerName, 150).ThrowIfAny();

        var email = _current.Email ?? throw new BadRequestApiException("Tài khoản không có email, hãy đăng nhập lại.");

        if (await _repo.CountActivePendingAsync(userId, ct) >= MaxPendingOrders)
            throw new ConflictApiException($"Bạn đang giữ chỗ {MaxPendingOrders} đơn chưa thanh toán. Hãy thanh toán hoặc huỷ bớt.");

        var hold = DateTime.UtcNow.AddMinutes(HoldMinutes);
        var order = await _repo.CreateOrderAsync(userId, email, r.TicketTypeId, r.Quantity, r.BuyerName!.Trim(), hold, ct)
            ?? throw await ExplainReserveFailureAsync(r.TicketTypeId, r.Quantity, ct);

        await _audit.LogAsync("ORDER_CREATED", "orders", order.Id, null,
            new { order.TicketTypeId, order.Quantity, order.TotalAmount, order.Status }, ct: ct);

        if (order.Status == "CONFIRMED")
            await PublishConfirmedAsync(order, isFree: true, ct);          // vé miễn phí: xác nhận ngay
        else
            await _bus.PublishAsync(new OrderCreated(order.Id, order.UserId, order.TotalAmount, order.HoldExpiresAt), ct);

        return order;
    }

    // ==================== Huỷ đơn đang giữ chỗ ====================
    public async Task<OrderDto> CancelAsync(long id, CancellationToken ct)
    {
        var order = await GetOwnedAsync(id, ct);
        if (order.Status != "PENDING")
            throw new ConflictApiException("Chỉ huỷ được đơn đang giữ chỗ (chưa thanh toán). Đơn đã thanh toán hãy huỷ từng vé.");

        if (!await _repo.ReleaseOrderAsync(id, "CANCELLED", false, ct))
            throw new ConflictApiException("Trạng thái đơn vừa thay đổi, hãy tải lại.");

        await _audit.LogAsync("ORDER_CANCELLED", "orders", id, new { status = "PENDING" }, new { status = "CANCELLED" }, ct: ct);
        await _bus.PublishAsync(new OrderExpired(id), ct);   // Payments huỷ giao dịch đang chờ
        return (await _repo.GetOrderAsync(id, ct))!;
    }

    // ==================== Xem ====================
    public async Task<OrderDto> GetAsync(long id, CancellationToken ct) => await GetOwnedAsync(id, ct);

    public Task<PagedResult<OrderDto>> ListMineAsync(OrderListQuery q, CancellationToken ct)
    {
        q.UserId = _current.RequireUserId();
        q.EventId = null;
        return _repo.ListOrdersAsync(q, ct);
    }

    public async Task<PagedResult<OrderDto>> ListByEventAsync(long eventId, OrderListQuery q, CancellationToken ct)
    {
        if (!_current.IsAdmin)
        {
            var managerId = await _catalog.GetManagerIdAsync(eventId, ct)
                ?? throw new NotFoundApiException("Không tìm thấy sự kiện.");
            if (managerId != _current.UserId)
                throw new ForbiddenApiException("Bạn chỉ xem được đơn của sự kiện do mình tạo.");
        }
        q.EventId = eventId;
        q.UserId = null;
        return await _repo.ListOrdersAsync(q, ct);
    }

    public Task<PagedResult<OrderDto>> ListAllAsync(OrderListQuery q, CancellationToken ct) => _repo.ListOrdersAsync(q, ct);

    public async Task<AvailabilityDto> GetAvailabilityAsync(long ticketTypeId, CancellationToken ct)
    {
        var inv = await _repo.GetInventoryAsync(ticketTypeId, ct)
            ?? throw new NotFoundApiException("Không tìm thấy loại vé.");

        var now = DateTime.UtcNow;
        string? reason = null;
        if (inv.EventStatus != "OPEN") reason = "Sự kiện chưa mở bán hoặc đã đóng bán.";
        else if (now < inv.SaleStart) reason = "Chưa đến thời gian bán vé.";
        else if (now >= inv.SaleEnd) reason = "Đã hết thời gian bán vé.";
        else if (inv.AvailableQty <= 0) reason = "Đã hết vé.";

        return new AvailabilityDto
        {
            TicketTypeId = ticketTypeId, TotalQty = inv.TotalQty, AvailableQty = inv.AvailableQty,
            OnSale = reason is null, Reason = reason
        };
    }

    // ==================== Được Consumer (RabbitMQ) và job nền gọi ====================
    /// <summary>Payments báo thanh toán thành công. Gọi lặp lại nhiều lần vẫn chỉ xác nhận một lần.</summary>
    public async Task ConfirmPaidAsync(PaymentSucceeded m, CancellationToken ct)
    {
        var order = await _repo.GetOrderAsync(m.OrderId, ct);
        if (order is null)
        {
            _logger.LogWarning("Nhận PaymentSucceeded cho đơn không tồn tại {OrderId}", m.OrderId);
            return;
        }
        if (order.Status == "CONFIRMED") return;   // đã xử lý rồi

        if (await _repo.ConfirmOrderAsync(order.Id, ct))
        {
            order.Status = "CONFIRMED";
            await _audit.LogAsync("ORDER_CONFIRMED", "orders", order.Id, null, new { m.PaymentId, m.ProviderRef }, ct: ct);
            await PublishConfirmedAsync(order, isFree: false, ct);
        }
        else
        {
            // Đơn đã hết hạn hoặc bị huỷ mà tiền vẫn về: không xác nhận, yêu cầu hoàn tiền.
            _logger.LogWarning("Thanh toán đến muộn cho đơn {OrderId} (trạng thái {Status}), yêu cầu hoàn tiền", order.Id, order.Status);
            await _audit.LogAsync("LATE_PAYMENT", "orders", order.Id, new { order.Status }, new { m.PaymentId, m.Amount }, ct: ct);
            await _bus.PublishAsync(new RefundRequested(order.Id, 0, m.Amount, order.BuyerEmail, "LATE_PAYMENT"), ct);
        }
    }

    /// <summary>
    /// Ticketing báo một vé đã bị huỷ (người dùng huỷ hoặc sự kiện bị huỷ): ghi nhận, trả vé về kho,
    /// rồi nhờ Payments hoàn tiền nếu có tiền phải hoàn. Nhận trùng message vẫn chỉ xử lý một lần.
    /// </summary>
    public async Task ApplyTicketCancelledAsync(TicketCancelled m, CancellationToken ct)
    {
        var reason = m.Reason == "EVENT_CANCELLED" ? "EVENT_CANCELLED" : "USER";
        var result = await _repo.ApplyTicketCancellationAsync(m.OrderId, m.TicketId, m.RefundPercent, m.RefundAmount,
            reason, m.CancelledBy, ct);

        if (result is null)
        {
            _logger.LogWarning("Bỏ qua TicketCancelled: đơn {OrderId} không tồn tại hoặc đã huỷ hết vé (vé {TicketId})", m.OrderId, m.TicketId);
            return;
        }
        if (result.Duplicate) return;

        await _audit.LogAsync("TICKET_CANCELLATION_RECORDED", "orders", m.OrderId, null,
            new { m.TicketId, m.RefundPercent, m.RefundAmount, reason }, m.CancelledBy, ct);

        if (m.RefundAmount > 0)
            await _bus.PublishAsync(new RefundRequested(m.OrderId, result.CancellationId, m.RefundAmount,
                result.BuyerEmail, reason), ct);
    }

    /// <summary>Quét và nhả các đơn giữ chỗ quá 10 phút. Trả về số đơn đã nhả.</summary>
    public async Task<int> ReleaseExpiredAsync(CancellationToken ct)
    {
        var ids = await _repo.GetExpiredPendingIdsAsync(200, ct);
        var count = 0;
        foreach (var id in ids)
            if (await ReleaseAsync(id, "EXPIRED", onlyIfExpired: true, ct)) count++;
        return count;
    }

    /// <summary>Sự kiện bị huỷ: huỷ mọi đơn đang giữ chỗ của sự kiện đó.</summary>
    public async Task CancelPendingOfEventAsync(long eventId, CancellationToken ct)
    {
        foreach (var id in await _repo.GetPendingIdsByEventAsync(eventId, ct))
            await ReleaseAsync(id, "CANCELLED", onlyIfExpired: false, ct);
    }

    // ==================== Nội bộ ====================
    private async Task<bool> ReleaseAsync(long orderId, string status, bool onlyIfExpired, CancellationToken ct)
    {
        if (!await _repo.ReleaseOrderAsync(orderId, status, onlyIfExpired, ct)) return false;

        await _audit.LogAsync(status == "EXPIRED" ? "ORDER_EXPIRED" : "ORDER_CANCELLED", "orders", orderId,
            new { status = "PENDING" }, new { status }, ct: ct);
        await _bus.PublishAsync(new OrderExpired(orderId), ct);
        return true;
    }

    private Task PublishConfirmedAsync(OrderDto o, bool isFree, CancellationToken ct) =>
        _bus.PublishAsync(new OrderConfirmed(o.Id, o.UserId, o.EventId, o.TicketTypeId, o.Quantity,
            o.UnitPrice, o.BuyerName, o.BuyerEmail, isFree), ct);

    /// <summary>Chủ đơn hoặc Admin mới xem và thao tác được đơn. Người khác nhận 404 (không lộ đơn có tồn tại).</summary>
    private async Task<OrderDto> GetOwnedAsync(long id, CancellationToken ct)
    {
        var order = await _repo.GetOrderAsync(id, ct) ?? throw new NotFoundApiException("Không tìm thấy đơn hàng.");
        if (!_current.IsAdmin && order.UserId != _current.UserId)
            throw new NotFoundApiException("Không tìm thấy đơn hàng.");
        return order;
    }

    /// <summary>Giải thích vì sao không giữ được vé, để người dùng biết phải làm gì.</summary>
    private async Task<Exception> ExplainReserveFailureAsync(long ticketTypeId, int quantity, CancellationToken ct)
    {
        var inv = await _repo.GetInventoryAsync(ticketTypeId, ct);
        if (inv is null) return new NotFoundApiException("Không tìm thấy loại vé.");

        var now = DateTime.UtcNow;
        if (inv.EventStatus != "OPEN") return new ConflictApiException("Sự kiện chưa mở bán hoặc đã đóng bán.");
        if (now < inv.SaleStart) return new ConflictApiException("Chưa đến thời gian bán vé.");
        if (now >= inv.SaleEnd) return new ConflictApiException("Đã hết thời gian bán vé.");
        return new ConflictApiException(inv.AvailableQty <= 0
            ? "Loại vé này đã hết."
            : $"Không đủ vé. Chỉ còn {inv.AvailableQty} vé, bạn chọn {quantity}.");
    }
}
