using Dapper;
using EventTicketing.Shared.Data;
using EventTicketing.Shared.Paging;
using Ticketing.Api.Models;

namespace Ticketing.Api.Repositories;

/// <summary>Toàn bộ câu SQL của schema ticketing (vé, check-in).</summary>
public class TicketingRepository : BaseRepository
{
    private const string TicketSelect =
        @"SELECT t.id, t.order_id, t.event_id, t.ticket_type_id, t.user_id, t.holder_name, t.buyer_email,
                 t.price, t.qr_token, t.status, t.issued_at, t.used_at";

    private static readonly Dictionary<string, string> TicketSort = new(StringComparer.OrdinalIgnoreCase)
    {
        ["issuedAt"] = "t.issued_at",
        ["status"] = "t.status",
        ["price"] = "t.price",
        ["holderName"] = "t.holder_name",
    };

    private static readonly Dictionary<string, string> CheckInSort = new(StringComparer.OrdinalIgnoreCase)
    {
        ["checkedAt"] = "c.checked_at",
        ["result"] = "c.result",
        ["holderName"] = "t.holder_name",
    };

    private static readonly Dictionary<string, string> AuditSort = new(StringComparer.OrdinalIgnoreCase)
    {
        ["createdAt"] = "created_at",
        ["action"] = "action",
        ["entity"] = "entity",
    };

    public TicketingRepository(IDbConnectionFactory db) : base(db) { }

    // ==================== Vé ====================
    public Task<TicketDto?> GetTicketAsync(long id, CancellationToken ct = default) =>
        QueryFirstOrDefaultAsync<TicketDto>($"{TicketSelect} FROM ticketing.tickets t WHERE t.id = @Id", new { Id = id }, ct);

    public Task<TicketDto?> GetTicketByQrAsync(string qrToken, CancellationToken ct = default) =>
        QueryFirstOrDefaultAsync<TicketDto>($"{TicketSelect} FROM ticketing.tickets t WHERE t.qr_token = @Qr", new { Qr = qrToken }, ct);

    public Task<PagedResult<TicketDto>> ListTicketsAsync(TicketListQuery q, CancellationToken ct = default) =>
        QueryPagedAsync<TicketDto>(
            TicketSelect,
            @"FROM ticketing.tickets t
              WHERE (@UserId IS NULL OR t.user_id = @UserId)
                AND (@EventId IS NULL OR t.event_id = @EventId)
                AND (@Status IS NULL OR t.status = @Status)
                AND (@Q IS NULL OR t.holder_name LIKE @Q OR t.buyer_email LIKE @Q)",
            new
            {
                q.UserId,
                q.EventId,
                Status = string.IsNullOrWhiteSpace(q.Status) ? null : q.Status.Trim().ToUpperInvariant(),
                Q = SqlHelper.LikePattern(q.Q)
            },
            q, TicketSort, "t.id DESC", ct);

    /// <summary>
    /// Phát hành vé cho một đơn. Khoá theo order_id nên nhận trùng message vẫn không phát hành hai lần.
    /// Trả về số vé mới tạo (0 nếu đơn này đã có vé).
    /// </summary>
    public Task<int> IssueTicketsAsync(long orderId, long eventId, long ticketTypeId, long userId,
        string holderName, string buyerEmail, decimal price, int quantity, CancellationToken ct = default) =>
        InTransactionAsync(async (conn, tx) =>
        {
            var existing = await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(1) FROM ticketing.tickets WITH (UPDLOCK, HOLDLOCK) WHERE order_id = @OrderId",
                new { OrderId = orderId }, tx);
            if (existing > 0) return 0;

            var now = DateTime.UtcNow;
            for (var i = 0; i < quantity; i++)
            {
                await conn.ExecuteAsync(
                    @"INSERT INTO ticketing.tickets
                        (order_id, event_id, ticket_type_id, user_id, holder_name, buyer_email, price, qr_token, status, issued_at, created_by)
                      VALUES (@OrderId, @EventId, @TypeId, @UserId, @Holder, @Email, @Price, @Qr, N'VALID', @Now, @UserId)",
                    new
                    {
                        OrderId = orderId, EventId = eventId, TypeId = ticketTypeId, UserId = userId,
                        Holder = holderName, Email = buyerEmail, Price = price,
                        Qr = Guid.NewGuid().ToString("N"), Now = now
                    }, tx);
            }
            return quantity;
        }, ct);

    /// <summary>Mọi vé còn hiệu lực của một sự kiện (dùng khi sự kiện bị huỷ).</summary>
    public async Task<List<TicketDto>> ListValidByEventAsync(long eventId, CancellationToken ct = default) =>
        (await QueryAsync<TicketDto>(
            $"{TicketSelect} FROM ticketing.tickets t WHERE t.event_id = @EventId AND t.status = N'VALID' ORDER BY t.id",
            new { EventId = eventId }, ct)).ToList();

    /// <summary>Huỷ vé: chỉ vé đang VALID mới huỷ được. Hai người cùng huỷ thì chỉ một bên thắng.</summary>
    public async Task<bool> CancelTicketAsync(long id, long by, CancellationToken ct = default) =>
        await ExecuteAsync(
            @"UPDATE ticketing.tickets SET status = N'CANCELLED', updated_at = SYSUTCDATETIME(), updated_by = @By
              WHERE id = @Id AND status = N'VALID'", new { Id = id, By = by }, ct) > 0;

    // ==================== Check-in ====================
    /// <summary>Đánh dấu đã dùng. Điều kiện nằm trong WHERE nên quét hai lần cùng lúc chỉ có một lần thành công.</summary>
    public async Task<bool> MarkUsedAsync(long id, long eventId, long by, CancellationToken ct = default) =>
        await ExecuteAsync(
            @"UPDATE ticketing.tickets
              SET status = N'USED', used_at = SYSUTCDATETIME(), updated_at = SYSUTCDATETIME(), updated_by = @By
              WHERE id = @Id AND event_id = @EventId AND status = N'VALID'",
            new { Id = id, EventId = eventId, By = by }, ct) > 0;

    public Task<int> InsertCheckInAsync(long? ticketId, long eventId, long by, string result, CancellationToken ct = default) =>
        ExecuteAsync(
            "INSERT INTO ticketing.check_ins (ticket_id, event_id, checked_by, result) VALUES (@TicketId, @EventId, @By, @Result)",
            new { TicketId = ticketId, EventId = eventId, By = by, Result = result }, ct);

    public Task<PagedResult<CheckInDto>> ListCheckInsAsync(long eventId, CheckInListQuery q, CancellationToken ct = default) =>
        QueryPagedAsync<CheckInDto>(
            "SELECT c.id, c.ticket_id, c.event_id, c.checked_by, c.result, c.checked_at, t.holder_name, t.buyer_email",
            @"FROM ticketing.check_ins c LEFT JOIN ticketing.tickets t ON t.id = c.ticket_id
              WHERE c.event_id = @EventId
                AND (@Result IS NULL OR c.result = @Result)
                AND (@Q IS NULL OR t.holder_name LIKE @Q OR t.buyer_email LIKE @Q)",
            new
            {
                EventId = eventId,
                Result = string.IsNullOrWhiteSpace(q.Result) ? null : q.Result.Trim().ToUpperInvariant(),
                Q = SqlHelper.LikePattern(q.Q)
            },
            q, CheckInSort, "c.id DESC", ct);

    // ==================== Nhật ký ====================
    public Task<PagedResult<AuditLogDto>> ListAuditLogsAsync(PagedRequest q, CancellationToken ct = default) =>
        QueryPagedAsync<AuditLogDto>(
            "SELECT id, actor_id, action, entity, entity_id, old_value, new_value, ip_address, created_at",
            "FROM ticketing.audit_logs WHERE (@Q IS NULL OR action LIKE @Q OR entity LIKE @Q OR entity_id LIKE @Q)",
            new { Q = SqlHelper.LikePattern(q.Q) }, q, AuditSort, "id DESC", ct);
}
