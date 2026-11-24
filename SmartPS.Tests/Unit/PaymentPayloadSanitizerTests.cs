using System.Text.Json.Nodes;
using SmartPS.Services.Payment;

namespace SmartPS.Tests.Unit;

public class PaymentPayloadSanitizerTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Blank_payload_becomes_empty_string(string? payload)
    {
        Assert.Equal(string.Empty, PaymentPayloadSanitizer.Redact(payload));
    }

    [Fact]
    public void Secret_keys_are_masked_and_others_preserved()
    {
        var json = """{"orderCode":123,"apiKey":"abc","checksum_key":"k","Client-Id":"c","password":"p","amount":5000}""";
        var node = JsonNode.Parse(PaymentPayloadSanitizer.Redact(json))!.AsObject();
        Assert.Equal("***", (string)node["apiKey"]!);
        Assert.Equal("***", (string)node["checksum_key"]!);
        Assert.Equal("***", (string)node["Client-Id"]!);
        Assert.Equal("***", (string)node["password"]!);
        Assert.Equal(123, (int)node["orderCode"]!);
        Assert.Equal(5000, (int)node["amount"]!);
    }

    [Fact]
    public void Nested_objects_and_arrays_are_redacted()
    {
        var json = """{"data":{"Authorization":"Bearer x","items":[{"secret":"s","name":"n"}]}}""";
        var redacted = PaymentPayloadSanitizer.Redact(json);
        Assert.DoesNotContain("Bearer x", redacted);
        Assert.DoesNotContain("\"s\"", redacted);
        Assert.Contains("\"name\":\"n\"", redacted);
    }

    [Fact]
    public void Key_match_is_case_insensitive()
    {
        var redacted = PaymentPayloadSanitizer.Redact("""{"X-API-KEY":"top","SECRET":"t2"}""");
        Assert.DoesNotContain("top", redacted);
        Assert.DoesNotContain("t2", redacted);
    }

    [Fact]
    public void Non_json_text_falls_back_to_masking_secret_words()
    {
        var redacted = PaymentPayloadSanitizer.Redact("apiKey=abc123&amount=5000");
        Assert.StartsWith("apiKey=***", redacted);
        Assert.Contains("amount=5000", redacted);
    }

    [Fact]
    public void Plain_text_without_secrets_is_unchanged()
    {
        Assert.Equal("hello world", PaymentPayloadSanitizer.Redact("hello world"));
    }

    [Fact]
    public void Json_null_literal_does_not_throw()
    {
        Assert.Equal("null", PaymentPayloadSanitizer.Redact("null"));
    }
}
