using System.Text.RegularExpressions;

namespace SmartPS.Web.Application.Features.Chatbot;

/// <summary>Dọn câu trả lời của AI trước khi gửi khách: bỏ phần bị cụt, lời chào mở đầu và câu hỏi thừa ở cuối.</summary>
internal static partial class ChatAnswerText
{
    /// <summary>Câu cố định khi khách hỏi ngoài phạm vi: là câu hỏi nhưng phải giữ nguyên.</summary>
    private const string OffTopicMarker = "liên quan đến bãi giữ xe";

    /// <summary>Kết thúc bằng dấu câu, hoặc bằng số tiền/số điện thoại (dòng liệt kê thường không có dấu chấm).</summary>
    public static bool IsComplete(string text) => CompleteEnd().IsMatch(text);

    /// <summary>Khách chọn tiếng Anh/Nhật thì câu trả lời không được là tiếng Việt ("đ" trong số tiền không tính; tên khu có thể có vài chữ Việt).</summary>
    public static bool IsInLanguage(string text, string language) => language switch
    {
        "en" => VietnameseWord().Count(text) < 4,
        "ja" => Kana().IsMatch(text) && VietnameseWord().Count(text) < 4,
        _ => true,
    };

    // Từ có nguyên âm mang dấu tiếng Việt
    [GeneratedRegex(@"\p{L}*[àáảãạăằắẳẵặâầấẩẫậèéẻẽẹêềếểễệìíỉĩịòóỏõọôồốổỗộơờớởỡợùúủũụưừứửữựỳýỷỹỵ]\p{L}*", RegexOptions.IgnoreCase)]
    private static partial Regex VietnameseWord();

    [GeneratedRegex(@"[\u3040-\u30FF]")]
    private static partial Regex Kana();

    /// <summary>Trả về null nếu sau khi bỏ phần cụt không còn câu trọn vẹn nào.</summary>
    public static string? Clean(string? text, int maxLength)
    {
        text = text?.Replace("**", string.Empty, StringComparison.Ordinal).Trim();
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        if (text.Length > maxLength)
        {
            text = text[..maxLength];
        }

        if (!IsComplete(text))
        {
            var last = SentenceEnd().Matches(text).LastOrDefault();
            if (last is null)
            {
                return null;
            }

            text = text[..(last.Index + last.Length)].TrimEnd();
        }

        var body = Opening().Replace(text, string.Empty);
        if (body.Length > 0 && body.Length < text.Length)
        {
            text = char.ToUpperInvariant(body[0]) + body[1..];
        }

        var closing = Closing().Match(text);
        if (closing.Success && closing.Index > 0 && !closing.Value.Contains(OffTopicMarker, StringComparison.OrdinalIgnoreCase))
        {
            text = text[..closing.Index].TrimEnd();
        }

        return text;
    }

    [GeneratedRegex(@"([.!?…。！？][""”’)」]*|\d[đ₫]|\d{8,})$")]
    private static partial Regex CompleteEnd();

    // Dấu chấm trong "25.000đ" không phải hết câu nên phải có khoảng trắng theo sau
    [GeneratedRegex(@"[.!?…](?=\s)|[。！？]")]
    private static partial Regex SentenceEnd();

    [GeneratedRegex(@"^(xin )?chào bạn( nhé| nha| ạ)?\s*[,.!]\s*", RegexOptions.IgnoreCase)]
    private static partial Regex Opening();

    [GeneratedRegex(@"(?<=[.!?]\s+)Bạn (có )?(còn )?cần (mình )?(hỗ trợ|giúp)[^.!?]*\?$", RegexOptions.IgnoreCase)]
    private static partial Regex Closing();
}
