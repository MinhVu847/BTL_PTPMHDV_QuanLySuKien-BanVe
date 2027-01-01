using EventTicketing.Shared.Auditing;
using EventTicketing.Shared.Caching;
using EventTicketing.Shared.Contracts;
using EventTicketing.Shared.Messaging;
using EventTicketing.Shared.Paging;
using EventTicketing.Shared.Security;
using EventTicketing.Shared.Web;
using Ticketing.Api.Models;
using Ticketing.Api.Repositories;

namespace Ticketing.Api.Services;

public class TicketService
{
    private readonly TicketingRepository _repo;
    private readonly CatalogClient _catalog;
    private readonly IAuditLogger _audit;
    private readonly ICurrentUser _current;
    private readonly IMessagePublisher _bus;
    private readonly NotificationRepository _notifRepo;
    private readonly NotificationService _notify;
    private readonly WebhookService _hooks;
    private readonly ILogger<TicketService> _logger;
    private readonly ICacheService _cache;

    public TicketService(TicketingRepository repo, CatalogClient catalog, IAuditLogger audit,
        ICurrentUser current, IMessagePublisher bus, NotificationRepository notifRepo,
        NotificationService notify, WebhookService hooks, ILogger<TicketService> logger, ICacheService cache)
    {
        _repo = repo; _catalog = catalog; _audit = audit; _current = current; _bus = bus;
        _notifRepo = notifRepo; _notify = notify; _hooks = hooks; _logger = logger; _cache = cache;
    }

    // ==================== Được Consumer gọi ====================
    /// <summary>Đơn đã xác nhận: phát hành đủ số vé, mỗi vé một mã QR riêng.</summary>
    public async Task IssueAsync(OrderConfirmed m, CancellationToken ct)
    {
        var n = await _repo.IssueTicketsAsync(m.OrderId, m.EventId, m.TicketTypeId, m.UserId,
            m.BuyerName, m.BuyerEmail, m.UnitPrice, m.Quantity, ct);
        if (n == 0) return;

        await _audit.LogAsync("TICKETS_ISSUED", "orders", m.OrderId, null, new { m.OrderId, count = n, m.EventId }, m.UserId, ct);
        await _cache.BumpVersionAsync(ReportService.CacheScope, ct);   // báo cáo cũ không còn đúng

        // Email, thông báo và webhook không được làm hỏng việc phát hành vé: lỗi chỉ ghi log
        var tickets = await _notifRepo.GetTicketsByOrderAsync(m.OrderId, ct);
        await SafeAsync("thông báo vé", () => _notify.NotifyTicketsIssuedAsync(m, tickets, ct));
        foreach (var t in tickets)
            await SafeAsync("webhook TICKET_SOLD", () => _hooks.EnqueueAsync("TICKET_SOLD", t, ct));
    }

    private async Task SafeAsync(string what, Func<Task> action)
    {
        try { await action(); }
        catch (Exception ex) { _logger.LogError(ex, "Lỗi {What}", what); }
    }

    // ==================== Xem vé ====================
    public Task<PagedResult<TicketDto>> ListMineAsync(TicketListQuery q, CancellationToken ct)
    {
        q.UserId = _current.RequireUserId();
        return _repo.ListTicketsAsync(q, ct);
    }

    public async Task<TicketDetailDto> GetDetailAsync(long id, CancellationToken ct)
    {
        var t = await GetOwnedAsync(id, ct);
        var ev = await SafeEventAsync(t.EventId, ct);
        return new TicketDetailDto
        {
            Ticket = t,
            Event = ev,
            TicketTypeName = await _catalog.GetTicketTypeNameAsync(t.EventId, t.TicketTypeId, ct),
            QrImage = TicketPdfService.QrDataUri(t.QrToken)
        };
    }

    public async Task<(byte[] Bytes, string FileName)> GetPdfAsync(long id, CancellationToken ct)
    {
        var t = await GetOwnedAsync(id, ct);
        var ev = await _catalog.GetEventAsync(t.EventId, ct) ?? throw new NotFoundApiException("Không tìm thấy sự kiện của vé.");
        var typeName = await _catalog.GetTicketTypeNameAsync(t.EventId, t.TicketTypeId, ct);
        return (TicketPdfService.BuildPdf(t, ev, typeName), $"ve-{t.Id}.pdf");
    }

    // ==================== Huỷ vé ====================
    /// <summary>
    /// Chính sách hoàn tiền: từ 7 ngày trở lên trước sự kiện hoàn 100%, từ 3 đến dưới 7 ngày hoàn 50%,
    /// dưới 3 ngày không hoàn. Vé miễn phí luôn hoàn 0. Sự kiện đã bắt đầu thì không huỷ được.
    /// </summary>
    public async Task<CancelTicketResult> CancelAsync(long id, CancelTicketRequest? r, CancellationToken ct)
    {
        var userId = _current.RequireUserId();
        var t = await GetOwnedAsync(id, ct);
        if (t.UserId != userId) throw new ForbiddenApiException("Chỉ chủ vé mới được huỷ vé.");
        if (t.Status != "VALID") throw new ConflictApiException($"Vé đang ở trạng thái {t.Status}, không huỷ được.");

        var ev = await _catalog.GetEventAsync(t.EventId, ct) ?? throw new NotFoundApiException("Không tìm thấy sự kiện của vé.");
        var daysLeft = (ev.StartTime - DateTime.UtcNow).TotalDays;
        if (daysLeft <= 0) throw new ConflictApiException("Sự kiện đã bắt đầu, không thể huỷ vé.");

        var percent = daysLeft >= 7 ? 100 : daysLeft >= 3 ? 50 : 0;
        var amount = t.Price <= 0 ? 0 : Math.Round(t.Price * percent / 100m, 0, MidpointRounding.AwayFromZero);
        if (t.Price <= 0) percent = 0;

        if (!await _repo.CancelTicketAsync(t.Id, userId, ct))
            throw new ConflictApiException("Vé vừa được thay đổi trạng thái, hãy tải lại.");

        var reason = string.IsNullOrWhiteSpace(r?.Reason) ? "USER_REQUEST" : r!.Reason!.Trim();
        if (reason.Length > 200) reason = reason[..200];

        await _audit.LogAsync("TICKET_CANCELLED", "tickets", t.Id, new { status = "VALID" },
            new { status = "CANCELLED", percent, amount }, userId, ct);
        await _bus.PublishAsync(new TicketCancelled(t.Id, t.OrderId, t.EventId, t.TicketTypeId, t.Price,
            percent, amount, reason, userId), ct);

        await _cache.BumpVersionAsync(ReportService.CacheScope, ct);
        t.Status = "CANCELLED";
        await SafeAsync("webhook TICKET_CANCELLED", () => _hooks.EnqueueAsync("TICKET_CANCELLED", t, ct));
        return new CancelTicketResult { Ticket = t, RefundPercent = percent, RefundAmount = amount };
    }

    // ==================== Check-in ====================
    /// <summary>
    /// Quét QR tại cửa. Mọi lần quét đều được ghi lại. Kết quả luôn trả 200, xem trường success/result:
    /// SUCCESS, ALREADY_USED, CANCELLED_TICKET, WRONG_EVENT, INVALID.
    /// </summary>
    public async Task<CheckInResult> CheckInAsync(CheckInRequest r, CancellationToken ct)
    {
        var by = _current.RequireUserId();
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(r.QrToken)) errors["qrToken"] = new[] { "Thiếu mã QR." };
        if (r.EventId is null or <= 0) errors["eventId"] = new[] { "Thiếu eventId." };
        if (errors.Count > 0) throw new BadRequestApiException("Dữ liệu check-in không hợp lệ.", errors);

        var eventId = r.EventId!.Value;
        await EnsureCanManageEventAsync(eventId, ct);

        var token = r.QrToken!.Trim();
        var ticket = await _repo.GetTicketByQrAsync(token, ct);

        string result, message;
        if (ticket is null)
        {
            result = "INVALID"; message = "Mã QR không tồn tại.";
        }
        else if (ticket.EventId != eventId)
        {
            result = "WRONG_EVENT"; message = "Vé này thuộc sự kiện khác.";
        }
        else if (await _repo.MarkUsedAsync(ticket.Id, eventId, by, ct))
        {
            result = "SUCCESS"; message = $"Check-in thành công: {ticket.HolderName}.";
            ticket.Status = "USED"; ticket.UsedAt = DateTime.UtcNow;
        }
        else
        {
            // Không đánh dấu được: đọc lại để biết vì sao (đã dùng hay đã huỷ)
            ticket = await _repo.GetTicketAsync(ticket.Id, ct) ?? ticket;
            if (ticket.Status == "CANCELLED") { result = "CANCELLED_TICKET"; message = "Vé đã bị huỷ."; }
            else if (ticket.Status == "USED") { result = "ALREADY_USED"; message = $"Vé đã được dùng lúc {ticket.UsedAt:HH:mm:ss dd/MM/yyyy} (UTC)."; }
            else { result = "INVALID"; message = "Vé không hợp lệ."; }
        }

        await _repo.InsertCheckInAsync(ticket?.Id, eventId, by, result, ct);
        if (result == "SUCCESS")
            await _audit.LogAsync("CHECKIN_SUCCESS", "tickets", ticket!.Id, null, new { eventId }, by, ct);
        if (result == "SUCCESS") await _cache.BumpVersionAsync(ReportService.CacheScope, ct);

        return new CheckInResult { Success = result == "SUCCESS", Result = result, Message = message, Ticket = ticket };
    }

    public async Task<PagedResult<CheckInDto>> ListCheckInsAsync(long eventId, CheckInListQuery q, CancellationToken ct)
    {
        await EnsureCanManageEventAsync(eventId, ct);
        return await _repo.ListCheckInsAsync(eventId, q, ct);
    }

    // ==================== Nội bộ ====================
    /// <summary>Lấy vé của chính mình (Admin xem được mọi vé). Vé của người khác trả 404 để không lộ sự tồn tại.</summary>
    private async Task<TicketDto> GetOwnedAsync(long id, CancellationToken ct)
    {
        var t = await _repo.GetTicketAsync(id, ct) ?? throw new NotFoundApiException("Không tìm thấy vé.");
        if (!_current.IsAdmin && t.UserId != _current.UserId) throw new NotFoundApiException("Không tìm thấy vé.");
        return t;
    }

    private async Task EnsureCanManageEventAsync(long eventId, CancellationToken ct)
    {
        var ev = await _catalog.GetEventAsync(eventId, ct) ?? throw new NotFoundApiException("Không tìm thấy sự kiện.");
        if (!_current.IsAdmin && ev.ManagerId != _current.UserId)
            throw new ForbiddenApiException("Bạn không phải Manager của sự kiện này.");
    }

    private async Task<EventInfo?> SafeEventAsync(long eventId, CancellationToken ct)
    {
        try { return await _catalog.GetEventAsync(eventId, ct); }
        catch (ApiException) { return null; }   // Catalog tắt thì vẫn xem được vé, chỉ thiếu tên sự kiện
    }
}
