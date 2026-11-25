using System.Globalization;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using SmartPS.Web.Application.Abstractions;

namespace SmartPS.Web.Infrastructure.Documents;

/// <summary>
/// Biên nhận thanh toán vé tháng (khổ A5) bằng QuestPDF – giấy phép Community (TECH-STACK). Chỉ in dữ liệu nghiệp vụ,
/// không có CCCD hay thông tin liên hệ của khách (SEC-82).
/// </summary>
internal sealed class QuestPdfReceiptRenderer : IReceiptRenderer
{
    private static readonly Dictionary<string, Dictionary<string, string>> s_labels = new()
    {
        ["vi"] = new()
        {
            ["Title"] = "BIÊN NHẬN THANH TOÁN VÉ THÁNG", ["Number"] = "Số biên nhận", ["Request"] = "Mã đơn", ["Ticket"] = "Mã vé",
            ["Customer"] = "Khách hàng", ["Plate"] = "Biển số", ["VehicleType"] = "Loại xe", ["Type"] = "Nội dung",
            ["Duration"] = "Số tháng", ["ValidUntil"] = "Hiệu lực đến", ["Method"] = "Hình thức", ["PaidAt"] = "Thời gian thu",
            ["CollectedBy"] = "Người thu", ["Amount"] = "Số tiền", ["Footer"] = "Biên nhận điện tử – giữ lại để đối chiếu khi cần.",
        },
        ["en"] = new()
        {
            ["Title"] = "MONTHLY PASS PAYMENT RECEIPT", ["Number"] = "Receipt no.", ["Request"] = "Application", ["Ticket"] = "Pass code",
            ["Customer"] = "Customer", ["Plate"] = "Licence plate", ["VehicleType"] = "Vehicle type", ["Type"] = "Item",
            ["Duration"] = "Months", ["ValidUntil"] = "Valid until", ["Method"] = "Payment method", ["PaidAt"] = "Paid at",
            ["CollectedBy"] = "Collected by", ["Amount"] = "Amount", ["Footer"] = "Electronic receipt – keep it for your records.",
        },
        ["ja"] = new()
        {
            ["Title"] = "月極券 支払領収書", ["Number"] = "領収書番号", ["Request"] = "申込番号", ["Ticket"] = "券コード",
            ["Customer"] = "お客様", ["Plate"] = "ナンバー", ["VehicleType"] = "車種", ["Type"] = "内容",
            ["Duration"] = "月数", ["ValidUntil"] = "有効期限", ["Method"] = "支払方法", ["PaidAt"] = "支払日時",
            ["CollectedBy"] = "担当者", ["Amount"] = "金額", ["Footer"] = "電子領収書です。必要に応じて保管してください。",
        },
    };

    static QuestPdfReceiptRenderer()
    {
        QuestPDF.Settings.License = LicenseType.Community;
        QuestPDF.Settings.UseSystemFonts = true;
        QuestPDF.Settings.ThrowOnMissingFontFamilies = false;
    }

    public byte[] Render(RegistrationReceipt receipt, string language)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        var labels = s_labels.TryGetValue(language, out var found) ? found : s_labels["vi"];
        var culture = CultureInfo.GetCultureInfo("vi-VN");

        return Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A5);
            page.Margin(28);
            page.DefaultTextStyle(x => x.FontSize(10).FontFamily("Arial", "Segoe UI", "Yu Gothic"));

            page.Header().Column(col =>
            {
                col.Item().Text("SmartPS").FontSize(16).Bold().FontColor("#B84B34");
                col.Item().Text("smartps.2dtech.id.vn").FontSize(8).FontColor(Colors.Grey.Darken1);
                col.Item().PaddingTop(10).Text(labels["Title"]).FontSize(13).Bold();
            });

            page.Content().PaddingTop(12).Column(col =>
            {
                col.Spacing(4);
                void Row(string key, string? value)
                {
                    if (!string.IsNullOrEmpty(value))
                    {
                        col.Item().Row(r =>
                        {
                            r.ConstantItem(110).Text(labels[key]).FontColor(Colors.Grey.Darken2);
                            r.RelativeItem().Text(value);
                        });
                    }
                }

                Row("Number", receipt.ReceiptNumber);
                Row("Request", receipt.RequestCode);
                Row("Ticket", receipt.TicketCode);
                Row("Customer", receipt.CustomerName);
                Row("Plate", receipt.LicensePlate);
                Row("VehicleType", receipt.VehicleTypeName);
                Row("Type", receipt.Type);
                Row("Duration", receipt.DurationMonths > 0 ? receipt.DurationMonths.ToString(CultureInfo.InvariantCulture) : null);
                Row("ValidUntil", receipt.ValidUntilLocal?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture));
                Row("Method", receipt.PaymentMethod);
                Row("PaidAt", receipt.PaidAtLocal.ToString("HH:mm dd/MM/yyyy", CultureInfo.InvariantCulture));
                Row("CollectedBy", receipt.CollectedBy);

                col.Item().PaddingTop(12).BorderTop(1).BorderColor(Colors.Grey.Lighten1).PaddingTop(8).Row(r =>
                {
                    r.RelativeItem().Text(labels["Amount"]).Bold();
                    r.RelativeItem().AlignRight().Text(receipt.Amount.ToString("N0", culture) + " đ").FontSize(14).Bold();
                });
            });

            page.Footer().AlignCenter().Text(labels["Footer"]).FontSize(8).FontColor(Colors.Grey.Darken1);
        })).GeneratePdf();
    }
}
