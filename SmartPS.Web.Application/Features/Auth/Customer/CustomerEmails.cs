using System.Net;
using System.Text;
using SmartPS.Web.Application.Abstractions;

namespace SmartPS.Web.Application.Features.Auth.Customer;

/// <summary>
/// Nội dung email gửi khách bằng vi/en/ja (bản văn bản thuần + HTML). Mọi chuỗi đưa vào HTML đều được mã hoá;
/// mã OTP không bao giờ đi kèm đường link đăng nhập (SEC-19).
/// </summary>
public static class CustomerEmails
{
    public const string RegisterCodeKey = "customer.register.code";
    public const string RegisterExistsKey = "customer.register.exists";
    public const string ResetCodeKey = "customer.reset.code";
    public const string PasswordChangedKey = "customer.password.changed";
    public const string ChangeEmailCodeKey = "customer.email.code";
    public const string EmailChangedKey = "customer.email.changed";

    public static readonly IReadOnlyList<string> Languages = ["vi", "en", "ja"];

    /// <summary>Ngôn ngữ hỗ trợ; giá trị lạ dùng tiếng Việt.</summary>
    public static string Normalize(string? language)
        => language is not null && Languages.Contains(language) ? language : "vi";

    public static EmailMessage RegisterCode(string to, string code, string? language) => Compose(to, RegisterCodeKey, language, code, new()
    {
        ["vi"] = ("SmartPS – Mã xác minh email", ["Mã xác minh tài khoản SmartPS của bạn là:", "Mã có hiệu lực trong 5 phút. Không chia sẻ mã này cho bất kỳ ai, kể cả nhân viên SmartPS.", "Nếu bạn không đăng ký, hãy bỏ qua email này."]),
        ["en"] = ("SmartPS – Email verification code", ["Your SmartPS verification code is:", "The code is valid for 5 minutes. Never share it with anyone, including SmartPS staff.", "If you did not register, please ignore this email."]),
        ["ja"] = ("SmartPS – メール確認コード", ["SmartPS の確認コードは次のとおりです：", "コードの有効期限は5分です。SmartPS のスタッフを含め、誰にも教えないでください。", "登録した覚えがない場合は、このメールを無視してください。"]),
    });

    public static EmailMessage AlreadyRegistered(string to, string? language) => Compose(to, RegisterExistsKey, language, null, new()
    {
        ["vi"] = ("SmartPS – Email đã được đăng ký", ["Có người vừa dùng email này để đăng ký tài khoản SmartPS, nhưng email đã có tài khoản.", "Nếu là bạn, hãy đăng nhập hoặc dùng chức năng \"Quên mật khẩu\". Nếu không phải bạn, hãy bỏ qua email này."]),
        ["en"] = ("SmartPS – Email already registered", ["Someone just tried to register a SmartPS account with this email, but it already has an account.", "If it was you, sign in or use \"Forgot password\". Otherwise, please ignore this email."]),
        ["ja"] = ("SmartPS – 登録済みのメールアドレス", ["このメールアドレスで SmartPS への登録が試みられましたが、既にアカウントがあります。", "ご本人の場合はログインするか「パスワードを忘れた場合」をご利用ください。心当たりがない場合は無視してください。"]),
    });

    public static EmailMessage ResetCode(string to, string code, string? language) => Compose(to, ResetCodeKey, language, code, new()
    {
        ["vi"] = ("SmartPS – Mã đặt lại mật khẩu", ["Mã đặt lại mật khẩu SmartPS của bạn là:", "Mã có hiệu lực trong 5 phút. Không chia sẻ mã này cho bất kỳ ai.", "Nếu bạn không yêu cầu, hãy bỏ qua email này – mật khẩu hiện tại vẫn an toàn."]),
        ["en"] = ("SmartPS – Password reset code", ["Your SmartPS password reset code is:", "The code is valid for 5 minutes. Never share it with anyone.", "If you did not ask for this, ignore this email – your current password is still safe."]),
        ["ja"] = ("SmartPS – パスワード再設定コード", ["SmartPS のパスワード再設定コードは次のとおりです：", "コードの有効期限は5分です。誰にも教えないでください。", "心当たりがない場合は無視してください。現在のパスワードは安全です。"]),
    });

    public static EmailMessage PasswordChanged(string to, string? language) => Compose(to, PasswordChangedKey, language, null, new()
    {
        ["vi"] = ("SmartPS – Mật khẩu đã được thay đổi", ["Mật khẩu tài khoản SmartPS của bạn vừa được thay đổi và mọi phiên đăng nhập khác đã bị đăng xuất.", "Nếu không phải bạn thực hiện, hãy dùng \"Quên mật khẩu\" ngay và liên hệ ban quản lý bãi xe."]),
        ["en"] = ("SmartPS – Your password was changed", ["The password of your SmartPS account was just changed and all other sessions were signed out.", "If this was not you, use \"Forgot password\" right away and contact the parking office."]),
        ["ja"] = ("SmartPS – パスワードが変更されました", ["SmartPS アカウントのパスワードが変更され、他のすべてのセッションはログアウトされました。", "心当たりがない場合は、すぐに「パスワードを忘れた場合」を利用し、駐車場の管理事務所にご連絡ください。"]),
    });

    public static EmailMessage ChangeEmailCode(string to, string code, string? language) => Compose(to, ChangeEmailCodeKey, language, code, new()
    {
        ["vi"] = ("SmartPS – Xác nhận email mới", ["Mã xác nhận đổi email đăng nhập SmartPS sang địa chỉ này là:", "Mã có hiệu lực trong 5 phút. Nếu bạn không yêu cầu, hãy bỏ qua email này."]),
        ["en"] = ("SmartPS – Confirm your new email", ["The code to change your SmartPS sign-in email to this address is:", "The code is valid for 5 minutes. If you did not ask for this, ignore this email."]),
        ["ja"] = ("SmartPS – 新しいメールアドレスの確認", ["SmartPS のログイン用メールアドレスをこのアドレスに変更するための確認コード：", "コードの有効期限は5分です。心当たりがない場合は無視してください。"]),
    });

    /// <summary>Gửi tới email cũ: chỉ ghi địa chỉ mới dạng che.</summary>
    public static EmailMessage EmailChanged(string to, string maskedNewEmail, string? language) => Compose(to, EmailChangedKey, language, null, new()
    {
        ["vi"] = ("SmartPS – Email đăng nhập đã thay đổi", [$"Email đăng nhập tài khoản SmartPS của bạn vừa được đổi sang {maskedNewEmail}. Mọi phiên đăng nhập đã bị đăng xuất.", "Nếu không phải bạn thực hiện, hãy liên hệ ngay ban quản lý bãi xe."]),
        ["en"] = ("SmartPS – Your sign-in email was changed", [$"The sign-in email of your SmartPS account was just changed to {maskedNewEmail}. All sessions were signed out.", "If this was not you, contact the parking office immediately."]),
        ["ja"] = ("SmartPS – ログイン用メールアドレスが変更されました", [$"SmartPS アカウントのログイン用メールアドレスが {maskedNewEmail} に変更され、すべてのセッションがログアウトされました。", "心当たりがない場合は、すぐに駐車場の管理事務所にご連絡ください。"]),
    });

    public const string RegistrationUpdateKey = "customer.registration.update";
    public const string TicketExpiringKey = "customer.ticket.expiring";

    /// <summary>Đơn đăng ký đổi trạng thái; <paramref name="status"/> là Approved/Rejected/NeedsInfo/Completed/Expired.</summary>
    public static EmailMessage RegistrationUpdate(string to, string requestCode, string status, string? language)
    {
        var lines = new Dictionary<string, Dictionary<string, string>>
        {
            ["vi"] = new()
            {
                ["Approved"] = "đã được duyệt. Vui lòng thanh toán tại quầy quản lý bãi xe trong 24 giờ để vé có hiệu lực.",
                ["Rejected"] = "không được duyệt. Xem lý do trong cổng khách hàng.",
                ["NeedsInfo"] = "cần bổ sung thông tin. Vui lòng mở cổng khách hàng để bổ sung.",
                ["Completed"] = "đã hoàn tất – vé tháng của bạn đã có hiệu lực.",
                ["Expired"] = "đã hết hạn thanh toán. Bạn có thể gửi đơn mới khi cần.",
            },
            ["en"] = new()
            {
                ["Approved"] = "has been approved. Please pay at the parking office within 24 hours to activate the pass.",
                ["Rejected"] = "was not approved. See the reason in the customer portal.",
                ["NeedsInfo"] = "needs more information. Please open the customer portal to update it.",
                ["Completed"] = "is complete – your monthly pass is now active.",
                ["Expired"] = "expired before payment. You can submit a new application at any time.",
            },
            ["ja"] = new()
            {
                ["Approved"] = "が承認されました。24時間以内に駐車場の窓口でお支払いください。",
                ["Rejected"] = "は承認されませんでした。理由はお客様ポータルでご確認ください。",
                ["NeedsInfo"] = "について追加情報が必要です。お客様ポータルから更新してください。",
                ["Completed"] = "の手続きが完了し、月極券が有効になりました。",
                ["Expired"] = "は支払期限が切れました。必要に応じて新しく申し込んでください。",
            },
        };
        var lang = Normalize(language);
        var line = lines[lang][status];
        return Compose(to, RegistrationUpdateKey, lang, null, new()
        {
            [lang] = lang switch
            {
                "en" => ($"SmartPS – Application {requestCode}", [$"Your application {requestCode} {line}"]),
                "ja" => ($"SmartPS – 申込み {requestCode}", [$"お申込み {requestCode} {line}"]),
                _ => ($"SmartPS – Đơn {requestCode}", [$"Đơn {requestCode} của bạn {line}"]),
            },
        });
    }

    public static EmailMessage TicketExpiring(string to, string ticketCode, string endDate, string? language) => Compose(to, TicketExpiringKey, language, null, new()
    {
        ["vi"] = ($"SmartPS – Vé {ticketCode} sắp hết hạn", [$"Vé tháng {ticketCode} của bạn sẽ hết hạn ngày {endDate}.", "Bạn có thể gửi đơn gia hạn ngay trong cổng khách hàng."]),
        ["en"] = ($"SmartPS – Pass {ticketCode} expires soon", [$"Your monthly pass {ticketCode} expires on {endDate}.", "You can request a renewal in the customer portal."]),
        ["ja"] = ($"SmartPS – 月極券 {ticketCode} の期限が近づいています", [$"月極券 {ticketCode} は {endDate} に期限切れになります。", "お客様ポータルから更新を申し込めます。"]),
    });

    private static EmailMessage Compose(
        string to, string key, string? language, string? code,
        Dictionary<string, (string Subject, string[] Paragraphs)> variants)
    {
        var lang = Normalize(language);
        var (subject, paragraphs) = variants[lang];

        var text = new StringBuilder();
        var html = new StringBuilder()
            .Append("<!doctype html><html lang=\"").Append(lang).Append("\"><head><meta charset=\"utf-8\"></head>")
            .Append("<body style=\"margin:0;padding:24px;background:#fffaf7;font-family:Arial,Helvetica,sans-serif;color:#3a2a3c\">")
            .Append("<div style=\"max-width:480px;margin:0 auto;background:#ffffff;border:1px solid #eadfd9;border-radius:12px;padding:24px\">")
            .Append("<div style=\"font-size:18px;font-weight:bold;color:#b84b34;margin-bottom:16px\">SmartPS</div>");

        for (var i = 0; i < paragraphs.Length; i++)
        {
            text.Append(paragraphs[i]).Append('\n');
            html.Append("<p style=\"margin:0 0 12px;line-height:1.5\">").Append(WebUtility.HtmlEncode(paragraphs[i])).Append("</p>");
            if (i == 0 && code is not null)
            {
                text.Append('\n').Append(code).Append("\n\n");
                html.Append("<p style=\"margin:8px 0 20px;font-size:28px;font-weight:bold;letter-spacing:6px\">")
                    .Append(WebUtility.HtmlEncode(code)).Append("</p>");
            }
        }

        html.Append("<p style=\"margin:20px 0 0;font-size:12px;color:#7a6a70\">SmartPS by 2DTech · smartps.2dtech.id.vn</p>")
            .Append("</div></body></html>");
        return new EmailMessage(to, subject, text.ToString(), key, html.ToString());
    }
}
