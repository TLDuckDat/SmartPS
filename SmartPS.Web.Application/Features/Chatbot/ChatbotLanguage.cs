namespace SmartPS.Web.Application.Features.Chatbot;

public enum ChatLang
{
    Vi,
    En,
    Ja,
}

public static class ChatLanguages
{
    /// <summary>Mã ngôn ngữ giao diện (vi/en/ja); rỗng hoặc lạ thì dùng tiếng Việt.</summary>
    public static ChatLang Parse(string? code) => code?.ToLowerInvariant() switch
    {
        "en" => ChatLang.En,
        "ja" => ChatLang.Ja,
        _ => ChatLang.Vi,
    };

    public static bool IsSupported(string? code) => code is null or "vi" or "en" or "ja";

    public static string Pick(this ChatLang lang, string vi, string en, string ja) => lang switch
    {
        ChatLang.En => en,
        ChatLang.Ja => ja,
        _ => vi,
    };

    /// <summary>Tên loại xe / khu vực mặc định trong dữ liệu mẫu, dịch theo ngôn ngữ; tên khác giữ nguyên.</summary>
    public static string CatalogName(this ChatLang lang, string name)
    {
        if (lang == ChatLang.Vi || !s_names.TryGetValue(name.Trim().ToLowerInvariant(), out var t))
        {
            return name;
        }

        return lang == ChatLang.En ? t.En : t.Ja;
    }

    private static readonly Dictionary<string, (string En, string Ja)> s_names = new()
    {
        ["xe máy"] = ("Motorbike", "バイク"),
        ["xe ô tô"] = ("Car", "乗用車"),
        ["xe đạp / xe điện"] = ("Bicycle / E-bike", "自転車・電動自転車"),
        ["khu a - xe máy (tầng b1)"] = ("Zone A – Motorbikes (B1)", "エリアA・バイク（B1）"),
        ["khu b - ô tô (tầng b2)"] = ("Zone B – Cars (B2)", "エリアB・乗用車（B2）"),
        ["khu cư dân (b2)"] = ("Resident Zone (B2)", "居住者専用エリア（B2）"),
        ["khu c - xe máy khách (tầng b1)"] = ("Zone C – Visitor motorbikes (B1)", "ゾーンC – 来客用バイク（B1）"),
        ["khu d - ô tô (tầng b3)"] = ("Zone D – Cars (B3)", "ゾーンD – 自動車（B3）"),
        ["khu e - xe đạp, xe điện (sân sau)"] = ("Zone E – Bicycles and e-bikes (back yard)", "ゾーンE – 自転車・電動バイク（裏庭）"),
    };
}
