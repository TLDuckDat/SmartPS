using System.Text;
using SkiaSharp;
using SmartPS.Web.Infrastructure.Storage;

namespace SmartPS.Web.Tests.Unit;

/// <summary>T-SEC-09 (SEC-43): chỉ JPEG/PNG/PDF theo nội dung, ảnh re-encode mất EXIF, PDF chủ động bị chặn.</summary>
public sealed class UploadSanitizerTests
{
    private readonly UploadSanitizer _sanitizer = new();

    public static byte[] Image(SKEncodedImageFormat format, int width = 40, int height = 30)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.Coral);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, 90);
        return data.ToArray();
    }

    /// <summary>Chèn một đoạn APP1/Exif giả chứa toạ độ GPS ngay sau SOI của JPEG.</summary>
    private static byte[] WithExif(byte[] jpeg, string secret)
    {
        var payload = Encoding.ASCII.GetBytes("Exif\0\0" + secret);
        var length = payload.Length + 2;
        var segment = new byte[] { 0xFF, 0xE1, (byte)(length >> 8), (byte)(length & 0xFF) }.Concat(payload);
        return jpeg.Take(2).Concat(segment).Concat(jpeg.Skip(2)).ToArray();
    }

    [Fact]
    public void Jpeg_is_reencoded_without_exif_metadata()
    {
        var input = WithExif(Image(SKEncodedImageFormat.Jpeg), "GPS 21.0285N 105.8542E");
        Encoding.ASCII.GetString(input).ShouldContain("GPS 21.0285N");

        var result = _sanitizer.Sanitize(input);

        result.ShouldNotBeNull();
        result.ContentType.ShouldBe("image/jpeg");
        result.Extension.ShouldBe(".jpg");
        Encoding.ASCII.GetString(result.Content).ShouldNotContain("GPS 21.0285N");
    }

    [Fact]
    public void Large_images_are_scaled_down()
    {
        var result = _sanitizer.Sanitize(Image(SKEncodedImageFormat.Png, 4000, 1000));

        result.ShouldNotBeNull();
        using var decoded = SKBitmap.Decode(result.Content);
        decoded.Width.ShouldBe(UploadSanitizer.MaxImageSide);
    }

    [Fact]
    public void A_plain_pdf_is_accepted_but_active_content_is_refused()
    {
        var plain = Encoding.ASCII.GetBytes("%PDF-1.4\n1 0 obj << /Type /Catalog >> endobj\n%%EOF");
        var scripted = Encoding.ASCII.GetBytes("%PDF-1.4\n1 0 obj << /Type /Catalog /OpenAction << /S /JavaScript /JS (app.alert(1)) >> >> endobj");

        _sanitizer.Sanitize(plain).ShouldNotBeNull().ContentType.ShouldBe("application/pdf");
        _sanitizer.Sanitize(scripted).ShouldBeNull();
    }

    [Theory]
    [InlineData("<html><script>alert(1)</script></html>")]
    [InlineData("GIF89a......")]
    [InlineData("MZ\u0090\0 not an image")]
    public void Anything_else_is_refused_whatever_its_name(string content)
        => _sanitizer.Sanitize(Encoding.Latin1.GetBytes(content)).ShouldBeNull();

    [Fact]
    public void A_fake_jpeg_header_with_garbage_is_refused()
        => _sanitizer.Sanitize([0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4, 5]).ShouldBeNull();
}
