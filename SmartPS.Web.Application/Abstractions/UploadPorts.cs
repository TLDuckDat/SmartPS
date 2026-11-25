namespace SmartPS.Web.Application.Abstractions;

/// <summary>File upload đã được làm sạch: kiểu xác định từ nội dung (không tin Content-Type/đuôi file của client).</summary>
public sealed record SanitizedUpload(string ContentType, string Extension, byte[] Content);

/// <summary>
/// SEC-43: chỉ nhận JPEG, PNG, PDF theo magic bytes; ảnh được decode + re-encode để xoá EXIF (GPS) và dữ liệu ẩn;
/// PDF có nội dung chủ động (JavaScript, Launch, file nhúng) bị từ chối.
/// </summary>
public interface IUploadSanitizer
{
    /// <returns>null khi file không hợp lệ.</returns>
    SanitizedUpload? Sanitize(byte[] content);
}

/// <summary>SEC-45: quét virus trước khi nhận file (Microsoft Defender trên server).</summary>
public interface IMalwareScanner
{
    Task<bool> IsCleanAsync(byte[] content, string extension, CancellationToken cancellationToken);
}

/// <summary>SEC-44: lưu ngoài web root, tên GUID theo thư mục năm/tháng; không dùng tên file của người dùng.</summary>
public interface IAttachmentStore
{
    /// <returns>Đường dẫn tương đối để lưu vào DB (yyyy/MM/guid.ext).</returns>
    Task<string> SaveAsync(byte[] content, string extension, DateTime nowUtc, CancellationToken cancellationToken);

    Stream OpenRead(string storedName);

    void Delete(string storedName);
}
