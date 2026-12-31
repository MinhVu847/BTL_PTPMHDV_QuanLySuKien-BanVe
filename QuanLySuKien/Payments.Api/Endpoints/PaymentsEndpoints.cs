using EventTicketing.Shared.Paging;
using EventTicketing.Shared.Security;
using Payments.Api.Models;
using Payments.Api.Repositories;
using Payments.Api.Services;

namespace Payments.Api.Endpoints;

public static class PaymentsEndpoints
{
    public static void MapPaymentsEndpoints(this WebApplication app)
    {
        app.MapPost("/payments/{orderId:long}/pay", async (long orderId, PayRequest r, PaymentService s, CancellationToken ct) =>
            Results.Ok(await s.PayAsync(orderId, r, ct))).RequirePermission("PAYMENTS.PAY");

        app.MapGet("/payments/mine", async (string? status, string? sort, int? page, int? pageSize,
                PaymentService s, CancellationToken ct) =>
        {
            var q = new PaymentListQuery { Status = status, Sort = sort }.WithPaging<PaymentListQuery>(page, pageSize);
            return Results.Ok(await s.ListMineAsync(q, ct));
        }).RequirePermission("PAYMENTS.VIEW_OWN");

        app.MapGet("/payments/{id:long}", async (long id, PaymentService s, CancellationToken ct) =>
            Results.Ok(await s.GetAsync(id, ct))).RequirePermission("PAYMENTS.VIEW_OWN");

        app.MapGet("/payments", async (string? q, string? status, long? orderId, long? userId, string? sort,
                int? page, int? pageSize, PaymentService s, CancellationToken ct) =>
        {
            var query = new PaymentListQuery { Q = q, Status = status, OrderId = orderId, UserId = userId, Sort = sort }
                .WithPaging<PaymentListQuery>(page, pageSize);
            return Results.Ok(await s.ListAllAsync(query, ct));
        }).RequirePermission("PAYMENTS.VIEW_ALL");

        app.MapGet("/invoices/mine", async (string? q, string? sort, int? page, int? pageSize,
                PaymentService s, CancellationToken ct) =>
        {
            var query = new PagedRequest { Q = q, Sort = sort }.WithPaging<PagedRequest>(page, pageSize);
            return Results.Ok(await s.ListInvoicesMineAsync(query, ct));
        }).RequirePermission("PAYMENTS.VIEW_OWN");

        app.MapGet("/invoices/{id:long}", async (long id, PaymentService s, CancellationToken ct) =>
            Results.Ok(await s.GetInvoiceAsync(id, ct))).RequirePermission("PAYMENTS.VIEW_OWN");

        app.MapGet("/audit-logs", async (string? q, string? sort, int? page, int? pageSize,
                PaymentsRepository repo, CancellationToken ct) =>
        {
            var query = new PagedRequest { Q = q, Sort = sort }.WithPaging<PagedRequest>(page, pageSize);
            return Results.Ok(await repo.ListAuditLogsAsync(query, ct));
        }).RequirePermission("AUDIT_LOGS.VIEW");
    }
}
