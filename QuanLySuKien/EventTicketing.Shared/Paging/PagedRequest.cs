namespace EventTicketing.Shared.Paging;

/// <summary>Tham số chung cho mọi API danh sách: ?q=...&amp;page=1&amp;pageSize=20&amp;sort=-createdAt</summary>
public class PagedRequest
{
    public const int MaxPageSize = 100;

    private int _page = 1;
    private int _pageSize = 20;

    public string? Q { get; set; }
    public string? Sort { get; set; }

    public int Page
    {
        get => _page;
        set => _page = value < 1 ? 1 : value;
    }

    public int PageSize
    {
        get => _pageSize;
        set => _pageSize = value < 1 ? 20 : Math.Min(value, MaxPageSize);
    }

    /// <summary>Gán page, pageSize nếu client có gửi; không gửi thì giữ mặc định (1 và 20).</summary>
    public T WithPaging<T>(int? page, int? pageSize) where T : PagedRequest
    {
        if (page.HasValue) Page = page.Value;
        if (pageSize.HasValue) PageSize = pageSize.Value;
        return (T)this;
    }
    public int Offset => (Page - 1) * PageSize;
}
