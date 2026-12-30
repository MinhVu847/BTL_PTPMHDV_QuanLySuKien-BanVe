using EventTicketing.Shared.Security;
using EventTicketing.Shared.Web;

namespace Catalog.Api.Services;

public static class Helpers
{
    /// <summary>Đưa mọi thời gian client gửi về UTC. Không ghi múi giờ thì coi như đã là UTC.</summary>
    public static DateTime ToUtc(DateTime d) =>
        d.Kind == DateTimeKind.Local ? d.ToUniversalTime() : DateTime.SpecifyKind(d, DateTimeKind.Utc);

    /// <summary>Admin làm được mọi sự kiện, Manager chỉ làm được sự kiện do mình tạo.</summary>
    public static void EnsureCanManage(ICurrentUser user, long eventManagerId)
    {
        if (user.IsAdmin || user.UserId == eventManagerId) return;
        throw new ForbiddenApiException("Bạn chỉ được thao tác trên sự kiện do mình tạo.");
    }

    public static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>Chỉ chấp nhận http hoặc https, chặn kiểu "javascript:..." (XSS).</summary>
    public static bool IsHttpUrl(string? s) =>
        Uri.TryCreate(s, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps);
}
