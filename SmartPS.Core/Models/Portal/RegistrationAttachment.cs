namespace SmartPS.Models.Portal;

public enum AttachmentKind : byte
{
    /// <summary>Giấy đăng ký xe (cà vẹt) – loại duy nhất khách được tải lên; không nhận ảnh CCCD (Q3).</summary>
    VehicleRegistration = 0,
    Other = 1,
}

/// <summary>
/// File khách đính kèm đơn (DATA-MODEL.md §2.6, SEC-43..45): đã kiểm magic bytes, ảnh được re-encode để xoá EXIF,
/// đã quét virus; lưu ngoài web root với tên GUID (<see cref="StoredFileName"/> là đường dẫn tương đối yyyy/MM/guid.ext).
/// </summary>
public class RegistrationAttachment
{
    public int AttachmentId { get; set; }

    public int RequestId { get; set; }
    public RegistrationRequest? Request { get; set; }

    public AttachmentKind Kind { get; set; }

    public string StoredFileName { get; set; } = string.Empty;

    public string ContentType { get; set; } = string.Empty;

    public long SizeBytes { get; set; }

    public byte[] Sha256 { get; set; } = [];

    public DateTime UploadedAt { get; set; }
}
