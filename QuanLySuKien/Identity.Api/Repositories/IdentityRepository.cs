using EventTicketing.Shared.Data;
using EventTicketing.Shared.Paging;
using Identity.Api.Models;

namespace Identity.Api.Repositories;

/// <summary>Toàn bộ câu SQL của schema auth. Luôn dùng tham số @..., không nối chuỗi.</summary>
public class IdentityRepository : BaseRepository
{
    private const string UserSelect = @"
        SELECT u.id, u.email, u.password_hash, u.full_name, u.phone, u.role_id, r.name AS role_name,
               u.status, u.failed_login_count, u.locked_until, u.last_login_at, u.created_at";

    private const string UserFrom = @"
        FROM auth.users u JOIN auth.roles r ON r.id = u.role_id";

    private static readonly Dictionary<string, string> UserSort = new(StringComparer.OrdinalIgnoreCase)
    {
        ["email"] = "u.email",
        ["fullName"] = "u.full_name",
        ["role"] = "r.name",
        ["status"] = "u.status",
        ["createdAt"] = "u.created_at",
        ["lastLoginAt"] = "u.last_login_at",
    };

    private static readonly Dictionary<string, string> AuditSort = new(StringComparer.OrdinalIgnoreCase)
    {
        ["createdAt"] = "created_at",
        ["action"] = "action",
        ["entity"] = "entity",
    };

    public IdentityRepository(IDbConnectionFactory db) : base(db) { }

    // ---------- Người dùng ----------
    public Task<UserRow?> GetUserByEmailAsync(string email, CancellationToken ct = default) =>
        QueryFirstOrDefaultAsync<UserRow>(
            $"{UserSelect} {UserFrom} WHERE u.email = @Email AND u.is_deleted = 0", new { Email = email }, ct);

    public Task<UserRow?> GetUserByIdAsync(long id, CancellationToken ct = default) =>
        QueryFirstOrDefaultAsync<UserRow>(
            $"{UserSelect} {UserFrom} WHERE u.id = @Id AND u.is_deleted = 0", new { Id = id }, ct);

    public async Task<long> InsertUserAsync(string email, string passwordHash, string fullName, string? phone,
        long roleId, long? createdBy, CancellationToken ct = default)
    {
        var id = await ExecuteScalarAsync<long>(@"
            INSERT INTO auth.users (email, password_hash, full_name, phone, role_id, created_by)
            OUTPUT INSERTED.id
            VALUES (@Email, @PasswordHash, @FullName, @Phone, @RoleId, @CreatedBy)",
            new { Email = email, PasswordHash = passwordHash, FullName = fullName, Phone = phone, RoleId = roleId, CreatedBy = createdBy }, ct);
        return id;
    }

    public Task<int> UpdateProfileAsync(long id, string fullName, string? phone, long? updatedBy, CancellationToken ct = default) =>
        ExecuteAsync(@"UPDATE auth.users SET full_name = @FullName, phone = @Phone,
                       updated_at = SYSUTCDATETIME(), updated_by = @UpdatedBy
                       WHERE id = @Id AND is_deleted = 0",
            new { Id = id, FullName = fullName, Phone = phone, UpdatedBy = updatedBy }, ct);

    public Task<int> UpdatePasswordAsync(long id, string passwordHash, CancellationToken ct = default) =>
        ExecuteAsync(@"UPDATE auth.users SET password_hash = @Hash, failed_login_count = 0, locked_until = NULL,
                       updated_at = SYSUTCDATETIME(), updated_by = @Id
                       WHERE id = @Id AND is_deleted = 0",
            new { Id = id, Hash = passwordHash }, ct);

    public Task<int> SetRoleAsync(long id, long roleId, long? updatedBy, CancellationToken ct = default) =>
        ExecuteAsync(@"UPDATE auth.users SET role_id = @RoleId, updated_at = SYSUTCDATETIME(), updated_by = @UpdatedBy
                       WHERE id = @Id AND is_deleted = 0",
            new { Id = id, RoleId = roleId, UpdatedBy = updatedBy }, ct);

    public Task<int> SetLockedAsync(long id, bool locked, long? updatedBy, CancellationToken ct = default) =>
        ExecuteAsync(@"UPDATE auth.users SET status = @Status, failed_login_count = 0, locked_until = NULL,
                       updated_at = SYSUTCDATETIME(), updated_by = @UpdatedBy
                       WHERE id = @Id AND is_deleted = 0",
            new { Id = id, Status = locked ? "LOCKED" : "ACTIVE", UpdatedBy = updatedBy }, ct);

    public Task<bool> SoftDeleteUserAsync(long id, long? deletedBy, CancellationToken ct = default) =>
        SoftDeleteAsync("auth.users", id, deletedBy, ct);

    public Task<int> RecordLoginFailureAsync(long id, int newCount, DateTime? lockedUntil, CancellationToken ct = default) =>
        ExecuteAsync("UPDATE auth.users SET failed_login_count = @Count, locked_until = @LockedUntil WHERE id = @Id",
            new { Id = id, Count = newCount, LockedUntil = lockedUntil }, ct);

    public Task<int> RecordLoginSuccessAsync(long id, CancellationToken ct = default) =>
        ExecuteAsync(@"UPDATE auth.users SET failed_login_count = 0, locked_until = NULL, last_login_at = SYSUTCDATETIME()
                       WHERE id = @Id", new { Id = id }, ct);

    public Task<PagedResult<UserDto>> ListUsersAsync(UserListQuery q, CancellationToken ct = default) =>
        QueryPagedAsync<UserDto>(
            @"SELECT u.id, u.email, u.full_name, u.phone, u.role_id, r.name AS role,
                     u.status, u.locked_until, u.last_login_at, u.created_at",
            @"FROM auth.users u JOIN auth.roles r ON r.id = u.role_id
              WHERE u.is_deleted = 0
                AND (@Q IS NULL OR u.email LIKE @Q OR u.full_name LIKE @Q)
                AND (@RoleId IS NULL OR u.role_id = @RoleId)
                AND (@Status IS NULL OR u.status = @Status)",
            new { Q = SqlHelper.LikePattern(q.Q), q.RoleId, Status = string.IsNullOrWhiteSpace(q.Status) ? null : q.Status.ToUpperInvariant() },
            q, UserSort, "u.id DESC", ct);

    // ---------- Vai trò và quyền ----------
    public Task<long?> GetRoleIdByNameAsync(string name, CancellationToken ct = default) =>
        ExecuteScalarAsync<long?>("SELECT id FROM auth.roles WHERE name = @Name", new { Name = name }, ct);

    public Task<string?> GetRoleNameAsync(long roleId, CancellationToken ct = default) =>
        ExecuteScalarAsync<string?>("SELECT name FROM auth.roles WHERE id = @Id", new { Id = roleId }, ct);

    /// <summary>Danh sách mã quyền dạng "SCREEN.ACTION" của một vai trò, nhét vào JWT khi đăng nhập.</summary>
    public Task<IReadOnlyList<string>> GetPermissionCodesAsync(long roleId, CancellationToken ct = default) =>
        QueryAsync<string>(@"SELECT p.screen + '.' + p.action
                             FROM auth.role_permissions rp JOIN auth.permissions p ON p.id = rp.permission_id
                             WHERE rp.role_id = @RoleId ORDER BY 1", new { RoleId = roleId }, ct);

    public async Task<IReadOnlyList<RoleDto>> ListRolesAsync(CancellationToken ct = default)
    {
        var roles = await QueryAsync<RolePlain>(@"
            SELECT r.id, r.name, r.description,
                   (SELECT COUNT(1) FROM auth.users u WHERE u.role_id = r.id AND u.is_deleted = 0) AS user_count
            FROM auth.roles r ORDER BY r.id", null, ct);
        var links = await QueryAsync<RolePermLink>("SELECT role_id, permission_id FROM auth.role_permissions", null, ct);

        return roles.Select(r => new RoleDto(r.Id, r.Name, r.Description, r.UserCount,
            links.Where(l => l.RoleId == r.Id).Select(l => l.PermissionId).OrderBy(x => x).ToArray())).ToList();
    }

    public Task<IReadOnlyList<PermissionDto>> ListPermissionsAsync(CancellationToken ct = default) =>
        QueryAsync<PermissionDto>("SELECT id, screen, action, description FROM auth.permissions ORDER BY screen, action", null, ct);

    public async Task<int> CountExistingPermissionsAsync(long[] ids, CancellationToken ct = default)
    {
        if (ids.Length == 0) return 0;
        return await ExecuteScalarAsync<int>("SELECT COUNT(1) FROM auth.permissions WHERE id IN @Ids", new { Ids = ids }, ct);
    }

    /// <summary>Đặt lại toàn bộ quyền của vai trò trong một transaction: xoá hết rồi thêm lại.</summary>
    public Task<bool> ReplaceRolePermissionsAsync(long roleId, long[] permissionIds, CancellationToken ct = default) =>
        InTransactionAsync(async (conn, tx) =>
        {
            await Dapper.SqlMapper.ExecuteAsync(conn, "DELETE FROM auth.role_permissions WHERE role_id = @RoleId",
                new { RoleId = roleId }, tx);
            foreach (var pid in permissionIds.Distinct())
                await Dapper.SqlMapper.ExecuteAsync(conn,
                    "INSERT INTO auth.role_permissions (role_id, permission_id) VALUES (@RoleId, @PermissionId)",
                    new { RoleId = roleId, PermissionId = pid }, tx);
            return true;
        }, ct);

    // ---------- Đặt lại mật khẩu ----------
    public Task<int> InsertResetTokenAsync(long userId, string tokenHash, DateTime expiresAt, CancellationToken ct = default) =>
        ExecuteAsync("INSERT INTO auth.password_reset_tokens (user_id, token_hash, expires_at) VALUES (@UserId, @Hash, @ExpiresAt)",
            new { UserId = userId, Hash = tokenHash, ExpiresAt = expiresAt }, ct);

    public Task<long?> FindValidResetTokenUserAsync(string tokenHash, CancellationToken ct = default) =>
        ExecuteScalarAsync<long?>(@"SELECT user_id FROM auth.password_reset_tokens
                                    WHERE token_hash = @Hash AND used_at IS NULL AND expires_at > SYSUTCDATETIME()",
            new { Hash = tokenHash }, ct);

    /// <summary>Đánh dấu mọi token chưa dùng của user là đã dùng (token vừa dùng và các token cũ).</summary>
    public Task<int> ConsumeResetTokensAsync(long userId, CancellationToken ct = default) =>
        ExecuteAsync("UPDATE auth.password_reset_tokens SET used_at = SYSUTCDATETIME() WHERE user_id = @UserId AND used_at IS NULL",
            new { UserId = userId }, ct);

    // ---------- Nhật ký ----------
    public Task<PagedResult<AuditLogDto>> ListAuditLogsAsync(PagedRequest q, CancellationToken ct = default) =>
        QueryPagedAsync<AuditLogDto>(
            "SELECT id, actor_id, action, entity, entity_id, old_value, new_value, ip_address, created_at",
            "FROM auth.audit_logs WHERE (@Q IS NULL OR action LIKE @Q OR entity LIKE @Q OR entity_id LIKE @Q)",
            new { Q = SqlHelper.LikePattern(q.Q) }, q, AuditSort, "id DESC", ct);

    public class RolePlain
    {
        public long Id { get; set; }
        public string Name { get; set; } = "";
        public string? Description { get; set; }
        public int UserCount { get; set; }
    }

    public class RolePermLink
    {
        public long RoleId { get; set; }
        public long PermissionId { get; set; }
    }
}
