using System.Security.Cryptography;
using System.Text;
using Catalog.Api.Models;
using Catalog.Api.Repositories;
using EventTicketing.Shared.Auditing;
using EventTicketing.Shared.Caching;
using EventTicketing.Shared.Contracts;
using EventTicketing.Shared.Messaging;
using EventTicketing.Shared.Paging;
using EventTicketing.Shared.Security;
using EventTicketing.Shared.Web;

namespace Catalog.Api.Services;

public class EventService
{
    private static readonly string[] ValidStatuses = { "DRAFT", "OPEN", "CLOSED", "CANCELLED" };

    private readonly CatalogRepository _repo;
    private readonly ICacheService _cache;
    private readonly IAuditLogger _audit;
    private readonly ICurrentUser _current;
    private readonly IMessagePublisher _bus;

    public EventService(CatalogRepository repo, ICacheService cache, IAuditLogger audit,
        ICurrentUser current, IMessagePublisher bus)
    {
        _repo = repo; _cache = cache; _audit = audit; _current = current; _bus = bus;
    }

    // ---------- Xem (công khai) ----------
    /// <summary>Danh sách công khai: không có sự kiện nháp. Kết quả được cache 60 giây.</summary>
    public async Task<PagedResult<EventDto>> ListPublicAsync(EventListQuery q, CancellationToken ct)
    {
        CheckStatus(q.Status);
        var ver = await _cache.GetVersionAsync("catalog", ct);
        var raw = $"{q.Q}|{q.City}|{q.From:O}|{q.To:O}|{q.Status}|{q.Sort}|{q.Page}|{q.PageSize}";
        var key = $"events:list:{ver}:{Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(raw)))}";

        return await _cache.GetOrCreateAsync(key,
            () => _repo.ListEventsAsync(q, null, false, ct), TimeSpan.FromSeconds(60), ct);
    }

    public async Task<EventDto> GetAsync(long id, CancellationToken ct)
    {
        var ev = await GetCachedAsync(id, ct) ?? throw new NotFoundApiException("Không tìm thấy sự kiện.");
        if (ev.Status == "DRAFT" && !CanSeeDraft(ev))
            throw new NotFoundApiException("Không tìm thấy sự kiện.");
        return ev;
    }

    /// <summary>Danh sách quản lý: có cả sự kiện nháp. Manager chỉ thấy của mình, Admin thấy tất cả.</summary>
    public Task<PagedResult<EventDto>> ListManageAsync(EventListQuery q, CancellationToken ct)
    {
        CheckStatus(q.Status);
        long? managerId = _current.IsAdmin ? null : _current.RequireUserId();
        return _repo.ListEventsAsync(q, managerId, true, ct);
    }

    // ---------- Tạo, sửa, xoá ----------
    public async Task<EventDto> CreateAsync(EventRequest r, CancellationToken ct)
    {
        var userId = _current.RequireUserId();
        var (start, end) = await ValidateAsync(r, isCreate: true, ct);

        var id = await _repo.InsertEventAsync(r.VenueId, userId, r.Title!.Trim(), Helpers.NullIfEmpty(r.Description),
            start, end, Helpers.NullIfEmpty(r.BannerUrl), ct);
        await _audit.LogAsync("EVENT_CREATED", "events", id, null, new { r.Title, r.VenueId, start, end }, ct: ct);
        await _cache.BumpVersionAsync("catalog", ct);

        var ev = (await _repo.GetEventAsync(id, ct))!;
        await PublishChangedAsync(ev, ct);
        return ev;
    }

    public async Task<EventDto> UpdateAsync(long id, EventRequest r, CancellationToken ct)
    {
        var before = await _repo.GetEventAsync(id, ct) ?? throw new NotFoundApiException("Không tìm thấy sự kiện.");
        Helpers.EnsureCanManage(_current, before.ManagerId);
        if (before.Status is not ("DRAFT" or "OPEN"))
            throw new ConflictApiException("Chỉ sửa được sự kiện ở trạng thái Nháp hoặc Đang mở bán.");

        var (start, end) = await ValidateAsync(r, isCreate: false, ct);
        var maxSaleEnd = await _repo.MaxSaleEndAsync(id, ct);
        if (maxSaleEnd is { } m && m > start)
            throw new BadRequestApiException("Thời gian bắt đầu sự kiện phải sau thời điểm kết thúc bán vé của mọi loại vé.");

        await _repo.UpdateEventAsync(id, r.VenueId, r.Title!.Trim(), Helpers.NullIfEmpty(r.Description),
            start, end, Helpers.NullIfEmpty(r.BannerUrl), _current.UserId, ct);
        await _audit.LogAsync("EVENT_UPDATED", "events", id,
            new { before.Title, before.VenueId, before.StartTime, before.EndTime },
            new { r.Title, r.VenueId, start, end }, ct: ct);
        await _cache.BumpVersionAsync("catalog", ct);

        var ev = (await _repo.GetEventAsync(id, ct))!;
        await PublishChangedAsync(ev, ct);
        return ev;
    }

    public async Task<MessageResponse> DeleteAsync(long id, CancellationToken ct)
    {
        var ev = await _repo.GetEventAsync(id, ct) ?? throw new NotFoundApiException("Không tìm thấy sự kiện.");
        Helpers.EnsureCanManage(_current, ev.ManagerId);
        if (ev.Status != "DRAFT")
            throw new ConflictApiException("Chỉ xoá được sự kiện nháp. Sự kiện đã mở bán hãy dùng chức năng Huỷ sự kiện.");

        await _repo.SoftDeleteEventAsync(id, _current.UserId, ct);
        await _audit.LogAsync("EVENT_DELETED", "events", id, new { ev.Title }, null, ct: ct);
        await _cache.BumpVersionAsync("catalog", ct);
        return new MessageResponse("Đã xoá sự kiện.");
    }

    // ---------- Đổi trạng thái ----------
    public async Task<EventDto> PublishAsync(long id, CancellationToken ct)
    {
        var ev = await LoadForManageAsync(id, ct);
        if (ev.Status != "DRAFT") throw new ConflictApiException("Chỉ mở bán được sự kiện đang ở trạng thái Nháp.");
        if (ev.StartTime <= DateTime.UtcNow) throw new BadRequestApiException("Sự kiện đã quá thời gian bắt đầu.");
        if (await _repo.CountTicketTypesAsync(id, ct) == 0)
            throw new BadRequestApiException("Cần tạo ít nhất một loại vé trước khi mở bán.");

        return await ChangeStatusAsync(ev, "OPEN", new[] { "DRAFT" }, "EVENT_PUBLISHED", ct);
    }

    public async Task<EventDto> CloseAsync(long id, CancellationToken ct)
    {
        var ev = await LoadForManageAsync(id, ct);
        if (ev.Status != "OPEN") throw new ConflictApiException("Chỉ đóng bán được sự kiện đang mở bán.");
        return await ChangeStatusAsync(ev, "CLOSED", new[] { "OPEN" }, "EVENT_CLOSED", ct);
    }

    public async Task<EventDto> CancelAsync(long id, CancelEventRequest r, CancellationToken ct)
    {
        new ValidationErrors().Required("reason", r.Reason, 200).ThrowIfAny();
        var ev = await LoadForManageAsync(id, ct);
        if (ev.Status is not ("DRAFT" or "OPEN"))
            throw new ConflictApiException("Chỉ huỷ được sự kiện đang Nháp hoặc Đang mở bán.");

        var result = await ChangeStatusAsync(ev, "CANCELLED", new[] { "DRAFT", "OPEN" }, "EVENT_CANCELLED", ct, new { reason = r.Reason!.Trim() });
        // Ticketing sẽ huỷ mọi vé còn hiệu lực với hoàn 100%, Booking ngừng bán.
        await _bus.PublishAsync(new EventCancelled(id, _current.RequireUserId(), DateTime.UtcNow), ct);
        return result;
    }

    // ---------- Nội bộ ----------
    private async Task<EventDto> ChangeStatusAsync(EventDto ev, string to, string[] allowedFrom, string auditAction,
        CancellationToken ct, object? extra = null)
    {
        if (!await _repo.SetEventStatusAsync(ev.Id, to, allowedFrom, _current.UserId, ct))
            throw new ConflictApiException("Trạng thái sự kiện vừa thay đổi, hãy tải lại và thử lại.");

        await _audit.LogAsync(auditAction, "events", ev.Id, new { status = ev.Status }, extra ?? new { status = to }, ct: ct);
        await _cache.BumpVersionAsync("catalog", ct);

        var updated = (await _repo.GetEventAsync(ev.Id, ct))!;
        await PublishChangedAsync(updated, ct);
        return updated;
    }

    private async Task<EventDto> LoadForManageAsync(long id, CancellationToken ct)
    {
        var ev = await _repo.GetEventAsync(id, ct) ?? throw new NotFoundApiException("Không tìm thấy sự kiện.");
        Helpers.EnsureCanManage(_current, ev.ManagerId);
        return ev;
    }

    private async Task<EventDto?> GetCachedAsync(long id, CancellationToken ct)
    {
        var ver = await _cache.GetVersionAsync("catalog", ct);
        return await _cache.GetOrCreateAsync<EventDto?>($"events:detail:{ver}:{id}",
            () => _repo.GetEventAsync(id, ct), TimeSpan.FromSeconds(120), ct);
    }

    private bool CanSeeDraft(EventDto ev) =>
        _current.IsAuthenticated && (_current.IsAdmin || _current.UserId == ev.ManagerId);

    private Task PublishChangedAsync(EventDto ev, CancellationToken ct) =>
        _bus.PublishAsync(new EventChanged(ev.Id, ev.ManagerId, ev.Title, ev.StartTime, ev.EndTime, ev.Status), ct);

    private static void CheckStatus(string? status)
    {
        if (!string.IsNullOrWhiteSpace(status) && !ValidStatuses.Contains(status.Trim().ToUpperInvariant()))
            throw new BadRequestApiException("Trạng thái phải là DRAFT, OPEN, CLOSED hoặc CANCELLED.");
    }

    private async Task<(DateTime Start, DateTime End)> ValidateAsync(EventRequest r, bool isCreate, CancellationToken ct)
    {
        var start = Helpers.ToUtc(r.StartTime);
        var end = Helpers.ToUtc(r.EndTime);

        var e = new ValidationErrors().Required("title", r.Title, 200);
        if (r.Description is { Length: > 20000 }) e.Add("description", "Mô tả tối đa 20.000 ký tự.");
        if (!string.IsNullOrWhiteSpace(r.BannerUrl) && (r.BannerUrl.Length > 500 || !Helpers.IsHttpUrl(r.BannerUrl)))
            e.Add("bannerUrl", "Đường dẫn ảnh phải bắt đầu bằng http:// hoặc https:// (tối đa 500 ký tự).");
        if (end <= start) e.Add("endTime", "Thời gian kết thúc phải sau thời gian bắt đầu.");
        if (isCreate && start <= DateTime.UtcNow) e.Add("startTime", "Thời gian bắt đầu phải ở tương lai.");
        e.ThrowIfAny();

        if (await _repo.GetVenueAsync(r.VenueId, ct) is null)
            throw new BadRequestApiException("Địa điểm không tồn tại.", new Dictionary<string, string[]> { ["venueId"] = new[] { "Địa điểm không tồn tại." } });

        return (start, end);
    }
}
