using EventTicketing.Shared.Caching;
using EventTicketing.Shared.Security;
using EventTicketing.Shared.Web;
using Ticketing.Api.Models;
using Ticketing.Api.Repositories;

namespace Ticketing.Api.Services;

/// <summary>
/// Báo cáo dashboard và báo cáo từng sự kiện. Kết quả được nhớ trong Redis 60 giây,
/// và bị bỏ ngay khi có vé mới, huỷ vé hoặc check-in (xem BumpVersionAsync trong TicketService).
/// </summary>
public class ReportService
{
    public const string CacheScope = "reports";
    private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(60);

    private readonly ReportRepository _repo;
    private readonly CatalogClient _catalog;
    private readonly ICacheService _cache;
    private readonly ICurrentUser _current;

    public ReportService(ReportRepository repo, CatalogClient catalog, ICacheService cache, ICurrentUser current)
    {
        _repo = repo; _catalog = catalog; _cache = cache; _current = current;
    }

    public async Task<DashboardReport> DashboardAsync(DateTime? from, DateTime? to, CancellationToken ct)
    {
        // Admin xem tất cả, Manager chỉ xem sự kiện của mình
        long? managerId = _current.IsAdmin ? null : _current.RequireUserId();

        if (from is not null && to is not null && from > to)
            throw new BadRequestApiException("Khoảng ngày không hợp lệ.",
                new Dictionary<string, string[]> { ["from"] = new[] { "Ngày bắt đầu phải trước hoặc bằng ngày kết thúc." } });

        var fromDate = from?.Date;
        var toExclusive = to?.Date.AddDays(1);

        var ver = await _cache.GetVersionAsync(CacheScope, ct);
        var key = $"reports:{ver}:dash:{managerId?.ToString() ?? "all"}:{fromDate:yyyyMMdd}:{toExclusive:yyyyMMdd}";

        return await _cache.GetOrCreateAsync(key, async () =>
        {
            // Biểu đồ theo ngày: mặc định 30 ngày gần nhất
            var dayTo = toExclusive ?? DateTime.UtcNow.Date.AddDays(1);
            var dayFrom = fromDate ?? dayTo.AddDays(-30);

            return new DashboardReport
            {
                Scope = managerId is null ? "ALL" : "OWN",
                From = fromDate?.ToString("yyyy-MM-dd"),
                To = to?.Date.ToString("yyyy-MM-dd"),
                Totals = await _repo.TotalsAsync(managerId, null, fromDate, toExclusive, ct),
                TopEvents = await _repo.TopEventsAsync(managerId, fromDate, toExclusive, 5, ct),
                ByDay = await _repo.ByDayAsync(managerId, dayFrom, dayTo, ct),
                GeneratedAt = DateTime.UtcNow
            };
        }, Ttl, ct);
    }

    public async Task<EventReport> EventAsync(long eventId, CancellationToken ct)
    {
        // Kiểm tra quyền trước, rồi mới lấy từ cache (cache dùng chung cho mọi người xem sự kiện này)
        var ev = await _catalog.GetEventAsync(eventId, ct) ?? throw new NotFoundApiException("Không tìm thấy sự kiện.");
        if (!_current.IsAdmin && ev.ManagerId != _current.RequireUserId())
            throw new ForbiddenApiException("Bạn không phải Manager của sự kiện này.");

        var ver = await _cache.GetVersionAsync(CacheScope, ct);
        return await _cache.GetOrCreateAsync($"reports:{ver}:event:{eventId}", async () =>
        {
            var types = await _catalog.GetTicketTypesAsync(eventId, ct);
            var rows = await _repo.ByTicketTypeAsync(eventId, ct);

            foreach (var row in rows)
            {
                var info = types.FirstOrDefault(x => x.Id == row.TicketTypeId);
                row.Name = info?.Name;
                row.QuantityTotal = info?.QuantityTotal;
            }
            // Loại vé chưa bán được vé nào vẫn hiện trong báo cáo
            foreach (var info in types.Where(x => rows.All(r => r.TicketTypeId != x.Id)))
                rows.Add(new TicketTypeRow { TicketTypeId = info.Id, Name = info.Name, QuantityTotal = info.QuantityTotal });

            var totals = await _repo.TotalsAsync(null, eventId, null, null, ct);
            var capacity = types.Sum(x => x.QuantityTotal);

            return new EventReport
            {
                Event = ev,
                Totals = totals,
                FillRate = capacity > 0 ? Math.Round((double)totals.Sold / capacity, 4) : null,
                ByTicketType = rows.OrderBy(r => r.TicketTypeId).ToList(),
                CheckInResults = await _repo.CheckInResultsAsync(eventId, ct),
                GeneratedAt = DateTime.UtcNow
            };
        }, Ttl, ct);
    }
}
