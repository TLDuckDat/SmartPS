using SmartPS.Services.Audit;

namespace SmartPS.Tests.Unit;

public class AuditDisplayTextTests
{
    private static string[] Lines(string text) => text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Action_blank_gives_empty(string? action)
    {
        Assert.Equal(string.Empty, AuditDisplayText.Action(action));
    }

    [Fact]
    public void Action_known_code_is_translated_and_unknown_code_is_kept()
    {
        Assert.Equal("Mở ca trực", AuditDisplayText.Action("SHIFT_OPEN"));
        Assert.Equal("SOMETHING_NEW", AuditDisplayText.Action("SOMETHING_NEW"));
    }

    [Fact]
    public void Outcome_is_translated_and_blank_or_unknown_is_handled()
    {
        Assert.Equal("Thành công", AuditDisplayText.Outcome(AuditOutcome.Success));
        Assert.Equal("Bị từ chối", AuditDisplayText.Outcome(AuditOutcome.Denied));
        Assert.Equal("Thất bại", AuditDisplayText.Outcome("Failed"));
        Assert.Equal(string.Empty, AuditDisplayText.Outcome(null));
        Assert.Equal(string.Empty, AuditDisplayText.Outcome(" "));
        Assert.Equal("Weird", AuditDisplayText.Outcome("Weird"));
    }

    [Fact]
    public void Entity_combines_translated_type_and_id()
    {
        Assert.Equal("Ca trực 12", AuditDisplayText.Entity("Shift", "12"));
        Assert.Equal("Ca trực", AuditDisplayText.Entity("Shift", null));
        Assert.Equal("Ca trực", AuditDisplayText.Entity("Shift", " "));
        Assert.Equal("Unknown 5", AuditDisplayText.Entity("Unknown", "5"));
    }

    [Fact]
    public void Entity_without_type_shows_id_or_nothing()
    {
        Assert.Equal("77", AuditDisplayText.Entity(null, "77"));
        Assert.Equal(string.Empty, AuditDisplayText.Entity("", null));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Details_blank_shows_no_details_message(string? json)
    {
        Assert.Equal("Không có thông tin thêm", AuditDisplayText.Details(json, false));
        Assert.Equal("Không có thông tin thêm", AuditDisplayText.Details(json, true));
    }

    [Fact]
    public void Details_shows_localized_label_and_money_format()
    {
        var text = AuditDisplayText.Details("""{"beginningCash":150000,"actualCash":140000.5}""", false);
        var lines = Lines(text);
        Assert.Contains("Tiền mặt đầu ca: 150.000 đ", lines);
        Assert.Contains(lines, l => l.StartsWith("Tiền mặt thực tế: 140.0") && l.EndsWith(" đ"));
    }

    [Fact]
    public void Details_number_in_non_money_field_is_shown_raw()
    {
        var text = AuditDisplayText.Details("""{"count":1500}""", false);
        Assert.Equal("count: 1500", text);
    }

    [Fact]
    public void Details_hides_technical_fields_for_end_users()
    {
        var text = AuditDisplayText.Details("""{"reason":"x","normalizedPlate":"51F12345","error":"boom","entityId":"9","requiredPermissions":["A"]}""", false);
        Assert.Equal("Lý do: x", text);
    }

    [Fact]
    public void Details_only_technical_fields_gives_no_details_message()
    {
        Assert.Equal("Không có thông tin thêm", AuditDisplayText.Details("""{"error":"boom","source":"app"}""", false));
        Assert.Equal("Không có thông tin thêm", AuditDisplayText.Details("{}", false));
    }

    [Fact]
    public void Details_developer_mode_keeps_all_fields_as_indented_json()
    {
        var text = AuditDisplayText.Details("""{"error":"boom","reason":"Nợ phí"}""", true);
        Assert.Contains("\"error\": \"boom\"", text);
        Assert.Contains("\"reason\": \"Nợ phí\"", text);
        Assert.Contains(Environment.NewLine, text);
    }

    [Fact]
    public void Details_booleans_and_nulls_are_localized()
    {
        var text = AuditDisplayText.Details("""{"a":true,"b":false,"c":null}""", false);
        Assert.Equal(new[] { "a: Có", "b: Không", "c: Không có" }, Lines(text));
    }

    [Fact]
    public void Details_utc_timestamps_are_shown_in_vietnam_time()
    {
        var text = AuditDisplayText.Details("""{"closedAt":"2026-11-10T03:15:20Z"}""", false);
        Assert.Equal("closedAt: 10/11/2026 10:15:20", text);
    }

    [Fact]
    public void Details_plain_dates_without_time_marker_are_not_converted()
    {
        Assert.Equal("day: 2026-11-10", AuditDisplayText.Details("""{"day":"2026-11-10"}""", false));
    }

    [Fact]
    public void Details_known_string_values_are_translated()
    {
        Assert.Equal("Hình thức thanh toán: Tiền mặt", AuditDisplayText.Details("""{"paymentMethod":"Cash"}""", false));
    }

    [Fact]
    public void Details_primitive_arrays_are_joined_and_empty_array_shows_none()
    {
        Assert.Equal("tags: Tiền mặt, Thẻ", AuditDisplayText.Details("""{"tags":["Cash","Card"]}""", false));
        Assert.Equal("tags: Không có", AuditDisplayText.Details("""{"tags":[]}""", false));
    }

    [Fact]
    public void Details_nested_objects_are_indented_under_their_label()
    {
        var lines = Lines(AuditDisplayText.Details("""{"before":{"amount":5000},"after":{"amount":7000}}""", false));
        Assert.Equal(new[] { "before:", "    Số tiền: 5.000 đ", "after:", "    Số tiền: 7.000 đ" }, lines);
    }

    [Fact]
    public void Details_arrays_of_objects_are_numbered()
    {
        var text = AuditDisplayText.Details("""{"items":[{"reason":"a"},{"reason":"b"}]}""", false);
        Assert.Contains("1.", text);
        Assert.Contains("2.", text);
        Assert.Contains("Lý do: a", text);
        Assert.Contains("Lý do: b", text);
    }

    [Fact]
    public void Details_invalid_json_is_hidden_for_users_but_raw_in_developer_mode()
    {
        Assert.Equal("Không có thông tin thêm", AuditDisplayText.Details("{not json", false));
        Assert.Equal("{not json", AuditDisplayText.Details("{not json", true));
    }

    [Fact]
    public void Details_scalar_root_does_not_throw()
    {
        Assert.Equal("Không có thông tin thêm", AuditDisplayText.Details("42", false));
        Assert.Equal("42", AuditDisplayText.Details("42", true));
    }
}
