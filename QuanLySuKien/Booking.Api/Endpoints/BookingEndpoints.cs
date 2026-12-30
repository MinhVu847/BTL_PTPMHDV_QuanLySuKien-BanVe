using Booking.Api.Models;
using Booking.Api.Repositories;
using Booking.Api.Services;
using EventTicketing.Shared.Paging;
using EventTicketing.Shared.Security;
using Microsoft.AspNetCore.RateLimiting;

namespace Booking.Api.Endpoints;

public static class BookingEndpoints
{
    public static void MapBookingEndpoints(this WebApplication app)
    {
        // ----- Đặt vé và xem đơn của mình -----
        app.MapPost("/orders", async (CreateOrderRequest r, OrderService s, CancellationToken ct) =>
        {
            var order = await s.CreateAsync(r, ct);
            return Results.Created($"/orders/{order.Id}", order);
        }).RequirePermission("ORDERS.CREATE").RequireRateLimiting("booking");

        app.MapGet("/orders/mine", async (string? status, string? sort, int? page, int? pageSize,
                OrderService s, CancellationToken ct) =>
        {
            var q = new OrderListQuery { Status = status, Sort = sort }.WithPaging<OrderListQuery>(page, pageSize);
            return Results.Ok(await s.ListMineAsync(q, ct));
        }).RequirePermission("ORDERS.VIEW_OWN");

        app.MapGet("/orders/{id:long}", async (long id, OrderService s, CancellationToken ct) =>
            Results.Ok(await s.GetAsync(id, ct))).RequirePermission("ORDERS.VIEW_OWN");

        app.MapPost("/orders/{id:long}/cancel", async (long id, OrderService s, CancellationToken ct) =>
            Results.Ok(await s.CancelAsync(id, ct))).RequirePermission("ORDERS.CREATE");

        // ----- Manager, Admin -----
        app.MapGet("/events/{eventId:long}/orders", async (long eventId, string? q, string? status, string? sort,
                int? page, int? pageSize, OrderService s, CancellationToken ct) =>
        {
            var query = new OrderListQuery { Q = q, Status = status, Sort = sort }.WithPaging<OrderListQuery>(page, pageSize);
            return Results.Ok(await s.ListByEventAsync(eventId, query, ct));
        }).RequirePermission("ORDERS.VIEW_EVENT");

        // ----- Admin -----
        app.MapGet("/orders", async (string? q, string? status, long? eventId, long? userId, string? sort,
                int? page, int? pageSize, OrderService s, CancellationToken ct) =>
        {
            var query = new OrderListQuery { Q = q, Status = status, EventId = eventId, UserId = userId, Sort = sort }
                .WithPaging<OrderListQuery>(page, pageSize);
            return Results.Ok(await s.ListAllAsync(query, ct));
        }).RequirePermission("ORDERS.VIEW_ALL");

        // ----- Công khai: còn bao nhiêu vé -----
        app.MapGet("/ticket-types/{id:long}/availability", async (long id, OrderService s, CancellationToken ct) =>
            Results.Ok(await s.GetAvailabilityAsync(id, ct)));

        app.MapGet("/audit-logs", async (string? q, string? sort, int? page, int? pageSize,
                BookingRepository repo, CancellationToken ct) =>
        {
            var query = new PagedRequest { Q = q, Sort = sort }.WithPaging<PagedRequest>(page, pageSize);
            return Results.Ok(await repo.ListAuditLogsAsync(query, ct));
        }).RequirePermission("AUDIT_LOGS.VIEW");
    }
}
