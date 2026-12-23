using Microsoft.Extensions.Options;
using SmartPS.Services.Currency;

namespace SmartPS.Web.Api.Jobs;

/// <summary>Giữ tỷ giá của cổng web luôn mới (30 phút một lần); mất mạng thì dùng tỷ giá đã lưu lần trước.</summary>
internal sealed partial class ExchangeRateJob(
    IHttpClientFactory httpClientFactory, IOptions<JobOptions> options, IConfiguration configuration,
    TimeProvider clock, ILogger<ExchangeRateJob> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
        {
            return;
        }

        var path = configuration["Web:ExchangeRatePath"] is { Length: > 0 } configured
            ? configured
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SmartPS", "exchange-rate.json");
        var client = new ExchangeRateClient(httpClientFactory, path);
        client.UseSaved();

        using var timer = new PeriodicTimer(ExchangeRateClient.RefreshInterval, clock);
        do
        {
            try
            {
                await client.RefreshAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogRefreshFailed(logger, ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Exchange rate refresh failed; keeping the previous rate.")]
    private static partial void LogRefreshFailed(ILogger logger, Exception exception);
}
