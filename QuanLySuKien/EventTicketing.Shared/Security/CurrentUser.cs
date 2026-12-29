using System.Security.Claims;
using EventTicketing.Shared.Web;
using Microsoft.AspNetCore.Http;

namespace EventTicketing.Shared.Security;

public sealed class CurrentUser : ICurrentUser
{
    private readonly IHttpContextAccessor _accessor;

    public CurrentUser(IHttpContextAccessor accessor)
    {
        _accessor = accessor;
    }

    private ClaimsPrincipal? Principal => _accessor.HttpContext?.User;

    public bool IsAuthenticated => Principal?.Identity?.IsAuthenticated ?? false;

    public long? UserId
    {
        get
        {
            var value = Principal?.FindFirst(ClaimTypes.NameIdentifier)?.Value
                        ?? Principal?.FindFirst("sub")?.Value;
            return long.TryParse(value, out var id) ? id : null;
        }
    }

    public string? Email =>
        Principal?.FindFirst(ClaimTypes.Email)?.Value ?? Principal?.FindFirst("email")?.Value;

    public string? Role =>
        Principal?.FindFirst(ClaimTypes.Role)?.Value ?? Principal?.FindFirst("role")?.Value;

    public string? IpAddress => _accessor.HttpContext?.Connection.RemoteIpAddress?.ToString();

    public bool IsAdmin => Role == AppRoles.Admin;

    public long RequireUserId() =>
        UserId ?? throw new UnauthorizedApiException("Bạn chưa đăng nhập hoặc phiên đã hết hạn.");
}
