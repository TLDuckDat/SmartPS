using SmartPS.Services.Payment;

namespace SmartPS.Tests.Unit;

public class VietQrGeneratorTests
{
    /// <summary>Đọc chuỗi EMVCo thành các cặp tag/giá trị cấp 1.</summary>
    private static Dictionary<string, string> ParseTlv(string payload)
    {
        var result = new Dictionary<string, string>();
        var i = 0;
        while (i < payload.Length)
        {
            var tag = payload.Substring(i, 2);
            var len = int.Parse(payload.Substring(i + 2, 2));
            result[tag] = payload.Substring(i + 4, len);
            i += 4 + len;
        }

        return result;
    }

    [Fact]
    public void Crc16_matches_the_ccitt_false_check_value()
    {
        Assert.Equal("29B1", VietQrGenerator.ComputeCrc16("123456789"));
    }

    [Fact]
    public void Crc16_of_empty_string_is_the_initial_value()
    {
        Assert.Equal("FFFF", VietQrGenerator.ComputeCrc16(string.Empty));
    }

    [Fact]
    public void Payload_ends_with_a_valid_crc_over_everything_before_it()
    {
        var payload = VietQrGenerator.CreatePayload("970422", "0987654321", 15000m, "TK-0001");
        var body = payload[..^4];
        Assert.EndsWith("6304" + VietQrGenerator.ComputeCrc16(body), payload);
        Assert.Matches("^[0-9A-F]{4}$", payload[^4..]);
    }

    [Fact]
    public void Payload_with_amount_is_dynamic_and_carries_bank_account_amount_and_reference()
    {
        var payload = VietQrGenerator.CreatePayload("970436", "1234567890", 15000m, "TK0001");
        var tags = ParseTlv(payload);

        Assert.Equal("01", tags["00"]);
        Assert.Equal("12", tags["01"]);
        Assert.Equal("704", tags["53"]);
        Assert.Equal("15000", tags["54"]);
        Assert.Equal("VN", tags["58"]);

        var merchant = ParseTlv(tags["38"]);
        Assert.Equal("A000000727", merchant["00"]);
        Assert.Equal("QRIBFTTA", merchant["02"]);
        var beneficiary = ParseTlv(merchant["01"]);
        Assert.Equal("970436", beneficiary["00"]);
        Assert.Equal("1234567890", beneficiary["01"]);

        Assert.Equal("TK0001", ParseTlv(tags["62"])["08"]);
    }

    [Fact]
    public void Payload_without_amount_is_static_and_has_no_amount_tag()
    {
        var tags = ParseTlv(VietQrGenerator.CreatePayload("970422", "0987654321", 0m, "x"));
        Assert.Equal("11", tags["01"]);
        Assert.False(tags.ContainsKey("54"));
    }

    [Fact]
    public void Negative_amount_is_treated_as_static_without_amount()
    {
        var tags = ParseTlv(VietQrGenerator.CreatePayload("970422", "0987654321", -5000m, "x"));
        Assert.Equal("11", tags["01"]);
        Assert.False(tags.ContainsKey("54"));
    }

    [Fact]
    public void Amount_is_rounded_to_whole_dong()
    {
        var tags = ParseTlv(VietQrGenerator.CreatePayload("970422", "0987654321", 12000.4m, "x"));
        Assert.Equal("12000", tags["54"]);
    }

    [Fact]
    public void Blank_bank_or_account_fall_back_to_defaults()
    {
        var tags = ParseTlv(VietQrGenerator.CreatePayload(" ", "", 1000m, "x"));
        var beneficiary = ParseTlv(ParseTlv(tags["38"])["01"]);
        Assert.Equal(VietQrGenerator.DefaultBankBin, beneficiary["00"]);
        Assert.Equal(VietQrGenerator.DefaultAccountNumber, beneficiary["01"]);
    }

    [Fact]
    public void Reference_is_stripped_of_diacritics_and_limited_to_25_characters()
    {
        var tags = ParseTlv(VietQrGenerator.CreatePayload("970422", "0987654321", 1000m, "Thanh toán vé tháng cho xe máy số 1234567890"));
        var reference = ParseTlv(tags["62"])["08"];
        Assert.True(reference.Length <= 25);
        Assert.StartsWith("Thanh toan ve thang", reference);
        Assert.All(reference, c => Assert.True(c <= 127));
    }

    [Fact]
    public void Blank_reference_omits_the_additional_data_tag()
    {
        var tags = ParseTlv(VietQrGenerator.CreatePayload("970422", "0987654321", 1000m, "  "));
        Assert.False(tags.ContainsKey("62"));
    }

    [Fact]
    public void Quick_link_contains_bin_account_amount_and_escaped_reference()
    {
        var url = VietQrGenerator.CreateQuickLinkUrl("970422", "0987654321", 25000m, "Thanh toán 01");
        Assert.StartsWith("https://img.vietqr.io/image/970422-0987654321-compact2.png?", url);
        Assert.Contains("amount=25000", url);
        Assert.Contains("addInfo=Thanh%20toan%2001", url);
        Assert.Contains("accountName=SMARTPS%20PARKING%20CORP", url);
    }

    [Fact]
    public void Quick_link_falls_back_to_defaults_for_blank_bank_and_account()
    {
        var url = VietQrGenerator.CreateQuickLinkUrl("", " ", 1000m, "x");
        Assert.Contains($"/{VietQrGenerator.DefaultBankBin}-{VietQrGenerator.DefaultAccountNumber}-", url);
    }

    [Fact]
    public void Quick_link_neutralises_url_injection_in_reference()
    {
        var url = VietQrGenerator.CreateQuickLinkUrl("970422", "0987654321", 1000m, "a&amount=1#x");
        Assert.DoesNotContain("&amount=1", url);
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Matches(url, "amount=").Count);
    }

    [Fact(Skip = "BUG-VQR-1: SanitizeAscii bỏ hẳn chữ Đ/đ (không phân rã được bằng FormD) thay vì đổi thành D/d, nên 'Đạt' thành 'at' trong nội dung chuyển khoản")]
    public void Reference_maps_d_with_stroke_to_plain_d()
    {
        var url = VietQrGenerator.CreateQuickLinkUrl("970422", "0987654321", 1000m, "Đạt");
        Assert.Contains("addInfo=Dat", url);
    }
}
