namespace SmartPS.Services.Localization;

/// <summary>Tỷ giá đã lấy được: số đồng Việt Nam cho 1 USD và 1 JPY, kèm nguồn và thời điểm nguồn công bố.</summary>
public sealed record ExchangeRateSnapshot(
    decimal VndPerUsd,
    decimal VndPerJpy,
    string Source,
    DateTimeOffset PublishedAt,
    DateTimeOffset RetrievedAt);

/// <summary>Tỷ giá đang dùng để hiển thị tiền. Số tiền lưu trong cơ sở dữ liệu luôn là VND, không bị quy đổi.</summary>
public static class CurrencyRates
{
    private static volatile ExchangeRateSnapshot? s_current;

    public static ExchangeRateSnapshot? Current => s_current;

    public static void Set(ExchangeRateSnapshot? snapshot) => s_current = snapshot;

    /// <summary>Số VND cho 1 đơn vị tiền; null nếu là VND hoặc chưa có tỷ giá.</summary>
    public static decimal? VndPer(string currencyCode) => currencyCode switch
    {
        "USD" => s_current?.VndPerUsd,
        "JPY" => s_current?.VndPerJpy,
        _ => null
    };
}
