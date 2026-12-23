using System.IO;
using System.Net.Http;
using System.Windows.Threading;
using SmartPS.Services.Localization;
using SmartPS.Services.Logging;

namespace SmartPS.Services.Currency;

/// <summary>
/// Giữ tỷ giá của app desktop luôn mới và hiển thị lại số tiền khi tỷ giá đổi.
/// Tỷ giá gần nhất được lưu ở %APPDATA%\SmartPS\exchange-rate.json.
/// </summary>
public sealed class ExchangeRateService(IHttpClientFactory httpClientFactory, LocalizationService localization)
{
    private readonly ExchangeRateClient _client = new(httpClientFactory,
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SmartPS", "exchange-rate.json"));
    private DispatcherTimer? _timer;

    /// <summary>Nạp tỷ giá đã lưu rồi cập nhật ngay, sau đó 30 phút một lần và mỗi khi đổi ngôn ngữ (gọi trên luồng giao diện).</summary>
    public void Start()
    {
        _client.UseSaved();

        localization.LanguageChanged += () => _ = RefreshAsync();
        _timer = new DispatcherTimer { Interval = ExchangeRateClient.RefreshInterval };
        _timer.Tick += (_, _) => _ = RefreshAsync();
        _timer.Start();
        _ = RefreshAsync();
    }

    public async Task RefreshAsync()
    {
        try
        {
            if (await _client.RefreshAsync() && Money.CurrentCode != "VND")
            {
                localization.RefreshDisplay();
            }
        }
        catch (Exception ex)
        {
            ErrorLog.Error("ExchangeRate.Refresh", ex);
        }
    }
}
