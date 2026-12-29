using System.Data;
using Dapper;

namespace EventTicketing.Shared.Data;

/// <summary>Cấu hình Dapper dùng chung, chỉ chạy một lần cho mỗi service.</summary>
public static class DapperSetup
{
    private static bool _done;
    private static readonly object Lock = new();

    public static void Init()
    {
        lock (Lock)
        {
            if (_done) return;

            // Cột created_at trong DB  ->  thuộc tính CreatedAt trong C#.
            DefaultTypeMap.MatchNamesWithUnderscores = true;

            // DATETIME2 trong DB lưu giờ UTC. Đánh dấu Kind = Utc để JSON ra dạng "...Z".
            SqlMapper.AddTypeHandler(new UtcDateTimeHandler());

            _done = true;
        }
    }

    private sealed class UtcDateTimeHandler : SqlMapper.TypeHandler<DateTime>
    {
        public override DateTime Parse(object value) =>
            DateTime.SpecifyKind((DateTime)value, DateTimeKind.Utc);

        public override void SetValue(IDbDataParameter parameter, DateTime value)
        {
            parameter.DbType = DbType.DateTime2;
            parameter.Value = value.Kind == DateTimeKind.Local ? value.ToUniversalTime() : value;
        }
    }
}
