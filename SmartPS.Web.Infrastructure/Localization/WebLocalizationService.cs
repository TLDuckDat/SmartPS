using System.Globalization;
using SmartPS.Services.Localization;

namespace SmartPS.Web.Infrastructure.Localization;

/// <summary>
/// Chuỗi phía server của cổng web. Thông báo hiển thị cho người dùng do frontend dịch theo mã lỗi; phía server chỉ cần
/// tiếng Việt cho nội dung tự sinh (file xuất báo cáo, email...). Đổi ngôn ngữ theo từng request: giai đoạn sau.
/// </summary>
internal sealed class WebLocalizationService : ILocalizationService
{
    public const string DefaultLanguage = "vi-VN";

    public string CurrentLanguage => DefaultLanguage;

    public CultureInfo CurrentCulture { get; } = CultureInfo.GetCultureInfo(DefaultLanguage);

#pragma warning disable CS0067 // Web không đổi ngôn ngữ toàn cục nên sự kiện không bao giờ phát.
    public event Action? LanguageChanged;
#pragma warning restore CS0067

    public string this[string key] => AppText.Get(key);

    public string GetString(string key, params object[] args) => AppText.Get(key, args);

    public void SetLanguage(string cultureCode)
        => throw new NotSupportedException("The web host does not switch the server-wide language.");

    /// <summary>Nạp bộ chuỗi tiếng Việt vào <see cref="AppText"/> (dùng bởi service của Core).</summary>
    public static void LoadDefaultCatalog(string contentRoot)
    {
        var path = Path.Combine(contentRoot, "Localization", $"Strings.{DefaultLanguage}.xaml");
        AppText.Load(XamlStringCatalog.Load(path));
    }
}
