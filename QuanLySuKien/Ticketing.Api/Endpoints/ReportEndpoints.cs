using EventTicketing.Shared.Security;
using EventTicketing.Shared.Web;
using Microsoft.AspNetCore.Mvc;
using Ticketing.Api.Services;

namespace Ticketing.Api.Endpoints;

public static class ReportEndpoints
{
    /// <summary>Admin có REPORTS.VIEW_ALL, Manager có REPORTS.VIEW_OWN: có một trong hai là xem được.</summary>
    private static readonly Action<Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder> ViewPolicy = p =>
        p.RequireAuthenticatedUser().RequireAssertion(ctx =>
            ctx.User.HasClaim("perm", "REPORTS.VIEW_OWN") || ctx.User.HasClaim("perm", "REPORTS.VIEW_ALL"));

    public static void MapReportEndpoints(this WebApplication app)
    {
        app.MapGet("/reports/dashboard", async ([FromQuery(Name = "from")] DateTime? dateFrom,
                [FromQuery(Name = "to")] DateTime? dateTo, ReportService s, CancellationToken ct) =>
            Results.Ok(await s.DashboardAsync(dateFrom, dateTo, ct))).RequireAuthorization(ViewPolicy);

        app.MapGet("/reports/events/{eventId:long}", async (long eventId, ReportService s, CancellationToken ct) =>
            Results.Ok(await s.EventAsync(eventId, ct))).RequireAuthorization(ViewPolicy);

        // format=xlsx hoặc pdf. Có eventId thì xuất báo cáo sự kiện, không có thì xuất tổng quan.
        app.MapGet("/reports/export", async (string? format, long? eventId, [FromQuery(Name = "from")] DateTime? dateFrom,
            [FromQuery(Name = "to")] DateTime? dateTo, ReportService s, CancellationToken ct) =>
        {
            var f = format?.Trim().ToLowerInvariant();
            if (f is not ("xlsx" or "pdf"))
                throw new BadRequestApiException("format phải là xlsx hoặc pdf.",
                    new Dictionary<string, string[]> { ["format"] = new[] { "Chỉ nhận xlsx hoặc pdf." } });

            const string xlsxType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
            if (eventId is not null)
            {
                var r = await s.EventAsync(eventId.Value, ct);
                return f == "xlsx"
                    ? Results.File(ReportExporter.EventXlsx(r), xlsxType, $"bao-cao-su-kien-{eventId}.xlsx")
                    : Results.File(ReportExporter.EventPdf(r), "application/pdf", $"bao-cao-su-kien-{eventId}.pdf");
            }

            var d = await s.DashboardAsync(dateFrom, dateTo, ct);
            return f == "xlsx"
                ? Results.File(ReportExporter.DashboardXlsx(d), xlsxType, "bao-cao-tong-quan.xlsx")
                : Results.File(ReportExporter.DashboardPdf(d), "application/pdf", "bao-cao-tong-quan.pdf");
        }).RequirePermission("REPORTS.EXPORT");
    }
}
