using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using QRCoder;
using SmartPS.Data;
using SmartPS.Models.Parking;

namespace SmartPS.Services.GateControl;

/// <summary>
/// Trang mã lấy xe để chạy thử và demo trên máy cá nhân. Bình thường cơ sở dữ liệu chỉ giữ dấu băm của mã; khi bật,
/// mã vừa cấp được ghi thêm ra <see cref="Folder"/> để thử làn ra mà không cần máy quét. Mặc định tắt, không bật ở bãi xe thật.
/// </summary>
public static class DemoCodes
{
    private sealed record Entry(int Id, string Code, string? Qr, string? Photo);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Thư mục chứa trang, đọc từ cấu hình DemoCodes:Folder. Trống là tắt.</summary>
    public static string? Folder { get; set; }

    private static string LogPath(string folder) => Path.Combine(folder, "ma_lay_xe.jsonl");

    public static void Save(ParkingSession session, string code)
    {
        // Mã vé tháng đổi mỗi 60 giây nên không ghi
        if (string.IsNullOrWhiteSpace(Folder) || session.IsMonthlyPass) return;
        var line = JsonSerializer.Serialize(new { id = session.SessionId, code }) + "\n";
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                File.AppendAllText(LogPath(Folder), line);
                return;
            }
            catch (IOException)
            {
                // App và web có thể cùng ghi một tệp
                Thread.Sleep(40);
            }
            catch (UnauthorizedAccessException e)
            {
                // Không để việc ghi phục vụ demo làm hỏng thao tác cấp vé
                System.Diagnostics.Trace.WriteLine($"[DemoCodes] {e.Message}");
                return;
            }
        }
    }

    /// <summary>Cập nhật dữ liệu của trang mỗi 3 giây cho tới khi bị hủy. Không làm gì khi chưa bật.</summary>
    public static async Task RunAsync(IDbContextFactory<SmartPsDbContext> factory, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(Folder)) return;
        var folder = Folder;
        var last = "";
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(3));
        try
        {
            do
            {
                try
                {
                    if (last.Length == 0) await PrepareAsync(folder, ct);
                    var content = await BuildAsync(factory, folder, ct);
                    if (content == last) continue;
                    await ReplaceAsync(Path.Combine(folder, "du_lieu.js"), Encoding.UTF8.GetBytes(content), ct);
                    last = content;
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    // Cơ sở dữ liệu chưa sẵn sàng hoặc tệp đang bận: thử lại ở nhịp sau
                    System.Diagnostics.Trace.WriteLine($"[DemoCodes] {e.Message}");
                }
            } while (await timer.WaitForNextTickAsync(ct));
        }
        catch (OperationCanceledException)
        {
            // Ứng dụng đang tắt
        }
    }

    private static async Task PrepareAsync(string folder, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.Combine(folder, "qr"));
        await using var page = typeof(DemoCodes).Assembly.GetManifestResourceStream("SmartPS.DemoCodes.html")!;
        using var buffer = new MemoryStream();
        await page.CopyToAsync(buffer, ct);
        await ReplaceAsync(Path.Combine(folder, "Ma_lay_xe.html"), buffer.ToArray(), ct);
    }

    private static async Task ReplaceAsync(string path, byte[] content, CancellationToken ct)
    {
        var temp = $"{path}.{Environment.ProcessId}.tmp";
        await File.WriteAllBytesAsync(temp, content, ct);
        File.Move(temp, path, true);
    }

    private static async Task<string> BuildAsync(IDbContextFactory<SmartPsDbContext> factory, string folder, CancellationToken ct)
    {
        var codes = new Dictionary<int, Entry>();
        if (File.Exists(LogPath(folder)))
        {
            foreach (var line in await File.ReadAllLinesAsync(LogPath(folder), ct))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                // Dòng sau của cùng một xe là mã cấp lại nên thay mã cũ
                if (JsonSerializer.Deserialize<Entry>(line, Json) is { } entry) codes[entry.Id] = entry;
            }
        }

        await using var db = await factory.CreateDbContextAsync(ct);
        var ids = codes.Keys.ToList();
        var rows = await db.ParkingSessions.AsNoTracking()
            .Where(s => s.Status == SessionStatus.Active || ids.Contains(s.SessionId))
            .OrderByDescending(s => s.CheckInTime).ThenByDescending(s => s.SessionId)
            .Select(s => new
            {
                s.SessionId, s.LicensePlate, s.VehicleTypeId, Type = s.VehicleType!.TypeName, Slot = s.Slot!.SlotCode, s.CheckInTime,
                s.CheckOutTime, s.TicketCode, s.Status, s.IsMonthlyPass, s.IsClaimToken, s.ExitTokenHash, s.CheckInImagePath,
            }).ToListAsync(ct);

        var items = rows.Select(s =>
        {
            var entry = codes.GetValueOrDefault(s.SessionId);
            var isValid = entry != null && !s.IsClaimToken &&
                s.ExitTokenHash == Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(entry.Code)));
            var state = s.Status != SessionStatus.Active ? "ra" : s.IsMonthlyPass ? "thang" : isValid ? "ok"
                : s.IsClaimToken ? "cho" : "khong";
            string? qr = null;
            if (state == "ok")
            {
                qr = entry!.Qr ?? $"qr/{s.LicensePlate}_{s.TicketCode}.png";
                var file = Path.Combine(folder, qr);
                if (!File.Exists(file)) File.WriteAllBytes(file, PngByteQRCodeHelper.GetQRCode(entry.Code, QRCodeGenerator.ECCLevel.M, 8));
            }

            var photo = entry?.Photo ?? s.CheckInImagePath;
            if (photo != null)
            {
                photo = Path.GetFullPath(photo, AppContext.BaseDirectory);
                if (!File.Exists(photo)) photo = null;
            }

            return new
            {
                bien = s.LicensePlate, loai = s.VehicleTypeId, ten = s.Type, o = s.Slot, vao = Local(s.CheckInTime), ra = Local(s.CheckOutTime),
                ve = s.TicketCode, tt = state, ma = state == "ok" ? entry!.Code : null, qr,
                anh = photo, src = photo == null ? null : new Uri(photo).AbsoluteUri,
            };
        });
        return "capNhat(" + JsonSerializer.Serialize(items) + ");\n";
    }

    private static string? Local(DateTime? utc) => utc?.AddHours(7).ToString("HH:mm dd/MM/yyyy", CultureInfo.InvariantCulture);
}
