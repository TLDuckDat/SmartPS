using System.Collections;
using System.Windows;

namespace SmartPS.Services.Localization;

/// <summary>Nạp <see cref="AppText"/> (ở SmartPS.Core, không biết WPF) từ ResourceDictionary chuỗi của ngôn ngữ đang chọn.</summary>
public static class AppTextResources
{
    /// <summary>Chép các chuỗi của <paramref name="dictionary"/> vào AppText (gọi trên luồng giao diện khi đổi ngôn ngữ).</summary>
    public static void Load(ResourceDictionary dictionary)
    {
        ArgumentNullException.ThrowIfNull(dictionary);

        var catalog = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (DictionaryEntry entry in dictionary)
        {
            if (entry.Key is string key && entry.Value is string value)
            {
                catalog[key] = value;
            }
        }

        AppText.Load(catalog);
    }
}
