using System.Globalization;
using System.Text;

namespace SmartPS.Web.Application.Features.Chatbot;

public enum ChatIntent
{
    Unknown,
    Greeting,
    Pricing,
    Availability,
    Contact,
    CounterVisit,
    CounterLocation,
    RegisterTicket,
    LostCard,
    ProxyVisit,
    OtpNotReceived,
    ApprovalTime,
    LostCardInLot,
    LostDayCard,
    LostMonthlyCard,
    MyTicketExpiry,
    MyQuota,
    MyYesterdaySessions,
    Careers,
    Thanks,
    Goodbye,
    Identity,
    Acknowledge,
}

/// <summary>Nhận diện ý định theo từ khoá (không dùng AI): bỏ dấu, chữ thường rồi so khớp cụm từ.</summary>
public static class ChatIntentDetector
{
    // Thứ tự quan trọng: ý cụ thể đứng trước ý chung. Mỗi mục: ý định + các cụm từ đã bỏ dấu.
    private static readonly (ChatIntent Intent, string[] Keywords)[] Rules =
    [
        (ChatIntent.ProxyVisit, ["nho nguoi khac", "nguoi khac den", "nguoi khac lam", "nguoi khac di", "nho nguoi", "den thay", "lam thay", "di thay", "thay mat", "uy quyen", "nguoi nha den", "nho ban"]),
        (ChatIntent.LostCardInLot, ["lay xe ra", "xe con trong bai", "xe dang trong bai", "xe o trong bai", "khong lay duoc xe", "chua lay duoc xe", "xe van con", "van con trong bai", "mat the xe", "mat ve xe"]),
        (ChatIntent.ApprovalTime, ["co ket qua", "duyet chua", "bao lau duyet", "bao lau thi don", "khi nao duyet", "don duoc duyet", "duyet don", "cho duyet", "bao lau duoc duyet", "duyet trong"]),
        (ChatIntent.OtpNotReceived, ["otp", "ma xac minh", "ma xac nhan", "khong nhan duoc ma", "chua nhan duoc ma", "khong thay ma", "ma khong ve", "ma het han"]),
        (ChatIntent.LostDayCard, ["mat the ngay", "mat ve ngay", "mat the luot", "mat ve luot"]),
        (ChatIntent.LostMonthlyCard, ["mat the thang", "mat ve thang", "cap lai the thang", "lam lai the thang", "cap lai ve thang"]),
        (ChatIntent.LostCard, ["mat the", "mat ve", "thay the", "cap lai the", "lost"]),
        (ChatIntent.MyTicketExpiry, ["toi co ve", "toi da co ve", "toi co mua ve", "co ve thang chua", "kiem tra ve", "kiem tra xem toi", "ve thang cua minh", "ve cua minh", "toi con ve", "ve toi con han", "ve toi het han"]),
        (ChatIntent.MyYesterdaySessions, ["hom qua", "xe vao luc", "xe ra luc", "xe toi vao", "xe toi ra", "luot gui", "vao luc may gio", "ra luc may gio"]),
        (ChatIntent.MyQuota, ["han muc", "con may xe", "toi da", "bao nhieu xe", "so xe cua ho", "xe cua ho"]),
        (ChatIntent.MyTicketExpiry, ["het han", "bao gio het", "han ve", "gia han", "ve cua toi", "ve thang cua toi"]),
        (ChatIntent.RegisterTicket, ["dang ky", "lam ve", "mua ve", "thu tuc", "dang ki", "de co ve", "muon co ve", "xin ve", "cap ve", "can giay to"]),
        (ChatIntent.CounterLocation, ["quay o khu", "quay quan ly o", "quay khu nao", "quay o tang"]),
        (ChatIntent.Availability, ["cho trong", "con cho", "het cho", "con trong", "khu nao", "con slot", "bai day", "day chua", "day xe", "bao nhieu cho", "cho do xe", "cho dau xe"]),
        (ChatIntent.Pricing, ["gia gui", "gia ve", "gia xe", "gia ca", "gia thang", "gia ngay", "gia bao", "gia the", "gia sao", "gia nhu", "hoi gia", "xem gia", "bao nhieu tien", "phi gui", "phi", "bang gia", "tien gui", "tinh tien", "chi phi", "mac khong", "ton bao", "mat bao nhieu"]),
        (ChatIntent.CounterLocation, ["quay o dau", "quay nam o dau", "quay cho nao", "dia chi quay", "dia chi ban quan ly", "vi tri quay", "tim quay", "di den quay"]),
        (ChatIntent.CounterVisit, ["toi qua", "toi den", "den quay", "qua quay", "ghe quay", "gap quan ly", "den luc nao", "luc nao den", "luc nao qua", "gio nao den", "may gio den", "den ban dem", "den ban khuya"]),
        (ChatIntent.Contact, ["gio hoat dong", "gio lam viec", "lam viec", "bao gio mo", "mo cua", "dong cua", "so dien thoai", "sdt", "hotline", "lien he", "ban quan ly", "quay", "nguoi that", "xe bi khoa", "bi khoa", "khoa xe"]),
        (ChatIntent.Careers, ["tuyen dung", "tuyen nhan", "dang tuyen", "viec lam", "ung tuyen", "careers", "nop cv", "vi tri"]),
        (ChatIntent.Identity, ["ban la ai", "ban la bot", "ban la robot", "ban la gi", "ban la nguoi that", "ban la may", "ban ten gi", "ai dang tra loi", "tro ly"]),
        (ChatIntent.Thanks, ["cam on", "thanks", "thank you", "cam on nhieu"]),
        (ChatIntent.Goodbye, ["tam biet", "bye", "hen gap lai", "chao nhe"]),
        (ChatIntent.Greeting, ["xin chao", "chao", "hello", "hi", "alo"]),
    ];

    public static ChatIntent Detect(string message)
    {
        var text = Normalize(message);
        if (text.Length == 0)
        {
            return ChatIntent.Unknown;
        }

        text = ExpandSlang(text);
        if (AckWords.Contains(text))
        {
            return ChatIntent.Acknowledge;
        }

        if (text is "gia" or "phi")
        {
            return ChatIntent.Pricing;
        }

        var padded = " " + text + " ";
        foreach (var (intent, keywords) in Rules)
        {
            // Từ khoá ngắn (vd "gia", "hi") phải khớp nguyên từ để không nhầm trong từ khác
            if (keywords.Any(k => k.Length <= 3 ? padded.Contains(" " + k + " ", StringComparison.Ordinal) : padded.Contains(k, StringComparison.Ordinal)))
            {
                return intent;
            }
        }

        // "bao nhiêu" chỉ là hỏi giá khi câu có nói tới xe/vé/gửi/thời gian (tránh "bạn bao nhiêu tuổi", "lương bao nhiêu")
        if (padded.Contains(" bao nhieu ", StringComparison.Ordinal)
            && PriceContext.Any(c => padded.Contains(" " + c, StringComparison.Ordinal)))
        {
            return ChatIntent.Pricing;
        }

        // Không khớp chính xác: cho phép gõ sai một ký tự ở các cụm từ khoá dài (vd "dang ki ve thag")
        var words = text.Split(' ');
        foreach (var (intent, keywords) in Rules)
        {
            if (keywords.Any(k => k.Length >= 11 && FuzzyContains(words, k)))
            {
                return intent;
            }
        }

        return ChatIntent.Unknown;
    }

    private static readonly HashSet<string> AckWords = new(StringComparer.Ordinal)
        { "ok", "oke", "okie", "vang", "da", "uh", "um", "dung roi", "duoc roi", "hieu roi", "ok roi", "da vang", "vang a", "da a" };

    private static readonly string[] PriceContext = ["xe", "ve", "gui", "ngay", "thang", "gio", "tieng", "phut", "the", "dem"];

    private static readonly Dictionary<string, string> Slang = new(StringComparer.Ordinal)
    {
        ["dc"] = "duoc", ["dk"] = "dang ky", ["dky"] = "dang ky", ["dki"] = "dang ky", ["k"] = "khong", ["ko"] = "khong", ["kh"] = "khong",
        ["hok"] = "khong", ["hong"] = "khong", ["hem"] = "khong", ["khg"] = "khong", ["kg"] = "khong", ["khum"] = "khong",
        ["tui"] = "toi", ["tao"] = "toi", ["onl"] = "online", ["onlien"] = "online", ["sdt"] = "so dien thoai",
        ["dt"] = "dien thoai", ["qly"] = "quan ly", ["bql"] = "ban quan ly", ["tk"] = "tai khoan", ["bsx"] = "bien so xe",
        ["bn"] = "bao nhieu", ["ntn"] = "nhu the nao", ["j"] = "gi",
        ["ck"] = "chuyen khoan", ["gx"] = "gui xe", ["vt"] = "ve thang", ["lh"] = "lien he", ["nv"] = "nhan vien",
        ["tg"] = "thoi gian", ["tgian"] = "thoi gian", ["hd"] = "huong dan", ["cmnd"] = "cccd",
    };

    /// <summary>Đổi cách viết tắt thường gặp ("đc", "k", "tui", "bql") thành từ đầy đủ đã bỏ dấu.</summary>
    private static string ExpandSlang(string text)
        => string.Join(' ', text.Split(' ').Select(w => Slang.TryGetValue(w, out var full) ? full : w));

    /// <summary>Cụm từ khoá có xuất hiện trong câu với tối đa một lỗi gõ (sai, thiếu, thừa một ký tự)?</summary>
    private static bool FuzzyContains(string[] words, string keyword)
    {
        var n = keyword.Count(c => c == ' ') + 1;
        for (var i = 0; i + n <= words.Length; i++)
        {
            if (WithinOneEdit(string.Join(' ', words.Skip(i).Take(n)), keyword))
            {
                return true;
            }
        }

        return false;
    }

    private static bool WithinOneEdit(string a, string b)
    {
        if (Math.Abs(a.Length - b.Length) > 1)
        {
            return false;
        }

        int i = 0, j = 0, edits = 0;
        while (i < a.Length && j < b.Length)
        {
            if (a[i] == b[j])
            {
                i++;
                j++;
                continue;
            }

            if (++edits > 1)
            {
                return false;
            }

            if (a.Length > b.Length)
            {
                i++;
            }
            else if (a.Length < b.Length)
            {
                j++;
            }
            else
            {
                i++;
                j++;
            }
        }

        return edits + (a.Length - i) + (b.Length - j) <= 1;
    }

    /// <summary>Chữ thường, bỏ dấu tiếng Việt, chỉ giữ chữ-số-khoảng trắng.</summary>
    public static string Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return string.Empty;
        }

        var decomposed = input.Trim().ToLowerInvariant().Replace('đ', 'd').Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            sb.Append(char.IsLetterOrDigit(c) ? c : ' ');
        }

        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}
