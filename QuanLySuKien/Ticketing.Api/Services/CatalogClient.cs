using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Ticketing.Api.Models;
using EventTicketing.Shared.Web;

namespace Ticketing.Api.Services;

/// <summary>Gọi sang Catalog để lấy thông tin sự kiện (tên, giờ bắt đầu, địa điểm, Manager). Có nhớ tạm 30 giây.</summary>
public class CatalogClient
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly HttpClient _http;
    private readonly IMemoryCache _cache;

    public CatalogClient(HttpClient http, IMemoryCache cache)
    {
        _http = http;
        _cache = cache;
    }

    /// <summary>Trả về null nếu sự kiện không tồn tại.</summary>
    public async Task<EventInfo?> GetEventAsync(long eventId, CancellationToken ct)
    {
        if (_cache.TryGetValue($"event:{eventId}", out EventInfo? cached)) return cached;

        try
        {
            using var res = await _http.GetAsync($"/events/{eventId}", ct);
            if (res.StatusCode == HttpStatusCode.NotFound) return null;
            res.EnsureSuccessStatusCode();

            var ev = await res.Content.ReadFromJsonAsync<EventInfo>(Json, ct);
            if (ev is not null) _cache.Set($"event:{eventId}", ev, TimeSpan.FromSeconds(30));
            return ev;
        }
        catch (HttpRequestException)
        {
            throw new ApiException(503, "Dịch vụ tạm thời không khả dụng", "Không kết nối được Catalog.Api. Hãy kiểm tra service Catalog đang chạy.");
        }
    }

    /// <summary>Danh sách loại vé của sự kiện (tên, tổng phát hành). Lỗi thì trả danh sách rỗng, báo cáo vẫn chạy.</summary>
    public async Task<List<TicketTypeInfo>> GetTicketTypesAsync(long eventId, CancellationToken ct)
    {
        try
        {
            using var res = await _http.GetAsync($"/events/{eventId}/ticket-types", ct);
            if (!res.IsSuccessStatusCode) return new();
            return await res.Content.ReadFromJsonAsync<List<TicketTypeInfo>>(Json, ct) ?? new();
        }
        catch (Exception) { return new(); }
    }

    /// <summary>Tên loại vé, lấy được thì tốt, không lấy được thì trả null (không làm hỏng yêu cầu chính).</summary>
    public async Task<string?> GetTicketTypeNameAsync(long eventId, long ticketTypeId, CancellationToken ct)
    {
        try
        {
            using var res = await _http.GetAsync($"/events/{eventId}/ticket-types", ct);
            if (!res.IsSuccessStatusCode) return null;
            using var doc = await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            foreach (var item in doc.RootElement.EnumerateArray())
                if (item.GetProperty("id").GetInt64() == ticketTypeId)
                    return item.GetProperty("name").GetString();
        }
        catch (Exception) { /* bỏ qua */ }
        return null;
    }
}
