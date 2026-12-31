using System.Security.Cryptography;
using System.Text.Json;
using EventTicketing.Shared.Auditing;
using EventTicketing.Shared.Paging;
using EventTicketing.Shared.Security;
using EventTicketing.Shared.Web;
using Ticketing.Api.Models;
using Ticketing.Api.Repositories;

namespace Ticketing.Api.Services;

/// <summary>Manager đăng ký một link webhook cho sự kiện; mỗi lần bán hoặc huỷ vé, hệ thống gọi link đó.</summary>
public class WebhookService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly NotificationRepository _repo;
    private readonly CatalogClient _catalog;
    private readonly ICurrentUser _current;
    private readonly IAuditLogger _audit;

    public WebhookService(NotificationRepository repo, CatalogClient catalog, ICurrentUser current, IAuditLogger audit)
    {
        _repo = repo; _catalog = catalog; _current = current; _audit = audit;
    }

    public async Task<WebhookDto> GetAsync(long eventId, CancellationToken ct)
    {
        await EnsureCanManageAsync(eventId, ct);
        return await _repo.GetWebhookAsync(eventId, ct) ?? throw new NotFoundApiException("Sự kiện này chưa đăng ký webhook.");
    }

    public async Task<WebhookDto> UpsertAsync(long eventId, WebhookRequest r, CancellationToken ct)
    {
        await EnsureCanManageAsync(eventId, ct);
        var by = _current.RequireUserId();

        var url = r.Url?.Trim();
        if (string.IsNullOrEmpty(url) || url.Length > 500 ||
            !Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https") ||
            !string.IsNullOrEmpty(uri.UserInfo))
            throw new BadRequestApiException("Link webhook không hợp lệ.",
                new Dictionary<string, string[]> { ["url"] = new[] { "Cần một địa chỉ http hoặc https đầy đủ, tối đa 500 ký tự." } });

        var active = r.IsActive ?? true;
        var existing = await _repo.GetWebhookAsync(eventId, ct);
        if (existing is null)
        {
            var secret = "whsec_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
            var id = await _repo.InsertWebhookAsync(eventId, url, active, secret, by, ct);
            await _audit.LogAsync("WEBHOOK_CREATED", "webhooks", id, null, new { eventId, url, active }, by, ct);
        }
        else
        {
            await _repo.UpdateWebhookAsync(eventId, url, active, by, ct);
            await _audit.LogAsync("WEBHOOK_UPDATED", "webhooks", existing.Id, new { existing.Url, existing.IsActive }, new { url, active }, by, ct);
        }
        return (await _repo.GetWebhookAsync(eventId, ct))!;
    }

    public async Task<object> DeleteAsync(long eventId, CancellationToken ct)
    {
        await EnsureCanManageAsync(eventId, ct);
        if (!await _repo.DeleteWebhookAsync(eventId, ct)) throw new NotFoundApiException("Sự kiện này chưa đăng ký webhook.");
        await _audit.LogAsync("WEBHOOK_DELETED", "webhooks", eventId, null, null, _current.RequireUserId(), ct);
        return new { deleted = true };
    }

    public async Task<PagedResult<WebhookDeliveryDto>> ListDeliveriesAsync(long eventId, DeliveryListQuery q, CancellationToken ct)
    {
        await EnsureCanManageAsync(eventId, ct);
        return await _repo.ListDeliveriesAsync(eventId, q, ct);
    }

    /// <summary>Xếp một lần gửi vào hàng chờ (WebhookDispatcher sẽ gửi). Không có link hoặc link đang tắt thì bỏ qua.</summary>
    public async Task EnqueueAsync(string eventType, TicketDto t, CancellationToken ct)
    {
        var hook = await _repo.GetWebhookAsync(t.EventId, ct);
        if (hook is null || !hook.IsActive) return;

        var payload = JsonSerializer.Serialize(new
        {
            id = Guid.NewGuid().ToString("N"),
            type = eventType,
            occurredAt = DateTime.UtcNow,
            data = new
            {
                eventId = t.EventId, orderId = t.OrderId, ticketId = t.Id, ticketTypeId = t.TicketTypeId,
                holderName = t.HolderName, price = t.Price, status = t.Status
            }
        }, Json);

        await _repo.InsertDeliveryAsync(hook.Id, t.Id, eventType, payload, ct);
    }

    private async Task EnsureCanManageAsync(long eventId, CancellationToken ct)
    {
        var ev = await _catalog.GetEventAsync(eventId, ct) ?? throw new NotFoundApiException("Không tìm thấy sự kiện.");
        if (!_current.IsAdmin && ev.ManagerId != _current.UserId)
            throw new ForbiddenApiException("Bạn không phải Manager của sự kiện này.");
    }
}
