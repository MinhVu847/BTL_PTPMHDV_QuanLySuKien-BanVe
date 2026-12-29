using EventTicketing.Shared.Auditing;
using EventTicketing.Shared.Paging;
using EventTicketing.Shared.Security;
using EventTicketing.Shared.Web;
using Identity.Api.Models;
using Identity.Api.Repositories;

namespace Identity.Api.Services;

/// <summary>Hồ sơ cá nhân (me) và quản lý tài khoản của Admin (users).</summary>
public class AccountService
{
    private readonly IdentityRepository _repo;
    private readonly IAuditLogger _audit;
    private readonly ICurrentUser _current;

    public AccountService(IdentityRepository repo, IAuditLogger audit, ICurrentUser current)
    {
        _repo = repo; _audit = audit; _current = current;
    }

    // ---------- Hồ sơ của chính mình ----------
    public async Task<UserDto> GetMeAsync(CancellationToken ct)
    {
        var user = await _repo.GetUserByIdAsync(_current.RequireUserId(), ct)
            ?? throw new UnauthorizedApiException("Tài khoản không còn tồn tại.");
        return user.ToDto();
    }

    public async Task<UserDto> UpdateMeAsync(UpdateProfileRequest r, CancellationToken ct)
    {
        new ValidationErrors().Required("fullName", r.FullName, 150).Phone("phone", r.Phone).ThrowIfAny();
        var id = _current.RequireUserId();
        var before = await _repo.GetUserByIdAsync(id, ct) ?? throw new NotFoundApiException();

        await _repo.UpdateProfileAsync(id, r.FullName!.Trim(), NullIfEmpty(r.Phone), id, ct);
        await _audit.LogAsync("PROFILE_UPDATED", "users", id,
            new { before.FullName, before.Phone }, new { FullName = r.FullName!.Trim(), r.Phone }, ct: ct);

        return (await _repo.GetUserByIdAsync(id, ct))!.ToDto();
    }

    // ---------- Admin quản lý tài khoản ----------
    public Task<PagedResult<UserDto>> ListAsync(UserListQuery q, CancellationToken ct) => _repo.ListUsersAsync(q, ct);

    public async Task<UserDto> GetAsync(long id, CancellationToken ct) =>
        (await _repo.GetUserByIdAsync(id, ct) ?? throw new NotFoundApiException("Không tìm thấy tài khoản.")).ToDto();

    public async Task<UserDto> CreateAsync(CreateUserRequest r, CancellationToken ct)
    {
        new ValidationErrors()
            .Email("email", r.Email).Password("password", r.Password)
            .Required("fullName", r.FullName, 150).Phone("phone", r.Phone)
            .ThrowIfAny();

        var email = r.Email!.Trim().ToLowerInvariant();
        if (await _repo.GetUserByEmailAsync(email, ct) is not null)
            throw new ConflictApiException("Email này đã được sử dụng.");
        if (await _repo.GetRoleNameAsync(r.RoleId, ct) is null)
            throw new BadRequestApiException("Vai trò không tồn tại.");

        var hash = BCrypt.Net.BCrypt.HashPassword(r.Password, 11);
        var id = await _repo.InsertUserAsync(email, hash, r.FullName!.Trim(), NullIfEmpty(r.Phone), r.RoleId, _current.UserId, ct);
        await _audit.LogAsync("USER_CREATED", "users", id, null, new { email, r.RoleId }, ct: ct);

        return (await _repo.GetUserByIdAsync(id, ct))!.ToDto();
    }

    public async Task<UserDto> UpdateAsync(long id, UpdateUserRequest r, CancellationToken ct)
    {
        new ValidationErrors().Required("fullName", r.FullName, 150).Phone("phone", r.Phone).ThrowIfAny();
        var before = await _repo.GetUserByIdAsync(id, ct) ?? throw new NotFoundApiException("Không tìm thấy tài khoản.");

        await _repo.UpdateProfileAsync(id, r.FullName!.Trim(), NullIfEmpty(r.Phone), _current.UserId, ct);
        await _audit.LogAsync("USER_UPDATED", "users", id,
            new { before.FullName, before.Phone }, new { FullName = r.FullName!.Trim(), r.Phone }, ct: ct);

        return (await _repo.GetUserByIdAsync(id, ct))!.ToDto();
    }

    public async Task<UserDto> AssignRoleAsync(long id, AssignRoleRequest r, CancellationToken ct)
    {
        var user = await _repo.GetUserByIdAsync(id, ct) ?? throw new NotFoundApiException("Không tìm thấy tài khoản.");
        if (id == _current.UserId) throw new BadRequestApiException("Không thể tự đổi vai trò của chính mình.");
        var newRole = await _repo.GetRoleNameAsync(r.RoleId, ct) ?? throw new BadRequestApiException("Vai trò không tồn tại.");

        await _repo.SetRoleAsync(id, r.RoleId, _current.UserId, ct);
        await _audit.LogAsync("USER_ROLE_CHANGED", "users", id, new { role = user.RoleName }, new { role = newRole }, ct: ct);

        return (await _repo.GetUserByIdAsync(id, ct))!.ToDto();
    }

    public async Task<UserDto> SetLockedAsync(long id, LockUserRequest r, CancellationToken ct)
    {
        _ = await _repo.GetUserByIdAsync(id, ct) ?? throw new NotFoundApiException("Không tìm thấy tài khoản.");
        if (id == _current.UserId) throw new BadRequestApiException("Không thể tự khoá chính mình.");

        await _repo.SetLockedAsync(id, r.Locked, _current.UserId, ct);
        await _audit.LogAsync(r.Locked ? "USER_LOCKED" : "USER_UNLOCKED", "users", id, ct: ct);

        return (await _repo.GetUserByIdAsync(id, ct))!.ToDto();
    }

    public async Task<MessageResponse> DeleteAsync(long id, CancellationToken ct)
    {
        if (id == _current.UserId) throw new BadRequestApiException("Không thể tự xoá chính mình.");
        if (!await _repo.SoftDeleteUserAsync(id, _current.UserId, ct))
            throw new NotFoundApiException("Không tìm thấy tài khoản.");

        await _audit.LogAsync("USER_DELETED", "users", id, ct: ct);
        return new MessageResponse("Đã xoá tài khoản.");
    }

    private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
