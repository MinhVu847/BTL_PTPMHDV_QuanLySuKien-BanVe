using System.Text.Json;
using EventTicketing.Shared.Data;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;

namespace EventTicketing.Shared.Web;

/// <summary>
/// Bắt mọi lỗi chưa xử lý và trả về một dạng duy nhất theo chuẩn RFC 7807 (ProblemDetails).
/// Lỗi lạ (500) không bao giờ để lộ chi tiết kỹ thuật cho client, chỉ ghi vào log.
/// </summary>
public sealed class ExceptionHandlingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<ExceptionHandlingMiddleware> _logger;

    public ExceptionHandlingMiddleware(RequestDelegate next, ILogger<ExceptionHandlingMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext ctx)
    {
        try
        {
            await _next(ctx);
        }
        catch (Exception ex) when (!ctx.Response.HasStarted)
        {
            var problem = ToProblem(ex);
            problem.Instance = ctx.Request.Path;
            problem.Extensions["traceId"] = ctx.TraceIdentifier;

            if (problem.Status >= 500)
                _logger.LogError(ex, "Lỗi không xử lý được ở {Path}", ctx.Request.Path);
            else
                _logger.LogWarning("{Status} {Title} ở {Path}: {Message}",
                    problem.Status, problem.Title, ctx.Request.Path, ex.Message);

            ctx.Response.Clear();
            ctx.Response.StatusCode = problem.Status ?? 500;
            await ctx.Response.WriteAsJsonAsync(problem, (JsonSerializerOptions?)null, "application/problem+json");
        }
    }

    private static ProblemDetails ToProblem(Exception ex)
    {
        switch (ex)
        {
            case ApiException api:
                var p = new ProblemDetails { Status = api.StatusCode, Title = api.Title, Detail = api.Message };
                if (api.Errors is not null) p.Extensions["errors"] = api.Errors;
                return p;

            // 2601, 2627: vi phạm UNIQUE (email trùng, mã giao dịch trùng...)
            case SqlException { Number: 2601 or 2627 }:
                return new ProblemDetails
                {
                    Status = 409, Title = "Xung đột dữ liệu",
                    Detail = "Dữ liệu đã tồn tại hoặc bị trùng."
                };

            // 547: vi phạm CHECK hoặc khoá ngoại (ví dụ số vé còn lại âm)
            case SqlException { Number: 547 }:
                return new ProblemDetails
                {
                    Status = 409, Title = "Xung đột dữ liệu",
                    Detail = "Thao tác vi phạm ràng buộc dữ liệu (ví dụ hết vé hoặc dữ liệu đang được sử dụng)."
                };

            // Lỗi do client gửi sai (thiếu tham số, JSON sai định dạng...): trả đúng mã 400
            case BadHttpRequestException bad:
                return new ProblemDetails
                {
                    Status = bad.StatusCode,
                    Title = "Yêu cầu không hợp lệ",
                    Detail = "Dữ liệu gửi lên không đúng định dạng hoặc thiếu thông tin."
                };
            case OperationCanceledException:
                return new ProblemDetails { Status = 400, Title = "Yêu cầu đã bị huỷ" };

            default:
                return new ProblemDetails
                {
                    Status = 500, Title = "Lỗi hệ thống",
                    Detail = "Có lỗi xảy ra, vui lòng thử lại sau."
                };
        }
    }
}
