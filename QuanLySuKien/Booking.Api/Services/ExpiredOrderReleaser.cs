namespace Booking.Api.Services;

/// <summary>Job nền: cứ 30 giây quét một lần, đơn giữ chỗ quá 10 phút mà chưa thanh toán thì nhả vé về kho.</summary>
public class ExpiredOrderReleaser : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<ExpiredOrderReleaser> _logger;

    public ExpiredOrderReleaser(IServiceScopeFactory scopes, ILogger<ExpiredOrderReleaser> logger)
    {
        _scopes = scopes;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        do
        {
            try
            {
                using var scope = _scopes.CreateScope();
                var orders = scope.ServiceProvider.GetRequiredService<OrderService>();
                var released = await orders.ReleaseExpiredAsync(stoppingToken);
                if (released > 0) _logger.LogInformation("Đã nhả {Count} đơn hết hạn giữ chỗ", released);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Lỗi khi quét đơn hết hạn");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
