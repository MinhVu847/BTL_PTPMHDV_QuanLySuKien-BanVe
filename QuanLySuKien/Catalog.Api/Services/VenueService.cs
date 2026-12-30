using Catalog.Api.Models;
using Catalog.Api.Repositories;
using EventTicketing.Shared.Auditing;
using EventTicketing.Shared.Caching;
using EventTicketing.Shared.Security;
using EventTicketing.Shared.Web;

namespace Catalog.Api.Services;

public class VenueService
{
    private readonly CatalogRepository _repo;
    private readonly ICacheService _cache;
    private readonly IAuditLogger _audit;
    private readonly ICurrentUser _current;

    public VenueService(CatalogRepository repo, ICacheService cache, IAuditLogger audit, ICurrentUser current)
    {
        _repo = repo; _cache = cache; _audit = audit; _current = current;
    }

    public async Task<IReadOnlyList<VenueDto>> ListAsync(string? city, string? q, CancellationToken ct)
    {
        var ver = await _cache.GetVersionAsync("catalog", ct);
        var key = $"venues:{ver}:{city}|{q}";
        return await _cache.GetOrCreateAsync<IReadOnlyList<VenueDto>>(key,
            async () => await _repo.ListVenuesAsync(city, q, ct), TimeSpan.FromMinutes(5), ct);
    }

    public async Task<VenueDto> CreateAsync(VenueRequest r, CancellationToken ct)
    {
        Validate(r);
        var id = await _repo.InsertVenueAsync(r.Name!.Trim(), r.Address!.Trim(), r.City!.Trim(), r.Capacity, _current.UserId, ct);
        await _audit.LogAsync("VENUE_CREATED", "venues", id, null, new { r.Name, r.City, r.Capacity }, ct: ct);
        await _cache.BumpVersionAsync("catalog", ct);
        return (await _repo.GetVenueAsync(id, ct))!;
    }

    public async Task<VenueDto> UpdateAsync(long id, VenueRequest r, CancellationToken ct)
    {
        Validate(r);
        var before = await _repo.GetVenueAsync(id, ct) ?? throw new NotFoundApiException("Không tìm thấy địa điểm.");
        await _repo.UpdateVenueAsync(id, r.Name!.Trim(), r.Address!.Trim(), r.City!.Trim(), r.Capacity, _current.UserId, ct);
        await _audit.LogAsync("VENUE_UPDATED", "venues", id,
            new { before.Name, before.City, before.Capacity }, new { r.Name, r.City, r.Capacity }, ct: ct);
        await _cache.BumpVersionAsync("catalog", ct);
        return (await _repo.GetVenueAsync(id, ct))!;
    }

    public async Task<MessageResponse> DeleteAsync(long id, CancellationToken ct)
    {
        _ = await _repo.GetVenueAsync(id, ct) ?? throw new NotFoundApiException("Không tìm thấy địa điểm.");
        if (await _repo.VenueHasEventsAsync(id, ct))
            throw new ConflictApiException("Địa điểm đang có sự kiện, không thể xoá.");

        await _repo.SoftDeleteVenueAsync(id, _current.UserId, ct);
        await _audit.LogAsync("VENUE_DELETED", "venues", id, ct: ct);
        await _cache.BumpVersionAsync("catalog", ct);
        return new MessageResponse("Đã xoá địa điểm.");
    }

    private static void Validate(VenueRequest r)
    {
        var e = new ValidationErrors()
            .Required("name", r.Name, 200).Required("address", r.Address, 300).Required("city", r.City, 100);
        if (r.Capacity < 1 || r.Capacity > 1_000_000) e.Add("capacity", "Sức chứa từ 1 đến 1.000.000.");
        e.ThrowIfAny();
    }
}
