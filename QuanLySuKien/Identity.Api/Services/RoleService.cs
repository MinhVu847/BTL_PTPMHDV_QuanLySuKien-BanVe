using EventTicketing.Shared.Auditing;
using EventTicketing.Shared.Paging;
using EventTicketing.Shared.Security;
using EventTicketing.Shared.Web;
using Identity.Api.Models;
using Identity.Api.Repositories;

namespace Identity.Api.Services;

public class RoleService
{
    private readonly IdentityRepository _repo;
    private readonly IAuditLogger _audit;

    public RoleService(IdentityRepository repo, IAuditLogger audit)
    {
        _repo = repo; _audit = audit;
    }

    public Task<IReadOnlyList<RoleDto>> ListRolesAsync(CancellationToken ct) => _repo.ListRolesAsync(ct);

    public Task<IReadOnlyList<PermissionDto>> ListPermissionsAsync(CancellationToken ct) => _repo.ListPermissionsAsync(ct);

    public async Task<RoleDto> SetPermissionsAsync(long roleId, SetPermissionsRequest r, CancellationToken ct)
    {
        var roles = await _repo.ListRolesAsync(ct);
        var role = roles.FirstOrDefault(x => x.Id == roleId) ?? throw new NotFoundApiException("Không tìm thấy vai trò.");

        // Không cho sửa quyền Admin để tránh tự khoá mình khỏi hệ thống.
        if (role.Name == AppRoles.Admin)
            throw new BadRequestApiException("Không được sửa quyền của vai trò Admin.");

        var ids = (r.PermissionIds ?? Array.Empty<long>()).Distinct().ToArray();
        if (await _repo.CountExistingPermissionsAsync(ids, ct) != ids.Length)
            throw new BadRequestApiException("Có mã quyền không tồn tại.");

        await _repo.ReplaceRolePermissionsAsync(roleId, ids, ct);
        await _audit.LogAsync("ROLE_PERMISSIONS_CHANGED", "roles", roleId,
            new { permissionIds = role.PermissionIds }, new { permissionIds = ids }, ct: ct);

        // Quyền đã nằm trong JWT nên người dùng phải đăng nhập lại mới có quyền mới.
        return (await _repo.ListRolesAsync(ct)).First(x => x.Id == roleId);
    }

    public Task<PagedResult<AuditLogDto>> ListAuditLogsAsync(PagedRequest q, CancellationToken ct) =>
        _repo.ListAuditLogsAsync(q, ct);
}
