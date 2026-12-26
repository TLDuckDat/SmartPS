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
    ChangePlate,
}

/// <summary>Nhận diện ý định theo từ khoá (không dùng AI): bỏ dấu, chữ thường rồi so khớp cụm từ.</summary>
public static class ChatIntentDetector
{
    // Thứ tự quan trọng: ý cụ thể đứng trước ý chung. Mỗi mục: ý định + các cụm từ đã bỏ dấu.
    private static readonly (ChatIntent Intent, string[] Keywords)[] Rules =
    [
        (ChatIntent.ProxyVisit, ["nho nguoi khac", "nguoi khac den", "nguoi khac lam", "nguoi khac di", "nho nguoi", "den thay", "lam thay", "di thay", "thay mat", "uy quyen", "nguoi nha den", "nho ban toi", "nho ban minh", "nho ban den"]),
        (ChatIntent.LostCardInLot, ["lay xe ra", "xe con trong bai", "xe dang trong bai", "xe o trong bai", "khong lay duoc xe", "chua lay duoc xe", "xe van con", "van con trong bai", "mat the xe", "mat ve xe"]),
        (ChatIntent.ApprovalTime, ["co ket qua", "duyet chua", "bao lau duyet", "bao lau thi don", "khi nao duyet", "don duoc duyet", "duyet don", "cho duyet", "bao lau duoc duyet", "duyet trong"]),
        (ChatIntent.OtpNotReceived, ["otp", "ma xac minh", "ma xac nhan", "khong nhan duoc ma", "chua nhan duoc ma", "khong thay ma", "ma khong ve", "ma het han"]),
        (ChatIntent.LostDayCard, ["mat the ngay", "mat ve ngay", "mat the luot", "mat ve luot"]),
        (ChatIntent.LostMonthlyCard, ["mat the thang", "mat ve thang", "cap lai the thang", "lam lai the thang", "cap lai ve thang"]),
        (ChatIntent.LostCard, ["mat the", "mat ve", "thay the", "cap lai the", "lost", "なくし", "紛失"]),
        // Trước ý hỏi giá: "đổi biển số có tốn phí không" là hỏi về biển số. Chữ Nhật viết theo dạng đã bỏ dấu đục (ナンバー → ナンハー)
        (ChatIntent.ChangePlate, ["doi bien", "doi lai bien", "thay bien", "cap nhat bien", "sua bien so", "hoi bien so", "hoi ve bien so", "change plate", "change my plate", "change the plate", "change license plate", "change my license plate", "change licence plate", "ナンハー変更", "ナンハーを変更", "ナンハーの変更"]),
        (ChatIntent.MyTicketExpiry, ["toi co ve", "toi da co ve", "toi co mua ve", "co ve thang chua", "kiem tra ve", "kiem tra xem toi", "ve thang cua minh", "ve cua minh", "toi con ve", "ve toi con han", "ve toi het han", "my pass"]),
        (ChatIntent.MyYesterdaySessions, ["hom qua", "xe vao luc", "xe ra luc", "xe toi vao", "xe toi ra", "luot gui", "vao luc may gio", "ra luc may gio", "vao may gio", "ra may gio"]),
        (ChatIntent.MyQuota, ["han muc", "con may xe", "duoc may xe", "duoc may chiec", "toi da", "bao nhieu xe", "so xe cua ho", "xe cua ho"]),
        (ChatIntent.MyTicketExpiry, ["het han", "bao gio het", "han ve", "gia han", "ve cua toi", "ve thang cua toi"]),
        (ChatIntent.RegisterTicket, ["dang ky", "lam ve", "mua ve", "thu tuc", "dang ki", "de co ve", "muon co ve", "xin ve", "cap ve", "can giay to", "register", "申請方法", "登録方法"]),
        (ChatIntent.CounterLocation, ["quay o khu", "quay quan ly o", "quay khu nao", "quay o tang"]),
        (ChatIntent.Availability, ["cho trong", "con cho", "het cho", "con trong", "khu nao", "con slot", "bai day", "day chua", "day xe", "bao nhieu cho", "cho do xe", "cho dau xe", "free slot", "available", "空き"]),
        (ChatIntent.Pricing, ["gia gui", "gia ve", "gia xe", "gia ca", "gia thang", "gia ngay", "gia bao", "gia the", "gia sao", "gia nhu", "hoi gia", "xem gia", "bao nhieu tien", "phi gui", "phi", "bang gia", "tien gui", "tinh tien", "chi phi", "mac khong", "ton bao", "mat bao nhieu", "how much", "price", "料金", "いくら"]),
        (ChatIntent.CounterLocation, ["quay o dau", "quay nam o dau", "quay cho nao", "dia chi quay", "dia chi ban quan ly", "vi tri quay", "tim quay", "di den quay"]),
        (ChatIntent.CounterVisit, ["toi qua", "toi den", "den quay", "qua quay", "ghe quay", "gap quan ly", "den luc nao", "luc nao den", "luc nao qua", "gio nao den", "may gio den", "den ban dem", "den ban khuya"]),
        (ChatIntent.Contact, ["gio hoat dong", "gio lam viec", "lam viec", "bao gio mo", "mo cua", "dong cua", "so dien thoai", "sdt", "hotline", "lien he", "ban quan ly", "quay", "nguoi that", "xe bi khoa", "bi khoa", "khoa xe", "phone number", "opening hour", "open now", "電話番号", "営業時間"]),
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

        text = NormalizeExpanded(message);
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
            // Từ khoá ngắn (vd "gia", "hi") phải khớp nguyên từ để không nhầm trong từ khác (tiếng Nhật viết liền nên không áp dụng)
            if (keywords.Any(k => k.Length <= 3 && char.IsAscii(k[0]) ? padded.Contains(" " + k + " ", StringComparison.Ordinal) : padded.Contains(k, StringComparison.Ordinal)))
            {
                return intent;
            }
        }

        // "bao nhiêu" chỉ là hỏi giá khi câu có nói tới xe/vé/gửi/thời gian (tránh "bạn bao nhiêu tuổi", "lương bao nhiêu")
        // Viết thiếu chữ "bao" ("gửi xe 1 tháng nhiêu") cũng tính khi "nhiêu" đứng cuối câu; "bảo vệ" không phải là "vé"
        var context = padded.Replace(" bao ve ", " ", StringComparison.Ordinal);
        if ((context.Contains(" bao nhieu ", StringComparison.Ordinal) || context.EndsWith(" nhieu ", StringComparison.Ordinal))
            && PriceContext.Any(c => context.Contains(" " + c, StringComparison.Ordinal)))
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

    /// <summary>
    /// Câu nối tiếp chuyện vừa nói ("z phí nhiêu", "vậy làm sao", "còn cái kia thì sao")? Chỉ có nghĩa khi đã có hội thoại trước đó.
    /// </summary>
    public static bool IsFollowUp(string message)
    {
        var text = NormalizeExpanded(message);
        var words = text.Split(' ');
        return FollowUpStarts.Any(s => text.StartsWith(s, StringComparison.Ordinal))
            || text.EndsWith(" thi sao", StringComparison.Ordinal) || text.EndsWith(" thi the nao", StringComparison.Ordinal)
            || (words.Length is > 1 and <= 6 && !words.Any(StandaloneWords.Contains));
    }

    private static readonly string[] FollowUpStarts = ["vay ", "the gio ", "the thi ", "the co ", "the con ", "the phi ", "roi ", "nhung ", "con cai "];

    // Có nhắc rõ đối tượng thì là câu hỏi độc lập
    private static readonly HashSet<string> StandaloneWords = new(StringComparer.Ordinal)
        { "xe", "ve", "gui", "bang", "dang", "quay", "don", "bai", "parking", "register", "pass", "料金" };

    /// <summary>Từ đệm không làm đổi nội dung câu hỏi.</summary>
    private static readonly HashSet<string> FillerWords = new(
        ("toi minh ban em anh chi ad oi a ah nhe nha voi giup cho hoi xin muon can bi lo lam sao the nao nhu gi thi la roi phai nhung ma va hay "
        + "duoc khong co chua vay the ha nhi di ne bay gio gio may khi nao bao lau bao nhieu tien phi het ton mat ve xe gui bai o dau tai ra "
        + "nhan thang thay gui ve mail email xem gia ca bang hien tai chi tiet cu the moi nhat dang tren web a voi u hu cac loai cach huong dan thu tuc quy trinh online ban quan ly quay nay do cua don ma i my me the is how what do to a an card please can for").Split(' '),
        StringComparer.Ordinal);

    /// <summary>
    /// Câu gõ có chi tiết riêng ngoài từ khoá của ý định (vd "mất thẻ của khách đi taxi")? Khi đó câu mẫu dễ lạc trọng tâm.
    /// </summary>
    public static bool HasExtraDetail(string message, ChatIntent intent)
    {
        var text = " " + NormalizeExpanded(message) + " ";
        foreach (var keyword in Rules.Where(r => r.Intent == intent).SelectMany(r => r.Keywords).OrderByDescending(k => k.Length))
        {
            text = text.Replace(" " + keyword + " ", " ", StringComparison.Ordinal);
        }

        return text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(w => char.IsAscii(w[0]) && !FillerWords.Contains(w));
    }

    // "vé nằm ở đâu", "thẻ năm ngoái" không phải là loại thẻ năm
    private static readonly System.Text.RegularExpressions.Regex YearCard =
        new(@" (the|ve)( gui)?( xe)?( theo| loai| 1| mot)? nam (?!o |trong |ngoai |nay |dau )|(annual|yearly|year) (parking )?(card|pass|ticket)|年間|年パス");

    private static readonly System.Text.RegularExpressions.Regex WeekCard =
        new(@" (the|ve)( gui)?( xe)?( theo| loai| 1| mot)? tuan (?!nay |truoc |sau )|week(ly)? (parking )?(card|pass|ticket)|週間パス|週パス");

    /// <summary>Loại thẻ/vé khách nhắc tới mà bãi không có: "year", "week" hoặc null.</summary>
    public static string? UnsupportedCard(string message)
    {
        var text = " " + NormalizeExpanded(message) + " ";
        return YearCard.IsMatch(text) ? "year" : WeekCard.IsMatch(text) ? "week" : null;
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
        ["t"] = "toi", ["ng"] = "nguoi", ["ngta"] = "nguoi ta", ["h"] = "gio", ["r"] = "roi", ["hqua"] = "hom qua", ["hnay"] = "hom nay",
        ["bh"] = "bao gio", ["bnh"] = "bao nhieu", ["bnhiu"] = "bao nhieu", ["bnhieu"] = "bao nhieu", ["nhiu"] = "nhieu", ["thg"] = "thang", ["thag"] = "thang",
        ["xm"] = "xe may", ["oto"] = "o to", ["gh"] = "gia han", ["lm"] = "lam", ["mun"] = "muon",
        ["z"] = "vay", ["zay"] = "vay", ["dzay"] = "vay", ["nma"] = "nhung ma", ["nhma"] = "nhung ma", ["s"] = "sao", ["tks"] = "cam on", ["thks"] = "cam on", ["thx"] = "cam on", ["cmon"] = "cam on", ["camon"] = "cam on",
    };

    /// <summary>Đổi cách viết tắt thường gặp ("đc", "k", "tui", "bql", "5h") thành từ đầy đủ đã bỏ dấu.</summary>
    private static string ExpandWord(string word)
        => Slang.TryGetValue(word, out var full) ? full
            : word.Length > 1 && word[^1] == 'h' && word[..^1].All(char.IsAsciiDigit) ? word[..^1] + " gio"
            : word;

    /// <summary>Như <see cref="Normalize"/>, đồng thời viết đủ các chữ viết tắt: dùng khi so khớp từ khoá.</summary>
    public static string NormalizeExpanded(string? input)
        => string.Join(' ', Normalize(input).Split(' ').Select(ExpandWord));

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
