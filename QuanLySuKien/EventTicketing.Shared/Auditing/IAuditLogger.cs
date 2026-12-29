namespace EventTicketing.Shared.Auditing;

/// <summary>Ghi nhật ký thao tác nhạy cảm vào bảng audit_logs của schema service đó.</summary>
public interface IAuditLogger
{
    /// <param name="action">Ví dụ: LOGIN, CREATE, UPDATE, DELETE, LOCK, CANCEL, REFUND, CHECK_IN</param>
    /// <param name="entity">Tên đối tượng, ví dụ: "ticket_types"</param>
    Task LogAsync(string action, string entity, object? entityId = null,
        object? oldValue = null, object? newValue = null, long? actorId = null,
        CancellationToken ct = default);
}
