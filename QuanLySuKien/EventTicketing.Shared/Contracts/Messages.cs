namespace EventTicketing.Shared.Contracts;

// 12 message của hệ thống (xem mục 10.2 tài liệu Sprint 2). Tên ở thì quá khứ: việc đã xảy ra.

// ----- Catalog gửi -----
public record TicketTypeChanged(long TicketTypeId, long EventId, decimal Price, int QuantityTotal,
    DateTime SaleStart, DateTime SaleEnd, bool IsDeleted, int Version, string EventStatus);

public record EventChanged(long EventId, long ManagerId, string Title, DateTime StartTime, DateTime EndTime, string Status);

public record EventCancelled(long EventId, long CancelledBy, DateTime CancelledAt);

// ----- Booking gửi -----
public record OrderCreated(long OrderId, long UserId, decimal Amount, DateTime HoldExpiresAt);

public record OrderConfirmed(long OrderId, long UserId, long EventId, long TicketTypeId, int Quantity,
    decimal UnitPrice, string BuyerName, string BuyerEmail, bool IsFree);

public record OrderExpired(long OrderId);

public record RefundRequested(long OrderId, long TicketCancellationId, decimal Amount, string BuyerEmail, string Reason);

// ----- Payments gửi -----
public record PaymentSucceeded(long OrderId, long PaymentId, decimal Amount, string ProviderRef, DateTime PaidAt);

public record PaymentFailed(long OrderId, long PaymentId, string Reason);

public record RefundCompleted(long OrderId, long UserId, string BuyerEmail, decimal Amount);

// ----- Ticketing gửi -----
public record TicketCancelled(long TicketId, long OrderId, long EventId, long TicketTypeId, decimal Price,
    int RefundPercent, decimal RefundAmount, string Reason, long CancelledBy);

// ----- Identity gửi -----
public record PasswordResetRequested(long UserId, string Email, string ResetLink, DateTime ExpiresAt);
