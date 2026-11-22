using Microsoft.Extensions.Configuration;

namespace SmartPS.Services.OcrLisencePlate;

/// <summary>
/// Chính sách vòng đời và phục hồi của LicensePlateEngine.exe.
/// Các giá trị này được đọc từ Ocr:Watchdog trong appsettings.json; mặc định vẫn an toàn
/// khi ứng dụng được khởi tạo trong test hoặc khi chưa có file cấu hình.
/// </summary>
public sealed class EngineWatchdogOptions
{
    public const string ConfigurationSectionName = "Ocr:Watchdog";

    public string EngineFileName { get; init; } = "LicensePlateEngine.exe";
    public int MaxRestarts { get; init; } = 3;
    public TimeSpan RestartWindow { get; init; } = TimeSpan.FromMinutes(5);
    public IReadOnlyList<TimeSpan> RestartDelays { get; init; } =
        new[] { TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10) };
    public TimeSpan StartupTimeout { get; init; } = TimeSpan.FromSeconds(15);
    public TimeSpan ShutdownTimeout { get; init; } = TimeSpan.FromSeconds(5);
    public TimeSpan RequestTimeout { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Dòng stdout mà engine thường trực phải phát ra sau khi nạp model xong.
    /// Không dùng Process.Start() làm tín hiệu ready.
    /// </summary>
    public string ReadySignal { get; init; } = "{\"event\":\"ready\"}";

    /// <summary>
    /// Lệnh stdin tùy chọn cho engine có giao thức shutdown. Engine CLI hiện tại không
    /// có lệnh này nên watchdog sẽ chờ rồi kill có kiểm soát khi cần.
    /// </summary>
    public string? ShutdownCommand { get; init; }

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(EngineFileName))
            throw new ArgumentException("EngineFileName must not be empty.", nameof(EngineFileName));
        if (MaxRestarts < 0)
            throw new ArgumentOutOfRangeException(nameof(MaxRestarts));
        if (RestartWindow <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(RestartWindow));
        if (StartupTimeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(StartupTimeout));
        if (ShutdownTimeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(ShutdownTimeout));
        if (RequestTimeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(RequestTimeout));
        if (string.IsNullOrWhiteSpace(ReadySignal))
            throw new ArgumentException("ReadySignal must not be empty.", nameof(ReadySignal));
        if (RestartDelays.Any(delay => delay < TimeSpan.Zero))
            throw new ArgumentOutOfRangeException(nameof(RestartDelays));
        if (RestartDelays.Count == 0)
            throw new ArgumentException("At least one restart delay is required.", nameof(RestartDelays));
    }

    public static EngineWatchdogOptions FromConfiguration(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var section = configuration.GetSection(ConfigurationSectionName);
        var configuredDelays = section.GetSection("RestartDelaySeconds")
            .GetChildren()
            .Select(child => TryParseDouble(child.Value, out var seconds)
                ? TimeSpan.FromSeconds(Math.Max(0, seconds))
                : (TimeSpan?)null)
            .Where(value => value.HasValue)
            .Select(value => value!.Value)
            .ToArray();

        var result = new EngineWatchdogOptions
        {
            EngineFileName = ReadString(section, "EngineFileName", "LicensePlateEngine.exe"),
            MaxRestarts = ReadInt(section, "MaxRestarts", 3, minimum: 0),
            RestartWindow = ReadSeconds(section, "RestartWindowSeconds", 300),
            RestartDelays = configuredDelays.Length == 0
                ? new[] { TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10) }
                : configuredDelays,
            StartupTimeout = ReadSeconds(section, "StartupTimeoutSeconds", 15),
            ShutdownTimeout = ReadSeconds(section, "ShutdownTimeoutSeconds", 5),
            RequestTimeout = ReadSeconds(section, "RequestTimeoutSeconds", 60),
            ReadySignal = ReadString(section, "ReadySignal", "{\"event\":\"ready\"}"),
            ShutdownCommand = string.IsNullOrWhiteSpace(section["ShutdownCommand"])
                ? null
                : section["ShutdownCommand"]
        };

        result.Validate();
        return result;
    }

    private static string ReadString(IConfigurationSection section, string key, string fallback)
        => string.IsNullOrWhiteSpace(section[key]) ? fallback : section[key]!;

    private static int ReadInt(IConfigurationSection section, string key, int fallback, int minimum)
        => int.TryParse(section[key], out var value) && value >= minimum ? value : fallback;

    private static TimeSpan ReadSeconds(IConfigurationSection section, string key, double fallback)
    {
        return TryParseDouble(section[key], out var value) && value > 0
            ? TimeSpan.FromSeconds(value)
            : TimeSpan.FromSeconds(fallback);
    }

    private static bool TryParseDouble(string? value, out double result)
        => double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out result);
}
