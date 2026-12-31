using EventTicketing.Shared.Paging;
using EventTicketing.Shared.Security;
using Ticketing.Api.Models;
using Ticketing.Api.Services;

namespace Ticketing.Api.Endpoints;

public static class NotificationEndpoints
{
    public static void MapNotificationEndpoints(this WebApplication app)
    {
        // ---- Thông báo trong ứng dụng ----
        app.MapGet("/notifications/mine", async (string? q, string? type, bool? isRead, string? sort,
                int? page, int? pageSize, NotificationService s, CancellationToken ct) =>
        {
            var query = new NotificationListQuery { Q = q, Type = type, IsRead = isRead, Sort = sort }
                .WithPaging<NotificationListQuery>(page, pageSize);
            return Results.Ok(await s.ListMineAsync(query, ct));
        }).RequirePermission("NOTIFICATIONS.VIEW_OWN");

        app.MapGet("/notifications/unread-count", async (NotificationService s, CancellationToken ct) =>
            Results.Ok(await s.UnreadCountAsync(ct))).RequirePermission("NOTIFICATIONS.VIEW_OWN");

        app.MapPut("/notifications/{id:long}/read", async (long id, NotificationService s, CancellationToken ct) =>
            Results.Ok(await s.MarkReadAsync(id, ct))).RequirePermission("NOTIFICATIONS.VIEW_OWN");

        // ---- Webhook của sự kiện ----
        app.MapGet("/webhooks/{eventId:long}", async (long eventId, WebhookService s, CancellationToken ct) =>
            Results.Ok(await s.GetAsync(eventId, ct))).RequirePermission("WEBHOOKS.MANAGE");

        app.MapPut("/webhooks/{eventId:long}", async (long eventId, WebhookRequest r, WebhookService s, CancellationToken ct) =>
            Results.Ok(await s.UpsertAsync(eventId, r, ct))).RequirePermission("WEBHOOKS.MANAGE");

        app.MapDelete("/webhooks/{eventId:long}", async (long eventId, WebhookService s, CancellationToken ct) =>
            Results.Ok(await s.DeleteAsync(eventId, ct))).RequirePermission("WEBHOOKS.MANAGE");

        app.MapGet("/webhooks/{eventId:long}/deliveries", async (long eventId, string? status, string? sort,
                int? page, int? pageSize, WebhookService s, CancellationToken ct) =>
        {
            var query = new DeliveryListQuery { Status = status, Sort = sort }.WithPaging<DeliveryListQuery>(page, pageSize);
            return Results.Ok(await s.ListDeliveriesAsync(eventId, query, ct));
        }).RequirePermission("WEBHOOKS.MANAGE");
    }
}
