using Microsoft.AspNetCore.Http;
using Serilog.Context;

namespace EventTicketing.Shared.Logging;

/// <summary>
/// Mỗi request có một mã X-Correlation-Id. Nếu ApiGateway đã gửi thì dùng lại, chưa có thì tạo mới.
/// Mã này in kèm trong mọi dòng log, giúp lần theo một request đi qua nhiều service.
/// </summary>
public sealed class CorrelationIdMiddleware
{
    public const string HeaderName = "X-Correlation-Id";
    private readonly RequestDelegate _next;

    public CorrelationIdMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext ctx)
    {
        var id = ctx.Request.Headers[HeaderName].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(id) || id.Length > 64) id = Guid.NewGuid().ToString("N");

        ctx.Items[HeaderName] = id;
        ctx.Response.Headers[HeaderName] = id;

        using (LogContext.PushProperty("CorrelationId", id))
        {
            await _next(ctx);
        }
    }
}
