using EventTicketing.Shared.Paging;

namespace Payments.Api.Models;

/// <summary>outcome: "success" hoặc "fail" (thanh toán giả lập, người dùng tự chọn kết quả).</summary>
public record PayRequest(string? Outcome);

public class PaymentListQuery : PagedRequest
{
    public string? Status { get; set; }
    public long? OrderId { get; set; }
    public long? UserId { get; set; }
}

public class PaymentDto
{
    public long Id { get; set; }
    public long OrderId { get; set; }
    public long UserId { get; set; }
    public decimal Amount { get; set; }
    public string Method { get; set; } = "";
    public string Status { get; set; } = "";
    public string? ProviderRef { get; set; }
    public DateTime? PaidAt { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class InvoiceDto
{
    public long Id { get; set; }
    public long PaymentId { get; set; }
    public long OrderId { get; set; }
    public long UserId { get; set; }
    public string InvoiceNo { get; set; } = "";
    public decimal Amount { get; set; }
    public DateTime IssuedAt { get; set; }
    public int Version { get; set; }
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
