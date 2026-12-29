using EventTicketing.Shared.Paging;
using EventTicketing.Shared.Security;
using Identity.Api.Models;
using Identity.Api.Services;
using Microsoft.AspNetCore.RateLimiting;

namespace Identity.Api.Endpoints;

public static class IdentityEndpoints
{
    public static void MapIdentityEndpoints(this WebApplication app)
    {
        // ---------- Công khai (chưa cần đăng nhập) ----------
        var auth = app.MapGroup("/auth").RequireRateLimiting("auth");

        auth.MapPost("/register", async (RegisterRequest r, AuthService s, CancellationToken ct) =>
            Results.Created("/me", await s.RegisterAsync(r, ct)));

        auth.MapPost("/login", async (LoginRequest r, AuthService s, CancellationToken ct) =>
            Results.Ok(await s.LoginAsync(r, ct)));

        auth.MapPost("/forgot-password", async (ForgotPasswordRequest r, AuthService s, CancellationToken ct) =>
            Results.Ok(await s.ForgotPasswordAsync(r, ct)));

        auth.MapPost("/reset-password", async (ResetPasswordRequest r, AuthService s, CancellationToken ct) =>
            Results.Ok(await s.ResetPasswordAsync(r, ct)));

        app.MapPost("/auth/change-password", async (ChangePasswordRequest r, AuthService s, CancellationToken ct) =>
            Results.Ok(await s.ChangePasswordAsync(r, ct)))
            .RequirePermission("PROFILE.CHANGE_PASSWORD");

        // ---------- Hồ sơ cá nhân ----------
        app.MapGet("/me", async (AccountService s, CancellationToken ct) => Results.Ok(await s.GetMeAsync(ct)))
            .RequirePermission("PROFILE.VIEW");

        app.MapPut("/me", async (UpdateProfileRequest r, AccountService s, CancellationToken ct) =>
            Results.Ok(await s.UpdateMeAsync(r, ct)))
            .RequirePermission("PROFILE.UPDATE");

        // ---------- Admin: tài khoản ----------
        app.MapGet("/users", async (string? q, int? page, int? pageSize, string? sort, long? roleId, string? status,
        AccountService s, CancellationToken ct) =>
        {
            var query = new UserListQuery { Q = q, Sort = sort, RoleId = roleId, Status = status }
                .WithPaging<UserListQuery>(page, pageSize);
            return Results.Ok(await s.ListAsync(query, ct));
        }).RequirePermission("USERS.VIEW");

        app.MapGet("/users/{id:long}", async (long id, AccountService s, CancellationToken ct) =>
            Results.Ok(await s.GetAsync(id, ct)))
            .RequirePermission("USERS.VIEW");

        app.MapPost("/users", async (CreateUserRequest r, AccountService s, CancellationToken ct) =>
        {
            var user = await s.CreateAsync(r, ct);
            return Results.Created($"/users/{user.Id}", user);
        }).RequirePermission("USERS.CREATE");

        app.MapPut("/users/{id:long}", async (long id, UpdateUserRequest r, AccountService s, CancellationToken ct) =>
            Results.Ok(await s.UpdateAsync(id, r, ct)))
            .RequirePermission("USERS.UPDATE");

        app.MapPut("/users/{id:long}/role", async (long id, AssignRoleRequest r, AccountService s, CancellationToken ct) =>
            Results.Ok(await s.AssignRoleAsync(id, r, ct)))
            .RequirePermission("USERS.ASSIGN_ROLE");

        app.MapPut("/users/{id:long}/lock", async (long id, LockUserRequest r, AccountService s, CancellationToken ct) =>
            Results.Ok(await s.SetLockedAsync(id, r, ct)))
            .RequirePermission("USERS.LOCK");

        app.MapDelete("/users/{id:long}", async (long id, AccountService s, CancellationToken ct) =>
            Results.Ok(await s.DeleteAsync(id, ct)))
            .RequirePermission("USERS.DELETE");

        // ---------- Admin: vai trò, quyền, nhật ký ----------
        app.MapGet("/roles", async (RoleService s, CancellationToken ct) => Results.Ok(await s.ListRolesAsync(ct)))
            .RequirePermission("ROLES.VIEW");

        app.MapGet("/permissions", async (RoleService s, CancellationToken ct) => Results.Ok(await s.ListPermissionsAsync(ct)))
            .RequirePermission("ROLES.VIEW");

        app.MapPut("/roles/{id:long}/permissions", async (long id, SetPermissionsRequest r, RoleService s, CancellationToken ct) =>
            Results.Ok(await s.SetPermissionsAsync(id, r, ct)))
            .RequirePermission("ROLES.UPDATE");

        app.MapGet("/audit-logs", async (string? q, int? page, int? pageSize, string? sort,
        RoleService s, CancellationToken ct) =>
        {
            var query = new PagedRequest { Q = q, Sort = sort }.WithPaging<PagedRequest>(page, pageSize);
            return Results.Ok(await s.ListAuditLogsAsync(query, ct));
        }).RequirePermission("AUDIT_LOGS.VIEW");
    }
}
