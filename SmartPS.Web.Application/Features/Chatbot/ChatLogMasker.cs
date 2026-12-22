using System.Text.RegularExpressions;

namespace SmartPS.Web.Application.Features.Chatbot;

/// <summary>Che số điện thoại và biển số, mã vé trước khi ghi nhật ký câu hỏi hoặc gửi cho AI.</summary>
public static partial class ChatLogMasker
{
    public static string Mask(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var masked = PhoneRegex().Replace(TicketRegex().Replace(text, "[MÃ VÉ]"), "[SĐT]");
        masked = IdRegex().Replace(masked, "[SỐ]");
        return PlateRegex().Replace(masked, "[BIỂN SỐ]");
    }

    [GeneratedRegex(@"(?<!\d)(\+?84|0)(?:[ .-]?\d){8,10}(?!\d)")]
    private static partial Regex PhoneRegex();

    [GeneratedRegex(@"\bV[TL]-\d+-\d+\b", RegexOptions.IgnoreCase)]
    private static partial Regex TicketRegex();

    [GeneratedRegex(@"\d{9,}")]
    private static partial Regex IdRegex();

    [GeneratedRegex(@"\b\d{2}[A-Za-z]{1,2}\d?[ -]?\d{3,5}([ .]\d{2})?\b", RegexOptions.IgnoreCase)]
    private static partial Regex PlateRegex();
}
