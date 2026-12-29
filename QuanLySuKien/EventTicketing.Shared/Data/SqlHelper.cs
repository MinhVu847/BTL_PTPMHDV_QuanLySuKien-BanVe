namespace EventTicketing.Shared.Data;

public static class SqlHelper
{
    /// <summary>
    /// Biến chuỗi tìm kiếm thành mẫu LIKE an toàn: "50%" không bị hiểu là ký tự đại diện.
    /// Trả về null nếu chuỗi rỗng, để viết điều kiện "(@Q IS NULL OR title LIKE @Q)".
    /// </summary>
    public static string? LikePattern(string? q)
    {
        if (string.IsNullOrWhiteSpace(q)) return null;
        var s = q.Trim()
            .Replace("[", "[[]")   // phải thay "[" trước
            .Replace("%", "[%]")
            .Replace("_", "[_]");
        return $"%{s}%";
    }

    /// <summary>
    /// Ghép mệnh đề ORDER BY từ tham số sort của client.
    /// Dạng sort: "title" (tăng dần), "-startTime" (giảm dần), nhiều cột cách nhau bằng dấu phẩy.
    /// Chỉ chấp nhận tên nằm trong danh sách cho phép, tên lạ bị bỏ qua, nên không thể SQL Injection.
    /// </summary>
    public static string BuildOrderBy(
        string? sort,
        IReadOnlyDictionary<string, string> allowed,
        string defaultOrderBy)
    {
        if (string.IsNullOrWhiteSpace(sort)) return defaultOrderBy;

        var parts = new List<string>();
        foreach (var raw in sort.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var desc = raw.StartsWith('-');
            var key = desc ? raw[1..] : raw;
            if (allowed.TryGetValue(key, out var column))
                parts.Add(column + (desc ? " DESC" : " ASC"));
        }

        return parts.Count == 0 ? defaultOrderBy : string.Join(", ", parts);
    }
}
