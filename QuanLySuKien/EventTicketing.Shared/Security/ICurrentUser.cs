namespace EventTicketing.Shared.Security;

/// <summary>Người đang gọi API, lấy từ JWT. Không bao giờ tin userId do client gửi lên.</summary>
public interface ICurrentUser
{
    bool IsAuthenticated { get; }
    long? UserId { get; }
    string? Email { get; }
    string? Role { get; }
    string? IpAddress { get; }
    bool IsAdmin { get; }

    /// <summary>Lấy id, ném lỗi 401 nếu chưa đăng nhập.</summary>
    long RequireUserId();
}
