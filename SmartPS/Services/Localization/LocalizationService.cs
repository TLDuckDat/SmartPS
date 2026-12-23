using System.Globalization;
using System.Windows;
using System.Windows.Markup;
using SmartPS.Services.Preferences;

namespace SmartPS.Services.Localization;

/// <summary>
/// Triển khai ILocalizationService quản lý thay đổi ngôn ngữ runtime tức thì (<10ms)
/// Sử dụng cơ chế MergedDictionaries và DynamicResource của WPF
/// </summary>
public class LocalizationService : ILocalizationService
{
    private const string DefaultLanguage = "vi-VN";

    private readonly IUserPreferencesStore? _preferences;
    private string _currentLanguage = DefaultLanguage;
    public string CurrentLanguage => _currentLanguage;

    public CultureInfo CurrentCulture => new CultureInfo(_currentLanguage);

    public event Action? LanguageChanged;

    public LocalizationService(IUserPreferencesStore? preferences = null)
    {
        _preferences = preferences;

        _currentLanguage = Normalize(preferences?.Current.Language) ?? DefaultLanguage;
        ApplyLanguage(_currentLanguage);
    }

    /// <summary>Chuẩn hóa mã ngôn ngữ; null nếu không phải ngôn ngữ ứng dụng hỗ trợ.</summary>
    private static string? Normalize(string? cultureCode) => cultureCode?.Trim().ToLowerInvariant() switch
    {
        "vi" or "vi-vn" => "vi-VN",
        "en" or "en-us" => "en-US",
        "ja" or "ja-jp" => "ja-JP",
        _ => null
    };

    public void SetLanguage(string cultureCode)
    {
        var normalizedCode = Normalize(cultureCode);
        if (normalizedCode == null || _currentLanguage == normalizedCode) return;

        _currentLanguage = normalizedCode;
        ApplyLanguage(_currentLanguage);
        _preferences?.Update(p => p.Language = normalizedCode);
        LanguageChanged?.Invoke();
    }

    /// <summary>Hiển thị lại các màn hình khi tỷ giá thay đổi mà ngôn ngữ giữ nguyên (gọi trên luồng giao diện).</summary>
    public void RefreshDisplay()
    {
        AppText.NotifyChanged();
        LanguageChanged?.Invoke();
    }

    private void ApplyLanguage(string cultureCode)
    {
        var culture = new CultureInfo(cultureCode);
        Thread.CurrentThread.CurrentCulture = culture;
        Thread.CurrentThread.CurrentUICulture = culture;
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;

        void UpdateDictionary()
        {
            var dictUri = new Uri($"Resources/Languages/Strings.{cultureCode}.xaml", UriKind.Relative);
            var newDict = new ResourceDictionary { Source = dictUri };

            var mergedDicts = Application.Current.Resources.MergedDictionaries;

            // Tìm vị trí dictionary ngôn ngữ cũ
            var oldDict = mergedDicts.FirstOrDefault(d =>
                d.Source != null && d.Source.OriginalString.Contains("Resources/Languages/Strings."));

            if (oldDict != null)
            {
                var index = mergedDicts.IndexOf(oldDict);
                mergedDicts[index] = newDict;
            }
            else
            {
                mergedDicts.Add(newDict);
            }

            // Bản sao cho service/model đọc chuỗi theo ngôn ngữ mới (AppText)
            AppTextResources.Load(newDict);

            // Đồng bộ XmlLanguage cho các cửa sổ đang mở để hỗ trợ định dạng số, ngày giờ tự động
            var xmlLanguage = XmlLanguage.GetLanguage(culture.IetfLanguageTag);
            foreach (Window window in Application.Current.Windows)
            {
                window.Language = xmlLanguage;
            }
        }

        if (Application.Current == null) return;

        if (Application.Current.Dispatcher.CheckAccess())
        {
            UpdateDictionary();
        }
        else
        {
            Application.Current.Dispatcher.Invoke(UpdateDictionary);
        }
    }

    public string GetString(string key, params object[] args)
    {
        if (string.IsNullOrEmpty(key)) return string.Empty;

        string? resourceText = null;

        if (Application.Current != null)
        {
            if (Application.Current.Dispatcher.CheckAccess())
            {
                resourceText = Application.Current.TryFindResource(key) as string;
            }
            else
            {
                resourceText = Application.Current.Dispatcher.Invoke(() =>
                    Application.Current.TryFindResource(key) as string);
            }
        }

        if (resourceText == null)
        {
            return key; // Trả về key làm fallback
        }

        // Chuẩn hóa ký tự xuống dòng: chuyển \n, \r\n hoặc chuỗi thoát literal "\n" thành Environment.NewLine
        resourceText = resourceText
            .Replace("\\r\\n", "\n")
            .Replace("\\n", "\n")
            .Replace("\r\n", "\n")
            .Replace("\n", Environment.NewLine);

        if (args != null && args.Length > 0)
        {
            try
            {
                return LiveText.Track(string.Format(CurrentCulture, resourceText, Money.WrapArgs(args)),
                    () => GetString(key, LiveText.AgainArgs(args)!));
            }
            catch
            {
                return resourceText;
            }
        }

        return LiveText.Track(resourceText, () => GetString(key));
    }

    public string this[string key] => GetString(key);
}
