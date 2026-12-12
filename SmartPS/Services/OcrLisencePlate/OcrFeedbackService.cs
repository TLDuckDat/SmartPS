using System.IO;
using System.Text.Json;
using SmartPS.Services.GateControl;

namespace SmartPS.Services.OcrLisencePlate;

/// <summary>
/// Lưu trữ mẫu ảnh và biển số do nhân viên kiểm tra/sửa lại khi OCR đọc sai hoặc có độ tin cậy thấp,
/// phục vụ xây dựng tập dữ liệu cải thiện mô hình ALPR sau này.
/// </summary>
public interface IOcrFeedbackService
{
    Task RecordCorrectionAsync(
        string lane,
        string? sourceImagePath,
        string? ocrPlate,
        double confidence,
        string correctedPlate,
        CancellationToken cancellationToken = default);
}

public sealed class OcrFeedbackService : IOcrFeedbackService
{
    private const int MaxStoredSamples = 500;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly string _rootDirectory;

    public OcrFeedbackService()
        : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SmartPS", "ocr-feedback"))
    {
    }

    public OcrFeedbackService(string rootDirectory)
    {
        _rootDirectory = rootDirectory ?? throw new ArgumentNullException(nameof(rootDirectory));
    }

    public string RootDirectory => _rootDirectory;

    public async Task RecordCorrectionAsync(
        string lane,
        string? sourceImagePath,
        string? ocrPlate,
        double confidence,
        string correctedPlate,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(correctedPlate))
        {
            return;
        }

        var normalizedOcr = LicensePlateNormalizer.Normalize(ocrPlate ?? string.Empty);
        var normalizedCorrected = LicensePlateNormalizer.Normalize(correctedPlate);
        var wasEdited = !string.Equals(normalizedOcr, normalizedCorrected, StringComparison.Ordinal);

        // Chỉ lưu khi nhân viên sửa biển số khác kết quả OCR hoặc độ tin cậy dưới ngưỡng 80%
        if (!wasEdited && confidence >= 0.80)
        {
            return;
        }

        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var imagesDir = Path.Combine(_rootDirectory, "images");
            Directory.CreateDirectory(imagesDir);

            string? savedImageFileName = null;
            if (!string.IsNullOrWhiteSpace(sourceImagePath) && File.Exists(sourceImagePath))
            {
                var ext = Path.GetExtension(sourceImagePath);
                if (string.IsNullOrWhiteSpace(ext))
                {
                    ext = ".jpg";
                }

                savedImageFileName = $"{DateTime.UtcNow:yyyyMMdd_HHmmss_fff}_{lane}_{Guid.NewGuid():N}{ext}";
                var destPath = Path.Combine(imagesDir, savedImageFileName);
                File.Copy(sourceImagePath, destPath, overwrite: true);
                PruneOldImages(imagesDir);
            }

            var entry = new OcrCorrectionSample(
                TimestampUtc: DateTime.UtcNow,
                Lane: lane,
                OcrPlate: ocrPlate?.Trim() ?? string.Empty,
                CorrectedPlate: correctedPlate.Trim(),
                Confidence: Math.Round(confidence, 4),
                WasEdited: wasEdited,
                ImageFileName: savedImageFileName);

            var logPath = Path.Combine(_rootDirectory, "corrections.jsonl");
            var line = JsonSerializer.Serialize(entry, JsonOptions) + Environment.NewLine;
            await File.AppendAllTextAsync(logPath, line, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Lưu mẫu là best-effort, không bao giờ làm gián đoạn thao tác đóng/mở barrier
            System.Diagnostics.Debug.WriteLine($"[OcrFeedbackService Warning]: {ex.Message}");
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private static void PruneOldImages(string imagesDir)
    {
        try
        {
            var files = new DirectoryInfo(imagesDir)
                .EnumerateFiles()
                .OrderByDescending(f => f.CreationTimeUtc)
                .Skip(MaxStoredSamples)
                .ToList();

            foreach (var file in files)
            {
                file.Delete();
            }
        }
        catch
        {
            // Bỏ qua lỗi dọn dẹp tệp cũ
        }
    }

    public sealed record OcrCorrectionSample(
        DateTime TimestampUtc,
        string Lane,
        string OcrPlate,
        string CorrectedPlate,
        double Confidence,
        bool WasEdited,
        string? ImageFileName);
}
