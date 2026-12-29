using System.Data.Common;

namespace EventTicketing.Shared.Data;

/// <summary>Nơi duy nhất tạo kết nối tới SQL Server. Các repository chỉ xin kết nối từ đây.</summary>
public interface IDbConnectionFactory
{
    /// <summary>Tạo và mở một kết nối mới. Người gọi phải dispose (dùng "await using").</summary>
    Task<DbConnection> OpenAsync(CancellationToken ct = default);
}
