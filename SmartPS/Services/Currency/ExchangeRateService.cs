using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows.Threading;
using System.Xml.Linq;
using SmartPS.Services.Localization;
using SmartPS.Services.Logging;

namespace SmartPS.Services.Currency;

/// <summary>
/// Lấy tỷ giá USD và JPY qua mạng để đổi đơn vị tiền theo ngôn ngữ: Vietcombank trước, open.er-api.com dự phòng.
/// Tỷ giá gần nhất được lưu ở %APPDATA%\SmartPS\exchange-rate.json để mất mạng vẫn hiển thị được.
/// </summary>
public sealed class ExchangeRateService
{
    public const string HttpClientName = "ExchangeRate";

    private const string VietcombankUrl = "https://portal.vietcombank.com.vn/Usercontrols/TVPortal.TyGia/pXML.aspx";
    private const string ErApiUrl = "https://open.er-api.com/v6/latest/USD";

    private static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan MinimumAge = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly LocalizationService _localization;
    private readonly string _filePath;
    private DispatcherTimer? _timer;
    private bool _isRefreshing;

    public ExchangeRateService(IHttpClientFactory httpClientFactory, LocalizationService localization)
        : this(httpClientFactory, localization,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SmartPS", "exchange-rate.json"))
    {
    }

    public ExchangeRateService(IHttpClientFactory httpClientFactory, LocalizationService localization, string filePath)
    {
        _httpClientFactory = httpClientFactory;
        _localization = localization;
        _filePath = filePath;
    }

    /// <summary>Nạp tỷ giá đã lưu rồi cập nhật ngay, sau đó 30 phút một lần và mỗi khi đổi ngôn ngữ (gọi trên luồng giao diện).</summary>
    public void Start()
    {
        CurrencyRates.Set(LoadSaved());

        _localization.LanguageChanged += () => _ = RefreshAsync();
        _timer = new DispatcherTimer { Interval = RefreshInterval };
        _timer.Tick += (_, _) => _ = RefreshAsync();
        _timer.Start();
        _ = RefreshAsync();
    }

    public async Task RefreshAsync()
    {
        if (_isRefreshing || CurrencyRates.Current is { } current && DateTimeOffset.UtcNow - current.RetrievedAt < MinimumAge) return;

        _isRefreshing = true;
        try
        {
            var latest = await FetchAsync(VietcombankUrl, ParseVietcombank) ?? await FetchAsync(ErApiUrl, ParseErApi);
            if (latest is null) return;

            var previous = CurrencyRates.Current;
            CurrencyRates.Set(latest);
            Save(latest);

            if (Money.CurrentCode != "VND" && (previous?.VndPerUsd, previous?.VndPerJpy, previous?.PublishedAt)
                != (latest.VndPerUsd, latest.VndPerJpy, latest.PublishedAt))
            {
                _localization.RefreshDisplay();
            }
        }
        catch (Exception ex)
        {
            ErrorLog.Error("ExchangeRate.Refresh", ex);
        }
        finally
        {
            _isRefreshing = false;
        }
    }

    private async Task<ExchangeRateSnapshot?> FetchAsync(string url, Func<string, ExchangeRateSnapshot?> parse)
    {
        try
        {
            using var client = _httpClientFactory.CreateClient(HttpClientName);
            return parse(await client.GetStringAsync(url));
        }
        catch (Exception ex)
        {
            // Mất mạng hoặc nguồn đổi định dạng: thử nguồn sau, cuối cùng giữ tỷ giá đã lưu
            ErrorLog.Error("ExchangeRate.Fetch", ex);
            return null;
        }
    }

    /// <summary>Bảng tỷ giá XML của Vietcombank, dùng cột mua chuyển khoản (Transfer).</summary>
    public static ExchangeRateSnapshot? ParseVietcombank(string xml)
    {
        var root = XDocument.Parse(xml.Trim()).Root;
        decimal Rate(string code) => decimal.TryParse(
            root?.Elements("Exrate").FirstOrDefault(e => (string?)e.Attribute("CurrencyCode") == code)?.Attribute("Transfer")?.Value,
            NumberStyles.Number, CultureInfo.InvariantCulture, out var value) ? value : 0;

        var published = DateTime.TryParse(root?.Element("DateTime")?.Value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
            ? new DateTimeOffset(DateTime.SpecifyKind(time, DateTimeKind.Unspecified), VietnamOffset)
            : DateTimeOffset.UtcNow;
        return Create(Rate("USD"), Rate("JPY"), "Vietcombank", published);
    }

    /// <summary>JSON của open.er-api.com: giá của 1 USD theo từng loại tiền.</summary>
    public static ExchangeRateSnapshot? ParseErApi(string json)
    {
        using var document = JsonDocument.Parse(json);
        var rates = document.RootElement.GetProperty("rates");
        var vnd = rates.GetProperty("VND").GetDecimal();
        var jpy = rates.GetProperty("JPY").GetDecimal();
        var published = DateTimeOffset.FromUnixTimeSeconds(document.RootElement.GetProperty("time_last_update_unix").GetInt64());
        return jpy <= 0 ? null : Create(vnd, Math.Round(vnd / jpy, 4), "ExchangeRate-API", published);
    }

    /// <summary>Chỉ nhận tỷ giá trong khoảng hợp lý để dữ liệu hỏng không làm sai số tiền trên màn hình.</summary>
    private static ExchangeRateSnapshot? Create(decimal usd, decimal jpy, string source, DateTimeOffset published)
        => usd is >= 10_000 and <= 100_000 && jpy is >= 50 and <= 1_000
            ? new ExchangeRateSnapshot(usd, jpy, source, published, DateTimeOffset.UtcNow)
            : null;

    private ExchangeRateSnapshot? LoadSaved()
    {
        try
        {
            if (!File.Exists(_filePath)) return null;
            var saved = JsonSerializer.Deserialize<ExchangeRateSnapshot>(File.ReadAllText(_filePath));
            return saved is null || Create(saved.VndPerUsd, saved.VndPerJpy, saved.Source, saved.PublishedAt) is null ? null : saved;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private void Save(ExchangeRateSnapshot snapshot)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
            var tempPath = _filePath + ".tmp";
            File.WriteAllText(tempPath, JsonSerializer.Serialize(snapshot));
            File.Move(tempPath, _filePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ErrorLog.Error("ExchangeRate.Save", ex);
        }
    }
}
