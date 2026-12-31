using EventTicketing.Shared.Paging;

namespace Ticketing.Api.Models;

public class NotificationListQuery : PagedRequest
{
    public string? Type { get; set; }
    public bool? IsRead { get; set; }
}

public class DeliveryListQuery : PagedRequest
{
    public string? Status { get; set; }
}

public record WebhookRequest(string? Url, bool? IsActive);

public class NotificationDto
{
    public long Id { get; set; }
    public long? EventId { get; set; }
    public long? TicketId { get; set; }
    public string Type { get; set; } = "";
    public string Subject { get; set; } = "";
    public string Body { get; set; } = "";
    public bool IsRead { get; set; }
    public DateTime? SentAt { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class PendingEmailDto
{
    public long Id { get; set; }
    public long? TicketId { get; set; }
    public string Type { get; set; } = "";
    public string RecipientEmail { get; set; } = "";
    public string Subject { get; set; } = "";
    public string Body { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

public class WebhookDto
{
    public long Id { get; set; }
    public long EventId { get; set; }
    public string Url { get; set; } = "";
    public string Secret { get; set; } = "";
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

public class WebhookDeliveryDto
{
    public long Id { get; set; }
    public long EndpointId { get; set; }
    public long? TicketId { get; set; }
    public string EventType { get; set; } = "";
    public string Payload { get; set; } = "";
    public string Status { get; set; } = "";
    public int Attempts { get; set; }
    public int? HttpStatus { get; set; }
    public DateTime? LastAttemptAt { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class DueDeliveryDto
{
    public long Id { get; set; }
    public string EventType { get; set; } = "";
    public string Payload { get; set; } = "";
    public int Attempts { get; set; }
    public string Url { get; set; } = "";
    public string Secret { get; set; } = "";
}
