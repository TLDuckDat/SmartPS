using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SmartPS.UiTests.Support;

/// <summary>Đo màu hiệu lực và tỉ lệ tương phản WCAG.</summary>
internal static class ColorMath
{
    public static double Luminance(Color c)
    {
        static double Channel(byte v)
        {
            var s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
    }

    public static double Ratio(Color a, Color b)
    {
        var la = Luminance(a);
        var lb = Luminance(b);
        var hi = Math.Max(la, lb);
        var lo = Math.Min(la, lb);
        return (hi + 0.05) / (lo + 0.05);
    }

    public static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}" + (c.A == 255 ? string.Empty : $"@{c.A}");

    public static Color? Solid(Brush? brush)
    {
        if (brush is not SolidColorBrush s) return null;
        var a = (byte)Math.Round(s.Color.A * s.Opacity);
        return Color.FromArgb(a, s.Color.R, s.Color.G, s.Color.B);
    }

    private static Color Over(Color top, Color bottom)
    {
        var a = top.A / 255.0;
        byte Mix(byte t, byte b) => (byte)Math.Round(t * a + b * (1 - a));
        return Color.FromRgb(Mix(top.R, bottom.R), Mix(top.G, bottom.G), Mix(top.B, bottom.B));
    }

    /// <summary>Màu nền thấy được tại phần tử: chồng các nền Panel/Border (phần tử thực sự vẽ nền trong template) của tổ tiên lên màu nền gốc.</summary>
    public static Color EffectiveBackground(DependencyObject element, Color fallback)
    {
        var layers = new List<Color>();
        for (var d = element; d != null; d = VisualTreeHelper.GetParent(d))
        {
            Brush? bg = d switch
            {
                Border b => b.Background,
                Panel p => p.Background,
                _ => null
            };
            var solid = Solid(bg);
            if (solid is { A: > 0 }) layers.Add(solid.Value);
        }

        var result = fallback;
        for (var i = layers.Count - 1; i >= 0; i--) result = Over(layers[i], result);
        return result;
    }
}
