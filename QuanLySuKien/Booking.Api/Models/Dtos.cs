using EventTicketing.Shared.Paging;

namespace Booking.Api.Models;

public record CreateOrderRequest(long TicketTypeId, int Quantity, string? BuyerName);

public class OrderListQuery : PagedRequest
{
    public string? Status { get; set; }
    public long? EventId { get; set; }
    public long? UserId { get; set; }
}

public class OrderDto
{
    public long Id { get; set; }
    public long UserId { get; set; }
    public long EventId { get; set; }
    public long TicketTypeId { get; set; }
    public int Quantity { get; set; }
    public int CancelledQty { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal TotalAmount { get; set; }
    public string BuyerName { get; set; } = "";
    public string BuyerEmail { get; set; } = "";
    public string Status { get; set; } = "";
    public DateTime HoldExpiresAt { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class InventoryDto
{
    public long TicketTypeId { get; set; }
    public long EventId { get; set; }
    public string EventStatus { get; set; } = "";
    public decimal Price { get; set; }
    public DateTime SaleStart { get; set; }
    public DateTime SaleEnd { get; set; }
    public int TotalQty { get; set; }
    public int AvailableQty { get; set; }
}

public class AvailabilityDto
{
    public long TicketTypeId { get; set; }
    public int TotalQty { get; set; }
    public int AvailableQty { get; set; }
    public bool OnSale { get; set; }
    public string? Reason { get; set; }
}

public class AuditLogDto
{
    public long Id { get; set; }
    public long? ActorId { get; set; }
    public string Action { get; set; } = "";
    public string Entity { get; set; } = "";
    public string? EntityId { get; set; }
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }
    public string? IpAddress { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>Dòng trả về khi giữ chỗ thành công (giá và sự kiện lấy cùng lúc với việc trừ kho).</summary>
public class ReservedRow
{
    public long EventId { get; set; }
    public decimal Price { get; set; }
}

public class ReleasedRow
{
    public long TicketTypeId { get; set; }
    public int Quantity { get; set; }
}
