namespace EventTicketing.Shared.Caching;

/// <summary>Cache dùng chung (Redis). Redis hỏng thì chương trình vẫn chạy bình thường, chỉ là chậm hơn.</summary>
public interface ICacheService
{
    /// <summary>Có trong cache thì trả về luôn, chưa có thì gọi factory lấy từ DB rồi lưu lại.</summary>
    Task<T> GetOrCreateAsync<T>(string key, Func<Task<T>> factory, TimeSpan ttl, CancellationToken ct = default);

    /// <summary>
    /// "Số phiên bản" của một nhóm cache. Khi dữ liệu đổi, tăng số này thì mọi khoá cũ tự bị bỏ qua
    /// (đưa số phiên bản vào tên khoá). Cách này khỏi phải xoá từng khoá.
    /// </summary>
    Task<string> GetVersionAsync(string scope, CancellationToken ct = default);

    Task BumpVersionAsync(string scope, CancellationToken ct = default);
}
