using System.Security.Cryptography;
using System.Text;
using Ticketing.Api.Repositories;

namespace Ticketing.Api.Services;

/// <summary>
/// Gửi email đang chờ (mỗi 10 giây) và tạo thông báo nhắc lịch (mỗi 5 phút).
/// Email gửi lỗi vẫn ở trạng thái chờ để thử lại, quá 30 phút mới ghi FAILED.
/// </summary>
public class NotificationDispatcher : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly IConfiguration _config;
    private readonly ILogger<NotificationDispatcher> _logger;
    private DateTime _lastReminderRun = DateTime.MinValue;

    public NotificationDispatcher(IServiceScopeFactory scopes, IConfiguration config, ILogger<NotificationDispatcher> logger)
    {
        _scopes = scopes; _config = config; _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        await Task.Delay(TimeSpan.FromSeconds(10), stop);
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopes.CreateScope();
                if (DateTime.UtcNow - _lastReminderRun >= TimeSpan.FromMinutes(_config.GetValue("Notifications:ReminderCheckMinutes", 5)))
                {
                    _lastReminderRun = DateTime.UtcNow;
                    await CreateRemindersAsync(scope.ServiceProvider, stop);
                }
                await SendPendingEmailsAsync(scope.ServiceProvider, stop);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { break; }
            catch (Exception ex) { _logger.LogError(ex, "Lỗi vòng gửi thông báo"); }

            await Task.Delay(TimeSpan.FromSeconds(10), stop);
        }
    }

    private async Task CreateRemindersAsync(IServiceProvider sp, CancellationToken ct)
    {
        var hours = _config.GetValue("Notifications:ReminderHours", 24);
        var n = await sp.GetRequiredService<NotificationRepository>().CreateRemindersAsync(hours, ct);
        if (n > 0) _logger.LogInformation("Đã tạo {Count} nhắc lịch (trước {Hours} giờ)", n, hours);
    }

    private async Task SendPendingEmailsAsync(IServiceProvider sp, CancellationToken ct)
    {
        var repo = sp.GetRequiredService<NotificationRepository>();
        var tickets = sp.GetRequiredService<TicketingRepository>();
        var catalog = sp.GetRequiredService<CatalogClient>();
        var sender = sp.GetRequiredService<EmailSender>();

        foreach (var mail in await repo.GetPendingEmailsAsync(20, ct))
        {
            try
            {
                var attachments = mail.Type == "TICKET_ISSUED" && mail.TicketId is not null
                    ? await BuildAttachmentsAsync(mail.TicketId.Value, repo, tickets, catalog, ct)
                    : new List<(string, byte[])>();

                await sender.SendAsync(mail.RecipientEmail, mail.Subject, mail.Body, attachments, ct);
                await repo.MarkEmailSentAsync(mail.Id, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Gửi email {Id} tới {To} lỗi", mail.Id, mail.RecipientEmail);
                if (DateTime.UtcNow - mail.CreatedAt > TimeSpan.FromMinutes(30))
                    await repo.MarkEmailFailedAsync(mail.Id, ct);
            }
        }
    }

    /// <summary>Đính kèm PDF của mọi vé trong cùng đơn. Không dựng được PDF thì vẫn gửi email, chỉ thiếu file.</summary>
    private async Task<List<(string, byte[])>> BuildAttachmentsAsync(long ticketId, NotificationRepository repo,
        TicketingRepository tickets, CatalogClient catalog, CancellationToken ct)
    {
        var list = new List<(string, byte[])>();
        try
        {
            var first = await tickets.GetTicketAsync(ticketId, ct);
            if (first is null) return list;
            var ev = await catalog.GetEventAsync(first.EventId, ct);
            if (ev is null) return list;
            var typeName = await catalog.GetTicketTypeNameAsync(first.EventId, first.TicketTypeId, ct);

            foreach (var t in await repo.GetTicketsByOrderAsync(first.OrderId, ct))
                list.Add(($"ve-{t.Id}.pdf", TicketPdfService.BuildPdf(t, ev, typeName)));
        }
        catch (Exception ex) { _logger.LogWarning(ex, "Không dựng được PDF đính kèm cho vé {TicketId}", ticketId); }
        return list;
    }
}

/// <summary>Gửi webhook (mỗi 5 giây): ký HMAC-SHA256, thử lại tối đa 5 lần với khoảng cách tăng dần.</summary>
public class WebhookDispatcher : BackgroundService
{
    private const int MaxAttempts = 5;
    private readonly IServiceScopeFactory _scopes;
    private readonly IHttpClientFactory _http;
    private readonly ILogger<WebhookDispatcher> _logger;

    public WebhookDispatcher(IServiceScopeFactory scopes, IHttpClientFactory http, ILogger<WebhookDispatcher> logger)
    {
        _scopes = scopes; _http = http; _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        await Task.Delay(TimeSpan.FromSeconds(10), stop);
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopes.CreateScope();
                var repo = scope.ServiceProvider.GetRequiredService<NotificationRepository>();
                foreach (var d in await repo.GetDueDeliveriesAsync(20, stop))
                {
                    int? status = null;
                    var ok = false;
                    try
                    {
                        using var req = new HttpRequestMessage(HttpMethod.Post, d.Url)
                        {
                            Content = new StringContent(d.Payload, Encoding.UTF8, "application/json")
                        };
                        req.Headers.Add("X-Event-Type", d.EventType);
                        req.Headers.Add("X-Delivery-Id", d.Id.ToString());
                        req.Headers.Add("X-Signature", "sha256=" + Sign(d.Secret, d.Payload));

                        using var res = await _http.CreateClient("webhooks").SendAsync(req, stop);
                        status = (int)res.StatusCode;
                        ok = res.IsSuccessStatusCode;
                    }
                    catch (OperationCanceledException) when (stop.IsCancellationRequested) { throw; }
                    catch (Exception ex) { _logger.LogWarning("Webhook {Id} lỗi kết nối: {Msg}", d.Id, ex.Message); }

                    await repo.RecordAttemptAsync(d.Id, status, ok, MaxAttempts, stop);
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { break; }
            catch (Exception ex) { _logger.LogError(ex, "Lỗi vòng gửi webhook"); }

            await Task.Delay(TimeSpan.FromSeconds(5), stop);
        }
    }

    private static string Sign(string secret, string payload)
    {
        using var h = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        return Convert.ToHexString(h.ComputeHash(Encoding.UTF8.GetBytes(payload))).ToLowerInvariant();
    }
}
