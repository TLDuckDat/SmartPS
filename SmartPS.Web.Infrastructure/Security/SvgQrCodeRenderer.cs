using System.Text;
using QRCoder;
using SmartPS.Web.Application.Abstractions;

namespace SmartPS.Web.Infrastructure.Security;

/// <summary>Vẽ QR bằng QRCoder (có sẵn trong Core) – secret TOTP không bao giờ gửi tới dịch vụ vẽ QR bên ngoài.</summary>
internal sealed class SvgQrCodeRenderer : IQrCodeRenderer
{
    public string ToSvgDataUri(string content)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(content, QRCodeGenerator.ECCLevel.M);
        var svg = new SvgQRCode(data).GetGraphic(4);
        return "data:image/svg+xml;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(svg));
    }
}
