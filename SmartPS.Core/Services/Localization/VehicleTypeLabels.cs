namespace SmartPS.Services.Localization;

public static class VehicleTypeLabels
{
    // Only the three seeded names have translations. Preserve custom names and stored values.
    public static string Display(string name, Func<string, string>? lookup = null)
    {
        var key = name switch
        {
            "Xe máy" => "Str_UI_Motorbike",
            "Xe ô tô" => "Str_UI_Car",
            "Xe đạp / Xe điện" => "Str_UI_Bicycle",
            _ => null
        };
        if (key == null) return name;
        var text = lookup == null ? AppText.Get(key) : lookup(key);
        return string.IsNullOrWhiteSpace(text) || text == key ? name : text;
    }
}
