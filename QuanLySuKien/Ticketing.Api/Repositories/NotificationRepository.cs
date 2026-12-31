using Dapper;
using EventTicketing.Shared.Data;
using EventTicketing.Shared.Paging;
using Ticketing.Api.Models;

namespace Ticketing.Api.Repositories;

/// <summary>SQL của thông báo, email, webhook và bảng tổng hợp sự kiện.</summary>
public class NotificationRepository : BaseRepository
{
    private static readonly Dictionary<string, string> NotifSort = new(StringComparer.OrdinalIgnoreCase)
    {
        ["createdAt"] = "created_at",
        ["type"] = "type",
        ["isRead"] = "is_read",
    };

    private static readonly Dictionary<string, string> DeliverySort = new(StringComparer.OrdinalIgnoreCase)
    {
        ["createdAt"] = "d.created_at",
        ["status"] = "d.status",
        ["attempts"] = "d.attempts",
    };

    public NotificationRepository(IDbConnectionFactory db) : base(db) { }

    // ==================== Vé của một đơn ====================
    public Task<IReadOnlyList<TicketDto>> GetTicketsByOrderAsync(long orderId, CancellationToken ct = default) =>
        QueryAsync<TicketDto>(
            @"SELECT id, order_id, event_id, ticket_type_id, user_id, holder_name, buyer_email, price, qr_token, status, issued_at, used_at
              FROM ticketing.tickets WHERE order_id = @OrderId ORDER BY id", new { OrderId = orderId }, ct);

    // ==================== Thông báo ====================
    /// <summary>EMAIL vào hàng chờ (PENDING), INAPP coi như đã gửi.</summary>
    public Task<long> InsertNotificationAsync(long userId, long? eventId, long? ticketId, string type, string channel,
        string? email, string subject, string body, CancellationToken ct = default) =>
        ExecuteScalarAsync<long>(
            @"INSERT INTO ticketing.notifications
                (user_id, event_id, ticket_id, type, channel, recipient_email, subject, body, status, sent_at, is_read)
              OUTPUT INSERTED.id
              VALUES (@UserId, @EventId, @TicketId, @Type, @Channel, @Email, @Subject, @Body,
                      CASE WHEN @Channel = N'INAPP' THEN N'SENT' ELSE N'PENDING' END,
                      CASE WHEN @Channel = N'INAPP' THEN SYSUTCDATETIME() ELSE NULL END, 0)",
            new
            {
                UserId = userId, EventId = eventId, TicketId = ticketId, Type = type, Channel = channel,
                Email = email, Subject = Truncate(subject, 200), Body = body
            }, ct)!;

    public Task<PagedResult<NotificationDto>> ListInAppAsync(long userId, NotificationListQuery q, CancellationToken ct = default) =>
        QueryPagedAsync<NotificationDto>(
            "SELECT id, event_id, ticket_id, type, subject, body, is_read, sent_at, created_at",
            @"FROM ticketing.notifications
              WHERE user_id = @UserId AND channel = N'INAPP'
                AND (@Type IS NULL OR type = @Type)
                AND (@IsRead IS NULL OR is_read = @IsRead)
                AND (@Q IS NULL OR subject LIKE @Q OR body LIKE @Q)",
            new
            {
                UserId = userId,
                Type = string.IsNullOrWhiteSpace(q.Type) ? null : q.Type.Trim().ToUpperInvariant(),
                q.IsRead,
                Q = SqlHelper.LikePattern(q.Q)
            },
            q, NotifSort, "id DESC", ct);

    public Task<int> UnreadCountAsync(long userId, CancellationToken ct = default) =>
        ExecuteScalarAsync<int>(
            "SELECT COUNT(1) FROM ticketing.notifications WHERE user_id = @UserId AND channel = N'INAPP' AND is_read = 0",
            new { UserId = userId }, ct)!;

    public async Task<bool> MarkReadAsync(long id, long userId, CancellationToken ct = default) =>
        await ExecuteAsync(
            "UPDATE ticketing.notifications SET is_read = 1 WHERE id = @Id AND user_id = @UserId AND channel = N'INAPP'",
            new { Id = id, UserId = userId }, ct) > 0;

    // ==================== Hàng chờ email ====================
    public Task<IReadOnlyList<PendingEmailDto>> GetPendingEmailsAsync(int batch, CancellationToken ct = default) =>
        QueryAsync<PendingEmailDto>(
            @"SELECT TOP (@Batch) id, ticket_id, type, recipient_email, subject, body, created_at
              FROM ticketing.notifications
              WHERE channel = N'EMAIL' AND status = N'PENDING' AND recipient_email IS NOT NULL
                AND (scheduled_at IS NULL OR scheduled_at <= SYSUTCDATETIME())
              ORDER BY id", new { Batch = batch }, ct);

    public Task<int> MarkEmailSentAsync(long id, CancellationToken ct = default) =>
        ExecuteAsync("UPDATE ticketing.notifications SET status = N'SENT', sent_at = SYSUTCDATETIME() WHERE id = @Id", new { Id = id }, ct);

    public Task<int> MarkEmailFailedAsync(long id, CancellationToken ct = default) =>
        ExecuteAsync("UPDATE ticketing.notifications SET status = N'FAILED' WHERE id = @Id", new { Id = id }, ct);

    // ==================== Nhắc lịch ====================
    /// <summary>
    /// Tạo thông báo nhắc cho mọi người có vé còn hiệu lực của sự kiện sắp diễn ra trong hoursBefore giờ tới.
    /// Mỗi người chỉ nhận một lần cho mỗi sự kiện. Trả về số email nhắc mới tạo.
    /// </summary>
    public Task<int> CreateRemindersAsync(int hoursBefore, CancellationToken ct = default) =>
        ExecuteScalarAsync<int>(@"
            DECLARE @n INT;

            INSERT INTO ticketing.notifications (user_id, event_id, ticket_id, type, channel, recipient_email, subject, body, status)
            SELECT t.user_id, t.event_id, MIN(t.id), N'REMINDER', N'EMAIL', t.buyer_email,
                   LEFT(N'Nhắc lịch: ' + s.event_title + N' sắp diễn ra', 200),
                   N'Sự kiện ""' + s.event_title + N'"" sẽ bắt đầu lúc ' + FORMAT(s.event_start_time, 'HH:mm dd/MM/yyyy') + N' (UTC). Hãy mang theo mã QR của bạn.',
                   N'PENDING'
            FROM ticketing.tickets t
            JOIN ticketing.event_summaries s ON s.event_id = t.event_id
            WHERE t.status = N'VALID'
              AND s.event_status IN (N'OPEN', N'CLOSED')
              AND s.event_start_time > SYSUTCDATETIME()
              AND s.event_start_time <= DATEADD(HOUR, @Hours, SYSUTCDATETIME())
              AND NOT EXISTS (SELECT 1 FROM ticketing.notifications n
                              WHERE n.user_id = t.user_id AND n.event_id = t.event_id AND n.type = N'REMINDER' AND n.channel = N'EMAIL')
            GROUP BY t.user_id, t.event_id, t.buyer_email, s.event_title, s.event_start_time;
            SET @n = @@ROWCOUNT;

            INSERT INTO ticketing.notifications (user_id, event_id, ticket_id, type, channel, subject, body, status, sent_at)
            SELECT t.user_id, t.event_id, MIN(t.id), N'REMINDER', N'INAPP',
                   LEFT(N'Nhắc lịch: ' + s.event_title + N' sắp diễn ra', 200),
                   N'Sự kiện ""' + s.event_title + N'"" sẽ bắt đầu lúc ' + FORMAT(s.event_start_time, 'HH:mm dd/MM/yyyy') + N' (UTC). Hãy mang theo mã QR của bạn.',
                   N'SENT', SYSUTCDATETIME()
            FROM ticketing.tickets t
            JOIN ticketing.event_summaries s ON s.event_id = t.event_id
            WHERE t.status = N'VALID'
              AND s.event_status IN (N'OPEN', N'CLOSED')
              AND s.event_start_time > SYSUTCDATETIME()
              AND s.event_start_time <= DATEADD(HOUR, @Hours, SYSUTCDATETIME())
              AND NOT EXISTS (SELECT 1 FROM ticketing.notifications n
                              WHERE n.user_id = t.user_id AND n.event_id = t.event_id AND n.type = N'REMINDER' AND n.channel = N'INAPP')
            GROUP BY t.user_id, t.event_id, s.event_title, s.event_start_time;

            SELECT @n;", new { Hours = hoursBefore }, ct)!;

    // ==================== Bảng tổng hợp sự kiện (nguồn cho nhắc lịch và báo cáo 4.1) ====================
    public Task<int> UpsertEventSummaryAsync(long eventId, long managerId, string title, DateTime startTime, string status, CancellationToken ct = default) =>
        ExecuteAsync(@"
            MERGE ticketing.event_summaries WITH (HOLDLOCK) AS s
            USING (SELECT @EventId AS event_id) AS src ON s.event_id = src.event_id
            WHEN MATCHED THEN UPDATE SET manager_id = @ManagerId, event_title = @Title, event_start_time = @Start,
                                         event_status = @Status, updated_at = SYSUTCDATETIME()
            WHEN NOT MATCHED THEN INSERT (event_id, manager_id, event_title, event_start_time, event_status)
                                  VALUES (@EventId, @ManagerId, @Title, @Start, @Status);",
            new { EventId = eventId, ManagerId = managerId, Title = Truncate(title, 200), Start = startTime, Status = status }, ct);

    public Task<int> SetEventStatusAsync(long eventId, string status, CancellationToken ct = default) =>
        ExecuteAsync("UPDATE ticketing.event_summaries SET event_status = @Status, updated_at = SYSUTCDATETIME() WHERE event_id = @EventId",
            new { EventId = eventId, Status = status }, ct);

    // ==================== Webhook ====================
    public Task<WebhookDto?> GetWebhookAsync(long eventId, CancellationToken ct = default) =>
        QueryFirstOrDefaultAsync<WebhookDto>(
            "SELECT id, event_id, url, secret, is_active, created_at, updated_at FROM ticketing.webhook_endpoints WHERE event_id = @EventId",
            new { EventId = eventId }, ct);

    public Task<long> InsertWebhookAsync(long eventId, string url, bool isActive, string secret, long by, CancellationToken ct = default) =>
        ExecuteScalarAsync<long>(
            @"INSERT INTO ticketing.webhook_endpoints (event_id, url, secret, is_active, created_by)
              OUTPUT INSERTED.id VALUES (@EventId, @Url, @Secret, @IsActive, @By)",
            new { EventId = eventId, Url = url, Secret = secret, IsActive = isActive, By = by }, ct)!;

    public Task<int> UpdateWebhookAsync(long eventId, string url, bool isActive, long by, CancellationToken ct = default) =>
        ExecuteAsync(
            @"UPDATE ticketing.webhook_endpoints SET url = @Url, is_active = @IsActive, updated_at = SYSUTCDATETIME(), updated_by = @By
              WHERE event_id = @EventId", new { EventId = eventId, Url = url, IsActive = isActive, By = by }, ct);

    /// <summary>Xoá link webhook cùng lịch sử gửi của nó (bảng lịch sử có khoá ngoại tới link).</summary>
    public Task<bool> DeleteWebhookAsync(long eventId, CancellationToken ct = default) =>
        InTransactionAsync(async (conn, tx) =>
        {
            var id = await conn.ExecuteScalarAsync<long?>(
                "SELECT id FROM ticketing.webhook_endpoints WHERE event_id = @EventId", new { EventId = eventId }, tx);
            if (id is null) return false;
            await conn.ExecuteAsync("DELETE FROM ticketing.webhook_deliveries WHERE endpoint_id = @Id", new { Id = id }, tx);
            await conn.ExecuteAsync("DELETE FROM ticketing.webhook_endpoints WHERE id = @Id", new { Id = id }, tx);
            return true;
        }, ct);

    public Task<long> InsertDeliveryAsync(long endpointId, long ticketId, string eventType, string payload, CancellationToken ct = default) =>
        ExecuteScalarAsync<long>(
            @"INSERT INTO ticketing.webhook_deliveries (endpoint_id, ticket_id, event_type, payload, status)
              OUTPUT INSERTED.id VALUES (@EndpointId, @TicketId, @Type, @Payload, N'PENDING')",
            new { EndpointId = endpointId, TicketId = ticketId, Type = eventType, Payload = payload }, ct)!;

    public Task<PagedResult<WebhookDeliveryDto>> ListDeliveriesAsync(long eventId, DeliveryListQuery q, CancellationToken ct = default) =>
        QueryPagedAsync<WebhookDeliveryDto>(
            "SELECT d.id, d.endpoint_id, d.ticket_id, d.event_type, d.payload, d.status, d.attempts, d.http_status, d.last_attempt_at, d.created_at",
            @"FROM ticketing.webhook_deliveries d JOIN ticketing.webhook_endpoints e ON e.id = d.endpoint_id
              WHERE e.event_id = @EventId AND (@Status IS NULL OR d.status = @Status)",
            new { EventId = eventId, Status = string.IsNullOrWhiteSpace(q.Status) ? null : q.Status.Trim().ToUpperInvariant() },
            q, DeliverySort, "d.id DESC", ct);

    /// <summary>Lần gửi đang chờ và đã đến giờ thử lại (lùi dần: 10s, 20s, 40s, 80s...).</summary>
    public Task<IReadOnlyList<DueDeliveryDto>> GetDueDeliveriesAsync(int batch, CancellationToken ct = default) =>
        QueryAsync<DueDeliveryDto>(
            @"SELECT TOP (@Batch) d.id, d.event_type, d.payload, d.attempts, e.url, e.secret
              FROM ticketing.webhook_deliveries d JOIN ticketing.webhook_endpoints e ON e.id = d.endpoint_id
              WHERE d.status = N'PENDING' AND e.is_active = 1
                AND (d.last_attempt_at IS NULL OR d.last_attempt_at <= DATEADD(SECOND, -(10 * POWER(2, d.attempts)), SYSUTCDATETIME()))
              ORDER BY d.id", new { Batch = batch }, ct);

    public Task<int> RecordAttemptAsync(long id, int? httpStatus, bool ok, int maxAttempts, CancellationToken ct = default) =>
        ExecuteAsync(
            @"UPDATE ticketing.webhook_deliveries
              SET attempts = attempts + 1, http_status = @Http, last_attempt_at = SYSUTCDATETIME(),
                  status = CASE WHEN @Ok = 1 THEN N'DELIVERED' WHEN attempts + 1 >= @Max THEN N'FAILED' ELSE N'PENDING' END
              WHERE id = @Id", new { Id = id, Http = httpStatus, Ok = ok, Max = maxAttempts }, ct);

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];
}
