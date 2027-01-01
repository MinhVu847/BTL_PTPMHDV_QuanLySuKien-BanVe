using EventTicketing.Shared.Data;
using Ticketing.Api.Models;

namespace Ticketing.Api.Repositories;

/// <summary>Các câu tổng hợp cho báo cáo. Mọi con số tính thẳng từ bảng vé và check-in (nguồn gốc đúng nhất).</summary>
public class ReportRepository : BaseRepository
{
    // Một vé tính là "bán ra" khi còn VALID hoặc đã USED. Vé CANCELLED đếm riêng.
    private const string Counts = @"
        ISNULL(SUM(CASE WHEN t.status IN (N'VALID', N'USED') THEN 1 ELSE 0 END), 0) AS sold,
        ISNULL(SUM(CASE WHEN t.status = N'CANCELLED' THEN 1 ELSE 0 END), 0) AS cancelled,
        ISNULL(SUM(CASE WHEN t.status = N'USED' THEN 1 ELSE 0 END), 0) AS checked_in,
        ISNULL(SUM(CASE WHEN t.status IN (N'VALID', N'USED') THEN t.price ELSE 0 END), 0) AS revenue";

    // Manager chỉ thấy sự kiện của mình (ManagerId có giá trị), Admin thấy tất cả (ManagerId null).
    private const string Filter = @"
        WHERE (@EventId IS NULL OR t.event_id = @EventId)
          AND (@ManagerId IS NULL OR s.manager_id = @ManagerId)
          AND (@From IS NULL OR t.issued_at >= @From)
          AND (@To IS NULL OR t.issued_at < @To)";

    private const string FromJoin = @"
        FROM ticketing.tickets t
        LEFT JOIN ticketing.event_summaries s ON s.event_id = t.event_id";

    public ReportRepository(IDbConnectionFactory db) : base(db) { }

    public async Task<ReportTotals> TotalsAsync(long? managerId, long? eventId, DateTime? from, DateTime? to, CancellationToken ct = default)
    {
        var r = await QueryFirstOrDefaultAsync<ReportTotals>(
            $"SELECT COUNT(DISTINCT t.event_id) AS event_count, {Counts} {FromJoin} {Filter}",
            new { ManagerId = managerId, EventId = eventId, From = from, To = to }, ct) ?? new ReportTotals();
        r.AttendanceRate = r.Sold == 0 ? 0 : Math.Round((double)r.CheckedIn / r.Sold, 4);
        return r;
    }

    public async Task<List<TopEventRow>> TopEventsAsync(long? managerId, DateTime? from, DateTime? to, int take, CancellationToken ct = default) =>
        (await QueryAsync<TopEventRow>(
            $@"SELECT TOP (@Take) t.event_id,
                      ISNULL(MAX(s.event_title), N'Sự kiện #' + CAST(t.event_id AS NVARCHAR(20))) AS title, {Counts}
               {FromJoin} {Filter.Replace("(@EventId IS NULL OR t.event_id = @EventId)", "1 = 1")}
               GROUP BY t.event_id
               ORDER BY revenue DESC, sold DESC",
            new { Take = take, ManagerId = managerId, From = from, To = to }, ct)).ToList();

    public async Task<List<DayRow>> ByDayAsync(long? managerId, DateTime from, DateTime to, CancellationToken ct = default) =>
        (await QueryAsync<DayRow>(
            $@"SELECT CONVERT(VARCHAR(10), CAST(t.issued_at AS DATE), 23) AS day, {Counts}
               {FromJoin} {Filter.Replace("(@EventId IS NULL OR t.event_id = @EventId)", "1 = 1")}
               GROUP BY CAST(t.issued_at AS DATE)
               ORDER BY CAST(t.issued_at AS DATE)",
            new { ManagerId = managerId, From = from, To = to }, ct)).ToList();

    public async Task<List<TicketTypeRow>> ByTicketTypeAsync(long eventId, CancellationToken ct = default) =>
        (await QueryAsync<TicketTypeRow>(
            $@"SELECT t.ticket_type_id, {Counts}
               FROM ticketing.tickets t WHERE t.event_id = @EventId
               GROUP BY t.ticket_type_id ORDER BY t.ticket_type_id",
            new { EventId = eventId }, ct)).ToList();

    public async Task<List<CheckInResultRow>> CheckInResultsAsync(long eventId, CancellationToken ct = default) =>
        (await QueryAsync<CheckInResultRow>(
            @"SELECT result, COUNT(1) AS count FROM ticketing.check_ins
              WHERE event_id = @EventId GROUP BY result ORDER BY COUNT(1) DESC",
            new { EventId = eventId }, ct)).ToList();
}
