using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ZXing;
using ZXing.Common;

namespace SmartPS.Services.GateControl;

/// <summary>Đọc nội dung mã QR trong một tệp ảnh, chạy ngay trên máy.</summary>
public static class QrImageReader
{
    /// <returns>Nội dung mã QR, hoặc null khi ảnh không có mã đọc được.</returns>
    public static string? Read(string path)
    {
        var source = new BitmapImage();
        source.BeginInit();
        source.CacheOption = BitmapCacheOption.OnLoad;
        source.UriSource = new Uri(path);
        source.EndInit();

        var reader = new BarcodeReaderGeneric
        {
            AutoRotate = true,
            Options = new DecodingOptions { TryHarder = true, TryInverted = true, PossibleFormats = [BarcodeFormat.QR_CODE] }
        };
        // Ảnh chụp màn hình đọc tốt ở cỡ gốc; ảnh chụp bằng camera nhiều nhiễu thường dễ đọc hơn khi thu nhỏ
        var longest = Math.Max(source.PixelWidth, source.PixelHeight);
        foreach (var size in new[] { longest, 1600, 1000, 600 })
        {
            if (size > longest) continue;
            var scale = (double)size / longest;
            BitmapSource image = scale < 1 ? new TransformedBitmap(source, new ScaleTransform(scale, scale)) : source;
            // Nền trong suốt được tô trắng, nếu không mã đen sẽ chìm vào nền đen
            var pixels = ToBgraOnWhite(image, out var width, out var height);
            var text = reader.Decode(new RGBLuminanceSource(pixels, width, height, RGBLuminanceSource.BitmapFormat.BGRA32))?.Text;
            if (!string.IsNullOrWhiteSpace(text)) return text.Trim();
        }

        return null;
    }

    private static byte[] ToBgraOnWhite(BitmapSource image, out int width, out int height)
    {
        var converted = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        width = converted.PixelWidth;
        height = converted.PixelHeight;
        var pixels = new byte[width * height * 4];
        converted.CopyPixels(Int32Rect.Empty, pixels, width * 4, 0);
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var alpha = pixels[i + 3];
            if (alpha == 255) continue;
            for (var c = 0; c < 3; c++) pixels[i + c] = (byte)((pixels[i + c] * alpha + 255 * (255 - alpha)) / 255);
            pixels[i + 3] = 255;
        }

        return pixels;
    }
}
