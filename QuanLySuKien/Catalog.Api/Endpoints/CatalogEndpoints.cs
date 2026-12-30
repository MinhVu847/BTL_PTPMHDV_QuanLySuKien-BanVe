using Catalog.Api.Models;
using Catalog.Api.Repositories;
using Catalog.Api.Services;
using EventTicketing.Shared.Paging;
using EventTicketing.Shared.Security;
using Microsoft.AspNetCore.Mvc;

namespace Catalog.Api.Endpoints;

public static class CatalogEndpoints
{
    public static void MapCatalogEndpoints(this WebApplication app)
    {
        // ================= Sự kiện: xem công khai =================
        app.MapGet("/events", async (string? q, string? city, [FromQuery(Name = "from")] DateTime? dateFrom,
                [FromQuery(Name = "to")] DateTime? dateTo, string? status, string? sort, int? page, int? pageSize,
                EventService s, CancellationToken ct) =>
        {
            var query = new EventListQuery { Q = q, City = city, From = dateFrom, To = dateTo, Status = status, Sort = sort }
                .WithPaging<EventListQuery>(page, pageSize);
            return Results.Ok(await s.ListPublicAsync(query, ct));
        });

        app.MapGet("/events/{id:long}", async (long id, EventService s, CancellationToken ct) =>
            Results.Ok(await s.GetAsync(id, ct)));

        app.MapGet("/events/{id:long}/ticket-types", async (long id, TicketTypeService s, CancellationToken ct) =>
            Results.Ok(await s.ListAsync(id, ct)));

        // ================= Sự kiện: quản lý =================
        // Bổ sung ngoài hợp đồng ban đầu: danh sách cho Manager/Admin, có cả sự kiện nháp.
        app.MapGet("/manage/events", async (string? q, string? city, [FromQuery(Name = "from")] DateTime? dateFrom,
                [FromQuery(Name = "to")] DateTime? dateTo, string? status, string? sort, int? page, int? pageSize,
                EventService s, CancellationToken ct) =>
        {
            var query = new EventListQuery { Q = q, City = city, From = dateFrom, To = dateTo, Status = status, Sort = sort }
                .WithPaging<EventListQuery>(page, pageSize);
            return Results.Ok(await s.ListManageAsync(query, ct));
        }).RequirePermission("EVENTS.UPDATE");

        app.MapPost("/events", async (EventRequest r, EventService s, CancellationToken ct) =>
        {
            var ev = await s.CreateAsync(r, ct);
            return Results.Created($"/events/{ev.Id}", ev);
        }).RequirePermission("EVENTS.CREATE");

        app.MapPut("/events/{id:long}", async (long id, EventRequest r, EventService s, CancellationToken ct) =>
            Results.Ok(await s.UpdateAsync(id, r, ct))).RequirePermission("EVENTS.UPDATE");

        app.MapDelete("/events/{id:long}", async (long id, EventService s, CancellationToken ct) =>
            Results.Ok(await s.DeleteAsync(id, ct))).RequirePermission("EVENTS.DELETE");

        app.MapPost("/events/{id:long}/publish", async (long id, EventService s, CancellationToken ct) =>
            Results.Ok(await s.PublishAsync(id, ct))).RequirePermission("EVENTS.PUBLISH");

        app.MapPost("/events/{id:long}/close", async (long id, EventService s, CancellationToken ct) =>
            Results.Ok(await s.CloseAsync(id, ct))).RequirePermission("EVENTS.PUBLISH");

        app.MapPost("/events/{id:long}/cancel", async (long id, CancelEventRequest r, EventService s, CancellationToken ct) =>
            Results.Ok(await s.CancelAsync(id, r, ct))).RequirePermission("EVENTS.CANCEL");

        // ================= Loại vé =================
        app.MapPost("/events/{id:long}/ticket-types", async (long id, TicketTypeRequest r, TicketTypeService s, CancellationToken ct) =>
        {
            var tt = await s.CreateAsync(id, r, ct);
            return Results.Created($"/events/{id}/ticket-types", tt);
        }).RequirePermission("TICKET_TYPES.CREATE");

        app.MapPut("/ticket-types/{id:long}", async (long id, TicketTypeRequest r, TicketTypeService s, CancellationToken ct) =>
            Results.Ok(await s.UpdateAsync(id, r, ct))).RequirePermission("TICKET_TYPES.UPDATE");

        app.MapDelete("/ticket-types/{id:long}", async (long id, TicketTypeService s, CancellationToken ct) =>
            Results.Ok(await s.DeleteAsync(id, ct))).RequirePermission("TICKET_TYPES.DELETE");

        // ================= Địa điểm =================
        app.MapGet("/venues", async (string? city, string? q, VenueService s, CancellationToken ct) =>
            Results.Ok(await s.ListAsync(city, q, ct)));

        app.MapPost("/venues", async (VenueRequest r, VenueService s, CancellationToken ct) =>
        {
            var v = await s.CreateAsync(r, ct);
            return Results.Created($"/venues/{v.Id}", v);
        }).RequirePermission("VENUES.CREATE");

        app.MapPut("/venues/{id:long}", async (long id, VenueRequest r, VenueService s, CancellationToken ct) =>
            Results.Ok(await s.UpdateAsync(id, r, ct))).RequirePermission("VENUES.UPDATE");

        app.MapDelete("/venues/{id:long}", async (long id, VenueService s, CancellationToken ct) =>
            Results.Ok(await s.DeleteAsync(id, ct))).RequirePermission("VENUES.DELETE");

        // ================= Nhật ký =================
        app.MapGet("/audit-logs", async (string? q, string? sort, int? page, int? pageSize,
                CatalogRepository repo, CancellationToken ct) =>
        {
            var query = new PagedRequest { Q = q, Sort = sort }.WithPaging<PagedRequest>(page, pageSize);
            return Results.Ok(await repo.ListAuditLogsAsync(query, ct));
        }).RequirePermission("AUDIT_LOGS.VIEW");
    }
}
