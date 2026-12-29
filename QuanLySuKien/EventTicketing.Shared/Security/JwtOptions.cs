namespace EventTicketing.Shared.Security;

/// <summary>Cấu hình JWT. Mọi service phải dùng CÙNG Issuer, Audience và Secret.</summary>
public class JwtOptions
{
    public string Issuer { get; set; } = "EventTicketing";
    public string Audience { get; set; } = "EventTicketing.Clients";
    /// <summary>Khoá ký, tối thiểu 32 ký tự. Khi triển khai thật lấy từ biến môi trường.</summary>
    public string Secret { get; set; } = "";
    public int ExpiresMinutes { get; set; } = 60;
}
