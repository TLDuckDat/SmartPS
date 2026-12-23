using System.Globalization;

namespace SmartPS.Services.Localization;

/// <summary>
/// Chuỗi giao diện theo ngôn ngữ đang chọn cho nơi không nhận ILocalizationService qua DI (service, model, code-behind).
/// LocalizationService nạp bản sao từ điển mỗi lần đổi ngôn ngữ, nên đọc được từ mọi luồng mà không cần gọi về luồng giao diện.
/// </summary>
public static class AppText
{
    private static volatile IReadOnlyDictionary<string, string> s_catalog = new Dictionary<string, string>();

    /// <summary>Phát sau khi đổi ngôn ngữ (trên luồng giao diện): ViewModel làm mới các chuỗi tự ghép.</summary>
    public static event Action? Changed;

    /// <summary>Chuỗi của <paramref name="key"/>; thiếu khoá thì trả về chính khoá (giống LocalizationService).</summary>
    public static string Get(string key, params object?[] args)
    {
        if (string.IsNullOrEmpty(key))
        {
            return string.Empty;
        }

        if (!s_catalog.TryGetValue(key, out var text))
        {
            text = key;
            if (args.Length == 0) return text;
        }

        var result = args.Length == 0 ? text : string.Format(CultureInfo.CurrentCulture, text, Money.WrapArgs(args));
        return LiveText.Track(result, () => Get(key, LiveText.AgainArgs(args)));
    }

    /// <summary>Báo các chuỗi có số tiền cần hiển thị lại (tỷ giá vừa đổi, ngôn ngữ giữ nguyên).</summary>
    public static void NotifyChanged() => Changed?.Invoke();

    /// <summary>
    /// Thay bộ chuỗi đang dùng rồi phát <see cref="Changed"/>. App desktop gọi qua <c>AppTextResources.Load</c> mỗi lần
    /// đổi ngôn ngữ; test nạp sẵn tiếng Việt khi khởi động.
    /// </summary>
    public static void Load(IReadOnlyDictionary<string, string> catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        s_catalog = catalog;
        Changed?.Invoke();
    }
}
