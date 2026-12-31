using EventTicketing.Shared.Paging;
using EventTicketing.Shared.Security;
using Ticketing.Api.Models;
using Ticketing.Api.Repositories;
using Ticketing.Api.Services;

namespace Ticketing.Api.Endpoints;

public static class TicketingEndpoints
{
    public static void MapTicketingEndpoints(this WebApplication app)
    {
        app.MapGet("/tickets/mine", async (string? q, string? status, long? eventId, string? sort,
                int? page, int? pageSize, TicketService s, CancellationToken ct) =>
        {
            var query = new TicketListQuery { Q = q, Status = status, EventId = eventId, Sort = sort }
                .WithPaging<TicketListQuery>(page, pageSize);
            return Results.Ok(await s.ListMineAsync(query, ct));
        }).RequirePermission("TICKETS.VIEW_OWN");

        app.MapGet("/tickets/{id:long}", async (long id, TicketService s, CancellationToken ct) =>
            Results.Ok(await s.GetDetailAsync(id, ct))).RequirePermission("TICKETS.VIEW_OWN");

        app.MapGet("/tickets/{id:long}/pdf", async (long id, TicketService s, CancellationToken ct) =>
        {
            var (bytes, name) = await s.GetPdfAsync(id, ct);
            return Results.File(bytes, "application/pdf", name);
        }).RequirePermission("TICKETS.DOWNLOAD");

        app.MapPost("/tickets/{id:long}/cancel", async (long id, CancelTicketRequest? r, TicketService s, CancellationToken ct) =>
            Results.Ok(await s.CancelAsync(id, r, ct))).RequirePermission("TICKETS.CANCEL_OWN");

        app.MapPost("/check-in", async (CheckInRequest r, TicketService s, CancellationToken ct) =>
            Results.Ok(await s.CheckInAsync(r, ct))).RequirePermission("CHECKIN.SCAN");

        app.MapGet("/events/{eventId:long}/check-ins", async (long eventId, string? q, string? result, string? sort,
                int? page, int? pageSize, TicketService s, CancellationToken ct) =>
        {
            var query = new CheckInListQuery { Q = q, Result = result, Sort = sort }.WithPaging<CheckInListQuery>(page, pageSize);
            return Results.Ok(await s.ListCheckInsAsync(eventId, query, ct));
        }).RequirePermission("CHECKIN.VIEW");

        app.MapGet("/audit-logs", async (string? q, string? sort, int? page, int? pageSize,
                TicketingRepository repo, CancellationToken ct) =>
        {
            var query = new PagedRequest { Q = q, Sort = sort }.WithPaging<PagedRequest>(page, pageSize);
            return Results.Ok(await repo.ListAuditLogsAsync(query, ct));
        }).RequirePermission("AUDIT_LOGS.VIEW");
    }
}
