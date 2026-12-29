using System.Text;
using EventTicketing.Shared.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;

namespace EventTicketing.Shared.Extensions;

public static class AuthExtensions
{
    /// <summary>
    /// Bật xác thực JWT và kiểm tra quyền theo màn hình và hành động. Gọi trong Program.cs của MỌI service:
    ///   builder.Services.AddSharedJwtAuth(builder.Configuration);
    /// rồi app.UseAuthentication(); app.UseAuthorization();
    /// </summary>
    public static IServiceCollection AddSharedJwtAuth(this IServiceCollection services, IConfiguration config)
    {
        var section = config.GetSection("Jwt");
        var jwt = section.Get<JwtOptions>() ?? new JwtOptions();
        if (string.IsNullOrWhiteSpace(jwt.Secret) || jwt.Secret.Length < 32)
            throw new InvalidOperationException("Jwt:Secret phải có ít nhất 32 ký tự (xem appsettings.json).");

        services.Configure<JwtOptions>(section);

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(o =>
            {
                o.MapInboundClaims = false; // giữ nguyên tên claim: sub, email, role, perm
                o.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = jwt.Issuer,
                    ValidateAudience = true,
                    ValidAudience = jwt.Audience,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.Secret)),
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.FromSeconds(30),
                    NameClaimType = "sub",
                    RoleClaimType = "role"
                };
            });

        // Đăng ký trước AddAuthorization để bộ tạo policy của mình được dùng.
        services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
        services.AddSingleton<IAuthorizationHandler, PermissionHandler>();
        services.AddAuthorization();

        return services;
    }
}
