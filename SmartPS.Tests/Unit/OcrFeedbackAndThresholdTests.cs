using System.IO;
using System.Text.Json;
using SmartPS.Services.OcrLisencePlate;
using SmartPS.ViewModels.GateControl;
using Xunit;

namespace SmartPS.Tests.Unit;

public sealed class OcrFeedbackAndThresholdTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), "smartps-ocr-feedback-test-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void LowConfidenceThreshold_is_80_percent()
    {
        Assert.Equal(0.80, GateControlViewModel.LowConfidenceThreshold);
    }

    [Fact]
    public async Task RecordCorrectionAsync_saves_sample_and_image_when_plate_edited()
    {
        var sourceImage = Path.Combine(_tempRoot, "source.jpg");
        Directory.CreateDirectory(_tempRoot);
        await File.WriteAllBytesAsync(sourceImage, [0xFF, 0xD8, 0xFF, 0xD9]);

        var feedbackDir = Path.Combine(_tempRoot, "feedback");
        var service = new OcrFeedbackService(feedbackDir);

        await service.RecordCorrectionAsync("IN", sourceImage, "30K-998.8B", 0.72, "30K-998.88");

        var logPath = Path.Combine(feedbackDir, "corrections.jsonl");
        Assert.True(File.Exists(logPath));

        var lines = await File.ReadAllLinesAsync(logPath);
        Assert.Single(lines);

        var entry = JsonSerializer.Deserialize<OcrFeedbackService.OcrCorrectionSample>(lines[0]);
        Assert.NotNull(entry);
        Assert.Equal("IN", entry!.Lane);
        Assert.Equal("30K-998.8B", entry.OcrPlate);
        Assert.Equal("30K-998.88", entry.CorrectedPlate);
        Assert.Equal(0.72, entry.Confidence);
        Assert.True(entry.WasEdited);
        Assert.False(string.IsNullOrWhiteSpace(entry.ImageFileName));
        Assert.True(File.Exists(Path.Combine(feedbackDir, "images", entry.ImageFileName!)));
    }

    [Fact]
    public async Task RecordCorrectionAsync_skips_high_confidence_unedited_plate()
    {
        var feedbackDir = Path.Combine(_tempRoot, "feedback-skip");
        var service = new OcrFeedbackService(feedbackDir);

        await service.RecordCorrectionAsync("IN", null, "30K-998.88", 0.94, "30K99888");

        Assert.False(File.Exists(Path.Combine(feedbackDir, "corrections.jsonl")));
    }

    [Fact]
    public async Task RecordCorrectionAsync_saves_low_confidence_even_when_confirmed_as_is()
    {
        var feedbackDir = Path.Combine(_tempRoot, "feedback-lowconf");
        var service = new OcrFeedbackService(feedbackDir);

        await service.RecordCorrectionAsync("OUT", null, "30K-998.88", 0.65, "30K-998.88");

        var logPath = Path.Combine(feedbackDir, "corrections.jsonl");
        Assert.True(File.Exists(logPath));
        var entry = JsonSerializer.Deserialize<OcrFeedbackService.OcrCorrectionSample>((await File.ReadAllLinesAsync(logPath))[0]);
        Assert.NotNull(entry);
        Assert.False(entry!.WasEdited);
        Assert.Equal(0.65, entry.Confidence);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }
        catch
        {
            // Bỏ qua lỗi dọn thư mục tạm
        }
    }
}
