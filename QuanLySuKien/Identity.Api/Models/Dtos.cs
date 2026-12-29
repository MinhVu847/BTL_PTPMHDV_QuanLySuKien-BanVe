using EventTicketing.Shared.Paging;

namespace Identity.Api.Models;

// ---------- Dữ liệu client gửi lên ----------
public record RegisterRequest(string? Email, string? Password, string? FullName, string? Phone);
public record LoginRequest(string? Email, string? Password);
public record ForgotPasswordRequest(string? Email);
public record ResetPasswordRequest(string? Token, string? NewPassword);
public record ChangePasswordRequest(string? CurrentPassword, string? NewPassword);
public record UpdateProfileRequest(string? FullName, string? Phone);
public record CreateUserRequest(string? Email, string? Password, string? FullName, string? Phone, long RoleId);
public record UpdateUserRequest(string? FullName, string? Phone);
public record AssignRoleRequest(long RoleId);
public record LockUserRequest(bool Locked);
public record SetPermissionsRequest(long[]? PermissionIds);

/// <summary>Tham số danh sách tài khoản: ?q=&amp;roleId=&amp;status=&amp;page=&amp;pageSize=&amp;sort=</summary>
public class UserListQuery : PagedRequest
{
    public long? RoleId { get; set; }
    public string? Status { get; set; }
}

// ---------- Dữ liệu trả về ----------
// Các lớp dưới đây được Dapper đọc thẳng từ SQL nên viết dạng class có get/set.
public class UserDto
{
    public long Id { get; set; }
    public string Email { get; set; } = "";
    public string FullName { get; set; } = "";
    public string? Phone { get; set; }
    public long RoleId { get; set; }
    public string Role { get; set; } = "";
    public string Status { get; set; } = "";
    public DateTime? LockedUntil { get; set; }
    public DateTime? LastLoginAt { get; set; }
    public DateTime CreatedAt { get; set; }
}

public record LoginResponse(string AccessToken, string TokenType, int ExpiresIn, UserDto User);

public record RoleDto(long Id, string Name, string? Description, int UserCount, long[] PermissionIds);
public class PermissionDto
{
    public long Id { get; set; }
    public string Screen { get; set; } = "";
    public string Action { get; set; } = "";
    public string? Description { get; set; }
}

public class AuditLogDto
{
    public long Id { get; set; }
    public long? ActorId { get; set; }
    public string Action { get; set; } = "";
    public string Entity { get; set; } = "";
    public string? EntityId { get; set; }
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }
    public string? IpAddress { get; set; }
    public DateTime CreatedAt { get; set; }
}

public record MessageResponse(string Message);

// ---------- Dòng đọc từ DB (dùng nội bộ) ----------
public class UserRow
{
    public long Id { get; set; }
    public string Email { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public string FullName { get; set; } = "";
    public string? Phone { get; set; }
    public long RoleId { get; set; }
    public string RoleName { get; set; } = "";
    public string Status { get; set; } = "";
    public int FailedLoginCount { get; set; }
    public DateTime? LockedUntil { get; set; }
    public DateTime? LastLoginAt { get; set; }
    public DateTime CreatedAt { get; set; }

    public UserDto ToDto() => new()
    {
        Id = Id, Email = Email, FullName = FullName, Phone = Phone, RoleId = RoleId, Role = RoleName,
        Status = Status, LockedUntil = LockedUntil, LastLoginAt = LastLoginAt, CreatedAt = CreatedAt
    };
}
