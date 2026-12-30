using EventTicketing.Shared.Paging;

namespace Catalog.Api.Models;

// ---------- Dữ liệu client gửi lên ----------
public record EventRequest(long VenueId, string? Title, string? Description, DateTime StartTime, DateTime EndTime, string? BannerUrl);
public record CancelEventRequest(string? Reason);
/// <summary>Version chỉ cần khi sửa: gửi đúng version đã đọc để chống ghi đè lẫn nhau.</summary>
public record TicketTypeRequest(string? Name, decimal Price, int QuantityTotal, DateTime SaleStart, DateTime SaleEnd, int Version);
public record VenueRequest(string? Name, string? Address, string? City, int Capacity);

public class EventListQuery : PagedRequest
{
    public string? City { get; set; }
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public string? Status { get; set; }
}

// ---------- Dữ liệu trả về (cũng là lớp Dapper đọc từ SQL) ----------
public class EventDto
{
    public long Id { get; set; }
    public long VenueId { get; set; }
    public string VenueName { get; set; } = "";
    public string? VenueAddress { get; set; }
    public int VenueCapacity { get; set; }
    public string City { get; set; } = "";
    public long ManagerId { get; set; }
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public DateTime StartTime { get; set; }
    public DateTime EndTime { get; set; }
    public string Status { get; set; } = "";
    public string? BannerUrl { get; set; }
    public decimal? MinPrice { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class TicketTypeDto
{
    public long Id { get; set; }
    public long EventId { get; set; }
    public string Name { get; set; } = "";
    public decimal Price { get; set; }
    public int QuantityTotal { get; set; }
    public DateTime SaleStart { get; set; }
    public DateTime SaleEnd { get; set; }
    public int Version { get; set; }
}

/// <summary>Loại vé kèm thông tin sự kiện chứa nó (để kiểm tra quyền và trạng thái).</summary>
public class TicketTypeContext : TicketTypeDto
{
    public long ManagerId { get; set; }
    public string EventStatus { get; set; } = "";
    public DateTime EventStartTime { get; set; }
}

public class VenueDto
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string Address { get; set; } = "";
    public string City { get; set; } = "";
    public int Capacity { get; set; }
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

public record MessageResponse(string Message);
