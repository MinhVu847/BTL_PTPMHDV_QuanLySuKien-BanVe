using EventTicketing.Shared.Auditing;
using EventTicketing.Shared.Caching;
using EventTicketing.Shared.Contracts;
using EventTicketing.Shared.Messaging;
using Ticketing.Api.Repositories;

namespace Ticketing.Api.Services;

/// <summary>
/// Sự kiện bị huỷ: huỷ mọi vé còn hiệu lực (VALID) và hoàn 100%. Vé đã check-in (USED) giữ nguyên.
/// Mỗi vé huỷ được gửi message TicketCancelled để Booking trả kho và nhờ Payments hoàn tiền.
/// Chạy lại nhiều lần vẫn an toàn vì chỉ vé còn VALID mới bị huỷ.
/// </summary>
public class EventCancellationService
{
    private readonly TicketingRepository _repo;
    private readonly NotificationService _notify;
    private readonly WebhookService _hooks;
    private readonly IMessagePublisher _bus;
    private readonly IAuditLogger _audit;
    private readonly ICacheService _cache;
    private readonly ILogger<EventCancellationService> _logger;

    public EventCancellationService(TicketingRepository repo, NotificationService notify, WebhookService hooks,
        IMessagePublisher bus, IAuditLogger audit, ICacheService cache, ILogger<EventCancellationService> logger)
    {
        _repo = repo; _notify = notify; _hooks = hooks; _bus = bus; _audit = audit; _cache = cache; _logger = logger;
    }

    public async Task CancelAllTicketsAsync(EventCancelled m, CancellationToken ct)
    {
        var tickets = await _repo.ListValidByEventAsync(m.EventId, ct);
        var cancelled = new List<Models.TicketDto>();

        foreach (var t in tickets)
        {
            if (!await _repo.CancelTicketAsync(t.Id, m.CancelledBy, ct)) continue;   // vừa bị đổi trạng thái: bỏ qua
            t.Status = "CANCELLED";
            cancelled.Add(t);

            var refund = t.Price > 0 ? t.Price : 0;
            await _bus.PublishAsync(new TicketCancelled(t.Id, t.OrderId, t.EventId, t.TicketTypeId, t.Price,
                t.Price > 0 ? 100 : 0, refund, "EVENT_CANCELLED", m.CancelledBy), ct);

            try { await _hooks.EnqueueAsync("TICKET_CANCELLED", t, ct); }
            catch (Exception ex) { _logger.LogError(ex, "Lỗi xếp webhook cho vé {TicketId}", t.Id); }
        }
        if (cancelled.Count == 0) return;

        await _audit.LogAsync("EVENT_TICKETS_CANCELLED", "events", m.EventId, null, new { count = cancelled.Count }, m.CancelledBy, ct);
        await _cache.BumpVersionAsync(ReportService.CacheScope, ct);

        // Mỗi người mua nhận một thông báo cho sự kiện này
        foreach (var g in cancelled.GroupBy(t => new { t.UserId, t.BuyerEmail }))
        {
            try
            {
                await _notify.NotifyEventCancelledAsync(m.EventId, g.Key.UserId, g.Key.BuyerEmail,
                    g.Count(), g.Any(t => t.Price > 0), ct);
            }
            catch (Exception ex) { _logger.LogError(ex, "Lỗi tạo thông báo huỷ sự kiện cho người dùng {UserId}", g.Key.UserId); }
        }
    }
}
