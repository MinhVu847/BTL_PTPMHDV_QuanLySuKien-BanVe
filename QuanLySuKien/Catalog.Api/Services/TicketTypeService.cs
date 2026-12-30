using Catalog.Api.Models;
using Catalog.Api.Repositories;
using EventTicketing.Shared.Auditing;
using EventTicketing.Shared.Caching;
using EventTicketing.Shared.Contracts;
using EventTicketing.Shared.Messaging;
using EventTicketing.Shared.Security;
using EventTicketing.Shared.Web;

namespace Catalog.Api.Services;

public class TicketTypeService
{
    private readonly CatalogRepository _repo;
    private readonly ICacheService _cache;
    private readonly IAuditLogger _audit;
    private readonly ICurrentUser _current;
    private readonly IMessagePublisher _bus;

    public TicketTypeService(CatalogRepository repo, ICacheService cache, IAuditLogger audit,
        ICurrentUser current, IMessagePublisher bus)
    {
        _repo = repo; _cache = cache; _audit = audit; _current = current; _bus = bus;
    }

    public async Task<IReadOnlyList<TicketTypeDto>> ListAsync(long eventId, CancellationToken ct)
    {
        var ev = await _repo.GetEventAsync(eventId, ct) ?? throw new NotFoundApiException("Không tìm thấy sự kiện.");
        var canSeeDraft = _current.IsAuthenticated && (_current.IsAdmin || _current.UserId == ev.ManagerId);
        if (ev.Status == "DRAFT" && !canSeeDraft) throw new NotFoundApiException("Không tìm thấy sự kiện.");

        var ver = await _cache.GetVersionAsync("catalog", ct);
        return await _cache.GetOrCreateAsync<IReadOnlyList<TicketTypeDto>>($"tickettypes:{ver}:{eventId}",
            async () => await _repo.ListTicketTypesAsync(eventId, ct), TimeSpan.FromSeconds(60), ct);
    }

    public async Task<TicketTypeDto> CreateAsync(long eventId, TicketTypeRequest r, CancellationToken ct)
    {
        var ev = await _repo.GetEventAsync(eventId, ct) ?? throw new NotFoundApiException("Không tìm thấy sự kiện.");
        Helpers.EnsureCanManage(_current, ev.ManagerId);
        if (ev.Status is not ("DRAFT" or "OPEN"))
            throw new ConflictApiException("Chỉ thêm được loại vé cho sự kiện Nháp hoặc Đang mở bán.");

        var (saleStart, saleEnd) = Validate(r, ev.StartTime);
        await CheckCapacityAsync(ev, r.QuantityTotal, null, ct);

        var id = await _repo.InsertTicketTypeAsync(eventId, r.Name!.Trim(), r.Price, r.QuantityTotal, saleStart, saleEnd, _current.UserId, ct);
        await _audit.LogAsync("TICKET_TYPE_CREATED", "ticket_types", id, null,
            new { r.Name, r.Price, r.QuantityTotal, saleStart, saleEnd }, ct: ct);
        await _cache.BumpVersionAsync("catalog", ct);

        var created = (await _repo.GetTicketTypeAsync(id, ct))!;
        await PublishAsync(created, ev.Status, false, ct);
        return created;
    }

    public async Task<TicketTypeDto> UpdateAsync(long id, TicketTypeRequest r, CancellationToken ct)
    {
        var current = await _repo.GetTicketTypeAsync(id, ct) ?? throw new NotFoundApiException("Không tìm thấy loại vé.");
        Helpers.EnsureCanManage(_current, current.ManagerId);
        if (current.EventStatus is not ("DRAFT" or "OPEN"))
            throw new ConflictApiException("Chỉ sửa được loại vé của sự kiện Nháp hoặc Đang mở bán.");

        var (saleStart, saleEnd) = Validate(r, current.EventStartTime);
        var ev = (await _repo.GetEventAsync(current.EventId, ct))!;
        await CheckCapacityAsync(ev, r.QuantityTotal, id, ct);

        var rows = await _repo.UpdateTicketTypeAsync(id, r.Version, r.Name!.Trim(), r.Price, r.QuantityTotal, saleStart, saleEnd, _current.UserId, ct);
        if (rows == 0)
            throw new ConflictApiException("Loại vé vừa được người khác sửa. Hãy tải lại dữ liệu mới nhất rồi sửa lại.");

        // Lịch sử đổi giá nằm trong old_value và new_value của audit log.
        await _audit.LogAsync("TICKET_TYPE_UPDATED", "ticket_types", id,
            new { current.Name, current.Price, current.QuantityTotal, current.SaleStart, current.SaleEnd, current.Version },
            new { r.Name, r.Price, r.QuantityTotal, saleStart, saleEnd, Version = current.Version + 1 }, ct: ct);
        await _cache.BumpVersionAsync("catalog", ct);

        var updated = (await _repo.GetTicketTypeAsync(id, ct))!;
        await PublishAsync(updated, current.EventStatus, false, ct);
        return updated;
    }

    public async Task<MessageResponse> DeleteAsync(long id, CancellationToken ct)
    {
        var tt = await _repo.GetTicketTypeAsync(id, ct) ?? throw new NotFoundApiException("Không tìm thấy loại vé.");
        Helpers.EnsureCanManage(_current, tt.ManagerId);
        if (tt.EventStatus != "DRAFT")
            throw new ConflictApiException("Chỉ xoá được loại vé của sự kiện Nháp.");

        await _repo.SoftDeleteTicketTypeAsync(id, _current.UserId, ct);
        await _audit.LogAsync("TICKET_TYPE_DELETED", "ticket_types", id, new { tt.Name, tt.Price }, null, ct: ct);
        await _cache.BumpVersionAsync("catalog", ct);
        await PublishAsync(tt, tt.EventStatus, true, ct);
        return new MessageResponse("Đã xoá loại vé.");
    }

    // ---------- Nội bộ ----------
    private static (DateTime SaleStart, DateTime SaleEnd) Validate(TicketTypeRequest r, DateTime eventStart)
    {
        var saleStart = Helpers.ToUtc(r.SaleStart);
        var saleEnd = Helpers.ToUtc(r.SaleEnd);

        var e = new ValidationErrors().Required("name", r.Name, 100);
        if (r.Price < 0 || r.Price > 1_000_000_000m) e.Add("price", "Giá từ 0 đến 1.000.000.000 đồng (0 là vé miễn phí).");
        if (r.Price != decimal.Truncate(r.Price)) e.Add("price", "Giá là số nguyên đồng.");
        if (r.QuantityTotal < 1 || r.QuantityTotal > 100_000) e.Add("quantityTotal", "Số lượng từ 1 đến 100.000.");
        if (saleEnd <= saleStart) e.Add("saleEnd", "Thời gian kết thúc bán phải sau thời gian bắt đầu bán.");
        if (saleEnd > eventStart) e.Add("saleEnd", "Kết thúc bán vé không được sau thời gian bắt đầu sự kiện.");
        e.ThrowIfAny();

        return (saleStart, saleEnd);
    }

    /// <summary>Tổng số vé của mọi loại vé không được vượt sức chứa của địa điểm.</summary>
    private async Task CheckCapacityAsync(EventDto ev, int newQuantity, long? excludeId, CancellationToken ct)
    {
        var others = await _repo.SumQuantityAsync(ev.Id, excludeId, ct);
        if (others + newQuantity > ev.VenueCapacity)
            throw new BadRequestApiException(
                $"Tổng số vé ({others + newQuantity}) vượt sức chứa của địa điểm ({ev.VenueCapacity}).",
                new Dictionary<string, string[]> { ["quantityTotal"] = new[] { $"Còn tối đa {Math.Max(0, ev.VenueCapacity - others)} vé." } });
    }

    private Task PublishAsync(TicketTypeDto t, string eventStatus, bool isDeleted, CancellationToken ct) =>
        _bus.PublishAsync(new TicketTypeChanged(t.Id, t.EventId, t.Price, t.QuantityTotal, t.SaleStart, t.SaleEnd, isDeleted, t.Version, eventStatus), ct);
}
