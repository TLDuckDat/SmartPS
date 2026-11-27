using Microsoft.EntityFrameworkCore;
using SmartPS.Constants;
using SmartPS.Data;
using SmartPS.DTOs.Parking;
using SmartPS.Models.Audit;
using SmartPS.Models.GateControl;
using SmartPS.Models.Parking;
using SmartPS.Models.Shifts;
using SmartPS.Services.Audit;
using SmartPS.Services.Authorization;
using SmartPS.Services.Pricing;
using SmartPS.Services.Storage;
using SmartPS.Services.Shifts;
using SmartPS.Services.Common;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using SmartPS.Services.Localization;

namespace SmartPS.Services.GateControl;

public class GateControlService : IGateControlService
{
    private readonly IAuthorizationGuard _guard;
    private readonly IAuditService _auditService;
    private readonly IDbContextFactory<SmartPsDbContext>? _dbContextFactory;
    private readonly IParkingFeeCalculator _feeCalculator;
    private readonly IImageStorageService _imageStorageService;
    private readonly IPlateOwnershipReader _plateOwnershipReader;

    // Đường dẫn tệp lưu trữ ngoại tuyến và nhật ký kiểm toán
    private readonly string _offlineFilePath;
    private readonly string _auditLogPath;

    // Bộ nhớ đệm InMemory Fallback dự phòng khi DB chưa kết nối
    // Đồng bộ đa luồng bằng _syncLock để tránh race-conditions giữa 2 làn xe
    private readonly object _syncLock = new();
    private readonly List<ParkingSession> _memorySessions = new();
    private readonly List<VehicleType> _memoryVehicleTypes = new();
    private readonly List<ParkingSlot> _memorySlots = new();
    private readonly List<PricingRule> _memoryPricingRules = new();
    private readonly List<MonthlyTicket> _memoryMonthlyTickets = new();
    // Phiên ngoại tuyến dùng SessionId ÂM (-1, -2, ...) để không bao giờ trùng khoá với phiên thật trong CSDL (luôn dương).
    private int _sessionSequence;
    private readonly SemaphoreSlim _offlineSyncLock = new(1, 1);
    // Số lần đồng bộ thất bại không do kết nối của từng phiên ngoại tuyến (trong bộ nhớ); đạt ngưỡng thì bỏ qua để không chặn phiên khác
    private readonly Dictionary<ParkingSession, int> _offlineSyncFailures = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<ParkingSession> _offlineSyncAbandoned = new(ReferenceEqualityComparer.Instance);
    internal const int MaxOfflineSyncAttempts = 3;

    private const int MaxVehicleNoteLength = 200;

    /// <summary>Tiền tố mã định danh của xe đạp gửi không biển số, ví dụ XD-261125-0001.</summary>
    public const string PlatelessPrefix = "XD";

    /// <summary>Mã định danh tạm của xe đạp không biển khi mất kết nối CSDL (có chữ N + đoạn ngẫu nhiên, không trùng mã có số thứ tự).</summary>
    private static string OfflinePlatelessCode(DateTime utc)
        => DocumentCodes.DailyPrefix(PlatelessPrefix, utc) + "N" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

    public GateControlService(
        IAuthorizationGuard guard,
        IAuditService auditService,
        IDbContextFactory<SmartPsDbContext>? dbContextFactory = null,
        IParkingFeeCalculator? feeCalculator = null,
        IImageStorageService? imageStorageService = null,
        IPlateOwnershipReader? plateOwnershipReader = null)
    {
        _guard = guard ?? throw new ArgumentNullException(nameof(guard));
        _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));
        _dbContextFactory = dbContextFactory;
        _feeCalculator = feeCalculator ?? new StandardParkingFeeCalculator();
        _imageStorageService = imageStorageService ?? new ImageStorageService();
        _plateOwnershipReader = plateOwnershipReader ?? new PlateOwnershipReader();

        var storageDir = Path.Combine(AppContext.BaseDirectory, "Storage");
        Directory.CreateDirectory(storageDir);
        _offlineFilePath = Path.Combine(storageDir, "offline_active_sessions.json");
        _auditLogPath = Path.Combine(storageDir, "gate_audit_log.jsonl");

        InitializeFallbackData();
        LoadOfflineSessions();
    }

    private void InitializeFallbackData()
    {
        _memoryVehicleTypes.AddRange(new[]
        {
            new VehicleType { VehicleTypeId = 1, TypeName = "Xe máy", Description = "Xe gắn máy hai bánh, xe tay ga, xe điện" },
            new VehicleType { VehicleTypeId = 2, TypeName = "Ô tô con", Description = "Xe du lịch từ 4 đến 7 chỗ ngồi" },
            new VehicleType { VehicleTypeId = 3, TypeName = "Xe đạp / Xe điện", Description = "Xe đạp truyền thống, xe đạp điện, xe máy điện mini" }
        });

        _memoryPricingRules.AddRange(new[]
        {
            new PricingRule
            {
                RuleId = 1, VehicleTypeId = 1, Block4hPrice = 5000,
                DailyPrice = 25000, OverQuotaDailyPrice = 25000, Monthly1Price = 100000, Description = "Biểu phí xe máy tiêu chuẩn"
            },
            new PricingRule
            {
                RuleId = 2, VehicleTypeId = 2, Block4hPrice = 25000,
                DailyPrice = 100000, OverQuotaDailyPrice = 100000, Monthly1Price = 1200000, Description = "Biểu phí ô tô con tiêu chuẩn"
            },
            new PricingRule
            {
                RuleId = 3, VehicleTypeId = 3, Block4hPrice = 2000,
                DailyPrice = 10000, OverQuotaDailyPrice = 10000, Monthly1Price = 50000, Description = "Biểu phí xe đạp tiêu chuẩn"
            }
        });

        for (int i = 1; i <= 5; i++)
        {
            _memorySlots.Add(new ParkingSlot
            {
                SlotId = 100 + i,
                SlotCode = $"C-{i:D2}",
                ZoneName = "Khu C - Xe đạp / Xe điện",
                VehicleTypeId = 3,
                Status = SlotStatus.Available
            });
        }

        for (int i = 1; i <= 20; i++)
        {
            _memorySlots.Add(new ParkingSlot
            {
                SlotId = i,
                SlotCode = i <= 10 ? $"A-{i:D2}" : $"B-{(i - 10):D2}",
                ZoneName = i <= 10 ? "Khu A - Xe Máy" : "Khu B - Ô Tô",
                VehicleTypeId = i <= 10 ? 1 : 2,
                Status = SlotStatus.Available
            });
        }
    }

    private static string NormalizePlate(string? plate)
    {
        if (string.IsNullOrWhiteSpace(plate)) return string.Empty;
        return Regex.Replace(plate, @"[^a-zA-Z0-9]", "").ToUpperInvariant();
    }

    private void SaveOfflineSessions()
    {
        try
        {
            var active = _memorySessions.Where(s => s.Status == SessionStatus.Active).Select(s => new OfflineSessionDto
            {
                SessionId = s.SessionId,
                TicketCode = s.TicketCode,
                LicensePlate = s.LicensePlate,
                VehicleTypeId = s.VehicleTypeId,
                VehicleTypeName = s.VehicleType?.TypeName,
                SlotId = s.SlotId,
                VehicleNote = s.VehicleNote,
                SlotCode = s.Slot?.SlotCode,
                CheckInTime = s.CheckInTime,
                CheckInImagePath = s.CheckInImagePath,
                Status = s.Status,
                IsMonthlyPass = s.IsMonthlyPass,
                CustomerId = s.CustomerId,
                CustomerName = s.Customer?.FullName,
                CustomerType = s.CustomerType,
                CreatedByUserId = s.CreatedByUserId,
                TotalFee = s.TotalFee
            }).ToList();

            var json = JsonSerializer.Serialize(active, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(_offlineFilePath, json);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[GateControlService SaveOffline Error]: {ex.Message}");
        }
    }

    private void LoadOfflineSessions()
    {
        try
        {
            if (!File.Exists(_offlineFilePath)) return;
            var json = File.ReadAllText(_offlineFilePath);
            if (string.IsNullOrWhiteSpace(json)) return;

            var list = JsonSerializer.Deserialize<List<OfflineSessionDto>>(json);
            if (list == null || !list.Any()) return;

            lock (_syncLock)
            {
                // Tiếp tục dãy ID âm sau các phiên ngoại tuyến đã lưu để không cấp trùng
                var minId = list.Min(i => i.SessionId);
                if (minId < 0)
                {
                    _sessionSequence = Math.Max(_sessionSequence, -minId);
                }

                foreach (var item in list)
                {
                    if (_memorySessions.Any(s => s.SessionId == item.SessionId || NormalizePlate(s.LicensePlate) == NormalizePlate(item.LicensePlate)))
                        continue;

                    var vType = _memoryVehicleTypes.FirstOrDefault(v => v.VehicleTypeId == item.VehicleTypeId);
                    var slot = item.SlotId.HasValue ? _memorySlots.FirstOrDefault(s => s.SlotId == item.SlotId.Value) : null;
                    if (slot != null)
                    {
                        slot.Status = SlotStatus.Occupied;
                        slot.CurrentLicensePlate = item.LicensePlate;
                    }

                    _memorySessions.Add(new ParkingSession
                    {
                        SessionId = item.SessionId,
                        TicketCode = item.TicketCode,
                        LicensePlate = item.LicensePlate,
                        VehicleNote = item.VehicleNote,
                        VehicleTypeId = item.VehicleTypeId,
                        VehicleType = vType,
                        SlotId = item.SlotId,
                        Slot = slot,
                        CheckInTime = item.CheckInTime,
                        CheckInImagePath = item.CheckInImagePath,
                        Status = item.Status,
                        IsMonthlyPass = item.IsMonthlyPass,
                        CustomerId = item.CustomerId,
                        Customer = !string.IsNullOrEmpty(item.CustomerName) ? new Customer { CustomerId = item.CustomerId ?? 0, FullName = item.CustomerName, Type = (item.CustomerType == 0 && !item.IsMonthlyPass && item.CustomerId == null) ? CustomerType.External : item.CustomerType } : null,
                        CustomerType = (item.CustomerType == 0 && !item.IsMonthlyPass && item.CustomerId == null) ? CustomerType.External : item.CustomerType,
                        CreatedByUserId = item.CreatedByUserId,
                        TotalFee = item.TotalFee
                    });
                }
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[GateControlService LoadOffline Error]: {ex.Message}");
        }
    }

    private void AppendAuditLog(string action, ParkingSession session, decimal? fee = null, string? payment = null, bool dbAuditWritten = true)
    {
        try
        {
            var auditEntry = new
            {
                Timestamp = DateTime.UtcNow,
                Action = action,
                SessionId = session.SessionId,
                TicketCode = session.TicketCode,
                LicensePlate = session.LicensePlate,
                VehicleType = session.VehicleType?.TypeName,
                SlotCode = session.Slot?.SlotCode,
                CheckInTime = session.CheckInTime,
                CheckOutTime = session.CheckOutTime,
                DurationMinutes = (session.CheckOutTime.HasValue ? session.CheckOutTime.Value - session.CheckInTime : DateTime.UtcNow - session.CheckInTime).TotalMinutes,
                TotalFee = fee ?? session.TotalFee,
                PaymentMethod = payment ?? session.PaymentMethod.ToString(),
                IsMonthlyPass = session.IsMonthlyPass,
                CustomerName = session.Customer?.FullName,
                CheckInImage = session.CheckInImagePath,
                CheckOutImage = session.CheckOutImagePath,
                DbAudit = dbAuditWritten
            };

            var line = JsonSerializer.Serialize(auditEntry);
            File.AppendAllLines(_auditLogPath, new[] { line });
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[GateControlService Audit Error]: {ex.Message}");
        }
    }

    public Task<List<VehicleType>> GetVehicleTypesAsync(CancellationToken cancellationToken = default)
        => GetVehicleTypesAsync(cancellationToken, null);

    private async Task<List<VehicleType>> GetVehicleTypesAsync(CancellationToken cancellationToken, DbProbe? probe)
    {
        if (_dbContextFactory != null && probe?.Failed != true)
        {
            try
            {
                await using var db = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
                var list = await db.VehicleTypes.AsNoTracking().ToListAsync(cancellationToken);
                if (list.Any()) return list;
            }
            catch (OperationCanceledException) { throw; }
            catch { probe?.MarkFailed(); }
        }
        lock (_syncLock)
        {
            return _memoryVehicleTypes.ToList();
        }
    }

    public Task<ParkingSlot?> SuggestAvailableSlotAsync(int vehicleTypeId, CancellationToken cancellationToken = default)
        => SuggestAvailableSlotAsync(vehicleTypeId, VehicleCategory.Visitor, cancellationToken, null);

    public Task<ParkingSlot?> SuggestAvailableSlotAsync(int vehicleTypeId, VehicleCategory category, CancellationToken cancellationToken = default)
        => SuggestAvailableSlotAsync(vehicleTypeId, category, cancellationToken, null);

    /// <summary>Gợi ý ô theo cùng quy tắc cấp ô khi check-in (theo đối tượng của khu), không khoá hay thay đổi trạng thái ô.</summary>
    private async Task<ParkingSlot?> SuggestAvailableSlotAsync(int vehicleTypeId, VehicleCategory category, CancellationToken cancellationToken, DbProbe? probe)
    {
        if (category == VehicleCategory.Blacklisted) return null;

        if (_dbContextFactory != null && probe?.Failed != true)
        {
            try
            {
                await using var db = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
                var candidates = await db.ParkingSlots
                    .AsNoTracking()
                    .Where(s => s.VehicleTypeId == vehicleTypeId
                                && s.Status == SlotStatus.Available
                                && !db.ParkingSessions.Any(p => p.SlotId == s.SlotId && p.Status == SessionStatus.Active))
                    .Select(s => new SlotCandidate(
                        s.SlotId,
                        s.SlotCode,
                        s.VehicleTypeId,
                        s.Status,
                        s.Zone == null ? ZoneAudience.Mixed : s.Zone.Audience,
                        s.ZoneId,
                        s.Zone == null ? null : s.Zone.ZoneCode,
                        false))
                    .ToListAsync(cancellationToken);

                var picked = SlotAllocationPolicy.PickSlot(candidates, category, vehicleTypeId);
                if (picked == null) return null;

                return await db.ParkingSlots
                    .AsNoTracking()
                    .Include(s => s.Zone)
                    .FirstOrDefaultAsync(s => s.SlotId == picked.SlotId, cancellationToken);
            }
            catch (OperationCanceledException) { throw; }
            catch { probe?.MarkFailed(); }
        }

        lock (_syncLock)
        {
            return _memorySlots.FirstOrDefault(s => s.VehicleTypeId == vehicleTypeId && s.Status == SlotStatus.Available);
        }
    }

    /// <summary>Phân loại xe theo biển số để hiển thị trước khi check-in/check-out; ngoại tuyến hoặc lỗi thì coi là khách vãng lai.</summary>
    public async Task<VehicleClassification> ClassifyVehicleAsync(string licensePlate, CancellationToken cancellationToken = default)
    {
        var norm = NormalizePlate(licensePlate);
        try
        {
            await _guard.DemandAnyAsync(new[] { Permissions.ParkingCheckIn, Permissions.ParkingCheckOut }, "ParkingSession", null, cancellationToken);
        }
        catch (PermissionDeniedException)
        {
            return VehicleClassification.Visitor(norm);
        }

        if (string.IsNullOrEmpty(norm) || _dbContextFactory == null) return VehicleClassification.Visitor(norm);

        try
        {
            await using var db = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
            var blacklist = await GateClassificationQueries.FindActiveBlacklistAsync(db, norm, cancellationToken);
            return await GateClassificationQueries.ClassifyAsync(db, _plateOwnershipReader, blacklist, norm, 0, DateTime.UtcNow, cancellationToken);
        }
        catch (OperationCanceledException) { throw; }
        catch
        {
            return VehicleClassification.Visitor(norm);
        }
    }

    // Hàm đọc: người dùng cần ít nhất một quyền của phân hệ bãi xe (xem bãi, cho xe vào hoặc ra). Chạy trước mọi giao dịch có khoá nhật ký.
    private static readonly string[] ParkingReadPermissions = { Permissions.ParkingView, Permissions.ParkingCheckIn, Permissions.ParkingCheckOut };
    private static readonly string[] HistoryReadPermissions = { Permissions.ReportView, Permissions.ShiftView };

    private Task DemandParkingReadAsync(CancellationToken cancellationToken)
        => _guard.DemandAnyAsync(ParkingReadPermissions, "ParkingSession", null, cancellationToken);

    private Task DemandHistoryReadAsync(CancellationToken cancellationToken)
        => _guard.DemandAnyAsync(HistoryReadPermissions, "ParkingSession", null, cancellationToken);

    public async Task<MonthlyTicket?> FindActiveMonthlyTicketAsync(string licensePlate, CancellationToken cancellationToken = default)
    {
        await DemandParkingReadAsync(cancellationToken);
        return await FindActiveMonthlyTicketAsync(licensePlate, cancellationToken, null);
    }

    private async Task<MonthlyTicket?> FindActiveMonthlyTicketAsync(string licensePlate, CancellationToken cancellationToken, DbProbe? probe)
    {
        var norm = NormalizePlate(licensePlate);
        if (string.IsNullOrEmpty(norm)) return null;

        if (_dbContextFactory != null && probe?.Failed != true)
        {
            try
            {
                await using var db = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
                var now = DateTime.UtcNow;
                var ownership = await _plateOwnershipReader.ReadAsync(db, norm, now, cancellationToken);
                var honoured = VehicleClassifier.Classify(norm, null, ownership, 0, now).Ticket;
                if (honoured != null)
                {
                    var matched = await db.MonthlyTickets
                        .AsNoTracking()
                        .Include(t => t.Customer)
                        .Include(t => t.VehicleType)
                        .FirstOrDefaultAsync(t => t.TicketId == honoured.TicketId, cancellationToken);
                    if (matched != null) return matched;
                }

                return null;
            }
            catch (OperationCanceledException) { throw; }
            catch { probe?.MarkFailed(); }
        }

        lock (_syncLock)
        {
            return _memoryMonthlyTickets.FirstOrDefault(t => NormalizePlate(t.RegisteredLicensePlate) == norm && t.IsCurrentlyValid);
        }
    }

    public async Task<Vehicle?> FindVehicleOwnerAsync(string licensePlate, CancellationToken cancellationToken = default)
    {
        await DemandParkingReadAsync(cancellationToken);
        return await FindVehicleOwnerAsync(licensePlate, cancellationToken, null);
    }

    private async Task<Vehicle?> FindVehicleOwnerAsync(string licensePlate, CancellationToken cancellationToken, DbProbe? probe)
    {
        var norm = NormalizePlate(licensePlate);
        if (string.IsNullOrEmpty(norm)) return null;

        if (_dbContextFactory != null && probe?.Failed != true)
        {
            try
            {
                await using var db = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
                var vehicles = await db.Vehicles
                    .Include(v => v.OwnerCustomer)
                        .ThenInclude(c => c!.Household)
                    .Include(v => v.VehicleType)
                    .Where(v => v.IsActive)
                    .ToListAsync(cancellationToken);

                return vehicles.FirstOrDefault(v => NormalizePlate(v.LicensePlate) == norm);
            }
            catch (OperationCanceledException) { throw; }
            catch { probe?.MarkFailed(); /* Dùng fallback */ }
        }

        return null;
    }

    public async Task<BlacklistedVehicle?> CheckBlacklistAsync(string licensePlate, CancellationToken cancellationToken = default)
    {
        await DemandParkingReadAsync(cancellationToken);
        return await CheckBlacklistAsync(licensePlate, cancellationToken, null);
    }

    private async Task<BlacklistedVehicle?> CheckBlacklistAsync(string licensePlate, CancellationToken cancellationToken, DbProbe? probe)
    {
        var norm = NormalizePlate(licensePlate);
        if (string.IsNullOrEmpty(norm)) return null;

        if (_dbContextFactory != null && probe?.Failed != true)
        {
            try
            {
                await using var db = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
                var blacklists = await db.BlacklistedVehicles
                    .Include(b => b.Customer)
                    .Where(b => b.IsActive)
                    .ToListAsync(cancellationToken);

                return blacklists.FirstOrDefault(b => NormalizePlate(b.LicensePlate) == norm);
            }
            catch (OperationCanceledException) { throw; }
            catch { probe?.MarkFailed(); /* Dùng fallback */ }
        }

        return null;
    }

    /// <summary>Remembers that a database call of the current request failed, so the request can skip further database work.</summary>
    private sealed class DbProbe
    {
        public bool Failed { get; private set; }

        public void MarkFailed() => Failed = true;
    }

    public async Task<GateCheckInResult> ProcessCheckInAsync(GateCheckInRequest request, CancellationToken cancellationToken = default)
    {
        try
        {
            if (request.CreatedByUserId.HasValue)
            {
                await _guard.DemandActorAsync(request.CreatedByUserId.Value, Permissions.ParkingCheckIn, "ParkingSession", null, cancellationToken);
            }
            else
            {
                await _guard.DemandAsync(Permissions.ParkingCheckIn, "ParkingSession", null, cancellationToken);
            }
        }
        catch (PermissionDeniedException ex)
        {
            return new GateCheckInResult { Success = false, IsPermissionDenied = true, RejectReason = CheckInRejectReason.PermissionDenied, Message = ex.Message };
        }

        var createdByUserId = request.CreatedByUserId ?? _guard.CurrentUserId;

        // Xe đạp (loại 3) được phép gửi không biển số: khi đó bắt buộc có ghi chú mô tả xe và hệ thống tự sinh mã định danh.
        var plateless = string.IsNullOrWhiteSpace(request.LicensePlate);
        var vehicleNote = string.IsNullOrWhiteSpace(request.VehicleNote) ? null : request.VehicleNote.Trim();
        if (vehicleNote is { Length: > MaxVehicleNoteLength })
        {
            vehicleNote = vehicleNote[..MaxVehicleNoteLength];
        }

        if (plateless && !VehicleTypeIds.IsBicycle(request.VehicleTypeId))
        {
            return new GateCheckInResult { Success = false, RejectReason = CheckInRejectReason.EmptyPlate, Message = AppText.Get("Msg_GateSvc_EmptyPlate") };
        }

        if (plateless && vehicleNote == null)
        {
            return new GateCheckInResult { Success = false, RejectReason = CheckInRejectReason.VehicleNoteRequired, Message = AppText.Get("Msg_GateSvc_VehicleNoteRequired") };
        }

        if (!plateless && !LicensePlateNormalizer.IsValid(request.LicensePlate))
        {
            return new GateCheckInResult
            {
                Success = false,
                RejectReason = CheckInRejectReason.PlateInvalid,
                Message = AppText.Get("Msg_GateSvc_InvalidPlate")
            };
        }

        var cleanPlate = plateless ? string.Empty : request.LicensePlate.Trim().ToUpperInvariant();
        var normPlate = NormalizePlate(cleanPlate);

        var probe = new DbProbe();
        VehicleClassification? classified = null;

        if (plateless)
        {
            // Không có biển số để tra danh sách đen, chủ xe hay vé tháng: luôn là khách vãng lai
            classified = VehicleClassification.Visitor(string.Empty);
        }
        else if (_dbContextFactory != null)
        {
            try
            {
                await using var classifyDb = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
                var nowUtc = DateTime.UtcNow;

                // 1. Danh sách cấm (bảng của nhóm quản lý khách hàng). Lỗi không phải mất kết nối thì từ chối (fail-closed).
                var blacklist = await GateClassificationQueries.FindActiveBlacklistAsync(classifyDb, normPlate, cancellationToken);
                if (blacklist != null)
                {
                    PlateOwnership? blockedOwner = null;
                    try
                    {
                        blockedOwner = await _plateOwnershipReader.ReadAsync(classifyDb, normPlate, nowUtc, cancellationToken);
                    }
                    catch (OperationCanceledException) { throw; }
                    catch { /* vẫn chặn; chỉ thiếu thông tin vé cho nhật ký */ }

                    var blocked = VehicleClassifier.Classify(normPlate, blacklist, blockedOwner, request.VehicleTypeId, nowUtc);
                    await _auditService.LogAsync(
                        GateAuditEntries.BlacklistBlocked(cleanPlate, normPlate, blocked.Ticket != null),
                        cancellationToken);
                    return BlacklistedResult(cleanPlate, blacklist);
                }

                // 2. Xe đang trong bãi (phiên Active trùng biển số đã chuẩn hoá)
                if (await GateClassificationQueries.HasActiveSessionAsync(classifyDb, normPlate, cancellationToken))
                {
                    return RejectedResult(CheckInRejectReason.AlreadyInside, VehicleCategory.Visitor, cleanPlate);
                }

                // 3. Chủ xe, hộ và vé tháng
                classified = await GateClassificationQueries.ClassifyAsync(
                    classifyDb, _plateOwnershipReader, null, normPlate, request.VehicleTypeId, nowUtc, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (DbConnectionHelper.IsConnectionException(ex))
            {
                probe.MarkFailed();
                classified = null;
            }
            catch (Exception ex) when (ex is not PermissionDeniedException and not AuditLockHeldException)
            {
                // Lỗi không phải mất kết nối: không đoán, không cho vào (tránh bỏ qua danh sách đen)
                System.Diagnostics.Debug.WriteLine($"[GateControlService Classification Error]: {ex.GetType().Name}");
                return new GateCheckInResult
                {
                    Success = false,
                    RejectReason = CheckInRejectReason.ClassificationFailed,
                    Message = AppText.Get("Msg_GateSvc_ClassificationFailed")
                };
            }
        }

        if (classified == null)
        {
            // Ngoại tuyến: chỉ kiểm tra phiên trong bộ nhớ, coi là khách vãng lai
            probe.MarkFailed();
            var memoryActive = await GetActiveSessionsAsync(cancellationToken, probe);
            if (memoryActive.Any(s => NormalizePlate(s.LicensePlate) == normPlate))
            {
                return RejectedResult(CheckInRejectReason.AlreadyInside, VehicleCategory.Visitor, cleanPlate);
            }

            classified = ClassifyFromMemory(normPlate);
        }

        // Biển thuộc xe đã đăng ký hoặc vé tháng: ép đúng loại xe của xe/vé thay vì loại bảo vệ đã chọn
        if (classified.Warning == ClassificationWarning.TicketVehicleTypeMismatch && classified.Owner != null)
        {
            classified = VehicleClassifier.Classify(normPlate, null, classified.Owner, 0, DateTime.UtcNow);
        }

        var classification = classified;
        var dbReachable = _dbContextFactory != null && !probe.Failed;

        var category = classification.Category;
        var ticket = classification.Ticket;
        var owner = classification.Owner;
        var isMonthly = classification.IsMonthlyPass;
        int? registeredTypeId = ticket?.VehicleTypeId ?? (owner?.VehicleId != null && owner.VehicleTypeId > 0 ? owner.VehicleTypeId : null);
        if (registeredTypeId is not > 0 && request.VehicleTypeId <= 0)
        {
            // Biển lạ: không đoán loại xe, bảo vệ phải chọn
            return new GateCheckInResult
            {
                Success = false,
                Category = category,
                RejectReason = CheckInRejectReason.VehicleTypeRequired,
                Message = AppText.Get("Msg_GateSvc_VehicleTypeRequired")
            };
        }

        var vehicleTypeId = registeredTypeId is > 0 ? registeredTypeId.Value : request.VehicleTypeId;
        var vehicleTypeForced = registeredTypeId is > 0 && request.VehicleTypeId > 0 && request.VehicleTypeId != vehicleTypeId;
        var activeOwner = owner is { OwnerIsActive: true, OwnerCustomerId: not null } ? owner : null;

        // Vé lượt nhận số thứ tự trong ngày (VL-yyMMdd-0001) bên trong giao dịch CSDL bên dưới.
        // Mã tạm này chỉ được giữ khi mất kết nối CSDL (chế độ ngoại tuyến).
        var issuedAtUtc = DateTime.UtcNow;
        var ticketCode = isMonthly
            ? ticket!.TicketCode
            : DocumentCodes.OfflineWalkInTicket(issuedAtUtc);

        // Lưu trữ an toàn vĩnh viễn tệp ảnh chụp khi xe vào (trước giao dịch có khoá nhật ký)
        var archivedImagePath = await _imageStorageService.ArchiveCaptureAsync(request.ImagePath, "CheckIn", plateless ? PlatelessPrefix : cleanPlate);

        var vTypes = await GetVehicleTypesAsync(cancellationToken, probe);
        var matchedVType = vTypes.FirstOrDefault(v => v.VehicleTypeId == vehicleTypeId);
        if (plateless)
        {
            // Mã tạm khi ngoại tuyến; khi có CSDL mã được cấp lại trong giao dịch
            cleanPlate = OfflinePlatelessCode(issuedAtUtc);
            normPlate = NormalizePlate(cleanPlate);
        }

        dbReachable = dbReachable && !probe.Failed;

        var session = new ParkingSession
        {
            TicketCode = ticketCode,
            LicensePlate = cleanPlate,
            VehicleNote = vehicleNote,
            VehicleTypeId = vehicleTypeId,
            VehicleType = matchedVType,
            CheckInTime = DateTime.UtcNow,
            CheckInImagePath = archivedImagePath ?? request.ImagePath,
            Status = SessionStatus.Active,
            IsMonthlyPass = isMonthly,
            CustomerId = activeOwner?.OwnerCustomerId,
            Customer = activeOwner == null ? null : new Customer
            {
                CustomerId = activeOwner.OwnerCustomerId!.Value,
                FullName = activeOwner.OwnerName ?? string.Empty,
                HouseholdId = activeOwner.HouseholdId
            },
            CustomerType = category == VehicleCategory.Resident ? CustomerType.Resident : CustomerType.External,
            CreatedByUserId = createdByUserId,
            TotalFee = 0
        };

        ParkingSlot? assignedSlot = null;
        SlotCandidate? allocatedSlot = null;
        var dbAuditWritten = false;
        BlacklistMatch? blockedBy = null;
        var rejection = CheckInRejectReason.None;
        int? requestedSlotId = request.SlotId is > 0 ? request.SlotId : null;

        if (dbReachable)
        {
            try
            {
                await using var db = await _dbContextFactory!.CreateDbContextAsync(cancellationToken);
                await using (var transaction = await _auditService.BeginAuditedTransactionAsync(db, System.Data.IsolationLevel.ReadCommitted, cancellationToken))
                {
                    // Kiểm tra lại danh sách đen trong giao dịch: biển số có thể vừa được thêm sau khi phân loại.
                    blockedBy = await GateClassificationQueries.FindActiveBlacklistAsync(db, normPlate, cancellationToken);

                    // Kiểm tra lại xe chưa ra bãi trong giao dịch: hai lượt vào song song cùng biển số chỉ một lượt thành công
                    var alreadyInside = blockedBy == null
                        && !plateless
                        && await GateClassificationQueries.HasActiveSessionAsync(db, normPlate, cancellationToken);
                    if (alreadyInside)
                    {
                        rejection = CheckInRejectReason.AlreadyInside;
                    }
                    else if (blockedBy == null)
                    {
                        // Ca trực của người thao tác: xe vào phải thuộc một ca đang mở (như xe ra)
                        var openShift = await ShiftAccounting.FindActiveShiftAsync(db, createdByUserId ?? 0, cancellationToken);
                        if (openShift == null)
                        {
                            return new GateCheckInResult
                            {
                                Success = false,
                                Category = category,
                                RejectReason = CheckInRejectReason.NoOpenShift,
                                Message = AppText.Get("Msg_GateSvc_OpenShiftForCheckIn")
                            };
                        }

                        if (plateless)
                        {
                            cleanPlate = await DocumentCodes.NextAsync(
                                db.ParkingSessions.Select(s => s.LicensePlate),
                                DocumentCodes.DailyPrefix(PlatelessPrefix, session.CheckInTime), 4, cancellationToken);
                            normPlate = NormalizePlate(cleanPlate);
                            session.LicensePlate = cleanPlate;
                        }

                        // Chốt bản giá lúc xe vào: lúc ra/tạo QR tính đúng bản này dù bảng giá đã đổi trong lúc xe gửi
                        var snapshotVersionId = (await PricingContextResolver.ResolvePolicyAsync(
                            db, vehicleTypeId, MemoryPricingRulesSnapshot(), cancellationToken)).PolicyVersionId;
                        session.PricingPolicyVersionId = snapshotVersionId;

                        var (slot, reason) = await GateSlotAllocator.AllocateAsync(
                            db, vehicleTypeId, category, requestedSlotId, cleanPlate, cancellationToken);
                        if (reason != CheckInRejectReason.None)
                        {
                            rejection = reason;
                        }
                        else
                        {
                            allocatedSlot = slot;
                            if (!isMonthly)
                            {
                                // Đang giữ khoá nhật ký: số thứ tự trong ngày không trùng giữa các máy trạm
                                session.TicketCode = await DocumentCodes.NextAsync(
                                    db.ParkingSessions.Select(s => s.TicketCode),
                                    DocumentCodes.DailyPrefix(DocumentCodes.WalkInTicket, session.CheckInTime),
                                    4, cancellationToken);
                            }

                            var dbSession = new ParkingSession
                            {
                                TicketCode = session.TicketCode,
                                LicensePlate = session.LicensePlate,
                                VehicleNote = session.VehicleNote,
                                VehicleTypeId = session.VehicleTypeId,
                                PricingPolicyVersionId = snapshotVersionId,
                                SlotId = slot?.SlotId,
                                CheckInTime = session.CheckInTime,
                                CheckInImagePath = session.CheckInImagePath,
                                Status = session.Status,
                                IsMonthlyPass = session.IsMonthlyPass,
                                CustomerId = session.CustomerId,
                                CustomerType = session.CustomerType,
                                CreatedByUserId = session.CreatedByUserId,
                                TotalFee = 0
                            };

                            db.ParkingSessions.Add(dbSession);
                            await db.SaveChangesAsync(cancellationToken);

                            // Cột CustomerType có giá trị mặc định External trong cấu hình bảng nên EF bỏ qua Resident (= 0) khi chèn.
                            // Luôn ghi lại rõ ràng, không phụ thuộc giá trị EF đọc lại; có thể bỏ khi mặc định được sửa.
                            if (session.CustomerType == CustomerType.Resident)
                            {
                                dbSession.CustomerType = CustomerType.Resident;
                                db.Entry(dbSession).Property(x => x.CustomerType).IsModified = true;
                            }

                            await _auditService.AppendAsync(db, new AuditEntry(
                                AuditActions.ParkingCheckIn,
                                AuditOutcome.Success,
                                "ParkingSession",
                                dbSession.SessionId.ToString(),
                                new
                                {
                                    LicensePlate = cleanPlate,
                                    TicketCode = session.TicketCode,
                                    VehicleTypeId = vehicleTypeId,
                                    SlotCode = slot?.SlotCode,
                                    IsMonthlyPass = isMonthly,
                                    Category = category.ToString(),
                                    CustomerId = session.CustomerId,
                                    ZoneCode = slot?.ZoneCode
                                }), cancellationToken);
                            await db.SaveChangesAsync(cancellationToken);
                            await transaction.CommitAsync(cancellationToken);

                            session.SessionId = dbSession.SessionId;
                            dbAuditWritten = true;
                        }
                    }
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (GateSlotAllocator.IsActiveSlotUniqueViolation(ex))
            {
                // Chốt chặn cuối: ô vừa bị phiên khác chiếm. Đây là từ chối nghiệp vụ, không phải mất kết nối.
                rejection = CheckInRejectReason.NoSlotAvailable;
            }
            catch (Exception ex) when (DbConnectionHelper.IsConnectionException(ex))
            {
                // Mất kết nối cơ sở dữ liệu: tiếp tục ở chế độ ngoại tuyến (bộ nhớ + JSONL)
                System.Diagnostics.Debug.WriteLine($"[GateControlService DB Error]: {ex.Message}");
                allocatedSlot = null;
                blockedBy = null;
                rejection = CheckInRejectReason.None;
            }
            catch (Exception ex)
            {
                // Lỗi khác trong giao dịch (tra cứu lại, khoá ngoại, ghi nhật ký, hết thời gian chờ khóa...): không lưu ngoại tuyến
                System.Diagnostics.Debug.WriteLine($"[GateControlService Check-in Persist Error]: {ex.GetType().Name}");
                return new GateCheckInResult
                {
                    Success = false,
                    RejectReason = CheckInRejectReason.PersistFailed,
                    Message = AppText.Get("Msg_GateSvc_PersistFailed")
                };
            }

            if (blockedBy != null)
            {
                // Ghi nhật ký sau khi giao dịch đã đóng (không giữ khoá nhật ký)
                await _auditService.LogAsync(
                    GateAuditEntries.BlacklistBlocked(cleanPlate, normPlate, ticket != null),
                    cancellationToken);
                return BlacklistedResult(cleanPlate, blockedBy);
            }

            if (rejection != CheckInRejectReason.None)
            {
                return RejectedResult(rejection, category, cleanPlate);
            }

            if (allocatedSlot != null)
            {
                assignedSlot = new ParkingSlot
                {
                    SlotId = allocatedSlot.SlotId,
                    SlotCode = allocatedSlot.SlotCode,
                    VehicleTypeId = allocatedSlot.VehicleTypeId,
                    ZoneId = allocatedSlot.ZoneId,
                    Status = SlotStatus.Occupied,
                    CurrentLicensePlate = cleanPlate
                };
                session.SlotId = assignedSlot.SlotId;
                session.Slot = assignedSlot;
            }
        }

        // Lưu bộ nhớ đệm và tệp ngoại tuyến (đồng bộ luồng)
        lock (_syncLock)
        {
            if (!dbAuditWritten && assignedSlot == null)
            {
                // Chế độ ngoại tuyến: dùng ô được chỉ định nếu còn trống và đúng loại xe, ngược lại ô trống đầu tiên trong bộ nhớ
                assignedSlot = requestedSlotId.HasValue
                    ? _memorySlots.FirstOrDefault(s => s.SlotId == requestedSlotId.Value && s.VehicleTypeId == vehicleTypeId && s.Status == SlotStatus.Available)
                    : null;
                assignedSlot ??= _memorySlots.FirstOrDefault(s => s.VehicleTypeId == vehicleTypeId && s.Status == SlotStatus.Available);
                session.SlotId = assignedSlot?.SlotId;
                session.Slot = assignedSlot;
            }

            if (session.SessionId <= 0)
            {
                session.SessionId = -Interlocked.Increment(ref _sessionSequence);
            }
            if (assignedSlot != null)
            {
                var memSlot = _memorySlots.FirstOrDefault(s => s.SlotId == assignedSlot.SlotId);
                if (memSlot != null)
                {
                    memSlot.Status = SlotStatus.Occupied;
                    memSlot.CurrentLicensePlate = cleanPlate;
                }
            }
            _memorySessions.RemoveAll(s => s.SessionId == session.SessionId || NormalizePlate(s.LicensePlate) == normPlate);
            _memorySessions.Insert(0, session);
            SaveOfflineSessions();
            AppendAuditLog("CHECK_IN", session, dbAuditWritten: dbAuditWritten);
        }

        var successMessage = category switch
        {
            VehicleCategory.Resident => AppText.Get("Msg_GateSvc_ResidentIn"),
            VehicleCategory.MonthlyPass => AppText.Get("Msg_GateSvc_MonthlyIn"),
            _ => AppText.Get("Msg_GateSvc_VisitorIn")
        };
        if (vehicleTypeForced)
        {
            successMessage += " " + AppText.Get("Msg_GateSvc_VehicleTypeForced", matchedVType?.TypeName ?? vehicleTypeId.ToString());
        }

        return new GateCheckInResult
        {
            Success = true,
            Message = successMessage,
            Session = session,
            Category = category,
            VehicleTypeForced = vehicleTypeForced,
            ForcedVehicleTypeName = vehicleTypeForced ? matchedVType?.TypeName : null,
            IsMonthlyTicket = isMonthly,
            IsResident = category == VehicleCategory.Resident,
            ApartmentCode = category == VehicleCategory.Resident ? owner?.ApartmentCode : null,
            TicketValidUntilUtc = ticket?.EndDateUtc,
            CustomerLockedWarning = classification.Warning == ClassificationWarning.CustomerLocked,
            TicketVehicleTypeMismatchWarning = classification.Warning == ClassificationWarning.TicketVehicleTypeMismatch,
            CustomerName = activeOwner?.OwnerName,
            AssignedSlotCode = assignedSlot?.SlotCode,
            AssignedZoneCode = allocatedSlot?.ZoneCode,
            AssignedZoneAudience = allocatedSlot?.Audience
        };
    }

    /// <summary>Ngoại tuyến không có dữ liệu chủ xe và vé: mọi xe được coi là khách vãng lai.</summary>
    private static VehicleClassification ClassifyFromMemory(string norm) => VehicleClassification.Visitor(norm);

    private static GateCheckInResult BlacklistedResult(string licensePlate, BlacklistMatch match) => new()
    {
        Success = false,
        Category = VehicleCategory.Blacklisted,
        RejectReason = CheckInRejectReason.Blacklisted,
        IsBlacklisted = true,
        BlacklistReason = match.Reason,
        Message = AppText.Get("Msg_GateSvc_Blacklisted", licensePlate, match.Reason)
    };

    private static GateCheckInResult RejectedResult(CheckInRejectReason reason, VehicleCategory category, string licensePlate) => new()
    {
        Success = false,
        Category = category,
        RejectReason = reason,
        Message = reason switch
        {
            CheckInRejectReason.NoSlotAvailable => AppText.Get("Msg_GateSvc_NoSlotFor", CategoryGroupName(category)),
            CheckInRejectReason.AlreadyInside => AppText.Get("Msg_GateSvc_AlreadyInside", licensePlate),
            CheckInRejectReason.SlotNotFound => AppText.Get("Msg_GateSvc_SlotNotFound"),
            CheckInRejectReason.SlotVehicleTypeMismatch => AppText.Get("Msg_GateSvc_SlotTypeMismatch"),
            CheckInRejectReason.SlotAudienceNotAllowed => AppText.Get("Msg_GateSvc_SlotAudienceNotAllowed", CategoryGroupName(category)),
            CheckInRejectReason.SlotNotAvailable => AppText.Get("Msg_GateSvc_SlotNotAvailable"),
            CheckInRejectReason.NoZoneForVehicleType => AppText.Get("Msg_GateSvc_NoZoneForVehicleType"),
            _ => AppText.Get("Msg_GateSvc_SlotAssignFailed")
        }
    };

    private static string CategoryGroupName(VehicleCategory category) => category switch
    {
        VehicleCategory.Resident => AppText.Get("Str_GateSvc_GroupResident"),
        VehicleCategory.MonthlyPass => AppText.Get("Str_GateSvc_GroupMonthly"),
        _ => AppText.Get("Str_GateSvc_GroupVisitor")
    };

    public async Task<GateCheckOutCalculationResult> CalculateCheckOutAsync(string licensePlate, CancellationToken cancellationToken = default)
    {
        await DemandParkingReadAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(licensePlate))
        {
            return new GateCheckOutCalculationResult { Success = false, Message = AppText.Get("Msg_GateSvc_EnterPlateOut") };
        }

        var norm = NormalizePlate(licensePlate);
        var activeSessions = await GetActiveSessionsAsync(cancellationToken, null);
        var session = activeSessions.FirstOrDefault(s => NormalizePlate(s.LicensePlate) == norm);

        if (session == null)
        {
            return new GateCheckOutCalculationResult
            {
                Success = false,
                Message = AppText.Get("Msg_GateSvc_NoActiveSession", licensePlate)
            };
        }

        var now = DateTime.UtcNow;
        var pricing = await ResolvePricingContextAsync(session, now, cancellationToken);
        var feeResult = _feeCalculator.CalculateFee(session, pricing.Policy, now, pricing.MonthlyPass, pricing.IsOverQuota);

        return new GateCheckOutCalculationResult
        {
            Success = true,
            ActiveSession = session,
            CheckOutTime = now,
            Duration = feeResult.Duration,
            RawFee = feeResult.RawFee,
            TotalFee = feeResult.TotalFee,
            IsMonthlyTicket = feeResult.IsMonthlyTicket,
            CustomerName = session.Customer?.FullName,
            Message = feeResult.Message,
            FeeDetails = feeResult.FeeDetails
        };
    }

    public async Task<GateCheckOutResult> CompleteCheckOutAsync(GateCheckOutRequest request, CancellationToken cancellationToken = default)
    {
        if (_dbContextFactory == null || request.ActorUserId <= 0)
            return new GateCheckOutResult { Success = false, Message = AppText.Get("Msg_GateSvc_LoginAndDbRequired") };

        try
        {
            await _guard.DemandActorAsync(request.ActorUserId, Permissions.ParkingCheckOut, "ParkingSession", request.SessionId.ToString(), cancellationToken);
        }
        catch (PermissionDeniedException ex)
        {
            return new GateCheckOutResult { Success = false, IsPermissionDenied = true, Message = ex.Message };
        }

        try
        {
            await using var db = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

            // Xử lý tệp ảnh trước khi mở giao dịch có khoá nhật ký (không I/O khi đang giữ khoá)
            var licensePlate = await db.ParkingSessions
                .AsNoTracking()
                .Where(s => s.SessionId == request.SessionId)
                .Select(s => s.LicensePlate)
                .FirstOrDefaultAsync(cancellationToken);
            var archivedOutImage = licensePlate == null
                ? null
                : await _imageStorageService.ArchiveCaptureAsync(request.CheckOutImagePath, "CheckOut", licensePlate);

            ParkingSession completedSession;
            PaymentMethod completedMethod;
            await using (var transaction = await _auditService.BeginAuditedTransactionAsync(db, System.Data.IsolationLevel.Serializable, cancellationToken))
            {
                var shift = await ShiftAccounting.FindActiveShiftAsync(db, request.ActorUserId, cancellationToken);
                if (shift == null)
                    return new GateCheckOutResult { Success = false, Message = AppText.Get("Msg_GateSvc_OpenShiftForCheckout") };

                var session = await db.ParkingSessions.Include(s => s.Slot)
                    .FirstOrDefaultAsync(s => s.SessionId == request.SessionId, cancellationToken);
                if (session == null || session.Status != SessionStatus.Active)
                    return new GateCheckOutResult { Success = false, Message = AppText.Get("Msg_Payment_SessionNotActive") };

                // Phí luôn do máy chủ tính lại bằng công thức và bảng giá hiện hành; số tiền từ máy trạm bị bỏ qua.
                var checkOutTime = DateTime.UtcNow;
                var pricing = await PricingContextResolver.ResolveAsync(db, session, checkOutTime, MemoryPricingRulesSnapshot(), cancellationToken);
                var feeResult = _feeCalculator.CalculateFee(session, pricing.Policy, checkOutTime, pricing.MonthlyPass, pricing.IsOverQuota);
                var serverFee = feeResult.TotalFee;
                var method = serverFee <= 0 ? PaymentMethod.Free : request.PaymentMethod;
                if (serverFee < 0 || (serverFee > 0 && method == PaymentMethod.Free))
                    return new GateCheckOutResult { Success = false, Message = AppText.Get("Msg_GateSvc_InvalidPayment") };
                if (serverFee > 0 && method == PaymentMethod.VietQR)
                    return new GateCheckOutResult { Success = false, Message = AppText.Get("Msg_GateSvc_QrMustUseGateway") };

                await ShiftAccounting.AddParkingFeeAsync(db, shift, request.ActorUserId,
                    session.SessionId, method, serverFee, null, cancellationToken);
                session.CheckOutTime = checkOutTime;
                session.CheckOutImagePath = archivedOutImage ?? request.CheckOutImagePath;
                session.TotalFee = serverFee;
                session.PricingPolicyVersionId = feeResult.PolicyVersionId;
                session.FeeBreakdownJson = feeResult.FeeBreakdownJson;
                session.PaymentMethod = method;
                session.Status = SessionStatus.Completed;
                if (session.Slot != null)
                {
                    session.Slot.Status = SlotStatus.Available;
                    session.Slot.CurrentLicensePlate = null;
                }

                await _auditService.AppendAsync(db, new AuditEntry(
                    AuditActions.ParkingCheckOut,
                    AuditOutcome.Success,
                    "ParkingSession",
                    session.SessionId.ToString(),
                    new
                    {
                        SessionId = session.SessionId,
                        LicensePlate = session.LicensePlate,
                        TicketCode = session.TicketCode,
                        Fee = serverFee,
                        PaymentMethod = method.ToString(),
                        ShiftId = shift.ShiftId
                    }), cancellationToken);
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);

                completedSession = session;
                completedMethod = method;
            }

            lock (_syncLock)
            {
                _memorySessions.RemoveAll(s => s.SessionId == completedSession.SessionId);
                if (completedSession.SlotId.HasValue)
                {
                    var memSlot = _memorySlots.FirstOrDefault(s => s.SlotId == completedSession.SlotId.Value);
                    if (memSlot != null)
                    {
                        memSlot.Status = SlotStatus.Available;
                        memSlot.CurrentLicensePlate = null;
                    }
                }
                SaveOfflineSessions();
                AppendAuditLog("CHECK_OUT", completedSession, completedSession.TotalFee, completedMethod.ToString());
            }
            return new GateCheckOutResult { Success = true, Message = AppText.Get("Msg_GateSvc_CheckoutDone"), CompletedSession = completedSession };
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[GateControlService CompleteCheckOut DB Error]: {ex}");
            return new GateCheckOutResult { Success = false, Message = AppText.Get("Msg_GateSvc_CheckoutFailed", ex.Message) };
        }
    }

    public async Task<List<ParkingSession>> GetActiveSessionsAsync(CancellationToken cancellationToken = default)
    {
        await DemandParkingReadAsync(cancellationToken);
        return await GetActiveSessionsAsync(cancellationToken, null);
    }

    private async Task<List<ParkingSession>> GetActiveSessionsAsync(CancellationToken cancellationToken, DbProbe? probe)
    {
        if (_dbContextFactory != null && probe?.Failed != true)
        {
            try
            {
                await SyncOfflineSessionsAsync(cancellationToken);
                await using var db = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
                var list = await db.ParkingSessions
                    .AsNoTracking()
                    .Include(s => s.VehicleType)
                    .Include(s => s.Slot)
                    .Include(s => s.Customer)
                    .Where(s => s.Status == SessionStatus.Active)
                    .OrderByDescending(s => s.CheckInTime)
                    .ToListAsync(cancellationToken);

                return list;
            }
            catch (OperationCanceledException) { throw; }
            catch { probe?.MarkFailed(); }
        }

        lock (_syncLock)
        {
            return _memorySessions
                .Where(s => s.Status == SessionStatus.Active)
                .OrderByDescending(s => s.CheckInTime)
                .ToList();
        }
    }

    /// <summary>
    /// Đồng bộ MỘT LẦN các phiên ngoại tuyến (SessionId âm) vào CSDL khi kết nối trở lại. Idempotent: phiên được đồng bộ
    /// đổi sang SessionId thật nên không được đồng bộ lần hai; biển số đã có phiên Active trong CSDL thì bỏ phiên ngoại tuyến.
    /// Lỗi/mất kết nối: giữ nguyên phiên trong bộ nhớ để thử lại lần sau.
    /// </summary>
    internal async Task SyncOfflineSessionsAsync(CancellationToken cancellationToken)
    {
        if (_dbContextFactory == null)
        {
            return;
        }

        List<ParkingSession> pending;
        lock (_syncLock)
        {
            pending = _memorySessions.Where(s => s.SessionId < 0 && s.Status == SessionStatus.Active && !_offlineSyncAbandoned.Contains(s)).ToList();
        }

        if (pending.Count == 0)
        {
            return;
        }

        await _offlineSyncLock.WaitAsync(cancellationToken);
        try
        {
            foreach (var offline in pending)
            {
                lock (_syncLock)
                {
                    if (!_memorySessions.Contains(offline) || offline.SessionId >= 0) continue;
                }

                try
                {
                    await using var db = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
                    var norm = NormalizePlate(offline.LicensePlate);
                    int newId;
                    string? slotCode = null;
                    await using (var transaction = await _auditService.BeginAuditedTransactionAsync(db, System.Data.IsolationLevel.ReadCommitted, cancellationToken))
                    {
                        if (!string.IsNullOrEmpty(norm) && await GateClassificationQueries.HasActiveSessionAsync(db, norm, cancellationToken))
                        {
                            // Xe đã có phiên thật: bỏ bản ngoại tuyến, không nhân đôi
                            lock (_syncLock)
                            {
                                _memorySessions.Remove(offline);
                                ReleaseMemorySlot(offline);
                                SaveOfflineSessions();
                            }
                            AppendAuditLog("OFFLINE_SYNC_SKIPPED_DUPLICATE", offline, dbAuditWritten: false);
                            continue;
                        }

                        var category = offline.CustomerType == CustomerType.Resident ? VehicleCategory.Resident : VehicleCategory.Visitor;
                        var (slot, reason) = await GateSlotAllocator.AllocateAsync(db, offline.VehicleTypeId, category, null, offline.LicensePlate, cancellationToken);
                        var dbSession = new ParkingSession
                        {
                            TicketCode = offline.TicketCode,
                            LicensePlate = offline.LicensePlate,
                            VehicleNote = offline.VehicleNote,
                            VehicleTypeId = offline.VehicleTypeId,
                            SlotId = reason == CheckInRejectReason.None ? slot?.SlotId : null,
                            CheckInTime = offline.CheckInTime,
                            CheckInImagePath = offline.CheckInImagePath,
                            Status = SessionStatus.Active,
                            IsMonthlyPass = offline.IsMonthlyPass,
                            CustomerId = offline.CustomerId,
                            CustomerType = offline.CustomerType,
                            CreatedByUserId = offline.CreatedByUserId,
                            TotalFee = 0
                        };
                        db.ParkingSessions.Add(dbSession);
                        await db.SaveChangesAsync(cancellationToken);
                        if (offline.CustomerType == CustomerType.Resident)
                        {
                            dbSession.CustomerType = CustomerType.Resident;
                            db.Entry(dbSession).Property(x => x.CustomerType).IsModified = true;
                        }

                        await _auditService.AppendAsync(db, new AuditEntry(
                            AuditActions.ParkingCheckIn,
                            AuditOutcome.Success,
                            "ParkingSession",
                            dbSession.SessionId.ToString(),
                            new
                            {
                                LicensePlate = offline.LicensePlate,
                                TicketCode = offline.TicketCode,
                                VehicleTypeId = offline.VehicleTypeId,
                                SlotCode = slot?.SlotCode,
                                SyncedFromOffline = true,
                                OfflineSessionId = offline.SessionId,
                                // Audit ghi theo người đang đăng nhập lúc đồng bộ; giữ lại người tạo phiên gốc
                                OriginalCreatedByUserId = offline.CreatedByUserId
                            }), cancellationToken);
                        await db.SaveChangesAsync(cancellationToken);
                        await transaction.CommitAsync(cancellationToken);
                        newId = dbSession.SessionId;
                        slotCode = slot?.SlotCode;
                    }

                    lock (_syncLock)
                    {
                        // Giải phóng ô bộ nhớ của phiên ngoại tuyến; phiên mang ID thật từ nay
                        ReleaseMemorySlot(offline);

                        offline.SessionId = newId;
                        offline.SlotId = null;
                        offline.Slot = null;
                        SaveOfflineSessions();
                        AppendAuditLog("OFFLINE_SYNCED", offline, dbAuditWritten: true);
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) when (DbConnectionHelper.IsConnectionException(ex))
                {
                    // Mất kết nối: báo cho người gọi (đánh dấu CSDL không dùng được), giữ phiên ngoại tuyến để thử lại
                    throw;
                }
                catch (Exception ex)
                {
                    // Lỗi không do kết nối (vd khoá ngoại không còn): xử lý độc lập từng phiên, không chặn các phiên sau
                    System.Diagnostics.Debug.WriteLine($"[GateControlService OfflineSync Error]: {ex.GetType().Name}");
                    bool abandoned;
                    int attempts;
                    lock (_syncLock)
                    {
                        _offlineSyncFailures.TryGetValue(offline, out attempts);
                        attempts++;
                        _offlineSyncFailures[offline] = attempts;
                        abandoned = attempts >= MaxOfflineSyncAttempts;
                        if (abandoned)
                        {
                            _offlineSyncAbandoned.Add(offline);
                        }
                    }

                    if (abandoned)
                    {
                        AppendAuditLog("OFFLINE_SYNC_ABANDONED", offline, dbAuditWritten: false);
                        System.Diagnostics.Debug.WriteLine($"[GateControlService OfflineSync]: bỏ đồng bộ phiên {offline.TicketCode} sau {attempts} lần lỗi ({ex.GetType().Name})");
                    }
                    continue;
                }
            }
        }
        finally
        {
            _offlineSyncLock.Release();
        }
    }

    /// <summary>Giải phóng ô bộ nhớ đang giữ bởi phiên ngoại tuyến. Gọi trong _syncLock.</summary>
    private void ReleaseMemorySlot(ParkingSession offline)
    {
        if (!offline.SlotId.HasValue) return;
        var memSlot = _memorySlots.FirstOrDefault(s => s.SlotId == offline.SlotId.Value);
        if (memSlot != null)
        {
            memSlot.Status = SlotStatus.Available;
            memSlot.CurrentLicensePlate = null;
        }
    }

    private List<PricingRule> MemoryPricingRulesSnapshot()
    {
        lock (_syncLock)
        {
            return _memoryPricingRules.ToList();
        }
    }

    /// <summary>
    /// Bảng giá, vé tháng và cờ vượt định mức của phiên để tính cước. Mất kết nối CSDL thì dùng bảng giá dự phòng trong
    /// bộ nhớ (khớp bảng giá mặc định), vé tháng theo cờ của phiên và không xét vượt định mức.
    /// </summary>
    private async Task<PricingContext> ResolvePricingContextAsync(ParkingSession session, DateTime nowUtc, CancellationToken cancellationToken)
    {
        if (_dbContextFactory != null)
        {
            try
            {
                await using var db = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
                return await PricingContextResolver.ResolveAsync(db, session, nowUtc, MemoryPricingRulesSnapshot(), cancellationToken);
            }
            catch (OperationCanceledException) { throw; }
            catch { /* Fallback */ }
        }

        var rule = MemoryPricingRulesSnapshot().FirstOrDefault(r => r.VehicleTypeId == session.VehicleTypeId);
        var policy = rule is null ? PricingPolicy.Default(session.VehicleTypeId) : PricingPolicy.FromRule(rule);
        var pass = session.IsMonthlyPass
            ? new MonthlyPassInfo(DateTime.MinValue, DateTime.MaxValue, MonthlyTicketStatus.Active)
            : null;
        return new PricingContext(policy, pass, false);
    }

    public async Task<List<ParkingSlot>> GetAllSlotsAsync(CancellationToken cancellationToken = default)
    {
        await DemandParkingReadAsync(cancellationToken);
        if (_dbContextFactory != null)
        {
            try
            {
                await using var db = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
                var list = await db.ParkingSlots
                    .AsNoTracking()
                    .Include(s => s.VehicleType)
                    .OrderBy(s => s.SlotCode)
                    .ToListAsync(cancellationToken);
                if (list.Any()) return list;
            }
            catch { /* Fallback */ }
        }

        lock (_syncLock)
        {
            return _memorySlots.ToList();
        }
    }

    public async Task<List<ParkingSession>> GetAllSessionsHistoryAsync(CancellationToken cancellationToken = default)
    {
        await DemandHistoryReadAsync(cancellationToken);
        if (_dbContextFactory != null)
        {
            try
            {
                await using var db = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
                var list = await db.ParkingSessions
                    .AsNoTracking()
                    .Include(s => s.VehicleType)
                    .Include(s => s.Slot)
                    .Include(s => s.Customer)
                    .OrderByDescending(s => s.CheckInTime)
                    .Take(100)
                    .ToListAsync(cancellationToken);
                if (list.Any()) return list;
            }
            catch { /* Fallback */ }
        }

        lock (_syncLock)
        {
            return _memorySessions.OrderByDescending(s => s.CheckInTime).ToList();
        }
    }

    public async Task<List<ParkingSession>> GetSessionsHistoryAsync(
        ParkingSessionHistoryFilterRequest filter,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        await DemandHistoryReadAsync(cancellationToken);
        if (filter.UserId <= 0)
        {
            return new List<ParkingSession>();
        }

        if (_dbContextFactory != null)
        {
            try
            {
                await using var db = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
                var query = db.ParkingSessions
                    .AsNoTracking()
                    .Include(s => s.VehicleType)
                    .Include(s => s.Slot)
                    .Include(s => s.Customer)
                    .Where(s =>
                        (s.CreatedByUserId == filter.UserId &&
                         (!filter.FromUtc.HasValue || s.CheckInTime >= filter.FromUtc.Value) &&
                         (!filter.ToUtc.HasValue || s.CheckInTime < filter.ToUtc.Value)) ||
                        db.FinancialTransactions.Any(t =>
                            t.ParkingSessionId == s.SessionId &&
                            t.CreatedByUserId == filter.UserId &&
                            t.Type == FinancialTransactionType.ParkingFee &&
                            (!filter.FromUtc.HasValue || t.CreatedAt >= filter.FromUtc.Value) &&
                            (!filter.ToUtc.HasValue || t.CreatedAt < filter.ToUtc.Value)));

                if (filter.Status.HasValue)
                {
                    query = query.Where(s => s.Status == filter.Status.Value);
                }

                var limit = Math.Clamp(filter.Limit, 1, 2000);
                return await query
                    .OrderByDescending(s => s.CheckInTime)
                    .Take(limit)
                    .ToListAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // Fallback to the in-memory sessions when the database is unavailable.
            }
        }

        lock (_syncLock)
        {
            var sessions = _memorySessions
                .Where(s => s.CreatedByUserId == filter.UserId)
                .Where(s => !filter.FromUtc.HasValue || s.CheckInTime >= filter.FromUtc.Value)
                .Where(s => !filter.ToUtc.HasValue || s.CheckInTime < filter.ToUtc.Value)
                .Where(s => !filter.Status.HasValue || s.Status == filter.Status.Value)
                .OrderByDescending(s => s.CheckInTime)
                .Take(Math.Clamp(filter.Limit, 1, 2000))
                .ToList();
            return sessions;
        }
    }

    public event EventHandler<ParkingSession>? SessionCompleted;

    public void NotifySessionCompleted(ParkingSession session)
    {
        if (session == null) return;

        lock (_syncLock)
        {
            _memorySessions.RemoveAll(s => s.SessionId == session.SessionId);
            if (session.SlotId.HasValue)
            {
                var memSlot = _memorySlots.FirstOrDefault(s => s.SlotId == session.SlotId.Value);
                if (memSlot != null)
                {
                    memSlot.Status = SlotStatus.Available;
                    memSlot.CurrentLicensePlate = null;
                }
            }
            SaveOfflineSessions();
            AppendAuditLog("CHECK_OUT_PAYMENT", session, session.TotalFee, session.PaymentMethod.ToString());
        }

        SessionCompleted?.Invoke(this, session);
    }
}

