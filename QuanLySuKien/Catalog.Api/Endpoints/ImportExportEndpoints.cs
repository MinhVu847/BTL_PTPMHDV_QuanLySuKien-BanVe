using EventTicketing.Shared.Security;
using EventTicketing.Shared.Web;
using Catalog.Api.Services;

namespace Catalog.Api.Endpoints;

public static class ImportExportEndpoints
{
    public static void MapImportExportEndpoints(this WebApplication app)
    {
        // Đọc file thẳng từ request (không dùng IFormFile) để khỏi vướng cơ chế antiforgery của .NET 8.
        // Đây là API dùng JWT trong header nên không có rủi ro CSRF kiểu cookie.
        app.MapPost("/import/{target}", async (string target, HttpRequest req, ImportExportService s, CancellationToken ct) =>
        {
            if (!req.HasFormContentType)
                throw new BadRequestApiException("Hãy gửi file bằng form-data, trường tên \"file\".");

            var form = await req.ReadFormAsync(ct);
            var file = form.Files.GetFile("file") ?? throw new BadRequestApiException("Thiếu trường file trong form-data.");

            await using var stream = file.OpenReadStream();
            return Results.Ok(await s.ImportAsync(target, file.FileName, file.Length, stream, ct));
        }).RequirePermission("IMPORT_EXPORT.IMPORT");

        app.MapGet("/export/{target}", async (string target, string? format, long? eventId,
            HttpContext ctx, ImportExportService s, CancellationToken ct) =>
        {
            var (bytes, type, name, jobId) = await s.ExportAsync(target, format, eventId, ct);
            ctx.Response.Headers["X-Job-Id"] = jobId.ToString();
            return Results.File(bytes, type, name);
        }).RequirePermission("IMPORT_EXPORT.EXPORT");

        app.MapGet("/jobs/{id:long}", async (long id, ImportExportService s, CancellationToken ct) =>
            Results.Ok(await s.GetJobAsync(id, ct))).RequirePermission("IMPORT_EXPORT.IMPORT");
    }
}
