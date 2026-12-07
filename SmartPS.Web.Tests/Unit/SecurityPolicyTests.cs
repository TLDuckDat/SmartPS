using Microsoft.Extensions.Configuration;
using OtpNet;
using SmartPS.Services.Security;
using SmartPS.Web.Application.Common.Security;
using SmartPS.Web.Infrastructure.Security;
using SmartPS.Web.Tests.Support;

namespace SmartPS.Web.Tests.Unit;

public sealed class PasswordPolicyTests
{
    [Theory]
    [InlineData("ab12!", PasswordPolicy.TooShort)]
    [InlineData("   ab12!   ", PasswordPolicy.TooShort)]
    [InlineData("aaaaaaaaaaaaaaa", PasswordPolicy.RepeatedCharacter)]
    [InlineData("nguyenvana-2026-xyz", PasswordPolicy.ContainsUsername)]
    public void Rejects_weak_passwords(string password, string expected)
        => PasswordPolicy.Check(password, PasswordPolicy.StaffMinLength, "nguyenvana").ShouldBe(expected);

    [Fact]
    public void Accepts_a_six_character_password()
    {
        PasswordPolicy.Check("x9k#2p", PasswordPolicy.StaffMinLength, "admin").ShouldBeNull();
        PasswordPolicy.Check("  X9K#2P  ", PasswordPolicy.CustomerMinLength, "khach").ShouldBeNull();
    }

    [Fact]
    public void Rejects_passwords_longer_than_bcrypt_can_hash()
    {
        // 25 ký tự có dấu = 75 byte UTF-8 > 72 byte của BCrypt
        var password = new string('ệ', 25);

        PasswordPolicy.Check(password, PasswordPolicy.StaffMinLength, null).ShouldBe(PasswordPolicy.TooLong);
    }

    [Fact]
    public void Accepts_a_long_passphrase_without_special_rules()
        => PasswordPolicy.Check("mua thu ha noi rat dep", PasswordPolicy.StaffMinLength, "admin").ShouldBeNull();
}

public sealed class CredentialNormalizerTests
{
    [Fact]
    public void Normalizes_usernames_and_emails_to_lowercase_without_spaces()
    {
        CredentialNormalizer.NormalizeUsername("  Admin . Demo \t").ShouldBe("admin.demo");
        CredentialNormalizer.NormalizeEmail("  CuDan.Demo @SmartPS.VN ").ShouldBe("cudan.demo@smartps.vn");
    }

    [Fact]
    public void Normalizes_passwords_to_lowercase_and_collapses_extra_whitespace()
    {
        CredentialNormalizer.NormalizePassword("  Mat   Khau\t 123  ").ShouldBe("mat khau 123");
        CredentialNormalizer.NormalizePassword("  SmartPs@2026  ").ShouldBe("smartps@2026");
    }

    [Fact]
    public void Verifies_normalized_hash_and_falls_back_to_legacy_mixed_case_hash()
    {
        var normalizedHash = BCrypt.Net.BCrypt.HashPassword(CredentialNormalizer.NormalizePassword("Abc@987"), 4);
        CredentialNormalizer.VerifyPassword("  ABC@987  ", normalizedHash, out var needsRehash1).ShouldBeTrue();
        needsRehash1.ShouldBeFalse();

        var legacyHash = BCrypt.Net.BCrypt.HashPassword("LegacyMix@99", 4);
        CredentialNormalizer.VerifyPassword("  LegacyMix@99  ", legacyHash, out var needsRehash2).ShouldBeTrue();
        needsRehash2.ShouldBeTrue();
    }
}

public sealed class LockoutPolicyTests
{
    [Theory]
    [InlineData(0, 15)]
    [InlineData(1, 30)]
    [InlineData(2, 60)]
    [InlineData(9, 60)]
    public void Lockout_grows_but_never_becomes_permanent(byte level, int minutes)
        => LockoutPolicy.Duration(level).ShouldBe(TimeSpan.FromMinutes(minutes));
}

public sealed class RecoveryCodesTests
{
    [Fact]
    public void Generates_ten_distinct_readable_codes()
    {
        var codes = RecoveryCodes.Generate();

        codes.Count.ShouldBe(10);
        codes.Distinct().Count().ShouldBe(10);
        codes.ShouldAllBe(c => c.Length == 9 && c[4] == '-');
    }

    [Fact]
    public void A_code_can_be_consumed_once_regardless_of_case_and_dash()
    {
        var codes = RecoveryCodes.Generate();
        var stored = RecoveryCodes.HashAll(codes);

        var remaining = RecoveryCodes.TryConsume(stored, codes[3].Replace("-", "").ToLowerInvariant());

        remaining.ShouldNotBeNull();
        RecoveryCodes.TryConsume(remaining, codes[3]).ShouldBeNull();
        RecoveryCodes.TryConsume(remaining, codes[4]).ShouldNotBeNull();
    }

    [Fact]
    public void Stored_value_does_not_contain_the_codes()
    {
        var codes = RecoveryCodes.Generate();

        var stored = RecoveryCodes.HashAll(codes);

        codes.ShouldAllBe(c => !stored.Contains(c.Replace("-", ""), StringComparison.OrdinalIgnoreCase));
    }
}

public sealed class TotpAuthenticatorTests
{
    private static readonly DateTimeOffset s_now = new(2026, 11, 21, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Accepts_the_current_code_once()
    {
        var authenticator = new TotpAuthenticator(new FixedTimeProvider(s_now));
        var secret = authenticator.GenerateSecret();
        var code = new Totp(Base32Encoding.ToBytes(secret)).ComputeTotp(s_now.UtcDateTime);

        authenticator.TryVerify(secret, code, lastUsedTimeStep: 0, out var step).ShouldBeTrue();
        authenticator.TryVerify(secret, code, lastUsedTimeStep: step, out _).ShouldBeFalse();
    }

    [Fact]
    public void Rejects_codes_outside_the_window()
    {
        var clock = new FixedTimeProvider(s_now);
        var authenticator = new TotpAuthenticator(clock);
        var secret = authenticator.GenerateSecret();
        var code = new Totp(Base32Encoding.ToBytes(secret)).ComputeTotp(s_now.UtcDateTime);

        clock.Advance(TimeSpan.FromMinutes(5));

        authenticator.TryVerify(secret, code, 0, out _).ShouldBeFalse();
    }

    [Fact]
    public void Provisioning_uri_has_issuer_and_escaped_account()
    {
        var uri = new TotpAuthenticator(TimeProvider.System).BuildProvisioningUri("ABC", "SmartPS:nguyen van a");

        uri.ShouldStartWith("otpauth://totp/SmartPS%3Anguyen%20van%20a?");
        uri.ShouldContain("issuer=SmartPS");
    }
}

public sealed class PwnedPasswordCheckerTests
{
    [Fact]
    public void Finds_the_suffix_with_a_positive_count_only()
    {
        const string body = "0018A45C4D1DEF81644B54AB7F969B88D65:3\r\n00D4F6E8FA6EECAD2A3AA415EEC418D38EC:0\r\n";

        PwnedPasswordChecker.ContainsSuffix(body, "0018A45C4D1DEF81644B54AB7F969B88D65").ShouldBeTrue();
        PwnedPasswordChecker.ContainsSuffix(body, "00D4F6E8FA6EECAD2A3AA415EEC418D38EC").ShouldBeFalse();
        PwnedPasswordChecker.ContainsSuffix(body, "FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF").ShouldBeFalse();
    }

    [Fact]
    public void The_default_admin_password_is_always_treated_as_breached()
        => CommonPasswords.Contains("admin@123").ShouldBeTrue();
}

/// <summary>Production không được khởi động với cấu hình yếu (captcha tắt, thiếu khoá OTP, email ghi file).</summary>
public sealed class ProductionConfigurationTests
{
    private static IConfiguration Config(Dictionary<string, string?> values)
        => new ConfigurationBuilder().AddInMemoryCollection(values).Build();

    private static Dictionary<string, string?> Secure() => new()
    {
        ["Captcha:Enabled"] = "true",
        ["Captcha:SecretKey"] = "secret",
        ["Otp:HmacKey"] = Convert.ToBase64String(new byte[32]),
        ["Email:Mode"] = "Smtp",
    };

    [Fact]
    public void A_complete_configuration_starts()
        => Should.NotThrow(() => SmartPS.Web.Infrastructure.WebInfrastructureServiceCollectionExtensions.EnsureProductionSecurity(Config(Secure())));

    [Theory]
    [InlineData("Captcha:Enabled", "false", "Captcha")]
    [InlineData("Captcha:SecretKey", "", "Captcha")]
    [InlineData("Otp:HmacKey", null, "Otp:HmacKey")]
    [InlineData("Email:Mode", "File", "Email:Mode")]
    [InlineData("Security:MalwareScanner", "None", "MalwareScanner")]
    public void A_weak_setting_stops_startup(string key, string? value, string mentioned)
    {
        var values = Secure();
        values[key] = value;

        var error = Should.Throw<InvalidOperationException>(
            () => SmartPS.Web.Infrastructure.WebInfrastructureServiceCollectionExtensions.EnsureProductionSecurity(Config(values)));

        error.Message.ShouldContain(mentioned);
    }
}
