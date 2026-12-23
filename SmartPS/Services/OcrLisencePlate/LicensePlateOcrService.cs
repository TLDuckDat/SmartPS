using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SmartPS.Models.Ocr;
using SmartPS.Services.Localization;

namespace SmartPS.Services.OcrLisencePlate;

/// <summary>
/// Giữ một tiến trình LicensePlateEngine.exe chạy nền suốt phiên làm việc (<c>LicensePlateEngine.exe --input</c>).
/// Engine nạp mô hình ONNX một lần, in <c>{"event":"ready"}</c>, sau đó mỗi ảnh là một dòng JSON gửi qua stdin
/// và một dòng JSON trả về qua stdout. Engine tự thoát khi stdin đóng, kể cả lúc ứng dụng bị tắt đột ngột.
/// </summary>
public class LicensePlateOcrService : IOcrLicensePlateService
{
    private const string EngineFileName = "LicensePlateEngine.exe";
    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan ShutdownTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan ResultRetention = TimeSpan.FromDays(1);

    // Engine xử lý tuần tự: khởi động, gửi ảnh và đọc phản hồi đều nằm trong khóa này
    private readonly SemaphoreSlim _runLock = new(1, 1);
    private readonly string _resultsRoot;

    private Process? _process;
    private long _requestCounter;
    private bool _isDisposed = false;

    public bool IsRunning => IsAlive(_process);
    public string? EngineExecutablePath { get; private set; }

    public LicensePlateOcrService()
    {
        EngineExecutablePath = ResolveEnginePath();
        _resultsRoot = Path.Combine(Path.GetTempPath(), "SmartPS", "ocr");
    }

    public static string? ResolveEnginePath()
    {
        var candidates = new List<string>();

        // 1. Theo AppContext.BaseDirectory
        var baseDir = AppContext.BaseDirectory;
        candidates.Add(Path.Combine(baseDir, "Services", "OcrLisencePlate", EngineFileName));

        // 2. Tìm ngược lên các thư mục cha từ BaseDirectory (phục vụ lúc chạy Debug/Release trong bin)
        var dirInfo = new DirectoryInfo(baseDir);
        for (int i = 0; i < 5 && dirInfo != null; i++)
        {
            candidates.Add(Path.Combine(dirInfo.FullName, "Services", "OcrLisencePlate", EngineFileName));
            dirInfo = dirInfo.Parent;
        }

        // 3. Theo CurrentDirectory
        var curDir = Directory.GetCurrentDirectory();
        candidates.Add(Path.Combine(curDir, "Services", "OcrLisencePlate", EngineFileName));

        foreach (var path in candidates)
        {
            if (File.Exists(path))
            {
                return Path.GetFullPath(path);
            }
        }

        return null;
    }

    /// <summary>Khởi động engine nếu chưa chạy và chờ nạp xong mô hình; gọi lại nhiều lần vẫn an toàn.</summary>
    public async Task<bool> EnsureEngineStartedAsync(CancellationToken cancellationToken = default)
    {
        await _runLock.WaitAsync(cancellationToken);
        try
        {
            return await StartEngineLockedAsync(cancellationToken);
        }
        finally
        {
            _runLock.Release();
        }
    }

    private async Task<bool> StartEngineLockedAsync(CancellationToken cancellationToken)
    {
        if (_isDisposed) return false;
        if (IsAlive(_process)) return true;

        DiscardProcess();

        if (string.IsNullOrEmpty(EngineExecutablePath) || !File.Exists(EngineExecutablePath))
        {
            EngineExecutablePath = ResolveEnginePath();
        }

        if (string.IsNullOrEmpty(EngineExecutablePath) || !File.Exists(EngineExecutablePath))
        {
            Debug.WriteLine($"[LicensePlateOcrService Error]: Không tìm thấy {EngineFileName}");
            return false;
        }

        PruneOldResults();

        var startInfo = new ProcessStartInfo
        {
            FileName = EngineExecutablePath,
            WorkingDirectory = Path.GetDirectoryName(EngineExecutablePath) ?? string.Empty,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add("--input");
        startInfo.Environment["PYTHONUTF8"] = "1";

        var process = new Process { StartInfo = startInfo };
        process.ErrorDataReceived += (_, e) =>
        {
            if (!string.IsNullOrEmpty(e.Data)) Debug.WriteLine($"[LicensePlateEngine STDERR]: {e.Data}");
        };

        try
        {
            if (!process.Start())
            {
                process.Dispose();
                return false;
            }

            _process = process;
            process.BeginErrorReadLine();
            await ReadMessageAsync(
                process,
                message => string.Equals(ReadString(message, "event"), "ready", StringComparison.OrdinalIgnoreCase),
                StartTimeout,
                cancellationToken);
            return true;
        }
        catch (OperationCanceledException)
        {
            DiscardProcess();
            throw;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[LicensePlateOcrService Exception during startup]: {ex.Message}");
            DiscardProcess();
            return false;
        }
    }

    public async Task<OcrPlateResponse> RecognizePlateAsync(string imagePath, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(imagePath))
        {
            return CreateErrorResponse("EMPTY_PATH", AppText.Get("Msg_Ocr_EmptyPath"));
        }

        var fullPath = Path.GetFullPath(imagePath);
        if (!File.Exists(fullPath))
        {
            return CreateErrorResponse("FILE_NOT_FOUND", AppText.Get("Msg_Ocr_FileNotFound", fullPath));
        }

        await _runLock.WaitAsync(cancellationToken);
        try
        {
            if (!await StartEngineLockedAsync(cancellationToken))
            {
                return CreateErrorResponse("ENGINE_NOT_READY", AppText.Get("Msg_Ocr_EngineNotReady", EngineFileName));
            }

            // Engine không đọc được đường dẫn có dấu: gửi bản sao tạm có tên không dấu
            var tempCopy = Ascii.IsValid(fullPath) ? null : CopyToAsciiPath(fullPath);
            try
            {
                return await SendImageAsync(_process!, tempCopy ?? fullPath, cancellationToken);
            }
            finally
            {
                if (tempCopy != null) DeleteQuietly(tempCopy);
            }
        }
        finally
        {
            _runLock.Release();
        }
    }

    private async Task<OcrPlateResponse> SendImageAsync(Process process, string imagePath, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        var requestId = (++_requestCounter).ToString();
        try
        {
            var request = JsonSerializer.Serialize(new { id = requestId, action = "process", type = "image", path = imagePath });
            await process.StandardInput.WriteLineAsync(request.AsMemory(), cancellationToken);
            await process.StandardInput.FlushAsync(cancellationToken);

            var reply = await ReadMessageAsync(
                process,
                message => ReadString(message, "request_id") == requestId,
                RequestTimeout,
                cancellationToken);
            stopwatch.Stop();
            return ParseEngineReply(reply, imagePath, stopwatch.Elapsed.TotalMilliseconds);
        }
        catch (OperationCanceledException)
        {
            // Phản hồi dở dang còn nằm trong ống dẫn: bỏ tiến trình này, ảnh sau sẽ mở tiến trình mới
            DiscardProcess();
            throw;
        }
        catch (TimeoutException)
        {
            DiscardProcess();
            return CreateErrorResponse("TIMEOUT", AppText.Get("Msg_Ocr_Timeout", RequestTimeout.TotalSeconds));
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[LicensePlateOcrService Exception]: {ex.Message}");
            DiscardProcess();
            return CreateErrorResponse("REQUEST_EXCEPTION", AppText.Get("Msg_Ocr_RequestError", ex.Message));
        }
    }

    /// <summary>Đọc stdout tới khi gặp thông điệp cần tìm; bỏ qua dòng không phải JSON.</summary>
    private static async Task<JsonObject> ReadMessageAsync(
        Process process, Func<JsonObject, bool> isMatch, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var elapsed = Stopwatch.StartNew();
        while (true)
        {
            var remaining = timeout - elapsed.Elapsed;
            if (remaining <= TimeSpan.Zero) throw new TimeoutException();

            var line = await process.StandardOutput.ReadLineAsync(CancellationToken.None).AsTask()
                .WaitAsync(remaining, cancellationToken);
            if (line == null) throw new IOException("Engine đã đóng luồng kết quả.");

            JsonObject? message = null;
            try
            {
                message = JsonNode.Parse(line) as JsonObject;
            }
            catch (JsonException)
            {
                Debug.WriteLine($"[LicensePlateEngine STDOUT]: {line}");
            }

            if (message != null && isMatch(message)) return message;
        }
    }

    private static string? ReadString(JsonObject message, string name)
        => message[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private OcrPlateResponse ParseEngineReply(JsonObject reply, string imagePath, double elapsedMs)
    {
        if (!string.Equals(ReadString(reply, "status"), "success", StringComparison.OrdinalIgnoreCase))
        {
            var reason = reply["error"]?["message"]?.ToString() ?? string.Empty;
            Debug.WriteLine($"[LicensePlateEngine Error]: {reason}");
            return CreateErrorResponse("ENGINE_FAILED", AppText.Get("Msg_Ocr_EngineFailed", reason));
        }

        var annotatedPath = ReadString(reply, "output_image");
        var jsonPath = ReadString(reply, "output_json");
        var detailJson = ReadDetailJson(jsonPath);
        if (!string.IsNullOrEmpty(jsonPath) && File.Exists(jsonPath))
        {
            (jsonPath, annotatedPath) = MoveResultFolder(jsonPath, annotatedPath);
        }

        var response = ParseEngineResult(reply, annotatedPath, elapsedMs);
        if (detailJson != null)
        {
            ApplyVehicleTypes(response.Plates, detailJson);

            var primary = response.Plates.FirstOrDefault();
            if (primary is { PlateBox: not null } && string.IsNullOrEmpty(primary.CropPath))
            {
                primary.CropPath = SavePlateCrop(imagePath, primary.PlateBox, Path.GetDirectoryName(jsonPath)!);
            }
        }

        return response;
    }

    private static string? ReadDetailJson(string? jsonPath)
    {
        try
        {
            return !string.IsNullOrEmpty(jsonPath) && File.Exists(jsonPath) ? File.ReadAllText(jsonPath) : null;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[LicensePlateOcrService Detail Warning]: {ex.Message}");
            return null;
        }
    }

    /// <summary>Phản hồi qua stdout không kèm loại xe, nên lấy từ tệp JSON chi tiết và ghép theo biển số.</summary>
    internal static void ApplyVehicleTypes(IEnumerable<OcrPlateItem> plates, string detailJson)
    {
        try
        {
            if (JsonNode.Parse(detailJson)?["vehicles"] is not JsonArray vehicles) return;

            foreach (var plate in plates)
            {
                foreach (var item in vehicles.OfType<JsonObject>())
                {
                    if (item["plate"] is not JsonObject detail || item["vehicle"] is not JsonObject vehicle) continue;
                    if (ReadString(detail, "status") != "ok") continue;
                    if (ReadString(detail, "formatted") != plate.PlateText && ReadString(detail, "text") != plate.PlateText) continue;

                    var confidence = vehicle["confidence"] is JsonValue value && value.TryGetValue<double>(out var score) ? score : 0;
                    if (plate.VehicleType != null && confidence <= plate.VehicleConfidence) continue;

                    plate.VehicleType = ReadString(vehicle, "class_name");
                    plate.VehicleConfidence = confidence;
                    plate.PlateBox = ReadBox(detail["best_bbox_xyxy"]);
                }
            }
        }
        catch (JsonException ex)
        {
            Debug.WriteLine($"[LicensePlateOcrService Detail Warning]: {ex.Message}");
        }
    }

    /// <summary>
    /// Chuyển phản hồi của engine (<c>{"status":"success","plates":[{"plate_text":"30K55555","ocr_confidence":0.82}]}</c>)
    /// sang <see cref="OcrPlateResponse"/>; biển số tin cậy nhất đứng đầu.
    /// </summary>
    internal static OcrPlateResponse ParseEngineResult(JsonObject reply, string? annotatedPath, double elapsedMs)
    {
        var plates = (reply["plates"].Deserialize<List<OcrPlateItem>>() ?? [])
            .Where(p => !string.IsNullOrWhiteSpace(p.PlateText))
            .ToList();

        if (plates.Count == 0)
        {
            var response = CreateErrorResponse("NO_PLATE", AppText.Get("Str_GateUi_NoPlateDetected"));
            response.OutputImage = annotatedPath;
            response.Processing = new OcrProcessingInfo { TotalMs = elapsedMs };
            return response;
        }

        plates.Sort((a, b) => b.OcrConfidence.CompareTo(a.OcrConfidence));
        return new OcrPlateResponse
        {
            Status = "success",
            InputType = "image",
            OutputImage = annotatedPath,
            Processing = new OcrProcessingInfo { TotalMs = elapsedMs },
            Count = plates.Count,
            Plates = plates
        };
    }

    /// <summary>Chuyển thư mục kết quả ra khỏi thư mục engine để không làm bẩn mã nguồn/thư mục cài đặt.</summary>
    private (string JsonPath, string? AnnotatedPath) MoveResultFolder(string jsonPath, string? annotatedPath)
    {
        try
        {
            var sourceDir = Path.GetDirectoryName(jsonPath);
            if (string.IsNullOrEmpty(sourceDir))
            {
                return (jsonPath, annotatedPath);
            }

            Directory.CreateDirectory(_resultsRoot);
            var targetDir = Path.Combine(_resultsRoot, $"{Path.GetFileName(sourceDir)}_{Guid.NewGuid():N}");
            Directory.Move(sourceDir, targetDir);

            var movedJson = Path.Combine(targetDir, Path.GetFileName(jsonPath));
            var movedAnnotated = annotatedPath == null ? null : Path.Combine(targetDir, Path.GetFileName(annotatedPath));
            return (movedJson, movedAnnotated);
        }
        catch (Exception ex)
        {
            // Khác ổ đĩa hoặc bị khóa: vẫn dùng kết quả tại chỗ
            Debug.WriteLine($"[LicensePlateOcrService Move Result Warning]: {ex.Message}");
            return (jsonPath, annotatedPath);
        }
    }

    private void PruneOldResults()
    {
        try
        {
            if (!Directory.Exists(_resultsRoot)) return;

            var cutoff = DateTime.UtcNow - ResultRetention;
            foreach (var dir in Directory.EnumerateDirectories(_resultsRoot))
            {
                if (Directory.GetCreationTimeUtc(dir) < cutoff)
                {
                    Directory.Delete(dir, recursive: true);
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[LicensePlateOcrService Prune Warning]: {ex.Message}");
        }
    }

    private string? CopyToAsciiPath(string imagePath)
    {
        try
        {
            Directory.CreateDirectory(_resultsRoot);
            var copy = Path.Combine(_resultsRoot, $"input_{Guid.NewGuid():N}{Path.GetExtension(imagePath)}");
            File.Copy(imagePath, copy);
            return copy;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[LicensePlateOcrService Copy Warning]: {ex.Message}");
            return null;
        }
    }

    private static void DeleteQuietly(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[LicensePlateOcrService Delete Warning]: {ex.Message}");
        }
    }

    private static int[]? ReadBox(JsonNode? node)
    {
        if (node is not JsonArray { Count: 4 } values) return null;

        var box = new int[4];
        for (var i = 0; i < 4; i++)
        {
            if (values[i] is not JsonValue value || !value.TryGetValue<double>(out var number)) return null;
            box[i] = (int)Math.Round(number);
        }

        return box;
    }

    /// <summary>Cắt vùng biển số từ ảnh gốc theo khung engine trả về; trả về null nếu không cắt được.</summary>
    private static string? SavePlateCrop(string imagePath, int[] box, string outputFolder)
    {
        try
        {
            BitmapSource image;
            using (var input = File.OpenRead(imagePath))
            {
                var frame = BitmapFrame.Create(input, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                image = ApplyExifRotation(frame);
            }

            // Chừa lề nhỏ để không cắt sát mép ký tự
            var padX = Math.Max(2, (box[2] - box[0]) / 20);
            var padY = Math.Max(2, (box[3] - box[1]) / 20);
            var left = Math.Clamp(box[0] - padX, 0, image.PixelWidth);
            var top = Math.Clamp(box[1] - padY, 0, image.PixelHeight);
            var right = Math.Clamp(box[2] + padX, 0, image.PixelWidth);
            var bottom = Math.Clamp(box[3] + padY, 0, image.PixelHeight);
            if (right <= left || bottom <= top) return null;

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(new CroppedBitmap(image, new Int32Rect(left, top, right - left, bottom - top))));

            var cropPath = Path.Combine(outputFolder, "plate_crop.png");
            using var output = File.Create(cropPath);
            encoder.Save(output);
            return cropPath;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[LicensePlateOcrService Crop Warning]: {ex.Message}");
            return null;
        }
    }

    /// <summary>Engine tự xoay ảnh theo EXIF trước khi tính khung, còn WPF thì không; xoay theo cho khớp tọa độ.</summary>
    private static BitmapSource ApplyExifRotation(BitmapFrame frame)
    {
        ushort orientation = 1;
        try
        {
            if (frame.Metadata is BitmapMetadata metadata
                && metadata.GetQuery("System.Photo.Orientation") is ushort value)
            {
                orientation = value;
            }
        }
        catch (Exception ex) when (ex is NotSupportedException or ArgumentException or InvalidOperationException)
        {
            // Định dạng không có EXIF
        }

        var angle = orientation switch { 3 => 180, 6 => 90, 8 => 270, _ => 0 };
        return angle == 0 ? frame : new TransformedBitmap(frame, new RotateTransform(angle));
    }

    private static bool IsAlive(Process? process)
    {
        try
        {
            return process is { HasExited: false };
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private void DiscardProcess()
    {
        var process = _process;
        _process = null;
        if (process == null) return;
        KillQuietly(process);
        process.Dispose();
    }

    private static void KillQuietly(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[LicensePlateOcrService Kill Warning]: {ex.Message}");
        }
    }

    private static OcrPlateResponse CreateErrorResponse(string code, string message)
    {
        return new OcrPlateResponse
        {
            Status = "error",
            Error = new OcrErrorInfo { Code = code, Message = message }
        };
    }

    public Task StopEngineAsync()
    {
        var process = _process;
        _process = null;
        if (process == null) return Task.CompletedTask;

        try
        {
            // Đóng stdin để engine tự thoát và dọn thư mục giải nén tạm; quá hạn mới buộc dừng.
            // Chờ đồng bộ vì OnExit của WPF không đợi tác vụ bất đồng bộ.
            process.StandardInput.Close();
            process.WaitForExit(ShutdownTimeout);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[LicensePlateOcrService Stop Warning]: {ex.Message}");
        }

        KillQuietly(process);
        return Task.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        if (_isDisposed) return;
        _isDisposed = true;

        await StopEngineAsync();
        GC.SuppressFinalize(this);
    }
}
