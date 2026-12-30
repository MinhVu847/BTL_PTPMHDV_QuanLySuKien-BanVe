using EventTicketing.Shared.Data;
using EventTicketing.Shared.Paging;
using Catalog.Api.Models;

namespace Catalog.Api.Repositories;

/// <summary>Toàn bộ câu SQL của schema catalog.</summary>
public class CatalogRepository : BaseRepository
{
    private const string MinPriceSql =
        "(SELECT MIN(t.price) FROM catalog.ticket_types t WHERE t.event_id = e.id AND t.is_deleted = 0)";

    private static readonly Dictionary<string, string> EventSort = new(StringComparer.OrdinalIgnoreCase)
    {
        ["startTime"] = "e.start_time",
        ["title"] = "e.title",
        ["status"] = "e.status",
        ["createdAt"] = "e.created_at",
        ["minPrice"] = "min_price",
    };

    private static readonly Dictionary<string, string> AuditSort = new(StringComparer.OrdinalIgnoreCase)
    {
        ["createdAt"] = "created_at",
        ["action"] = "action",
        ["entity"] = "entity",
    };

    public CatalogRepository(IDbConnectionFactory db) : base(db) { }

    // ==================== Địa điểm ====================
    public Task<IReadOnlyList<VenueDto>> ListVenuesAsync(string? city, string? q, CancellationToken ct = default) =>
        QueryAsync<VenueDto>(@"SELECT id, name, address, city, capacity FROM catalog.venues
                               WHERE is_deleted = 0 AND (@City IS NULL OR city = @City)
                                 AND (@Q IS NULL OR name LIKE @Q OR address LIKE @Q)
                               ORDER BY name",
            new { City = city, Q = SqlHelper.LikePattern(q) }, ct);

    public Task<VenueDto?> GetVenueAsync(long id, CancellationToken ct = default) =>
        QueryFirstOrDefaultAsync<VenueDto>(
            "SELECT id, name, address, city, capacity FROM catalog.venues WHERE id = @Id AND is_deleted = 0", new { Id = id }, ct);

    public Task<long> InsertVenueAsync(string name, string address, string city, int capacity, long? by, CancellationToken ct = default) =>
        ExecuteScalarAsync<long>(@"INSERT INTO catalog.venues (name, address, city, capacity, created_by)
                                   OUTPUT INSERTED.id VALUES (@Name, @Address, @City, @Capacity, @By)",
            new { Name = name, Address = address, City = city, Capacity = capacity, By = by }, ct)!;

    public Task<int> UpdateVenueAsync(long id, string name, string address, string city, int capacity, long? by, CancellationToken ct = default) =>
        ExecuteAsync(@"UPDATE catalog.venues SET name = @Name, address = @Address, city = @City, capacity = @Capacity,
                       updated_at = SYSUTCDATETIME(), updated_by = @By WHERE id = @Id AND is_deleted = 0",
            new { Id = id, Name = name, Address = address, City = city, Capacity = capacity, By = by }, ct);

    public Task<bool> SoftDeleteVenueAsync(long id, long? by, CancellationToken ct = default) =>
        SoftDeleteAsync("catalog.venues", id, by, ct);

    public async Task<bool> VenueHasEventsAsync(long venueId, CancellationToken ct = default) =>
        await ExecuteScalarAsync<int>("SELECT COUNT(1) FROM catalog.events WHERE venue_id = @Id AND is_deleted = 0",
            new { Id = venueId }, ct) > 0;

    // ==================== Sự kiện ====================
    public Task<PagedResult<EventDto>> ListEventsAsync(EventListQuery q, long? managerId, bool includeDraft, CancellationToken ct = default) =>
        QueryPagedAsync<EventDto>(
            $@"SELECT e.id, e.venue_id, v.name AS venue_name, v.city, e.manager_id, e.title, e.start_time, e.end_time,
                      e.status, e.banner_url, e.created_at, {MinPriceSql} AS min_price",
            @"FROM catalog.events e JOIN catalog.venues v ON v.id = e.venue_id
              WHERE e.is_deleted = 0
                AND (@Q IS NULL OR e.title LIKE @Q OR v.name LIKE @Q)
                AND (@City IS NULL OR v.city = @City)
                AND (@From IS NULL OR e.start_time >= @From)
                AND (@To IS NULL OR e.start_time < @To)
                AND (@Status IS NULL OR e.status = @Status)
                AND (@ManagerId IS NULL OR e.manager_id = @ManagerId)
                AND (@IncludeDraft = 1 OR e.status <> N'DRAFT')",
            new
            {
                Q = SqlHelper.LikePattern(q.Q),
                City = string.IsNullOrWhiteSpace(q.City) ? null : q.City.Trim(),
                q.From,
                q.To,
                Status = string.IsNullOrWhiteSpace(q.Status) ? null : q.Status.Trim().ToUpperInvariant(),
                ManagerId = managerId,
                IncludeDraft = includeDraft ? 1 : 0
            },
            q, EventSort, "e.start_time ASC, e.id ASC", ct);

    public Task<EventDto?> GetEventAsync(long id, CancellationToken ct = default) =>
        QueryFirstOrDefaultAsync<EventDto>(
            $@"SELECT e.id, e.venue_id, v.name AS venue_name, v.address AS venue_address, v.capacity AS venue_capacity, v.city,
                      e.manager_id, e.title, e.description, e.start_time, e.end_time, e.status, e.banner_url,
                      e.created_at, {MinPriceSql} AS min_price
               FROM catalog.events e JOIN catalog.venues v ON v.id = e.venue_id
               WHERE e.id = @Id AND e.is_deleted = 0", new { Id = id }, ct);

    public Task<long> InsertEventAsync(long venueId, long managerId, string title, string? description,
        DateTime start, DateTime end, string? bannerUrl, CancellationToken ct = default) =>
        ExecuteScalarAsync<long>(@"INSERT INTO catalog.events
                (venue_id, manager_id, title, description, start_time, end_time, status, banner_url, created_by)
              OUTPUT INSERTED.id
              VALUES (@VenueId, @ManagerId, @Title, @Description, @Start, @End, N'DRAFT', @BannerUrl, @ManagerId)",
            new { VenueId = venueId, ManagerId = managerId, Title = title, Description = description, Start = start, End = end, BannerUrl = bannerUrl }, ct)!;

    public Task<int> UpdateEventAsync(long id, long venueId, string title, string? description,
        DateTime start, DateTime end, string? bannerUrl, long? by, CancellationToken ct = default) =>
        ExecuteAsync(@"UPDATE catalog.events SET venue_id = @VenueId, title = @Title, description = @Description,
                       start_time = @Start, end_time = @End, banner_url = @BannerUrl,
                       updated_at = SYSUTCDATETIME(), updated_by = @By
                       WHERE id = @Id AND is_deleted = 0",
            new { Id = id, VenueId = venueId, Title = title, Description = description, Start = start, End = end, BannerUrl = bannerUrl, By = by }, ct);

    /// <summary>Đổi trạng thái nếu đang ở một trong các trạng thái cho phép. Trả về false nếu không đổi được.</summary>
    public async Task<bool> SetEventStatusAsync(long id, string to, string[] allowedFrom, long? by, CancellationToken ct = default) =>
        await ExecuteAsync(@"UPDATE catalog.events SET status = @To, updated_at = SYSUTCDATETIME(), updated_by = @By
                             WHERE id = @Id AND is_deleted = 0 AND status IN @AllowedFrom",
            new { Id = id, To = to, AllowedFrom = allowedFrom, By = by }, ct) > 0;

    public Task<bool> SoftDeleteEventAsync(long id, long? by, CancellationToken ct = default) =>
        SoftDeleteAsync("catalog.events", id, by, ct);

    // ==================== Loại vé ====================
    public Task<IReadOnlyList<TicketTypeDto>> ListTicketTypesAsync(long eventId, CancellationToken ct = default) =>
        QueryAsync<TicketTypeDto>(@"SELECT id, event_id, name, price, quantity_total, sale_start, sale_end, version
                                    FROM catalog.ticket_types WHERE event_id = @EventId AND is_deleted = 0 ORDER BY price, id",
            new { EventId = eventId }, ct);

    public Task<TicketTypeContext?> GetTicketTypeAsync(long id, CancellationToken ct = default) =>
        QueryFirstOrDefaultAsync<TicketTypeContext>(
            @"SELECT t.id, t.event_id, t.name, t.price, t.quantity_total, t.sale_start, t.sale_end, t.version,
                     e.manager_id, e.status AS event_status, e.start_time AS event_start_time
              FROM catalog.ticket_types t JOIN catalog.events e ON e.id = t.event_id
              WHERE t.id = @Id AND t.is_deleted = 0 AND e.is_deleted = 0", new { Id = id }, ct);

    public Task<long> InsertTicketTypeAsync(long eventId, string name, decimal price, int qty,
        DateTime saleStart, DateTime saleEnd, long? by, CancellationToken ct = default) =>
        ExecuteScalarAsync<long>(@"INSERT INTO catalog.ticket_types
                (event_id, name, price, quantity_total, sale_start, sale_end, created_by)
              OUTPUT INSERTED.id
              VALUES (@EventId, @Name, @Price, @Qty, @SaleStart, @SaleEnd, @By)",
            new { EventId = eventId, Name = name, Price = price, Qty = qty, SaleStart = saleStart, SaleEnd = saleEnd, By = by }, ct)!;

    /// <summary>Sửa có kiểm tra version. Trả về 0 dòng nghĩa là có người sửa trước hoặc loại vé đã bị xoá.</summary>
    public Task<int> UpdateTicketTypeAsync(long id, int version, string name, decimal price, int qty,
        DateTime saleStart, DateTime saleEnd, long? by, CancellationToken ct = default) =>
        ExecuteAsync(@"UPDATE catalog.ticket_types
                       SET name = @Name, price = @Price, quantity_total = @Qty, sale_start = @SaleStart, sale_end = @SaleEnd,
                           version = version + 1, updated_at = SYSUTCDATETIME(), updated_by = @By
                       WHERE id = @Id AND version = @Version AND is_deleted = 0",
            new { Id = id, Version = version, Name = name, Price = price, Qty = qty, SaleStart = saleStart, SaleEnd = saleEnd, By = by }, ct);

    public Task<bool> SoftDeleteTicketTypeAsync(long id, long? by, CancellationToken ct = default) =>
        SoftDeleteAsync("catalog.ticket_types", id, by, ct);

    public Task<int> CountTicketTypesAsync(long eventId, CancellationToken ct = default) =>
        ExecuteScalarAsync<int>("SELECT COUNT(1) FROM catalog.ticket_types WHERE event_id = @EventId AND is_deleted = 0",
            new { EventId = eventId }, ct);

    public Task<int> SumQuantityAsync(long eventId, long? excludeTicketTypeId, CancellationToken ct = default) =>
        ExecuteScalarAsync<int>(@"SELECT ISNULL(SUM(quantity_total), 0) FROM catalog.ticket_types
                                  WHERE event_id = @EventId AND is_deleted = 0 AND (@ExcludeId IS NULL OR id <> @ExcludeId)",
            new { EventId = eventId, ExcludeId = excludeTicketTypeId }, ct);

    public Task<DateTime?> MaxSaleEndAsync(long eventId, CancellationToken ct = default) =>
        ExecuteScalarAsync<DateTime?>("SELECT MAX(sale_end) FROM catalog.ticket_types WHERE event_id = @EventId AND is_deleted = 0",
            new { EventId = eventId }, ct);

    // ==================== Nhật ký ====================
    public Task<PagedResult<AuditLogDto>> ListAuditLogsAsync(PagedRequest q, CancellationToken ct = default) =>
        QueryPagedAsync<AuditLogDto>(
            "SELECT id, actor_id, action, entity, entity_id, old_value, new_value, ip_address, created_at",
            "FROM catalog.audit_logs WHERE (@Q IS NULL OR action LIKE @Q OR entity LIKE @Q OR entity_id LIKE @Q)",
            new { Q = SqlHelper.LikePattern(q.Q) }, q, AuditSort, "id DESC", ct);
}
