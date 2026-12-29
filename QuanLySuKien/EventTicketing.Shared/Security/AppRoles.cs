namespace EventTicketing.Shared.Security;

/// <summary>Tên 3 vai trò, khớp với bảng auth.roles.</summary>
public static class AppRoles
{
    public const string Admin = "Admin";
    public const string Manager = "Manager";
    public const string User = "User";

    public const string AdminOrManager = Admin + "," + Manager;
}
