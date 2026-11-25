namespace SmartPS.Web.Application.Abstractions;

/// <summary>Vẽ mã QR thành ảnh SVG dạng data URI để hiển thị trực tiếp trên trang (không gọi dịch vụ ngoài).</summary>
public interface IQrCodeRenderer
{
    string ToSvgDataUri(string content);
}
