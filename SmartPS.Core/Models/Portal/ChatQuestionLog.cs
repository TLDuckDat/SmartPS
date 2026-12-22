namespace SmartPS.Models.Portal;

/// <summary>Câu hỏi khách chọn từ menu hay tự gõ.</summary>
public enum ChatQuestionSource : byte
{
    Menu = 0,
    Typed = 1,
}

/// <summary>Ai trả lời: kịch bản có sẵn, AI (câu ngoài kịch bản) hay câu mặc định khi AI tắt/lỗi.</summary>
public enum ChatAnsweredBy : byte
{
    Script = 0,
    Ai = 1,
    Fallback = 2,
}

/// <summary>
/// Danh sách câu hỏi khách đã hỏi chatbot (để ban quản lý biết khách quan tâm gì và bổ sung kịch bản).
/// Chữ khách gõ được che số điện thoại, biển số, số dài trước khi lưu; không lưu câu trả lời.
/// </summary>
public class ChatQuestionLog
{
    public long ChatQuestionLogId { get; set; }

    public DateTime AskedAt { get; set; } = DateTime.UtcNow;

    /// <summary>Tài khoản khách đã đăng nhập khi hỏi (không ràng buộc khoá ngoại); null = khách vãng lai.</summary>
    public int? CustomerAccountId { get; set; }

    /// <summary>vi / en / ja.</summary>
    public string Language { get; set; } = "vi";

    public ChatQuestionSource Source { get; set; }

    /// <summary>Nội dung câu hỏi (đã che dữ liệu cá nhân).</summary>
    public string Question { get; set; } = string.Empty;

    /// <summary>Ý định nhận diện được (vd Pricing, Unknown).</summary>
    public string Intent { get; set; } = string.Empty;

    public ChatAnsweredBy AnsweredBy { get; set; }
}
