using System.Data.Common;
using Dapper;
using EventTicketing.Shared.Paging;

namespace EventTicketing.Shared.Data;

/// <summary>
/// Lớp cha cho mọi repository. Gom các việc lặp lại: mở kết nối, truy vấn, phân trang,
/// xoá mềm, transaction. Repository con chỉ viết câu SQL riêng của mình.
/// </summary>
public abstract class BaseRepository
{
    protected readonly IDbConnectionFactory Db;

    protected BaseRepository(IDbConnectionFactory db)
    {
        Db = db;
    }

    protected async Task<IReadOnlyList<T>> QueryAsync<T>(string sql, object? param = null, CancellationToken ct = default)
    {
        await using var conn = await Db.OpenAsync(ct);
        var rows = await conn.QueryAsync<T>(new CommandDefinition(sql, param, cancellationToken: ct));
        return rows.AsList();
    }

    protected async Task<T?> QueryFirstOrDefaultAsync<T>(string sql, object? param = null, CancellationToken ct = default)
    {
        await using var conn = await Db.OpenAsync(ct);
        return await conn.QueryFirstOrDefaultAsync<T>(new CommandDefinition(sql, param, cancellationToken: ct));
    }

    protected async Task<T?> ExecuteScalarAsync<T>(string sql, object? param = null, CancellationToken ct = default)
    {
        await using var conn = await Db.OpenAsync(ct);
        return await conn.ExecuteScalarAsync<T>(new CommandDefinition(sql, param, cancellationToken: ct));
    }

    /// <summary>Chạy INSERT/UPDATE/DELETE, trả về số dòng bị ảnh hưởng.</summary>
    protected async Task<int> ExecuteAsync(string sql, object? param = null, CancellationToken ct = default)
    {
        await using var conn = await Db.OpenAsync(ct);
        return await conn.ExecuteAsync(new CommandDefinition(sql, param, cancellationToken: ct));
    }

    /// <summary>
    /// Truy vấn có phân trang. Hai tham số @Offset và @PageSize được thêm tự động,
    /// đừng đặt trùng tên.
    /// selectSql : "SELECT id, title, start_time"
    /// fromSql   : "FROM catalog.events WHERE is_deleted = 0 AND (@Q IS NULL OR title LIKE @Q)"
    /// </summary>
    protected async Task<PagedResult<T>> QueryPagedAsync<T>(
        string selectSql,
        string fromSql,
        object? param,
        PagedRequest request,
        IReadOnlyDictionary<string, string> allowedSort,
        string defaultOrderBy,
        CancellationToken ct = default)
    {
        var orderBy = SqlHelper.BuildOrderBy(request.Sort, allowedSort, defaultOrderBy);

        var p = new DynamicParameters(param);
        p.Add("Offset", request.Offset);
        p.Add("PageSize", request.PageSize);

        var countSql = $"SELECT COUNT(1) {fromSql}";
        var dataSql = $"{selectSql} {fromSql} ORDER BY {orderBy} OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY";

        await using var conn = await Db.OpenAsync(ct);
        var total = await conn.ExecuteScalarAsync<int>(new CommandDefinition(countSql, p, cancellationToken: ct));
        var items = await conn.QueryAsync<T>(new CommandDefinition(dataSql, p, cancellationToken: ct));

        return new PagedResult<T>(items.AsList(), request.Page, request.PageSize, total);
    }

    /// <summary>
    /// Xoá mềm: chỉ đánh dấu is_deleted. Trả về false nếu không có dòng nào (không tồn tại hoặc đã xoá).
    /// "table" phải là chuỗi viết sẵn trong code (ví dụ "catalog.events"), không bao giờ lấy từ client.
    /// </summary>
    protected async Task<bool> SoftDeleteAsync(string table, long id, long? deletedBy, CancellationToken ct = default)
    {
        var sql = $@"UPDATE {table}
                     SET is_deleted = 1, deleted_at = SYSUTCDATETIME(), deleted_by = @DeletedBy
                     WHERE id = @Id AND is_deleted = 0";
        var rows = await ExecuteAsync(sql, new { Id = id, DeletedBy = deletedBy }, ct);
        return rows > 0;
    }

    /// <summary>
    /// Chạy nhiều lệnh trong một transaction: hoặc tất cả thành công, hoặc huỷ hết.
    /// Dùng khi đặt vé (trừ kho + tạo đơn).
    /// </summary>
    protected async Task<T> InTransactionAsync<T>(
        Func<DbConnection, DbTransaction, Task<T>> work,
        CancellationToken ct = default)
    {
        await using var conn = await Db.OpenAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        try
        {
            var result = await work(conn, tx);
            await tx.CommitAsync(ct);
            return result;
        }
        catch
        {
            await tx.RollbackAsync(CancellationToken.None);
            throw;
        }
    }
}
