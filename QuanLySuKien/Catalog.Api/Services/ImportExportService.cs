using System.Globalization;
using Catalog.Api.Models;
using Catalog.Api.Repositories;
using EventTicketing.Shared.Auditing;
using EventTicketing.Shared.Security;
using EventTicketing.Shared.Web;

namespace Catalog.Api.Services;

/// <summary>
/// Nhập và xuất Excel, CSV cho sự kiện và loại vé. Mỗi lần nhập hoặc xuất ghi một dòng "job" để xem lại.
/// Nhập dùng lại đúng hàm tạo sự kiện, tạo loại vé nên mọi kiểm tra, ghi nhật ký và gửi message đều giống khi tạo tay.
/// Mỗi dòng độc lập: dòng lỗi bị bỏ qua và báo lại, các dòng đúng vẫn được tạo.
/// </summary>
public class ImportExportService
{
    private const long MaxFileBytes = 2 * 1024 * 1024;
    private static readonly string[] EventHeaders = { "id", "venueId", "venueName", "managerId", "title", "description", "startTime", "endTime", "status", "bannerUrl" };
    private static readonly string[] TicketTypeHeaders = { "id", "eventId", "eventTitle", "name", "price", "quantityTotal", "saleStart", "saleEnd", "version" };
    private static readonly string[] DateFormats =
    {
        "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm", "yyyy-MM-dd", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-ddTHH:mm:ssZ",
        "dd/MM/yyyy HH:mm:ss", "dd/MM/yyyy HH:mm", "dd/MM/yyyy"
    };

    private readonly ImportExportRepository _repo;
    private readonly EventService _events;
    private readonly TicketTypeService _types;
    private readonly IAuditLogger _audit;
    private readonly ICurrentUser _current;

    public ImportExportService(ImportExportRepository repo, EventService events, TicketTypeService types,
        IAuditLogger audit, ICurrentUser current)
    {
        _repo = repo; _events = events; _types = types; _audit = audit; _current = current;
    }

    // ==================== Xuất ====================
    public async Task<(byte[] Bytes, string ContentType, string FileName, long JobId)> ExportAsync(
        string target, string? format, long? eventId, CancellationToken ct)
    {
        var userId = _current.RequireUserId();
        target = CheckTarget(target);
        var f = (format ?? "xlsx").Trim().ToLowerInvariant();
        if (f is not ("xlsx" or "csv"))
            throw new BadRequestApiException("format phải là xlsx hoặc csv.",
                new Dictionary<string, string[]> { ["format"] = new[] { "Chỉ nhận xlsx hoặc csv." } });

        long? managerId = _current.IsAdmin ? null : userId;   // Manager chỉ xuất dữ liệu của mình
        var fileName = $"{target}-{DateTime.UtcNow:yyyyMMdd-HHmmss}.{f}";
        var jobId = await _repo.InsertJobAsync("EXPORT", target, fileName, userId, ct);

        try
        {
            string[] headers;
            List<object?[]> rows;
            if (target == "events")
            {
                headers = EventHeaders;
                rows = (await _repo.ExportEventsAsync(managerId, ct)).Select(e => new object?[]
                    { e.Id, e.VenueId, e.VenueName, e.ManagerId, e.Title, e.Description, e.StartTime, e.EndTime, e.Status, e.BannerUrl }).ToList();
            }
            else
            {
                headers = TicketTypeHeaders;
                rows = (await _repo.ExportTicketTypesAsync(managerId, eventId, ct)).Select(t => new object?[]
                    { t.Id, t.EventId, t.EventTitle, t.Name, t.Price, t.QuantityTotal, t.SaleStart, t.SaleEnd, t.Version }).ToList();
            }

            var bytes = f == "csv" ? TabularFile.WriteCsv(headers, rows) : TabularFile.WriteXlsx(target, headers, rows);
            await _repo.FinishJobAsync(jobId, "DONE", $"Đã xuất {rows.Count} dòng", ct);
            await _audit.LogAsync("EXPORT", "import_export_jobs", jobId, null, new { target, format = f, rows = rows.Count }, ct: ct);

            var type = f == "csv" ? "text/csv; charset=utf-8" : "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
            return (bytes, type, fileName, jobId);
        }
        catch (Exception ex)
        {
            await _repo.FinishJobAsync(jobId, "FAILED", ex.Message, ct);
            throw;
        }
    }

    // ==================== Nhập ====================
    public async Task<ImportResult> ImportAsync(string target, string fileName, long length, Stream content, CancellationToken ct)
    {
        var userId = _current.RequireUserId();
        target = CheckTarget(target);
        if (length <= 0) throw new BadRequestApiException("File rỗng.");
        if (length > MaxFileBytes) throw new BadRequestApiException("File lớn quá 2 MB.");

        var table = TabularFile.Read(content, fileName);   // lỗi định dạng dừng ở đây, chưa tạo job

        var required = target == "events"
            ? new[] { "venueId", "title", "startTime", "endTime" }
            : new[] { "eventId", "name", "price", "quantityTotal", "saleStart", "saleEnd" };
        var missing = required.Where(h => !table.Headers.Contains(h, StringComparer.OrdinalIgnoreCase)).ToList();
        if (missing.Count > 0)
            throw new BadRequestApiException("File thiếu cột bắt buộc: " + string.Join(", ", missing) + ".");

        var jobId = await _repo.InsertJobAsync("IMPORT", target, Path.GetFileName(fileName), userId, ct);
        var result = new ImportResult { JobId = jobId, Total = table.Rows.Count };

        foreach (var row in table.Rows)
        {
            try
            {
                if (target == "events") await ImportEventRowAsync(row, ct);
                else await ImportTicketTypeRowAsync(row, ct);
                result.Succeeded++;
            }
            catch (ApiException ex)
            {
                AddError(result, row.Number, Describe(ex));
            }
            catch (Exception ex) when (ex is FormatException or InvalidOperationException)
            {
                AddError(result, row.Number, ex.Message);
            }
            catch (Exception)
            {
                AddError(result, row.Number, "Lỗi hệ thống khi xử lý dòng này.");
            }
        }

        result.Failed = result.Total - result.Succeeded;
        result.Status = result.Total == 0 || result.Succeeded == 0 ? "FAILED" : "DONE";
        var message = result.Total == 0
            ? "File không có dòng dữ liệu."
            : $"Thành công {result.Succeeded}/{result.Total} dòng." +
              (result.Errors.Count > 0 ? " Lỗi: " + string.Join(" | ", result.Errors.Take(5).Select(e => $"dòng {e.Row}: {e.Message}")) : "");
        await _repo.FinishJobAsync(jobId, result.Status, message, ct);
        await _audit.LogAsync("IMPORT", "import_export_jobs", jobId, null,
            new { target, result.Total, result.Succeeded, result.Failed }, ct: ct);
        return result;
    }

    public async Task<JobDto> GetJobAsync(long id, CancellationToken ct)
    {
        var job = await _repo.GetJobAsync(id, ct) ?? throw new NotFoundApiException("Không tìm thấy job.");
        if (!_current.IsAdmin && job.RequestedBy != _current.UserId) throw new NotFoundApiException("Không tìm thấy job.");
        return job;
    }

    // ==================== Từng dòng ====================
    private async Task ImportEventRowAsync(TabularFile.Row row, CancellationToken ct)
    {
        var req = new EventRequest(
            ParseLong(row.Get("venueId"), "venueId"),
            row.Get("title"),
            row.Get("description"),
            ParseDate(row.Get("startTime"), "startTime"),
            ParseDate(row.Get("endTime"), "endTime"),
            row.Get("bannerUrl"));
        await _events.CreateAsync(req, ct);
    }

    private async Task ImportTicketTypeRowAsync(TabularFile.Row row, CancellationToken ct)
    {
        var req = new TicketTypeRequest(
            row.Get("name"),
            ParseDecimal(row.Get("price"), "price"),
            (int)ParseLong(row.Get("quantityTotal"), "quantityTotal"),
            ParseDate(row.Get("saleStart"), "saleStart"),
            ParseDate(row.Get("saleEnd"), "saleEnd"),
            0);
        await _types.CreateAsync(ParseLong(row.Get("eventId"), "eventId"), req, ct);
    }

    // ==================== Nội bộ ====================
    private static string CheckTarget(string target)
    {
        var t = target.Trim().ToLowerInvariant();
        if (t is not ("events" or "ticket-types"))
            throw new NotFoundApiException("target phải là events hoặc ticket-types.");
        return t;
    }

    private static void AddError(ImportResult r, int row, string message)
    {
        if (r.Errors.Count < 50) r.Errors.Add(new ImportRowError { Row = row, Message = message });
    }

    private static string Describe(ApiException ex)
    {
        var details = ex.Errors?.SelectMany(e => e.Value).ToList();
        return details is { Count: > 0 } ? string.Join("; ", details) : ex.Message;
    }

    private static long ParseLong(string s, string column) =>
        long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v)
            ? v : throw new FormatException($"Cột {column} phải là số nguyên.");

    private static decimal ParseDecimal(string s, string column) =>
        decimal.TryParse(s.Replace(" ", ""), NumberStyles.Number, CultureInfo.InvariantCulture, out var v)
            ? v : throw new FormatException($"Cột {column} phải là số.");

    private static DateTime ParseDate(string s, string column) =>
        DateTime.TryParseExact(s.Trim(), DateFormats, CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d)
            ? d : throw new FormatException($"Cột {column} sai định dạng ngày (ví dụ 2027-03-15 19:00 hoặc 15/03/2027 19:00).");
}
