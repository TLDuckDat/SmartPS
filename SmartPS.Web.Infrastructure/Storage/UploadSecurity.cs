using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using SkiaSharp;
using SmartPS.Web.Application.Abstractions;

namespace SmartPS.Web.Infrastructure.Storage;

/// <summary>Kiểm magic bytes, re-encode ảnh bằng SkiaSharp (mất EXIF), chặn PDF có nội dung chủ động (SEC-43).</summary>
internal sealed partial class UploadSanitizer : IUploadSanitizer
{
    /// <summary>Ảnh lớn hơn (vd 8000x8000) bị thu nhỏ – đủ đọc giấy tờ, tránh "decompression bomb".</summary>
    public const int MaxImageSide = 3000;

    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF];
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly byte[] Pdf = "%PDF-"u8.ToArray();

    public SanitizedUpload? Sanitize(byte[] content)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (content.AsSpan().StartsWith(Pdf))
        {
            return IsPassivePdf(content) ? new SanitizedUpload("application/pdf", ".pdf", content) : null;
        }

        var isJpeg = content.AsSpan().StartsWith(Jpeg);
        return isJpeg || content.AsSpan().StartsWith(Png) ? ReencodeImage(content, isJpeg) : null;
    }

    private static SanitizedUpload? ReencodeImage(byte[] content, bool jpeg)
    {
        using var codec = SKCodec.Create(new SKMemoryStream(content));
        if (codec is null || codec.Info.Width <= 0 || codec.Info.Height <= 0
            || (long)codec.Info.Width * codec.Info.Height > 100_000_000)
        {
            return null;
        }

        using var decoded = SKBitmap.Decode(codec);
        if (decoded is null)
        {
            return null;
        }

        var scale = Math.Min(1d, (double)MaxImageSide / Math.Max(decoded.Width, decoded.Height));
        using var resized = scale < 1
            ? decoded.Resize(new SKImageInfo((int)(decoded.Width * scale), (int)(decoded.Height * scale)), new SKSamplingOptions(SKFilterMode.Linear))
            : null;
        using var image = SKImage.FromBitmap(resized ?? decoded);
        using var data = image.Encode(jpeg ? SKEncodedImageFormat.Jpeg : SKEncodedImageFormat.Png, 85);
        return data is null
            ? null
            : new SanitizedUpload(jpeg ? "image/jpeg" : "image/png", jpeg ? ".jpg" : ".png", data.ToArray());
    }

    /// <summary>Từ chối PDF chứa JavaScript, hành động mở chương trình, file nhúng hoặc form tự gửi.</summary>
    private static bool IsPassivePdf(byte[] content)
        => !ActivePdfContent().IsMatch(Encoding.Latin1.GetString(content));

    [GeneratedRegex(@"/(JavaScript|JS|Launch|EmbeddedFile|OpenAction|AA|SubmitForm|RichMedia)\b")]
    private static partial Regex ActivePdfContent();
}

/// <summary>
/// Quét bằng Microsoft Defender (SEC-45): ghi file tạm rồi gọi <c>MpCmdRun.exe -Scan -ScanType 3 -File ... -DisableRemediation</c>
/// (mã thoát 0 = sạch, 2 = có mối đe doạ). Không chạy được Defender thì coi là KHÔNG an toàn (an toàn hơn là nhận file).
/// </summary>
internal sealed partial class DefenderMalwareScanner(IConfiguration configuration, ILogger<DefenderMalwareScanner> logger) : IMalwareScanner
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    public async Task<bool> IsCleanAsync(byte[] content, string extension, CancellationToken cancellationToken)
    {
        var exe = configuration["Security:DefenderPath"] ?? @"C:\Program Files\Windows Defender\MpCmdRun.exe";
        if (!File.Exists(exe))
        {
            LogDefenderMissing(logger, exe);
            return false;
        }

        var path = Path.Combine(Path.GetTempPath(), "smartps-scan-" + Guid.NewGuid().ToString("N") + extension);
        await File.WriteAllBytesAsync(path, content, cancellationToken);
        try
        {
            using var process = Process.Start(new ProcessStartInfo(exe)
            {
                ArgumentList = { "-Scan", "-ScanType", "3", "-File", path, "-DisableRemediation" },
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
            }) ?? throw new InvalidOperationException("Defender did not start.");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(Timeout);
            await process.StandardOutput.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token);
            if (process.ExitCode != 0)
            {
                LogThreat(logger, process.ExitCode.ToString(CultureInfo.InvariantCulture));
            }

            return process.ExitCode == 0;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or OperationCanceledException
                                       && !cancellationToken.IsCancellationRequested)
        {
            LogScanFailed(logger, ex);
            return false;
        }
        finally
        {
            File.Delete(path);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Microsoft Defender not found at {Path}; uploads are refused.")]
    private static partial void LogDefenderMissing(ILogger logger, string path);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Upload rejected by Microsoft Defender (exit code {ExitCode}).")]
    private static partial void LogThreat(ILogger logger, string exitCode);

    [LoggerMessage(Level = LogLevel.Error, Message = "Malware scan failed; upload refused.")]
    private static partial void LogScanFailed(ILogger logger, Exception exception);
}

/// <summary>Lưu file đính kèm ngoài web root (mặc định %ProgramData%\SmartPS\attachments) – SEC-44.</summary>
internal sealed class FileAttachmentStore(IConfiguration configuration) : IAttachmentStore
{
    private string Root => configuration["Storage:AttachmentsPath"] is { Length: > 0 } configured
        ? configured
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SmartPS", "attachments");

    public async Task<string> SaveAsync(byte[] content, string extension, DateTime nowUtc, CancellationToken cancellationToken)
    {
        var relative = Path.Combine(
            nowUtc.ToString("yyyy", CultureInfo.InvariantCulture),
            nowUtc.ToString("MM", CultureInfo.InvariantCulture),
            Guid.NewGuid().ToString("N") + extension);
        var full = Resolve(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        await File.WriteAllBytesAsync(full, content, cancellationToken);
        return relative.Replace('\\', '/');
    }

    public Stream OpenRead(string storedName) => File.OpenRead(Resolve(storedName));

    public void Delete(string storedName)
    {
        var full = Resolve(storedName);
        if (File.Exists(full))
        {
            File.Delete(full);
        }
    }

    /// <summary>Chặn path traversal: đường dẫn cuối cùng phải nằm trong thư mục gốc.</summary>
    private string Resolve(string relative)
    {
        var root = Path.GetFullPath(Root);
        var full = Path.GetFullPath(Path.Combine(root, relative));
        if (!full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Invalid attachment path.");
        }

        return full;
    }
}
