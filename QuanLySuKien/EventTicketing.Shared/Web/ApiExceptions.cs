namespace EventTicketing.Shared.Web;

/// <summary>Lỗi nghiệp vụ có mã HTTP rõ ràng. Middleware sẽ đổi thành ProblemDetails.</summary>
public class ApiException : Exception
{
    public int StatusCode { get; }
    public string Title { get; }
    public IDictionary<string, string[]>? Errors { get; }

    public ApiException(int statusCode, string title, string? detail = null,
        IDictionary<string, string[]>? errors = null)
        : base(detail ?? title)
    {
        StatusCode = statusCode;
        Title = title;
        Errors = errors;
    }
}

public class BadRequestApiException : ApiException
{
    public BadRequestApiException(string detail, IDictionary<string, string[]>? errors = null)
        : base(400, "Dữ liệu không hợp lệ", detail, errors) { }
}

public class UnauthorizedApiException : ApiException
{
    public UnauthorizedApiException(string detail = "Bạn chưa đăng nhập.")
        : base(401, "Chưa đăng nhập", detail) { }
}

public class ForbiddenApiException : ApiException
{
    public ForbiddenApiException(string detail = "Bạn không có quyền thực hiện thao tác này.")
        : base(403, "Không đủ quyền", detail) { }
}

public class NotFoundApiException : ApiException
{
    public NotFoundApiException(string detail = "Không tìm thấy dữ liệu.")
        : base(404, "Không tìm thấy", detail) { }
}

public class ConflictApiException : ApiException
{
    public ConflictApiException(string detail)
        : base(409, "Xung đột dữ liệu", detail) { }
}
