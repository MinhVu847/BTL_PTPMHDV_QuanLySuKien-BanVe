using EventTicketing.Shared.Paging;

namespace Ticketing.Api.Models;

public class TicketListQuery : PagedRequest
{
    public string? Status { get; set; }
    public long? EventId { get; set; }
    public long? UserId { get; set; }
}

public class CheckInListQuery : PagedRequest
{
    public string? Result { get; set; }
}

public record CancelTicketRequest(string? Reason);

public record CheckInRequest(string? QrToken, long? EventId);

// ---- Dapper đọc vào các lớp này, nên phải là class có get/set ----
public class TicketDto
{
    public long Id { get; set; }
    public long OrderId { get; set; }
    public long EventId { get; set; }
    public long TicketTypeId { get; set; }
    public long UserId { get; set; }
    public string HolderName { get; set; } = "";
    public string BuyerEmail { get; set; } = "";
    public decimal Price { get; set; }
    public string QrToken { get; set; } = "";
    public string Status { get; set; } = "";
    public DateTime IssuedAt { get; set; }
    public DateTime? UsedAt { get; set; }
}

public class CheckInDto
{
    public long Id { get; set; }
    public long? TicketId { get; set; }
    public long EventId { get; set; }
    public long CheckedBy { get; set; }
    public string Result { get; set; } = "";
    public DateTime CheckedAt { get; set; }
    public string? HolderName { get; set; }
    public string? BuyerEmail { get; set; }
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

// ---- Kết quả trả về cho API ----
public class EventInfo
{
    public long Id { get; set; }
    public long ManagerId { get; set; }
    public string Title { get; set; } = "";
    public DateTime StartTime { get; set; }
    public DateTime EndTime { get; set; }
    public string Status { get; set; } = "";
    public string VenueName { get; set; } = "";
    public string? VenueAddress { get; set; }
}

public class TicketDetailDto
{
    public TicketDto Ticket { get; set; } = new();
    public EventInfo? Event { get; set; }
    public string? TicketTypeName { get; set; }
    /// <summary>Ảnh QR dạng data URI, gán thẳng vào thẻ img src.</summary>
    public string QrImage { get; set; } = "";
}

public class CancelTicketResult
{
    public TicketDto Ticket { get; set; } = new();
    public int RefundPercent { get; set; }
    public decimal RefundAmount { get; set; }
}

public class CheckInResult
{
    public bool Success { get; set; }
    public string Result { get; set; } = "";
    public string Message { get; set; } = "";
    public TicketDto? Ticket { get; set; }
}
