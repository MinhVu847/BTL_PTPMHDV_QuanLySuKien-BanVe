using EventTicketing.Shared.Contracts;
using EventTicketing.Shared.Paging;
using EventTicketing.Shared.Security;
using EventTicketing.Shared.Web;
using Ticketing.Api.Models;
using Ticketing.Api.Repositories;

namespace Ticketing.Api.Services;

/// <summary>Tạo thông báo (email vào hàng chờ, thông báo trong ứng dụng) và cho người dùng xem thông báo của mình.</summary>
public class NotificationService
{
    private readonly NotificationRepository _repo;
    private readonly CatalogClient _catalog;
    private readonly ICurrentUser _current;

    public NotificationService(NotificationRepository repo, CatalogClient catalog, ICurrentUser current)
    {
        _repo = repo; _catalog = catalog; _current = current;
    }

    // ==================== Tạo thông báo ====================
    public async Task NotifyTicketsIssuedAsync(OrderConfirmed m, IReadOnlyList<TicketDto> tickets, CancellationToken ct)
    {
        if (tickets.Count == 0) return;

        var title = await EventTitleAsync(m.EventId, ct);
        var subject = $"Vé của bạn cho {title}";
        var body = $"Xin chào {m.BuyerName}, bạn đã đặt thành công {tickets.Count} vé cho sự kiện \"{title}\". " +
                   "Vé PDF có mã QR nằm trong file đính kèm. Bạn cũng có thể xem vé trong mục Vé của tôi.";
        var firstTicket = tickets[0].Id;

        await _repo.InsertNotificationAsync(m.UserId, m.EventId, firstTicket, "TICKET_ISSUED", "EMAIL", m.BuyerEmail, subject, body, ct);
        await _repo.InsertNotificationAsync(m.UserId, m.EventId, firstTicket, "TICKET_ISSUED", "INAPP", null, subject, body, ct);
    }

    public async Task NotifyEventCancelledAsync(long eventId, long userId, string email, int ticketCount, bool refunded, CancellationToken ct)
    {
        var title = await EventTitleAsync(eventId, ct);
        var subject = $"Sự kiện \"{title}\" đã bị huỷ";
        var body = $"Rất tiếc, sự kiện \"{title}\" đã bị huỷ. {ticketCount} vé của bạn đã được huỷ" +
                   (refunded ? " và bạn sẽ được hoàn 100% tiền vé. Chúng tôi sẽ báo khi hoàn tiền xong." : ".");

        await _repo.InsertNotificationAsync(userId, eventId, null, "EVENT_CANCELLED", "EMAIL", email, subject, body, ct);
        await _repo.InsertNotificationAsync(userId, eventId, null, "EVENT_CANCELLED", "INAPP", null, subject, body, ct);
    }

    public async Task NotifyRefundAsync(RefundCompleted m, CancellationToken ct)
    {
        var amount = TicketPdfService.FormatMoney(m.Amount);
        var subject = $"Đã hoàn tiền đơn #{m.OrderId}";
        var body = $"Chúng tôi đã hoàn {amount} cho đơn hàng #{m.OrderId}. Số tiền sẽ về phương thức thanh toán ban đầu của bạn.";

        await _repo.InsertNotificationAsync(m.UserId, null, null, "REFUND", "EMAIL", m.BuyerEmail, subject, body, ct);
        await _repo.InsertNotificationAsync(m.UserId, null, null, "REFUND", "INAPP", null, subject, body, ct);
    }

    public Task NotifyPasswordResetAsync(PasswordResetRequested m, CancellationToken ct)
    {
        var body = $"Bạn vừa yêu cầu đặt lại mật khẩu. Bấm vào liên kết sau để đặt mật khẩu mới (hết hạn lúc {m.ExpiresAt:HH:mm dd/MM/yyyy} UTC):\n\n{m.ResetLink}\n\n" +
                   "Nếu không phải bạn yêu cầu, hãy bỏ qua email này.";
        return _repo.InsertNotificationAsync(m.UserId, null, null, "PASSWORD_RESET", "EMAIL", m.Email, "Đặt lại mật khẩu", body, ct);
    }

    // ==================== API cho người dùng ====================
    public Task<PagedResult<NotificationDto>> ListMineAsync(NotificationListQuery q, CancellationToken ct) =>
        _repo.ListInAppAsync(_current.RequireUserId(), q, ct);

    public async Task<object> UnreadCountAsync(CancellationToken ct) =>
        new { unread = await _repo.UnreadCountAsync(_current.RequireUserId(), ct) };

    public async Task<object> MarkReadAsync(long id, CancellationToken ct)
    {
        if (!await _repo.MarkReadAsync(id, _current.RequireUserId(), ct))
            throw new NotFoundApiException("Không tìm thấy thông báo.");
        return new { id, isRead = true };
    }

    private async Task<string> EventTitleAsync(long eventId, CancellationToken ct)
    {
        try { return (await _catalog.GetEventAsync(eventId, ct))?.Title ?? $"sự kiện #{eventId}"; }
        catch (ApiException) { return $"sự kiện #{eventId}"; }
    }
}
