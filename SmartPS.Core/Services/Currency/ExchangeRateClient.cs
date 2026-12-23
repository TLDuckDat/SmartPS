using System.Globalization;
using System.Text.Json;
using System.Xml.Linq;
using SmartPS.Services.Localization;
using SmartPS.Services.Logging;

namespace SmartPS.Services.Currency;

/// <summary>
/// Lấy tỷ giá USD và JPY qua mạng, dùng chung cho desktop và cổng web: Vietcombank trước, open.er-api.com dự phòng.
/// Kết quả đặt vào <see cref="CurrencyRates"/> và lưu ra tệp để mất mạng vẫn hiển thị được.
/// </summary>
public sealed class ExchangeRateClient(IHttpClientFactory httpClientFactory, string filePath)
{
    public const string HttpClientName = "ExchangeRate";

    /// <summary>Chu kỳ cập nhật của cả desktop và cổng web.</summary>
    public static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(30);

    private const string VietcombankUrl = "https://portal.vietcombank.com.vn/Usercontrols/TVPortal.TyGia/pXML.aspx";
    private const string ErApiUrl = "https://open.er-api.com/v6/latest/USD";

    private static readonly TimeSpan MinimumAge = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

    private readonly string _filePath = filePath;
    private int _isRefreshing;

    /// <summary>Dùng tỷ giá đã lưu lần trước trong khi chờ lấy tỷ giá mới.</summary>
    public void UseSaved() => CurrencyRates.Set(LoadSaved());

    /// <summary>Lấy tỷ giá mới nếu tỷ giá hiện có đã quá 5 phút. Trả về true khi tỷ giá thay đổi.</summary>
    public async Task<bool> RefreshAsync(CancellationToken ct = default)
    {
        var previous = CurrencyRates.Current;
        if (previous is not null && DateTimeOffset.UtcNow - previous.RetrievedAt < MinimumAge) return false;
        if (Interlocked.Exchange(ref _isRefreshing, 1) == 1) return false;

        try
        {
            var latest = await FetchAsync(VietcombankUrl, ParseVietcombank, ct) ?? await FetchAsync(ErApiUrl, ParseErApi, ct);
            if (latest is null) return false;

            CurrencyRates.Set(latest);
            Save(latest);
            return (previous?.VndPerUsd, previous?.VndPerJpy, previous?.PublishedAt) != (latest.VndPerUsd, latest.VndPerJpy, latest.PublishedAt);
        }
        finally
        {
            Volatile.Write(ref _isRefreshing, 0);
        }
    }

    private async Task<ExchangeRateSnapshot?> FetchAsync(string url, Func<string, ExchangeRateSnapshot?> parse, CancellationToken ct)
    {
        try
        {
            using var client = httpClientFactory.CreateClient(HttpClientName);
            return parse(await client.GetStringAsync(url, ct));
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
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
