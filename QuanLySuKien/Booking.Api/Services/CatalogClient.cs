using System.Net;
using System.Text.Json;

namespace Booking.Api.Services;

/// <summary>Gọi sang Catalog để biết ai là Manager của một sự kiện (dùng cho kiểm tra quyền xem đơn).</summary>
public class CatalogClient
{
    private readonly HttpClient _http;

    public CatalogClient(HttpClient http)
    {
        _http = http;
    }

    /// <summary>Trả về null nếu sự kiện không tồn tại.</summary>
    public async Task<long?> GetManagerIdAsync(long eventId, CancellationToken ct)
    {
        using var res = await _http.GetAsync($"/events/{eventId}", ct);
        if (res.StatusCode == HttpStatusCode.NotFound) return null;
        res.EnsureSuccessStatusCode();

        await using var stream = await res.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        return doc.RootElement.GetProperty("managerId").GetInt64();
    }
}
