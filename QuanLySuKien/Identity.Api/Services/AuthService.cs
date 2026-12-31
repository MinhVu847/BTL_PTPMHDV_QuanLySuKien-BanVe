using EventTicketing.Shared.Auditing;
using EventTicketing.Shared.Contracts;
using EventTicketing.Shared.Messaging;
using EventTicketing.Shared.Security;
using EventTicketing.Shared.Web;
using Identity.Api.Models;
using Identity.Api.Repositories;

namespace Identity.Api.Services;

/// <summary>Đăng ký, đăng nhập, quên và đặt lại mật khẩu, đổi mật khẩu.</summary>
public class AuthService
{
    private const int MaxFailedLogins = 5;
    private const int LockMinutes = 15;
    private const int ResetTokenMinutes = 30;
    private const int BcryptCost = 11;

    private readonly IdentityRepository _repo;
    private readonly TokenService _tokens;
    private readonly IAuditLogger _audit;
    private readonly ICurrentUser _current;
    private readonly IConfiguration _config;
    private readonly ILogger<AuthService> _logger;
    private readonly IMessagePublisher _bus;

    public AuthService(IdentityRepository repo, TokenService tokens, IAuditLogger audit,
        ICurrentUser current, IConfiguration config, ILogger<AuthService> logger, IMessagePublisher bus)
    {
        _repo = repo; _tokens = tokens; _audit = audit; _current = current; _config = config; _logger = logger; _bus = bus;
    }

    public async Task<UserDto> RegisterAsync(RegisterRequest r, CancellationToken ct)
    {
        new ValidationErrors()
            .Email("email", r.Email).Password("password", r.Password)
            .Required("fullName", r.FullName, 150).Phone("phone", r.Phone)
            .ThrowIfAny();

        var email = r.Email!.Trim().ToLowerInvariant();
        if (await _repo.GetUserByEmailAsync(email, ct) is not null)
            throw new ConflictApiException("Email này đã được đăng ký.");

        var roleId = await _repo.GetRoleIdByNameAsync(AppRoles.User, ct)
            ?? throw new InvalidOperationException("Chưa có vai trò User trong database (chạy script 03).");

        var hash = BCrypt.Net.BCrypt.HashPassword(r.Password, BcryptCost);
        var id = await _repo.InsertUserAsync(email, hash, r.FullName!.Trim(), NullIfEmpty(r.Phone), roleId, null, ct);
        await _audit.LogAsync("REGISTER", "users", id, null, new { email }, id, ct);

        return (await _repo.GetUserByIdAsync(id, ct))!.ToDto();
    }

    public async Task<LoginResponse> LoginAsync(LoginRequest r, CancellationToken ct)
    {
        new ValidationErrors().Email("email", r.Email).Required("password", r.Password, 72).ThrowIfAny();

        var email = r.Email!.Trim().ToLowerInvariant();
        var user = await _repo.GetUserByEmailAsync(email, ct);
        const string wrong = "Email hoặc mật khẩu không đúng.";
        if (user is null) throw new UnauthorizedApiException(wrong);

        if (user.LockedUntil is { } until && until > DateTime.UtcNow)
        {
            var minutes = (int)Math.Ceiling((until - DateTime.UtcNow).TotalMinutes);
            throw new ForbiddenApiException($"Tài khoản tạm khoá do nhập sai nhiều lần. Thử lại sau {minutes} phút.");
        }
        if (user.Status == "LOCKED")
            throw new ForbiddenApiException("Tài khoản đã bị khoá. Vui lòng liên hệ quản trị viên.");

        if (!BCrypt.Net.BCrypt.Verify(r.Password, user.PasswordHash))
        {
            var count = user.FailedLoginCount + 1;
            if (count >= MaxFailedLogins)
            {
                await _repo.RecordLoginFailureAsync(user.Id, 0, DateTime.UtcNow.AddMinutes(LockMinutes), ct);
                await _audit.LogAsync("LOGIN_LOCKED", "users", user.Id, null, new { minutes = LockMinutes }, user.Id, ct);
            }
            else
            {
                await _repo.RecordLoginFailureAsync(user.Id, count, null, ct);
                await _audit.LogAsync("LOGIN_FAILED", "users", user.Id, null, new { count }, user.Id, ct);
            }
            throw new UnauthorizedApiException(wrong);
        }

        await _repo.RecordLoginSuccessAsync(user.Id, ct);
        var permissions = await _repo.GetPermissionCodesAsync(user.RoleId, ct);
        var token = _tokens.CreateAccessToken(user, permissions);
        await _audit.LogAsync("LOGIN", "users", user.Id, null, null, user.Id, ct);

        return new LoginResponse(token, "Bearer", _tokens.ExpiresInSeconds, user.ToDto());
    }

    /// <summary>Luôn trả về cùng một thông báo dù email có tồn tại hay không (không để lộ email nào đã đăng ký).</summary>
    public async Task<MessageResponse> ForgotPasswordAsync(ForgotPasswordRequest r, CancellationToken ct)
    {
        new ValidationErrors().Email("email", r.Email).ThrowIfAny();
        var reply = new MessageResponse("Nếu email tồn tại, chúng tôi đã gửi hướng dẫn đặt lại mật khẩu.");

        var user = await _repo.GetUserByEmailAsync(r.Email!.Trim().ToLowerInvariant(), ct);
        if (user is null) return reply;

        var token = TokenService.NewResetToken();
        await _repo.InsertResetTokenAsync(user.Id, TokenService.HashToken(token), DateTime.UtcNow.AddMinutes(ResetTokenMinutes), ct);

        var frontend = _config["App:FrontendUrl"] ?? "http://localhost:3000";
        var link = $"{frontend.TrimEnd('/')}/reset-password.html?token={token}";

        // Ticketing nhận message này và gửi email chứa liên kết. Link vẫn in ra log để thử khi chưa bật email.
        await _bus.PublishAsync(new PasswordResetRequested(user.Id, user.Email, link, DateTime.UtcNow.AddMinutes(ResetTokenMinutes)), ct);
        _logger.LogInformation("[DEV] Link đặt lại mật khẩu cho {Email}: {Link}", user.Email, link);

        await _audit.LogAsync("PASSWORD_RESET_REQUESTED", "users", user.Id, null, null, user.Id, ct);
        return reply;
    }

    public async Task<MessageResponse> ResetPasswordAsync(ResetPasswordRequest r, CancellationToken ct)
    {
        new ValidationErrors().Required("token", r.Token, 200).Password("newPassword", r.NewPassword).ThrowIfAny();

        var userId = await _repo.FindValidResetTokenUserAsync(TokenService.HashToken(r.Token!.Trim()), ct)
            ?? throw new BadRequestApiException("Liên kết đặt lại mật khẩu không đúng hoặc đã hết hạn.");

        await _repo.UpdatePasswordAsync(userId, BCrypt.Net.BCrypt.HashPassword(r.NewPassword, BcryptCost), ct);
        await _repo.ConsumeResetTokensAsync(userId, ct);
        await _audit.LogAsync("PASSWORD_RESET", "users", userId, null, null, userId, ct);

        return new MessageResponse("Đặt lại mật khẩu thành công. Hãy đăng nhập bằng mật khẩu mới.");
    }

    public async Task<MessageResponse> ChangePasswordAsync(ChangePasswordRequest r, CancellationToken ct)
    {
        new ValidationErrors().Required("currentPassword", r.CurrentPassword, 72).Password("newPassword", r.NewPassword).ThrowIfAny();

        var userId = _current.RequireUserId();
        var user = await _repo.GetUserByIdAsync(userId, ct) ?? throw new UnauthorizedApiException();

        if (!BCrypt.Net.BCrypt.Verify(r.CurrentPassword, user.PasswordHash))
            throw new BadRequestApiException("Mật khẩu hiện tại không đúng.");

        await _repo.UpdatePasswordAsync(userId, BCrypt.Net.BCrypt.HashPassword(r.NewPassword, BcryptCost), ct);
        await _audit.LogAsync("PASSWORD_CHANGED", "users", userId, ct: ct);

        return new MessageResponse("Đổi mật khẩu thành công.");
    }

    private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
