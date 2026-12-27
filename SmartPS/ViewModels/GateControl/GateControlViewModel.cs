using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using SmartPS.Constants;
using SmartPS.Models.GateControl;
using SmartPS.Models.Ocr;
using SmartPS.Models.Parking;
using SmartPS.Models.Payment;
using SmartPS.Services.Audio;
using SmartPS.Services.Auth;
using SmartPS.Services.Authorization;
using SmartPS.Services.Dialog;
using SmartPS.Services.GateControl;
using SmartPS.Services.Localization;
using SmartPS.Services.OcrLisencePlate;
using SmartPS.Services.Payment;
using SmartPS.Services.Preferences;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SmartPS.ViewModels.GateControl;

public class GateControlViewModel : ViewModelBase
{
    private readonly IOcrLicensePlateService _ocrService;
    private readonly IGateControlService _gateControlService;
    private readonly ICameraWatcherService _cameraWatcherService;
    private readonly IDialogService _dialogService;
    private readonly ILocalizationService _localizationService;
    private readonly IAuthService _authService;
    private readonly IPermissionService _permissionService;
    private readonly IAudioAlertService _audioAlertService;
    private readonly IPaymentService? _paymentService;
    private readonly IUserPreferencesStore? _preferences;
    private readonly IOcrFeedbackService? _ocrFeedbackService;

    /// <summary>Ngưỡng độ tin cậy OCR tối thiểu để cho phép tự động xác nhận/mở cổng (80%).</summary>
    public const double LowConfidenceThreshold = 0.80;

    /// <summary>Ngưỡng tin cậy tối thiểu để dùng loại xe do bộ nhận dạng trả về.</summary>
    public const double VehicleTypeConfidenceThreshold = 0.50;

    private const int MotorcycleTypeId = 1;
    private const int CarTypeId = 2;

    private string? _lastInOcrPlate;
    private double _lastInOcrConfidence;
    private string? _lastInOcrImagePath;

    private string? _lastOutOcrPlate;
    private double _lastOutOcrConfidence;
    private string? _lastOutOcrImagePath;

    private readonly DispatcherTimer _barrierInTimer;
    private readonly DispatcherTimer _barrierOutTimer;
    private readonly DispatcherTimer _vietQrPollTimer;
    private int _vietQrPollCount = 0;

    // Danh sách loại xe và phiên gửi xe đang hoạt động trong bãi
    public ObservableCollection<VehicleType> VehicleTypes { get; } = new();
    public ObservableCollection<ParkingSession> ActiveSessions { get; } = new();

    #region Chế Độ Tự Động Hóa (Smart Auto Gate)

    private bool _isAutoModeEnabled = true;
    public bool IsAutoModeEnabled
    {
        get => _isAutoModeEnabled;
        set
        {
            if (SetProperty(ref _isAutoModeEnabled, value))
            {
                OnPropertyChanged(nameof(AutoModeStatusText));
                OnPropertyChanged(nameof(AutoModeBadgeBackground));
                OnPropertyChanged(nameof(AutoModeBadgeBorder));
                OnPropertyChanged(nameof(AutoModeBadgeForeground));
            }
        }
    }

    public string AutoModeStatusText => _localizationService.GetString(IsAutoModeEnabled ? "Str_GateUi_AutoOn" : "Str_GateUi_AutoOff");
    public string AutoModeBadgeBackground => IsAutoModeEnabled ? "#E6F9F0" : "#0B3A70";
    public string AutoModeBadgeBorder => IsAutoModeEnabled ? "#9AE6C1" : "#1E4A80";
    public string AutoModeBadgeForeground => IsAutoModeEnabled ? "#168A5B" : "#B8C6D8";

    private bool _isCameraWatcherActive;
    public bool IsCameraWatcherActive
    {
        get => _isCameraWatcherActive;
        set
        {
            if (SetProperty(ref _isCameraWatcherActive, value))
            {
                if (value)
                    _cameraWatcherService.Start();
                else
                    _cameraWatcherService.Stop();

                OnPropertyChanged(nameof(CameraWatcherStatusText));
            }
        }
    }

    public string CameraWatcherStatusText => _localizationService.GetString(IsCameraWatcherActive ? "Str_GateUi_CameraWatchOn" : "Str_GateUi_CameraWatchOff");

    private bool _isSimulationRunning;
    public bool IsSimulationRunning
    {
        get => _isSimulationRunning;
        set => SetProperty(ref _isSimulationRunning, value);
    }

    private bool _isOcrEngineAvailable;
    public bool IsOcrEngineAvailable
    {
        get => _isOcrEngineAvailable;
        set
        {
            if (SetProperty(ref _isOcrEngineAvailable, value))
            {
                OnPropertyChanged(nameof(OcrEngineStatusText));
            }
        }
    }

    public string OcrEngineStatusText => _localizationService.GetString(IsOcrEngineAvailable ? "Str_GateUi_OcrReady" : "Str_GateUi_OcrMissing");

    #endregion

    #region Làn Vào (In Gate) Properties

    private string? _inImagePath;
    public string? InImagePath
    {
        get => _inImagePath;
        set => SetProperty(ref _inImagePath, value);
    }

    private string? _inAnnotatedImagePath;
    public string? InAnnotatedImagePath
    {
        get => _inAnnotatedImagePath;
        set => SetProperty(ref _inAnnotatedImagePath, value);
    }

    private string? _inCropImagePath;
    public string? InCropImagePath
    {
        get => _inCropImagePath;
        set => SetProperty(ref _inCropImagePath, value);
    }

    private string _inPlateText = string.Empty;
    private CancellationTokenSource? _inPlateCts;
    public string InPlateText
    {
        get => _inPlateText;
        set
        {
            if (SetProperty(ref _inPlateText, value))
            {
                SetInRecorded(false);
                _ = DebounceCheckMonthlyPassInAsync(value);
            }
        }
    }

    // Xe trên màn hình đã được ghi nhận vào bãi: khóa nút xác nhận để không gửi lần hai
    private bool _isInRecorded;

    private void SetInRecorded(bool value)
    {
        if (_isInRecorded == value) return;
        _isInRecorded = value;
        ConfirmCheckInCommand?.RaiseCanExecuteChanged();
    }

    private async Task DebounceCheckMonthlyPassInAsync(string plate)
    {
        _inPlateCts?.Cancel();
        _inPlateCts?.Dispose();
        _inPlateCts = new CancellationTokenSource();
        var ct = _inPlateCts.Token;

        try
        {
            if (!string.IsNullOrWhiteSpace(plate))
            {
                await Task.Delay(200, ct);
            }
            if (ct.IsCancellationRequested) return;
            await CheckMonthlyPassInAsync(plate);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private double _inConfidence;
    public double InConfidence
    {
        get => _inConfidence;
        set
        {
            if (SetProperty(ref _inConfidence, value))
            {
                OnPropertyChanged(nameof(InConfidenceFormatted));
                OnPropertyChanged(nameof(IsInLowConfidence));
                OnPropertyChanged(nameof(InConfidenceBrush));
            }
        }
    }
    public string InConfidenceFormatted => _inConfidence > 0 ? $"{_inConfidence * 100:0.0}%" : "0%";
    public bool IsInLowConfidence => _inConfidence > 0 && _inConfidence < LowConfidenceThreshold;
    public string InConfidenceBrush => IsInLowConfidence ? "#FF6B6B" : "#7DD3FC";

    private double _inProcessingTimeMs;
    public double InProcessingTimeMs
    {
        get => _inProcessingTimeMs;
        set => SetProperty(ref _inProcessingTimeMs, value);
    }

    private VehicleType? _inSelectedVehicleType;
    public VehicleType? InSelectedVehicleType
    {
        get => _inSelectedVehicleType;
        set
        {
            if (SetProperty(ref _inSelectedVehicleType, value))
            {
                _ = SuggestSlotInAsync();
            }
        }
    }

    private string? _inSuggestedSlotCode;
    public string? InSuggestedSlotCode
    {
        get => _inSuggestedSlotCode;
        set => SetProperty(ref _inSuggestedSlotCode, value);
    }

    private string? _inCustomerBadge;
    public string? InCustomerBadge
    {
        get => _inCustomerBadge;
        set => SetProperty(ref _inCustomerBadge, value);
    }

    private bool _isMonthlyTicketIn;
    public bool IsMonthlyTicketIn
    {
        get => _isMonthlyTicketIn;
        set => SetProperty(ref _isMonthlyTicketIn, value);
    }

    private bool _isBarrierInOpen;
    public bool IsBarrierInOpen
    {
        get => _isBarrierInOpen;
        set => SetProperty(ref _isBarrierInOpen, value);
    }

    private bool _isInOcrBusy;
    public bool IsInOcrBusy
    {
        get => _isInOcrBusy;
        set => SetProperty(ref _isInOcrBusy, value);
    }

    private string _inStatusMessage = string.Empty;
    public string InStatusMessage
    {
        get => _inStatusMessage;
        set => SetProperty(ref _inStatusMessage, value);
    }

    private string? _lastInTimeFormatted;
    public string? LastInTimeFormatted
    {
        get => _lastInTimeFormatted;
        set => SetProperty(ref _lastInTimeFormatted, value);
    }

    private string? _lastInTicketCode;
    public string? LastInTicketCode
    {
        get => _lastInTicketCode;
        set => SetProperty(ref _lastInTicketCode, value);
    }

    private string? _lastInSlotCode;
    public string? LastInSlotCode
    {
        get => _lastInSlotCode;
        set => SetProperty(ref _lastInSlotCode, value);
    }

    #endregion

    #region Làn Ra (Out Gate) Properties

    private string? _outImagePath;
    public string? OutImagePath
    {
        get => _outImagePath;
        set => SetProperty(ref _outImagePath, value);
    }

    private string? _outAnnotatedImagePath;
    public string? OutAnnotatedImagePath
    {
        get => _outAnnotatedImagePath;
        set => SetProperty(ref _outAnnotatedImagePath, value);
    }

    private string? _outCropImagePath;
    public string? OutCropImagePath
    {
        get => _outCropImagePath;
        set => SetProperty(ref _outCropImagePath, value);
    }

    private string _outPlateText = string.Empty;
    private CancellationTokenSource? _outLaneCts;
    private long _outLaneVersion;
    private bool _suppressOutLaneSync;
    public string OutPlateText
    {
        get => _outPlateText;
        set
        {
            if (SetProperty(ref _outPlateText, value) && !_suppressOutLaneSync)
            {
                _isOutPlateFromCode = false;
                _ = DebounceMatchSessionOutAsync(value);
            }
        }
    }

    private async Task DebounceMatchSessionOutAsync(string plate)
    {
        _outLaneCts?.Cancel();
        _outLaneCts?.Dispose();
        _outLaneCts = new CancellationTokenSource();
        var ct = _outLaneCts.Token;
        var version = Interlocked.Increment(ref _outLaneVersion);

        try
        {
            if (!string.IsNullOrWhiteSpace(plate))
            {
                await Task.Delay(200, ct);
            }
            if (ct.IsCancellationRequested || version != Volatile.Read(ref _outLaneVersion)) return;
            await MatchSessionOutAsync(plate, version);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private double _outConfidence;
    public double OutConfidence
    {
        get => _outConfidence;
        set
        {
            if (SetProperty(ref _outConfidence, value))
            {
                OnPropertyChanged(nameof(OutConfidenceFormatted));
                OnPropertyChanged(nameof(IsOutLowConfidence));
                OnPropertyChanged(nameof(OutConfidenceBrush));
            }
        }
    }
    public string OutConfidenceFormatted => _outConfidence > 0 ? $"{_outConfidence * 100:0.0}%" : "0%";
    public bool IsOutLowConfidence => _outConfidence > 0 && _outConfidence < LowConfidenceThreshold;
    public string OutConfidenceBrush => IsOutLowConfidence ? "#FF6B6B" : "#7DD3FC";

    private double _outProcessingTimeMs;
    public double OutProcessingTimeMs
    {
        get => _outProcessingTimeMs;
        set => SetProperty(ref _outProcessingTimeMs, value);
    }

    private ParkingSession? _matchedSession;
    public ParkingSession? MatchedSession
    {
        get => _matchedSession;
        set
        {
            if (SetProperty(ref _matchedSession, value))
            {
                // Đã biết mã của xe nào thì giữ lại để đối chiếu với xe vừa chọn; mã chưa xác định thì bỏ
                if (_codePlate == null) ExitCode = "";
                EvaluatePlateMatch();
            }
        }
    }

    private bool? _isPlateMatched;
    public bool? IsPlateMatched
    {
        get => _isPlateMatched;
        set
        {
            if (SetProperty(ref _isPlateMatched, value))
            {
                OnPropertyChanged(nameof(PlateMatchStatusText));
                OnPropertyChanged(nameof(PlateMatchBadgeColor));
            }
        }
    }

    public string PlateMatchStatusText => IsPlateMatched switch
    {
        true => _localizationService.GetString("Str_GateUi_PlateMatched"),
        false => _localizationService.GetString("Str_GateUi_PlateMismatch"),
        _ => _localizationService.GetString("Str_GateUi_PlateNotChecked")
    };

    public string PlateMatchBadgeColor => IsPlateMatched switch
    {
        true => "#168A5B",   // Emerald Green
        false => "#C93B4B",  // Crimson Coral
        _ => "#55657D"       // Warm Plum Gray
    };

    private string _durationFormatted = "--:--";
    public string DurationFormatted
    {
        get => _durationFormatted;
        set => SetProperty(ref _durationFormatted, value);
    }

    private decimal _calculatedFee;
    public decimal CalculatedFee
    {
        get => _calculatedFee;
        set
        {
            if (SetProperty(ref _calculatedFee, value))
            {
                OnPropertyChanged(nameof(CalculatedFeeFormatted));
            }
        }
    }
    public string CalculatedFeeFormatted => Money.FormatWithVnd(CalculatedFee);

    private string _feeDetails = string.Empty;
    public string FeeDetails
    {
        get => _feeDetails;
        set => SetProperty(ref _feeDetails, value);
    }

    private bool _isMonthlyTicketOut;
    public bool IsMonthlyTicketOut
    {
        get => _isMonthlyTicketOut;
        set => SetProperty(ref _isMonthlyTicketOut, value);
    }

    public sealed record PaymentMethodOption(PaymentMethod Value, string DisplayName);

    private PaymentMethod _selectedPaymentMethod = PaymentMethod.VietQR;
    public PaymentMethod SelectedPaymentMethod
    {
        get => _selectedPaymentMethod;
        set => SetProperty(ref _selectedPaymentMethod, value);
    }

    public ObservableCollection<PaymentMethodOption> AvailablePaymentMethods { get; } = new();

    private void RefreshPaymentMethodOptions()
    {
        var current = SelectedPaymentMethod;
        AvailablePaymentMethods.Clear();
        AvailablePaymentMethods.Add(new PaymentMethodOption(PaymentMethod.Cash, GetPaymentMethodDisplayName(PaymentMethod.Cash)));
        AvailablePaymentMethods.Add(new PaymentMethodOption(PaymentMethod.VietQR, GetPaymentMethodDisplayName(PaymentMethod.VietQR)));
        AvailablePaymentMethods.Add(new PaymentMethodOption(PaymentMethod.Card, GetPaymentMethodDisplayName(PaymentMethod.Card)));
        AvailablePaymentMethods.Add(new PaymentMethodOption(PaymentMethod.Free, GetPaymentMethodDisplayName(PaymentMethod.Free)));
        SelectedPaymentMethod = current;
        // Làm lại danh sách khiến ô chọn mất dòng đang chọn dù giá trị không đổi: báo để ô hiện lại
        OnPropertyChanged(nameof(SelectedPaymentMethod));
    }

    private string GetPaymentMethodDisplayName(PaymentMethod method) => method switch
    {
        PaymentMethod.Cash => _localizationService.GetString("Str_Shifts_PaymentCash"),
        PaymentMethod.VietQR => "VietQR",
        PaymentMethod.Card => _localizationService.GetString("Str_Shifts_PaymentCard"),
        PaymentMethod.Free => _localizationService.GetString("Str_Shifts_PaymentFree"),
        _ => method.ToString()
    };

    private void SyncDefaultPaymentMethod(decimal fee, bool isMonthlyTicket)
    {
        if (fee <= 0 || isMonthlyTicket)
        {
            SelectedPaymentMethod = PaymentMethod.Free;
        }
        else if (SelectedPaymentMethod == PaymentMethod.Free)
        {
            SelectedPaymentMethod = PaymentMethod.VietQR;
        }
    }

    private bool _isBarrierOutOpen;
    public bool IsBarrierOutOpen
    {
        get => _isBarrierOutOpen;
        private set => SetProperty(ref _isBarrierOutOpen, value);
    }

    private bool _isOutOcrBusy;
    public bool IsOutOcrBusy
    {
        get => _isOutOcrBusy;
        set => SetProperty(ref _isOutOcrBusy, value);
    }

    private string _outStatusMessage = string.Empty;
    public string OutStatusMessage
    {
        get => _outStatusMessage;
        set => SetProperty(ref _outStatusMessage, value);
    }

    #endregion

    #region VietQR Payment Modal Properties

    private bool _isVietQrModalOpen;
    public bool IsVietQrModalOpen
    {
        get => _isVietQrModalOpen;
        set => SetProperty(ref _isVietQrModalOpen, value);
    }

    private bool _isVietQrLoading;
    public bool IsVietQrLoading
    {
        get => _isVietQrLoading;
        set => SetProperty(ref _isVietQrLoading, value);
    }

    private bool _isVietQrPaidSuccess;
    public bool IsVietQrPaidSuccess
    {
        get => _isVietQrPaidSuccess;
        set => SetProperty(ref _isVietQrPaidSuccess, value);
    }

    private int _vietQrPaymentId;
    public int VietQrPaymentId
    {
        get => _vietQrPaymentId;
        set => SetProperty(ref _vietQrPaymentId, value);
    }

    private string _vietQrTransactionReference = string.Empty;
    public string VietQrTransactionReference
    {
        get => _vietQrTransactionReference;
        set => SetProperty(ref _vietQrTransactionReference, value);
    }

    private decimal _vietQrAmount;
    public decimal VietQrAmount
    {
        get => _vietQrAmount;
        set
        {
            if (SetProperty(ref _vietQrAmount, value))
            {
                OnPropertyChanged(nameof(VietQrAmountFormatted));
            }
        }
    }
    public string VietQrAmountFormatted => Money.FormatWithVnd(VietQrAmount);

    private string _vietQrStatusText = string.Empty;
    public string VietQrStatusText
    {
        get => _vietQrStatusText;
        set => SetProperty(ref _vietQrStatusText, value);
    }

    private ImageSource? _vietQrImageSource;
    public ImageSource? VietQrImageSource
    {
        get => _vietQrImageSource;
        set => SetProperty(ref _vietQrImageSource, value);
    }

    private string _vietQrDescription = string.Empty;
    public string VietQrDescription
    {
        get => _vietQrDescription;
        set => SetProperty(ref _vietQrDescription, value);
    }

    private string _vietQrBankName = VietQrGenerator.DefaultBankName;
    public string VietQrBankName
    {
        get => _vietQrBankName;
        set => SetProperty(ref _vietQrBankName, value);
    }

    private string _vietQrAccountNumber = VietQrGenerator.DefaultAccountNumber;
    public string VietQrAccountNumber
    {
        get => _vietQrAccountNumber;
        set => SetProperty(ref _vietQrAccountNumber, value);
    }

    private string _vietQrAccountName = VietQrGenerator.DefaultAccountName;
    public string VietQrAccountName
    {
        get => _vietQrAccountName;
        set => SetProperty(ref _vietQrAccountName, value);
    }


    #endregion

    private ParkingSession? _selectedActiveSession;
    public ParkingSession? SelectedActiveSession
    {
        get => _selectedActiveSession;
        set
        {
            if (SetProperty(ref _selectedActiveSession, value) && value != null && !_suppressOutLaneSync)
            {
                _ = LoadSessionToOutLaneAsync(value);
            }
        }
    }

    #region Commands

    public RelayCommand ToggleAutoModeCommand { get; }
    public RelayCommand ToggleCameraWatcherCommand { get; }
    public AsyncRelayCommand RunAutoSimulationCommand { get; }

    public RelayCommand SelectInImageCommand { get; }
    public AsyncRelayCommand QuickTestInCommand { get; }
    public AsyncRelayCommand RunInOcrCommand { get; }
    public AsyncRelayCommand ConfirmCheckInCommand { get; }
    public RelayCommand ToggleBarrierInCommand { get; }

    public RelayCommand SelectOutImageCommand { get; }
    public AsyncRelayCommand SelectExitQrCommand { get; }
    public AsyncRelayCommand QuickTestOutCommand { get; }
    public AsyncRelayCommand RunOutOcrCommand { get; }
    public AsyncRelayCommand ConfirmCheckOutCommand { get; }
    private readonly ExitSecurity? _security;
    private string _exitCode = "";
    public string ExitCode
    {
        get => _exitCode;
        set
        {
            if (!SetProperty(ref _exitCode, value)) return;
            ConfirmCheckOutCommand?.RaiseCanExecuteChanged();
            _ = ResolveExitCodeAsync(value);
        }
    }

    // Biển số ứng với mã lấy xe đang nhập; null khi chưa có mã hợp lệ
    private string? _codePlate;
    private bool _isOutPlateFromCode;
    private int _exitCodeVersion;

    /// <summary>
    /// Mã lấy xe vừa nhập thuộc xe nào thì điền biển số đó vào làn ra rồi so với xe đã chọn. Biển số đã đọc từ ảnh hoặc nhập tay
    /// không bị ghi đè. Chỉ có mã thì chưa đủ để cho ra: vẫn cần xe được chọn trong danh sách hoặc ảnh làn ra.
    /// </summary>
    private async Task ResolveExitCodeAsync(string code)
    {
        var version = ++_exitCodeVersion;
        _codePlate = null;
        if (_isOutPlateFromCode) SetOutPlateFromCode(string.Empty);
        code = code.Trim();
        if (_security == null || code.Length != 64) return;

        try
        {
            var plate = await _security.FindPlateAsync(_authService.CurrentUser?.UserId ?? 0, code);
            if (version != _exitCodeVersion) return;
            if (plate == null)
            {
                OutStatusMessage = _localizationService.GetString("Msg_GateUi_CodeInvalid");
                return;
            }

            _codePlate = plate;
            if (string.IsNullOrWhiteSpace(OutPlateText)) SetOutPlateFromCode(plate);
            ShowCodeResult();
        }
        catch (Exception ex)
        {
            if (version == _exitCodeVersion) OutStatusMessage = ex.Message;
        }
    }

    /// <summary>Báo mã lấy xe có đúng của xe đang chọn (hoặc xe trong ảnh làn ra) hay không.</summary>
    private void ShowCodeResult()
    {
        if (_codePlate == null) return;
        if (MatchedSession == null)
        {
            OutStatusMessage = _localizationService.GetString("Msg_GateUi_CodePickVehicle", _codePlate);
            return;
        }

        var isSameVehicle = IsCodeOf(MatchedSession);
        OutStatusMessage = isSameVehicle
            ? _localizationService.GetString("Msg_GateUi_CodeMatched", _codePlate)
            : _localizationService.GetString("Msg_GateUi_CodeMismatch", _codePlate, MatchedSession.LicensePlate);
        if (!isSameVehicle) _audioAlertService.PlayWarningAlert();
    }

    private bool IsCodeOf(ParkingSession session) => Normalize(_codePlate) == Normalize(session.LicensePlate);

    private void SetOutPlateFromCode(string plate)
    {
        // Không để biển số lấy từ mã tự tìm ra lượt gửi, nếu không mã sẽ tự khớp với chính nó
        _suppressOutLaneSync = true;
        try { OutPlateText = plate; }
        finally { _suppressOutLaneSync = false; }
        _isOutPlateFromCode = plate.Length > 0;
        EvaluatePlateMatch();
    }
    public string IncidentReason { get; set; } = "";
    public bool PaperTicket { get; set; }
    public AsyncRelayCommand ScanExitCommand { get; }
    public AsyncRelayCommand HoldCommand { get; }
    public AsyncRelayCommand ReissueCommand { get; }
    public AsyncRelayCommand LostCommand { get; }
    public AsyncRelayCommand ApproveCommand { get; }
    public AsyncRelayCommand UnlockCommand { get; }
    public AsyncRelayCommand ExceptionExitCommand { get; }

    private async Task SecurityAction(ExitAction action)
    {
        if (_security == null || MatchedSession is not { } session) return;
        if (action is ExitAction.Approve or ExitAction.Unlock &&
            !_dialogService.ShowYesNo($"Đã kiểm tra giấy tờ, ảnh vào và quyền sử dụng xe {session.LicensePlate}?", "Xác minh chủ xe")) return;
        try
        {
            var ticket = await _security.ActAsync(_authService.CurrentUser?.UserId ?? 0, session.SessionId, action, IncidentReason);
            if (ticket != null && !DisplayTicket(ticket)) throw new InvalidOperationException("Chưa in vé QR");
            ExitCode = "";
            OutStatusMessage = "Đã ghi nhận • " + session.LicensePlate;
            await LoadActiveSessionsAsync();
        }
        catch (Exception e) { _dialogService.ShowWarning(e.Message); }
    }

    /// <summary>
    /// Hiện vé QR. Với mã nhận vé bằng điện thoại (<paramref name="isReceived"/>), hộp thoại chỉ đóng được khi khách đã nhận vé
    /// hoặc nhân viên chủ động chuyển sang vé giấy, tránh lỡ tay bấm X làm khách mất vé.
    /// </summary>
    private static bool DisplayTicket(ExitTicket ticket, Func<Task<bool>>? isReceived = null)
    {
        var bitmap = new BitmapImage();
        using var stream = new MemoryStream(Convert.FromBase64String(ticket.Png));
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.StreamSource = stream;
        bitmap.EndInit();
        var panel = new System.Windows.Controls.StackPanel { Margin = new Thickness(20) };
        var slip = new System.Windows.Controls.StackPanel { Background = Brushes.White };
        slip.Children.Add(new System.Windows.Controls.TextBlock {
            Text = $"SmartPS   {ticket.Plate}   {ticket.Entered.ToLocalTime():dd/MM HH:mm}", Foreground = Brushes.Black,
            HorizontalAlignment = HorizontalAlignment.Center });
        slip.Children.Add(new System.Windows.Controls.Image { Source = bitmap, Width = 290, Height = 290 });
        panel.Children.Add(slip);
        // Lấy cửa sổ chủ trước khi tạo hộp thoại: sau đăng nhập MainWindow có thể trống và WPF sẽ gán chính hộp thoại mới vào đó
        var owner = Application.Current.Windows.OfType<Window>().FirstOrDefault(x => x.IsActive)
            ?? Application.Current.Windows.OfType<Window>().FirstOrDefault(x => x.IsVisible);
        var dialog = new Window { Owner = owner, Content = panel, Title = "Vé gửi xe",
            SizeToContent = SizeToContent.WidthAndHeight, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var button = new System.Windows.Controls.Button { Padding = new Thickness(10) };
        var canClose = false;
        void CloseWith(bool result)
        {
            canClose = true;
            dialog.DialogResult = result;
        }

        if (ticket.Expires is not { } expires)
        {
            button.Content = "In vé QR • giữ phiếu bên người";
            button.Click += (_, _) =>
            {
                try
                {
                    var printer = new System.Windows.Controls.PrintDialog();
                    if (printer.ShowDialog() == true)
                    {
                        printer.PrintVisual(slip, "SmartPS");
                        CloseWith(true);
                    }
                }
                catch (Exception e) { MessageBox.Show(e.Message); }
            };
            panel.Children.Add(button);
            dialog.Closing += (_, e) => e.Cancel = !canClose && MessageBox.Show(dialog,
                "Chưa in vé cho khách. Vẫn đóng?", "Vé gửi xe", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes;
            return dialog.ShowDialog() == true;
        }

        button.Content = $"Đang chờ khách quét • hết hạn {expires.ToLocalTime():HH:mm:ss}";
        button.IsEnabled = false;
        button.Click += (_, _) => CloseWith(true);
        panel.Children.Add(button);
        var paper = new System.Windows.Controls.Button { Content = "Không quét được • chuyển sang vé giấy", Padding = new Thickness(8) };
        paper.Click += (_, _) => CloseWith(false);
        panel.Children.Add(paper);

        var checking = false;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += async (_, _) =>
        {
            if (checking || isReceived == null) return;
            checking = true;
            try
            {
                if (await isReceived())
                {
                    timer.Stop();
                    canClose = true;
                    button.Content = "✓ Khách đã nhận vé • nhắc khách lưu ảnh rồi đóng";
                    button.IsEnabled = true;
                    paper.Visibility = Visibility.Collapsed;
                }
                else if (DateTime.UtcNow > expires)
                {
                    button.Content = "Mã đã hết hạn • chuyển sang vé giấy bên dưới";
                }
            }
            catch (Exception e)
            {
                // Mất kết nối tạm thời: giữ hộp thoại và kiểm tra lại ở nhịp sau
                System.Diagnostics.Debug.WriteLine($"[GateControl]: {e.Message}");
            }
            finally { checking = false; }
        };
        dialog.Closing += (_, e) => e.Cancel = !canClose;
        dialog.Closed += (_, _) => timer.Stop();
        timer.Start();
        return dialog.ShowDialog() == true;
    }

    public AsyncRelayCommand RefreshActiveSessionsCommand { get; }

    public AsyncRelayCommand CancelVietQrPaymentCommand { get; }
    public AsyncRelayCommand RefreshVietQrStatusCommand { get; }
    public AsyncRelayCommand ConfirmPaymentReceivedCommand { get; }
    public RelayCommand CompletePaymentCommand { get; }
    public RelayCommand CopyAccountNumberCommand { get; }
    public RelayCommand CopyDescriptionCommand { get; }

    #endregion

    public GateControlViewModel(
        IOcrLicensePlateService ocrService,
        IGateControlService gateControlService,
        ICameraWatcherService cameraWatcherService,
        IDialogService dialogService,
        ILocalizationService localizationService,
        IAuthService authService,
        IPermissionService permissionService,
        IAudioAlertService? audioAlertService = null,
        IPaymentService? paymentService = null,
        IUserPreferencesStore? preferences = null,
        IOcrFeedbackService? ocrFeedbackService = null, ExitSecurity? security = null)
    {
        _preferences = preferences;
        _ocrFeedbackService = ocrFeedbackService;
        _ocrService = ocrService ?? throw new ArgumentNullException(nameof(ocrService));
        _gateControlService = gateControlService ?? throw new ArgumentNullException(nameof(gateControlService));
        _cameraWatcherService = cameraWatcherService ?? throw new ArgumentNullException(nameof(cameraWatcherService));
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
        _localizationService = localizationService ?? throw new ArgumentNullException(nameof(localizationService));
        _authService = authService ?? throw new ArgumentNullException(nameof(authService));
        _permissionService = permissionService ?? throw new ArgumentNullException(nameof(permissionService));
        _audioAlertService = audioAlertService ?? new SystemAudioAlertService();
        _paymentService = paymentService;

        // Chuỗi mặc định theo ngôn ngữ hiện tại; đổi ngôn ngữ thì làm mới các chuỗi tự ghép
        _inCustomerBadge = _visitorBadgeDefault = _localizationService.GetString("Str_Gate_Badge_Visitor");
        _inStatusMessage = _inReadyDefault = _localizationService.GetString("Str_GateUi_InReady");
        _outStatusMessage = _outReadyDefault = _localizationService.GetString("Str_GateUi_OutReady");
        _vietQrStatusText = _localizationService.GetString("Str_GateUi_QrCreatingStatus");
        RefreshPaymentMethodOptions();
        _localizationService.LanguageChanged += OnLanguageChanged;

        // Timer polling kiểm tra trạng thái thanh toán VietQR
        _vietQrPollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        _vietQrPollTimer.Tick += OnVietQrPollTick;

        // Lắng nghe sự kiện ảnh từ Camera Watcher
        _cameraWatcherService.ImageArrivedAtInLane += OnCameraImageIn;
        _cameraWatcherService.ImageArrivedAtOutLane += OnCameraImageOut;

        // Timer tự động đóng barrier sau 3 giây
        _barrierInTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _barrierInTimer.Tick += (s, e) =>
        {
            IsBarrierInOpen = false;
            _barrierInTimer.Stop();
        };

        _barrierOutTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _barrierOutTimer.Tick += (s, e) =>
        {
            IsBarrierOutOpen = false;
            _barrierOutTimer.Stop();
        };

        // Commands Tự động
        ToggleAutoModeCommand = new RelayCommand(() => IsAutoModeEnabled = !IsAutoModeEnabled);
        ToggleCameraWatcherCommand = new RelayCommand(() => IsCameraWatcherActive = !IsCameraWatcherActive);
        RunAutoSimulationCommand = new AsyncRelayCommand(ExecuteAutoSimulationAsync);

        // Commands Làn Vào
        SelectInImageCommand = new RelayCommand(ExecuteSelectInImage);
        QuickTestInCommand = new AsyncRelayCommand(ExecuteQuickTestInAsync);
        RunInOcrCommand = new AsyncRelayCommand(ExecuteRunInOcrAsync);
        ConfirmCheckInCommand = new AsyncRelayCommand(ExecuteConfirmCheckInAsync, () => !_isInRecorded && _permissionService.HasPermission(Permissions.ParkingCheckIn));
        ToggleBarrierInCommand = new RelayCommand(() => IsBarrierInOpen = !IsBarrierInOpen);

        // Commands Làn Ra
        SelectOutImageCommand = new RelayCommand(ExecuteSelectOutImage);
        SelectExitQrCommand = new AsyncRelayCommand(ExecuteSelectExitQrAsync);
        QuickTestOutCommand = new AsyncRelayCommand(ExecuteQuickTestOutAsync);
        RunOutOcrCommand = new AsyncRelayCommand(ExecuteRunOutOcrAsync);
        ConfirmCheckOutCommand = new AsyncRelayCommand(ExecuteConfirmCheckOutAsync, () => ExitCode.Length == 64 && _permissionService.HasPermission(Permissions.ParkingCheckOut));
        _security = security;
        ScanExitCommand = new AsyncRelayCommand(async () =>
        {
            if (IsAutoModeEnabled && ExitCode.Length == 64) await PerformCheckOutAsync(true);
        });
        HoldCommand = new AsyncRelayCommand(() => SecurityAction(ExitAction.Lock));
        ReissueCommand = new AsyncRelayCommand(() => SecurityAction(ExitAction.Reissue));
        LostCommand = new AsyncRelayCommand(() => SecurityAction(ExitAction.Request));
        ApproveCommand = new AsyncRelayCommand(() => SecurityAction(ExitAction.Approve), () => _permissionService.HasPermission(Permissions.IncidentManage));
        UnlockCommand = new AsyncRelayCommand(() => SecurityAction(ExitAction.Unlock), () => _permissionService.HasPermission(Permissions.IncidentManage));
        ExceptionExitCommand = new AsyncRelayCommand(ExecuteConfirmCheckOutAsync, () => _permissionService.HasPermission(Permissions.ParkingCheckOut));

        // Commands Thanh Toán VietQR
        CancelVietQrPaymentCommand = new AsyncRelayCommand(ExecuteCancelVietQrPaymentAsync);
        RefreshVietQrStatusCommand = new AsyncRelayCommand(ExecuteRefreshVietQrStatusAsync);
        ConfirmPaymentReceivedCommand = new AsyncRelayCommand(ExecuteConfirmPaymentReceivedAsync);
        CompletePaymentCommand = new RelayCommand(ExecuteCompletePayment);
        CopyAccountNumberCommand = new RelayCommand(() => CopyToClipboard(VietQrAccountNumber));
        CopyDescriptionCommand = new RelayCommand(() => CopyToClipboard(VietQrDescription));

        RefreshActiveSessionsCommand = new AsyncRelayCommand(LoadActiveSessionsAsync);

        RestorePreferences();

        _ = InitializeDataAsync();
    }

    /// <summary>Khôi phục các công tắc tự động / giám sát camera đã chọn lần trước, rồi bắt đầu lưu khi người dùng đổi.</summary>
    private void RestorePreferences()
    {
        if (_preferences == null) return;

        var saved = _preferences.Current;
        if (saved.GateAutoMode is { } autoMode) IsAutoModeEnabled = autoMode;
        if (saved.GateCameraWatcher is { } cameraWatcher) IsCameraWatcherActive = cameraWatcher;

        PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(IsAutoModeEnabled):
                    _preferences.Update(p => p.GateAutoMode = IsAutoModeEnabled);
                    break;
                case nameof(IsCameraWatcherActive):
                    _preferences.Update(p => p.GateCameraWatcher = IsCameraWatcherActive);
                    break;
            }
        };
    }

    private void OnCameraImageIn(string filePath)
    {
        Application.Current?.Dispatcher.InvokeAsync(async () =>
        {
            InImagePath = filePath;
            InAnnotatedImagePath = null;
            InCropImagePath = null;
            await ProcessInLanePipelineAsync(isAutoTrigger: true);
        });
    }

    private void OnCameraImageOut(string filePath)
    {
        Application.Current?.Dispatcher.InvokeAsync(async () =>
        {
            OutImagePath = filePath;
            OutAnnotatedImagePath = null;
            OutCropImagePath = null;
            await ProcessOutLanePipelineAsync(isAutoTrigger: true);
        });
    }

    private async Task InitializeDataAsync()
    {
        try
        {
            var types = await _gateControlService.GetVehicleTypesAsync();
            VehicleTypes.Clear();
            foreach (var t in types)
            {
                VehicleTypes.Add(t);
            }
            InSelectedVehicleType = VehicleTypes.FirstOrDefault();

            await LoadActiveSessionsAsync();

            // Kiểm tra Engine OCR để hiển thị trạng thái thật trên giao diện
            try
            {
                IsOcrEngineAvailable = await _ocrService.EnsureEngineStartedAsync();
            }
            catch
            {
                IsOcrEngineAvailable = false;
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[GateControlViewModel Init Error]: {ex.Message}");
        }
    }

    public async Task LoadActiveSessionsAsync()
    {
        try
        {
            var sessions = await _gateControlService.GetActiveSessionsAsync();
            ActiveSessions.Clear();
            foreach (var s in sessions)
            {
                ActiveSessions.Add(s);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[GateControlViewModel LoadActiveSessions Error]: {ex.Message}");
        }
    }

    #region Làn Vào Methods & Auto Pipeline

    private void ExecuteSelectInImage()
    {
        var filePath = _dialogService.ShowOpenFileDialog(
            filter: _localizationService.GetString("Msg_GateUi_ImageFilter"),
            title: _localizationService.GetString("Str_GateUi_PickInTitle"));

        if (!string.IsNullOrEmpty(filePath))
        {
            InImagePath = filePath;
            InAnnotatedImagePath = null;
            InCropImagePath = null;
            _ = ProcessInLanePipelineAsync(isAutoTrigger: IsAutoModeEnabled);
        }
    }

    private async Task ExecuteQuickTestInAsync()
    {
        var sampleImage = FindSampleImage();
        if (string.IsNullOrEmpty(sampleImage) || !File.Exists(sampleImage))
        {
            _dialogService.ShowWarning(_localizationService.GetString("Msg_GateUi_NoSampleImage"));
            return;
        }

        InImagePath = sampleImage;
        InAnnotatedImagePath = null;
        InCropImagePath = null;
        await ProcessInLanePipelineAsync(isAutoTrigger: IsAutoModeEnabled);
    }

    private async Task ExecuteRunInOcrAsync()
    {
        await ProcessInLanePipelineAsync(isAutoTrigger: false);
    }

    /// <summary>
    /// Pipeline Làn Vào: Tự động chạy OCR -> Nhận diện biển số -> Check-in -> Mở barrier nếu bật Auto Mode
    /// </summary>
    public async Task<bool> ProcessInLanePipelineAsync(bool isAutoTrigger)
    {
        if (string.IsNullOrEmpty(InImagePath) || !File.Exists(InImagePath))
        {
            if (!isAutoTrigger) _dialogService.ShowWarning(_localizationService.GetString("Msg_GateUi_PickInImageFirst"));
            return false;
        }

        try
        {
            IsInOcrBusy = true;
            SetInRecorded(false);
            InStatusMessage = _localizationService.GetString("Msg_GateUi_InOcrRunning");

            var response = await _ocrService.RecognizePlateAsync(InImagePath);
            if (response.IsSuccess && response.Plates.Any())
            {
                var plate = response.Plates.First();
                InPlateText = plate.PlateText;
                InConfidence = plate.OcrConfidence > 0 ? plate.OcrConfidence : plate.DetectionConfidence;
                InProcessingTimeMs = response.TotalMilliseconds;

                _lastInOcrPlate = plate.PlateText;
                _lastInOcrConfidence = InConfidence;
                _lastInOcrImagePath = InImagePath;

                InAnnotatedImagePath = !string.IsNullOrEmpty(response.OutputImage) && File.Exists(response.OutputImage)
                    ? response.OutputImage
                    : InImagePath;

                InCropImagePath = !string.IsNullOrEmpty(plate.CropPath) && File.Exists(plate.CropPath)
                    ? plate.CropPath
                    : null;

                var isVehicleTypeKnown = await ResolveInVehicleTypeAsync(plate);

                if (IsInLowConfidence)
                {
                    InStatusMessage = _localizationService.GetString("Msg_GateUi_InLowConfidence", InPlateText, InConfidenceFormatted);
                    _audioAlertService.PlayWarningAlert();
                    return true;
                }

                InStatusMessage = _localizationService.GetString("Msg_GateUi_InRecognized", InPlateText, InConfidenceFormatted, InProcessingTimeMs);

                // NẾU BẬT CHẾ ĐỘ TỰ ĐỘNG -> TỰ ĐỘNG XÁC NHẬN XE VÀO & MỞ BARRIER!
                if (isAutoTrigger || IsAutoModeEnabled)
                {
                    // Không rõ loại xe thì không tự cho vào, tránh ghi sai loại và tính sai phí
                    if (!isVehicleTypeKnown)
                    {
                        InStatusMessage = _localizationService.GetString("Msg_GateUi_InNeedVehicleType", InPlateText);
                        _audioAlertService.PlayWarningAlert();
                        return false;
                    }

                    InStatusMessage = _localizationService.GetString("Msg_GateUi_InAutoSaving", InPlateText);
                    await Task.Delay(200); // Đệm mượt hiệu ứng
                    var checkInSuccess = await PerformCheckInAsync(silent: true);
                    return checkInSuccess;
                }
                return true;
            }
            else
            {
                InSelectedVehicleType = null;
                InStatusMessage = _localizationService.GetString("Msg_GateUi_InNotRecognized", response.Error?.Message ?? _localizationService.GetString("Str_GateUi_NoPlateDetected"));
                if (!isAutoTrigger) _dialogService.ShowWarning(InStatusMessage);
                return false;
            }
        }
        catch (Exception ex)
        {
            InStatusMessage = _localizationService.GetString("Msg_GateUi_InOcrError", ex.Message);
            if (!isAutoTrigger) _dialogService.ShowError(InStatusMessage);
            return false;
        }
        finally
        {
            IsInOcrBusy = false;
        }
    }

    /// <summary>
    /// Chọn loại xe cho lượt vào: ưu tiên loại đã đăng ký (cư dân, vé tháng), sau đó tới loại do bộ nhận dạng trả về.
    /// Trả về false khi chưa xác định được và cần nhân viên chọn.
    /// </summary>
    private async Task<bool> ResolveInVehicleTypeAsync(OcrPlateItem plate)
    {
        var classification = await _gateControlService.ClassifyVehicleAsync(plate.PlateText);
        ApplyInClassification(classification);

        if (classification.Category == VehicleCategory.Blacklisted) return true;

        var registeredTypeId = classification.Ticket?.VehicleTypeId ?? classification.Owner?.VehicleTypeId ?? 0;
        if (registeredTypeId > 0 && VehicleTypes.Any(v => v.VehicleTypeId == registeredTypeId)) return true;

        var detectedTypeId = plate.VehicleConfidence < VehicleTypeConfidenceThreshold ? 0 : plate.VehicleType switch
        {
            "motorcycle" => MotorcycleTypeId,
            "car" => CarTypeId,
            _ => 0
        };
        var detectedType = VehicleTypes.FirstOrDefault(v => v.VehicleTypeId == detectedTypeId);

        // Không rõ loại xe thì để trống, không giữ loại của xe trước, để nhân viên bắt buộc chọn
        InSelectedVehicleType = detectedType;
        return detectedType != null;
    }

    private VehicleCategory _inCategory = VehicleCategory.Visitor;

    private async Task CheckMonthlyPassInAsync(string plate)
    {
        if (string.IsNullOrWhiteSpace(plate))
        {
            _inCategory = VehicleCategory.Visitor;
            InCustomerBadge = _localizationService.GetString("Str_Gate_Badge_Visitor");
            IsMonthlyTicketIn = false;
            return;
        }

        var classification = await _gateControlService.ClassifyVehicleAsync(plate);
        ApplyInClassification(classification);
        await SuggestSlotInAsync();
    }

    private void ApplyInClassification(VehicleClassification classification)
    {
        _inCategory = classification.Category;
        IsMonthlyTicketIn = classification.IsMonthlyPass;

        var owner = classification.Owner;
        var ticket = classification.Ticket;
        var name = owner?.OwnerName ?? string.Empty;
        var ticketUntil = ticket == null
            ? string.Empty
            : LiveText.Compose($" · {_localizationService.GetString("Str_Gate_Badge_TicketUntil", ticket.EndDateUtc.ToLocalTime().ToString("dd/MM/yyyy"))}");

        switch (classification.Category)
        {
            case VehicleCategory.Blacklisted:
                InCustomerBadge = _localizationService.GetString("Str_Gate_Badge_Blacklisted", classification.Blacklist?.Reason ?? string.Empty);
                return;
            case VehicleCategory.Resident:
                InCustomerBadge = LiveText.Compose($"{_localizationService.GetString("Str_Gate_Badge_Resident", name, owner?.ApartmentCode ?? string.Empty)}{ticketUntil}");
                break;
            case VehicleCategory.MonthlyPass:
                InCustomerBadge = _localizationService.GetString("Str_Gate_Badge_MonthlyPass", name, ticket!.EndDateUtc.ToLocalTime().ToString("dd/MM/yyyy"));
                break;
            default:
                InCustomerBadge = _localizationService.GetString("Str_Gate_Badge_Visitor");
                break;
        }

        if (classification.Warning == ClassificationWarning.CustomerLocked)
        {
            InCustomerBadge = LiveText.Compose($"{InCustomerBadge} ({_localizationService.GetString("Str_Gate_Badge_CustomerLocked")})");
        }
        else if (classification.Warning == ClassificationWarning.TicketVehicleTypeMismatch)
        {
            InCustomerBadge = LiveText.Compose($"{InCustomerBadge} ({_localizationService.GetString("Str_Gate_Badge_TicketVehicleTypeMismatch")})");
        }

        var typeId = ticket?.VehicleTypeId ?? owner?.VehicleTypeId ?? 0;
        if (typeId > 0 && VehicleTypes.Any(v => v.VehicleTypeId == typeId))
        {
            InSelectedVehicleType = VehicleTypes.First(v => v.VehicleTypeId == typeId);
        }
    }

    private async Task SuggestSlotInAsync()
    {
        if (InSelectedVehicleType == null)
        {
            InSuggestedSlotCode = null;
            return;
        }

        var slot = await _gateControlService.SuggestAvailableSlotAsync(InSelectedVehicleType.VehicleTypeId, _inCategory);
        InSuggestedSlotCode = slot?.SlotCode ?? _localizationService.GetString("Str_GateUi_FreeSlot");
    }

    private string LocalizeCheckInFailure(GateCheckInResult result)
    {
        if (result.IsPermissionDenied) return _localizationService.GetString("Msg_Auth_PermissionDenied");

        var group = _localizationService.GetString(result.Category switch
        {
            VehicleCategory.Resident => "Str_Gate_Group_Resident",
            VehicleCategory.MonthlyPass => "Str_Gate_Group_MonthlyPass",
            _ => "Str_Gate_Group_Visitor"
        });

        return result.RejectReason switch
        {
            CheckInRejectReason.Blacklisted => _localizationService.GetString("Msg_Gate_BlacklistBlocked", result.BlacklistReason ?? string.Empty),
            CheckInRejectReason.NoSlotAvailable => _localizationService.GetString("Msg_Gate_NoSlotFor", group),
            CheckInRejectReason.SlotNotFound => _localizationService.GetString("Msg_Gate_SlotNotFound"),
            CheckInRejectReason.SlotVehicleTypeMismatch => _localizationService.GetString("Msg_Gate_SlotVehicleTypeMismatch"),
            CheckInRejectReason.SlotAudienceNotAllowed => _localizationService.GetString("Msg_Gate_SlotAudienceNotAllowed"),
            CheckInRejectReason.SlotNotAvailable => _localizationService.GetString("Msg_Gate_SlotNotAvailable"),
            CheckInRejectReason.PlateInvalid => _localizationService.GetString("Msg_Gate_PlateInvalid"),
            CheckInRejectReason.ClassificationFailed => _localizationService.GetString("Msg_Gate_ClassificationFailed"),
            CheckInRejectReason.AlreadyInside => _localizationService.GetString("Msg_Gate_AlreadyInside"),
            CheckInRejectReason.EmptyPlate => _localizationService.GetString("Msg_Gate_EmptyPlate"),
            _ => _localizationService.GetString("Msg_Gate_CheckInFailed")
        };
    }

    private string BuildCheckInWarning(GateCheckInResult result)
    {
        var parts = new List<string>();
        if (result.TicketVehicleTypeMismatchWarning)
        {
            parts.Add(_localizationService.GetString("Str_Gate_Badge_TicketVehicleTypeMismatch"));
        }

        if (result.CustomerLockedWarning)
        {
            parts.Add(_localizationService.GetString("Str_Gate_Badge_CustomerLocked"));
        }

        return LiveText.Join("; ", parts);
    }

    private string LocalizeCheckInSuccess(GateCheckInResult result) => _localizationService.GetString(result.Category switch
    {
        VehicleCategory.Resident => "Msg_Gate_CheckInResident",
        VehicleCategory.MonthlyPass => "Msg_Gate_CheckInMonthly",
        _ => "Msg_Gate_CheckInVisitor"
    });

    private async Task ExecuteConfirmCheckInAsync()
    {
        await PerformCheckInAsync(silent: false);
    }

    private async Task<bool> PerformCheckInAsync(bool silent)
    {
        if (string.IsNullOrWhiteSpace(InPlateText))
        {
            if (!silent) _dialogService.ShowWarning(_localizationService.GetString("Msg_GateUi_EnterPlateIn"));
            return false;
        }

        if (InSelectedVehicleType == null)
        {
            if (!silent) _dialogService.ShowWarning(_localizationService.GetString("Msg_GateUi_PickVehicleType"));
            return false;
        }

        var request = new GateCheckInRequest
        {
            LicensePlate = InPlateText.Trim(),
            ImagePath = InAnnotatedImagePath ?? InImagePath,
            CropImagePath = InCropImagePath,
            VehicleTypeId = InSelectedVehicleType.VehicleTypeId,
            CreatedByUserId = _authService.CurrentUser?.UserId
        };

        var result = await _gateControlService.ProcessCheckInAsync(request);
        if (result.Success)
        {
            SetInRecorded(true);
            var checkInLocalTime = result.Session?.CheckInTimeLocal ?? DateTime.Now;
            LastInTimeFormatted = checkInLocalTime.ToString("dd/MM/yyyy HH:mm:ss");
            LastInTicketCode = result.Session?.TicketCode ?? string.Empty;
            LastInSlotCode = result.AssignedSlotCode ?? _localizationService.GetString("Str_GateUi_FreeSlot");

            InStatusMessage = _localizationService.GetString("Msg_GateUi_InSuccess", InPlateText, LastInTimeFormatted, LastInTicketCode, LastInSlotCode);

            var warning = BuildCheckInWarning(result);
            if (warning.Length > 0)
            {
                InStatusMessage = LiveText.Compose($"{InStatusMessage} | ⚠ {warning}");
            }

            if (result.Session is { IsMonthlyPass: false } entered)
            {
                try
                {
                    var slip = await _security!.ActAsync(request.CreatedByUserId ?? 0, entered.SessionId,
                        PaperTicket ? ExitAction.Paper : ExitAction.Claim, "");
                    var delivered = DisplayTicket(slip!, () => _security.HasReceivedAsync(entered.SessionId));
                    if (slip!.Expires != null)
                    {
                        if (await _security.HasReceivedAsync(entered.SessionId)) delivered = true;
                        else
                        {
                            var paper = await _security.ActAsync(request.CreatedByUserId ?? 0, entered.SessionId, ExitAction.Paper, "");
                            delivered = DisplayTicket(paper!);
                        }
                    }
                    if (!delivered) throw new InvalidOperationException("Chưa in vé QR");
                }
                catch (Exception e)
                {
                    _dialogService.ShowError("Đã lưu phiên nhưng chưa giao vé. Cần xử lý tại quầy. " + e.Message);
                    return false;
                }
            }
            // Mở barrier làn vào 3 giây
            IsBarrierInOpen = true;
            _barrierInTimer.Stop();
            _barrierInTimer.Start();

            // Lưu mẫu ảnh & biển số nếu nhân viên sửa lại hoặc độ tin cậy OCR thấp (< 80%)
            if (_ocrFeedbackService != null && !string.IsNullOrWhiteSpace(_lastInOcrPlate))
            {
                await _ocrFeedbackService.RecordCorrectionAsync("IN", _lastInOcrImagePath, _lastInOcrPlate, _lastInOcrConfidence, request.LicensePlate);
                _lastInOcrPlate = null;
                _lastInOcrImagePath = null;
                _lastInOcrConfidence = 0;
            }

            // Phát âm thanh báo hiệu xe vào
            PlayNotificationSound();

            await LoadActiveSessionsAsync();

            if (!silent)
            {
                if (warning.Length > 0)
                {
                    _dialogService.ShowWarning(LocalizeCheckInSuccess(result) + Environment.NewLine + warning);
                }
                else
                {
                    _dialogService.ShowSuccess(LocalizeCheckInSuccess(result));
                }
            }
            return true;
        }
        else
        {
            var denyMessage = LocalizeCheckInFailure(result);
            InStatusMessage = LiveText.Compose($"🔴 [{_localizationService.GetString("Str_GateUi_TagInDenied")}] {denyMessage}");
            if (!silent) _dialogService.ShowError(denyMessage);
            return false;
        }
    }

    #endregion

    #region Làn Ra Methods & Auto Pipeline

    /// <summary>Chọn ảnh vé đã lưu, đọc mã lấy xe trong ảnh rồi điền như khi quét.</summary>
    private async Task ExecuteSelectExitQrAsync()
    {
        var path = _dialogService.ShowOpenFileDialog(title: _localizationService.GetString("Str_GateUi_PickQrTip"));
        if (string.IsNullOrEmpty(path)) return;

        string? text;
        try
        {
            text = await Task.Run(() => QrImageReader.Read(path));
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or System.Runtime.InteropServices.COMException
            or UnauthorizedAccessException or FileFormatException)
        {
            text = null;
        }

        var isCode = text is { Length: 64 } && text.All(Uri.IsHexDigit);
        if (!isCode)
        {
            OutStatusMessage = _localizationService.GetString(text == null ? "Msg_GateUi_QrNotFound"
                : text.Contains("/receive-ticket#", StringComparison.Ordinal) ? "Msg_GateUi_QrIsClaimLink" : "Msg_GateUi_QrNotExitCode");
            _dialogService.ShowWarning(OutStatusMessage);
            return;
        }

        // Chọn lại đúng ảnh cũ vẫn phải kiểm tra lại từ đầu
        ExitCode = "";
        ExitCode = text!.ToUpperInvariant();
    }

    private void ExecuteSelectOutImage()
    {
        var filePath = _dialogService.ShowOpenFileDialog(
            filter: _localizationService.GetString("Msg_GateUi_ImageFilter"),
            title: _localizationService.GetString("Str_GateUi_PickOutTitle"));

        if (!string.IsNullOrEmpty(filePath))
        {
            OutImagePath = filePath;
            OutAnnotatedImagePath = null;
            OutCropImagePath = null;
            _ = ProcessOutLanePipelineAsync(isAutoTrigger: IsAutoModeEnabled);
        }
    }

    private async Task ExecuteQuickTestOutAsync()
    {
        var sampleImage = FindSampleImage();
        if (string.IsNullOrEmpty(sampleImage) || !File.Exists(sampleImage))
        {
            _dialogService.ShowWarning(_localizationService.GetString("Msg_GateUi_NoSampleImage"));
            return;
        }

        OutImagePath = sampleImage;
        OutAnnotatedImagePath = null;
        OutCropImagePath = null;
        await ProcessOutLanePipelineAsync(isAutoTrigger: IsAutoModeEnabled);
    }

    private async Task ExecuteRunOutOcrAsync()
    {
        await ProcessOutLanePipelineAsync(isAutoTrigger: false);
    }

    /// <summary>
    /// Pipeline Làn Ra: Tự động chạy OCR -> Khớp phiên vào -> Tính cước -> Tự động xuất bãi & Mở barrier nếu bật Auto Mode
    /// </summary>
    public async Task<bool> ProcessOutLanePipelineAsync(bool isAutoTrigger)
    {
        if (string.IsNullOrEmpty(OutImagePath) || !File.Exists(OutImagePath))
        {
            if (!isAutoTrigger) _dialogService.ShowWarning(_localizationService.GetString("Msg_GateUi_PickOutImageFirst"));
            return false;
        }

        try
        {
            IsOutOcrBusy = true;
            OutStatusMessage = _localizationService.GetString("Msg_GateUi_OutOcrRunning");

            var response = await _ocrService.RecognizePlateAsync(OutImagePath);
            if (response.IsSuccess && response.Plates.Any())
            {
                var plate = response.Plates.First();
                OutPlateText = plate.PlateText;
                _isOutPlateFromCode = false;
                OutConfidence = plate.OcrConfidence > 0 ? plate.OcrConfidence : plate.DetectionConfidence;
                OutProcessingTimeMs = response.TotalMilliseconds;

                _lastOutOcrPlate = plate.PlateText;
                _lastOutOcrConfidence = OutConfidence;
                _lastOutOcrImagePath = OutImagePath;

                OutAnnotatedImagePath = !string.IsNullOrEmpty(response.OutputImage) && File.Exists(response.OutputImage)
                    ? response.OutputImage
                    : OutImagePath;

                OutCropImagePath = !string.IsNullOrEmpty(plate.CropPath) && File.Exists(plate.CropPath)
                    ? plate.CropPath
                    : null;

                // Đối soát phiên gửi
                await MatchSessionOutAsync(OutPlateText);

                if (IsOutLowConfidence)
                {
                    OutStatusMessage = _localizationService.GetString("Msg_GateUi_OutLowConfidence", OutPlateText, OutConfidenceFormatted);
                    _audioAlertService.PlayWarningAlert();
                    return true;
                }

                OutStatusMessage = _localizationService.GetString("Msg_GateUi_OutRecognized", OutPlateText, OutConfidenceFormatted, OutProcessingTimeMs);

                if (MatchedSession != null)
                    OutStatusMessage = MatchedSession.SecurityHold == null ? "Chờ quét QR lấy xe" : "XE ĐANG KHÓA • " + MatchedSession.SecurityHold;
                if (MatchedSession is not { SecurityHold: not null }) ShowCodeResult();
                return true;
            }
            else
            {
                OutStatusMessage = _localizationService.GetString("Msg_GateUi_OutNotRecognized", response.Error?.Message ?? _localizationService.GetString("Str_GateUi_NoPlateDetected"));
                if (!isAutoTrigger) _dialogService.ShowWarning(OutStatusMessage);
                return false;
            }
        }
        catch (Exception ex)
        {
            OutStatusMessage = _localizationService.GetString("Msg_GateUi_OutOcrError", ex.Message);
            if (!isAutoTrigger) _dialogService.ShowError(OutStatusMessage);
            return false;
        }
        finally
        {
            IsOutOcrBusy = false;
        }
    }

    private async Task MatchSessionOutAsync(string plate, long? expectedVersion = null)
    {
        var version = expectedVersion ?? Interlocked.Increment(ref _outLaneVersion);

        if (string.IsNullOrWhiteSpace(plate))
        {
            IsPlateMatched = MatchedSession == null ? null : false;
            if (MatchedSession == null)
            {
                DurationFormatted = "--:--";
                CalculatedFee = 0;
            }
            return;
        }

        // Nếu người dùng đã chọn một xe trong danh sách, KHÔNG thay MatchedSession
        // bằng kết quả OCR. Khi đó biển OCR phải được so sánh với xe đã chọn.
        if (MatchedSession != null && SelectedActiveSession != null &&
            MatchedSession.SessionId == SelectedActiveSession.SessionId)
        {
            EvaluatePlateMatch();
            OutStatusMessage = IsPlateMatched == true
                ? _localizationService.GetString("Msg_GateUi_PlateMatchedNamed", MatchedSession.LicensePlate)
                : _localizationService.GetString("Msg_GateUi_PlateMismatchNamed", MatchedSession.LicensePlate, plate);
            return;
        }

        // Chưa chọn xe thủ công: dùng biển OCR để tìm phiên đang gửi.
        var calcResult = await _gateControlService.CalculateCheckOutAsync(plate);
        if (version != Volatile.Read(ref _outLaneVersion) || _suppressOutLaneSync)
        {
            return;
        }

        if (calcResult.Success && calcResult.ActiveSession != null)
        {
            MatchedSession = calcResult.ActiveSession;
            DurationFormatted = calcResult.DurationFormatted;
            CalculatedFee = calcResult.TotalFee;
            IsMonthlyTicketOut = calcResult.IsMonthlyTicket;
            FeeDetails = calcResult.FeeDetails;
            SyncDefaultPaymentMethod(calcResult.TotalFee, calcResult.IsMonthlyTicket);
            EvaluatePlateMatch();
            OutStatusMessage = calcResult.Message;
        }
        else
        {
            MatchedSession = null;
            IsPlateMatched = false;
            DurationFormatted = "--:--";
            CalculatedFee = 0;
            FeeDetails = string.Empty;
            OutStatusMessage = calcResult.Message;
        }
    }

    private void EvaluatePlateMatch()
    {
        if (MatchedSession == null || string.IsNullOrWhiteSpace(OutPlateText))
        {
            IsPlateMatched = null;
            return;
        }

        var normIn = Normalize(MatchedSession.LicensePlate);
        var normOut = Normalize(OutPlateText);

        IsPlateMatched = string.Equals(normIn, normOut, StringComparison.OrdinalIgnoreCase);
    }

    private static string Normalize(string? text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        return System.Text.RegularExpressions.Regex.Replace(text, @"[^a-zA-Z0-9]", "").ToUpperInvariant();
    }

    private async Task LoadSessionToOutLaneAsync(ParkingSession session)
    {
        _outLaneCts?.Cancel();
        var version = Interlocked.Increment(ref _outLaneVersion);

        // Chỉ nạp xe được chọn làm xe cần đối soát.
        // Không ghi đè OutPlateText vì đây phải là biển số thực tế nhận từ OCR làn ra.
        MatchedSession = session;

        var calcResult = await _gateControlService.CalculateCheckOutAsync(session.LicensePlate);
        if (version != Volatile.Read(ref _outLaneVersion) || _suppressOutLaneSync)
        {
            return;
        }

        if (calcResult.Success && calcResult.ActiveSession != null)
        {
            MatchedSession = calcResult.ActiveSession;
            DurationFormatted = calcResult.DurationFormatted;
            CalculatedFee = calcResult.TotalFee;
            IsMonthlyTicketOut = calcResult.IsMonthlyTicket;
            FeeDetails = calcResult.FeeDetails;
            SyncDefaultPaymentMethod(calcResult.TotalFee, calcResult.IsMonthlyTicket);
        }

        EvaluatePlateMatch();

        if (string.IsNullOrWhiteSpace(OutPlateText))
        {
            OutStatusMessage = _localizationService.GetString("Msg_GateUi_SessionSelected", session.LicensePlate);
        }
        else if (IsPlateMatched == true)
        {
            OutStatusMessage = _localizationService.GetString("Msg_GateUi_PlateMatchedSession", session.LicensePlate);
        }
        else
        {
            OutStatusMessage = _localizationService.GetString("Msg_GateUi_PlateMismatchSession", session.LicensePlate, OutPlateText);
        }

        ShowCodeResult();
    }

    private async Task ExecuteConfirmCheckOutAsync()
    {
        await PerformCheckOutAsync(silent: false);
    }

    private async Task<bool> PerformCheckOutAsync(bool silent)
    {
        var sessionSnapshot = MatchedSession;
        if (sessionSnapshot == null)
        {
            if (!silent) _dialogService.ShowWarning(_localizationService.GetString("Msg_GateUi_NoSessionToCheckOut"));
            return false;
        }

        if (string.IsNullOrWhiteSpace(OutPlateText))
        {
            OutStatusMessage = _localizationService.GetString("Msg_GateUi_PlateOutMissing");
            if (!silent) _dialogService.ShowWarning(OutStatusMessage);
            return false;
        }

        if (_codePlate != null && !IsCodeOf(sessionSnapshot))
        {
            OutStatusMessage = _localizationService.GetString("Msg_GateUi_CodeMismatch", _codePlate, sessionSnapshot.LicensePlate);
            if (!silent) _dialogService.ShowWarning(OutStatusMessage);
            return false;
        }

        // Biển số làn ra bắt buộc phải khớp với biển số lúc vào.
        if (IsPlateMatched != true)
        {
            var message = _localizationService.GetString("Msg_GateUi_PlateMismatchBlock", sessionSnapshot.LicensePlate, OutPlateText);
            OutStatusMessage = LiveText.Compose($"🔴 [{_localizationService.GetString("Str_GateUi_TagOutDenied")}] {message}");
            if (!silent) _dialogService.ShowWarning(message);
            return false;
        }

        var inTimeStr = sessionSnapshot.CheckInTimeLocal.ToString("dd/MM/yyyy HH:mm:ss");
        var durationStr = DurationFormatted;

        var observed = OutPlateText;
        var scanned = ExitCode;
        if (CalculatedFee > 0 && _security != null && (SelectedPaymentMethod == PaymentMethod.VietQR || silent))
        {
            var check = await _security.BeforePaymentAsync(sessionSnapshot.SessionId, _authService.CurrentUser?.UserId ?? 0, scanned);
            if (MatchedSession != sessionSnapshot || observed != OutPlateText || scanned != ExitCode) return false;
            if (check.Error != null)
            {
                OutStatusMessage = check.Error;
                return false;
            }
            if (!check.Paid)
            {
                if (SelectedPaymentMethod == PaymentMethod.VietQR) return await InitiateVietQrPaymentAsync(silent);
                OutStatusMessage = "Xác nhận đã thu tiền để cho xe ra";
                return false;
            }
        }
        if (silent && !IsAutoModeEnabled) return false;

        var request = new GateCheckOutRequest
        {
            ObservedPlate = observed, ExitCode = scanned, Automatic = silent,
            SessionId = sessionSnapshot.SessionId,
            ActorUserId = _authService.CurrentUser?.UserId ?? 0,
            CheckOutImagePath = OutAnnotatedImagePath ?? OutImagePath,
            PaymentMethod = SelectedPaymentMethod,
            TotalFee = CalculatedFee
        };

        var result = await _gateControlService.CompleteCheckOutAsync(request);
        if (result.Success)
        {
            // Nguồn chân lý duy nhất: lấy biển số, tiền và phương thức từ phiên vừa hoàn tất trong DB
            var completed = result.CompletedSession;
            var completedPlate = completed?.LicensePlate ?? sessionSnapshot.LicensePlate;
            var completedFee = completed?.TotalFee ?? request.TotalFee;
            var completedFeeStr = LiveText.Of(() => Money.FormatWithVnd(completedFee));
            var completedMethod = completed?.PaymentMethod ?? (completedFee <= 0 ? PaymentMethod.Free : request.PaymentMethod);
            var completedMethodStr = GetPaymentMethodDisplayName(completedMethod);
            var outTimeStr = (completed?.CheckOutTimeLocal ?? DateTime.Now).ToString("dd/MM/yyyy HH:mm:ss");

            OutStatusMessage = _localizationService.GetString("Msg_GateUi_OutSuccess", completedPlate, inTimeStr, outTimeStr, durationStr, completedFeeStr, completedMethodStr);

            // Mở barrier làn ra 3 giây
            IsBarrierOutOpen = true;
            _barrierOutTimer.Stop();
            _barrierOutTimer.Start();

            // Lưu mẫu ảnh & biển số nếu nhân viên sửa lại hoặc độ tin cậy OCR thấp (< 80%)
            if (_ocrFeedbackService != null && !string.IsNullOrWhiteSpace(_lastOutOcrPlate))
            {
                await _ocrFeedbackService.RecordCorrectionAsync("OUT", _lastOutOcrImagePath, _lastOutOcrPlate, _lastOutOcrConfidence, completedPlate);
                _lastOutOcrPlate = null;
                _lastOutOcrImagePath = null;
                _lastOutOcrConfidence = 0;
            }

            // Âm báo xuất bãi
            PlayNotificationSound();

            // Reset Làn Ra trước khi tải lại danh sách để không bị SelectionChanged ghi đè phiên khác
            _suppressOutLaneSync = true;
            try
            {
                _outLaneCts?.Cancel();
                Interlocked.Increment(ref _outLaneVersion);

                ExitCode = "";
                _isOutPlateFromCode = false;
                SelectedActiveSession = null;
                MatchedSession = null;
                OutPlateText = string.Empty;
                OutImagePath = null;
                OutAnnotatedImagePath = null;
                OutCropImagePath = null;
                IsPlateMatched = null;
                IsMonthlyTicketOut = false;
                CalculatedFee = 0;
                DurationFormatted = "--:--";
                FeeDetails = string.Empty;

                await LoadActiveSessionsAsync();
            }
            finally
            {
                _suppressOutLaneSync = false;
            }

            if (!silent)
            {
                _dialogService.ShowSuccess(_localizationService.GetString("Msg_GateUi_OutSuccessDialog", completedPlate, completedFeeStr));
            }

            return true;
        }
        else
        {
            var denyMessage = result.IsPermissionDenied ? _localizationService.GetString("Msg_Auth_PermissionDenied") : result.Message;
            OutStatusMessage = LiveText.Compose($"🔴 [{_localizationService.GetString("Str_GateUi_TagOutDenied")}] {denyMessage}");
            if (!silent) _dialogService.ShowError(denyMessage);
            return false;
        }
    }

    private async Task<bool> InitiateVietQrPaymentAsync(bool silent)
    {
        if (MatchedSession == null) return false;
        if (_paymentService == null)
        {
            if (!silent) _dialogService.ShowError(_localizationService.GetString("Msg_GateUi_QrNotConfigured"));
            return false;
        }

        IsVietQrModalOpen = true;
        IsVietQrLoading = true;
        IsVietQrPaidSuccess = false;
        VietQrImageSource = null;
        VietQrStatusText = _localizationService.GetString("Msg_GateUi_QrConnecting");
        VietQrAmount = CalculatedFee;

        try
        {
            var req = new CreatePaymentRequest
            {
                SessionId = MatchedSession.SessionId,
                ActorUserId = _authService.CurrentUser?.UserId ?? 0,
                CheckoutImagePath = OutAnnotatedImagePath ?? OutImagePath
            };

            var result = await _paymentService.CreatePaymentAsync(req);
            if (!result.Success)
            {
                IsVietQrModalOpen = false;
                IsVietQrLoading = false;
                var denyMessage = result.IsPermissionDenied ? _localizationService.GetString("Msg_Auth_PermissionDenied") : result.Message;
                OutStatusMessage = LiveText.Compose($"🔴 [{_localizationService.GetString("Str_GateUi_TagQrCreateError")}] {denyMessage}");
                if (!silent) _dialogService.ShowError(denyMessage);
                return false;
            }

            VietQrPaymentId = result.PaymentId;
            VietQrTransactionReference = result.TransactionReference;
            VietQrAmount = result.Amount;
            VietQrDescription = result.Description;
            VietQrAccountNumber = !string.IsNullOrWhiteSpace(result.AccountNumber) ? result.AccountNumber : VietQrGenerator.DefaultAccountNumber;
            VietQrAccountName = !string.IsNullOrWhiteSpace(result.AccountName) ? result.AccountName : VietQrGenerator.DefaultAccountName;
            VietQrBankName = !string.IsNullOrWhiteSpace(result.BankCode) ? result.BankCode : VietQrGenerator.DefaultBankName;
            VietQrStatusText = _localizationService.GetString("Msg_GateUi_QrWaiting");

            if (result.QrImagePng != null && result.QrImagePng.Length > 0)
            {
                VietQrImageSource = LoadBitmapFromBytes(result.QrImagePng);
            }

            IsVietQrLoading = false;
            _vietQrPollCount = 0;
            _vietQrPollTimer.Stop();
            _vietQrPollTimer.Start();
            return true;
        }
        catch (Exception ex)
        {
            IsVietQrModalOpen = false;
            IsVietQrLoading = false;
            OutStatusMessage = LiveText.Compose($"🔴 [{_localizationService.GetString("Str_GateUi_TagPaymentError")}] {ex.Message}");
            if (!silent) _dialogService.ShowError(ex.Message);
            return false;
        }
    }

    /// <summary>
    /// Đổi ngôn ngữ hoặc tỷ giá: mọi câu đang hiện ở hai làn (trạng thái, nhóm khách, chi tiết phí, QR) đổi theo.
    /// </summary>
    private void OnLanguageChanged()
    {
        string Swap(string current, string key, ref string previousDefault)
        {
            var next = _localizationService.GetString(key);
            var result = current == previousDefault ? next : current;
            previousDefault = next;
            return result;
        }

        InStatusMessage = Swap(InStatusMessage, "Str_GateUi_InReady", ref _inReadyDefault);
        OutStatusMessage = Swap(OutStatusMessage, "Str_GateUi_OutReady", ref _outReadyDefault);
        InCustomerBadge = Swap(InCustomerBadge ?? string.Empty, "Str_Gate_Badge_Visitor", ref _visitorBadgeDefault);

        // Câu của thao tác đã xảy ra: dựng lại chữ theo ngôn ngữ mới, không tính lại phí hay đổi trạng thái thanh toán
        InStatusMessage = LiveText.Again(InStatusMessage);
        OutStatusMessage = LiveText.Again(OutStatusMessage);
        InCustomerBadge = LiveText.Again(InCustomerBadge);
        FeeDetails = LiveText.Again(FeeDetails);
        VietQrStatusText = LiveText.Again(VietQrStatusText);
        if (LastInSlotCode != null) LastInSlotCode = LiveText.Again(LastInSlotCode);

        OnPropertyChanged(nameof(AutoModeStatusText));
        OnPropertyChanged(nameof(CameraWatcherStatusText));
        OnPropertyChanged(nameof(OcrEngineStatusText));
        OnPropertyChanged(nameof(PlateMatchStatusText));
        OnPropertyChanged(nameof(CalculatedFeeFormatted));
        OnPropertyChanged(nameof(VietQrAmountFormatted));
        RefreshPaymentMethodOptions();
    }

    private string _inReadyDefault = string.Empty;
    private string _outReadyDefault = string.Empty;
    private string _visitorBadgeDefault = string.Empty;

    private async void OnVietQrPollTick(object? sender, EventArgs e)
    {
        if (!IsVietQrModalOpen || VietQrPaymentId <= 0 || _paymentService == null)
        {
            _vietQrPollTimer.Stop();
            return;
        }

        _vietQrPollCount++;

        // Cho khách hàng khoảng 3-4 giây để hướng camera quét mã VietQR trên màn hình
        if (_vietQrPollCount < 2)
        {
            VietQrStatusText = _localizationService.GetString("Msg_GateUi_QrWaiting");
            return;
        }

        try
        {
            VietQrStatusText = _localizationService.GetString("Msg_GateUi_QrChecking");
            var status = await _paymentService.RefreshFromGatewayAsync(VietQrPaymentId);
            if (status.Success && status.Status == PaymentStatus.Paid && !IsVietQrPaidSuccess)
            {
                _vietQrPollTimer.Stop();
                IsVietQrPaidSuccess = true;
                VietQrStatusText = _localizationService.GetString("Msg_GateUi_QrPaidOpening");



                if (MatchedSession != null)
                {
                    OutStatusMessage = _localizationService.GetString("Msg_GateUi_QrPaidOpening");
                }

                await LoadActiveSessionsAsync();

            }
        }
        catch
        {
            // Bỏ qua lỗi mạng trong quá trình polling
        }
    }

    private async Task ExecuteConfirmPaymentReceivedAsync()
    {
        if (VietQrPaymentId <= 0 || _paymentService == null || IsVietQrPaidSuccess) return;

        try
        {
            IsVietQrLoading = true;
            VietQrStatusText = _localizationService.GetString("Msg_GateUi_QrChecking");

            var status = await _paymentService.ConfirmPaymentReceivedAsync(
                VietQrPaymentId,
                _authService.CurrentUser?.UserId ?? 0);

            if (status.Success && status.Status == PaymentStatus.Paid)
            {
                _vietQrPollTimer.Stop();
                IsVietQrPaidSuccess = true;
                VietQrStatusText = _localizationService.GetString("Msg_GateUi_QrConfirmed");


                if (MatchedSession != null)
                {
                    OutStatusMessage = _localizationService.GetString("Msg_GateUi_QrPaidOpening");
                }

                await LoadActiveSessionsAsync();
            }
            else
            {
                VietQrStatusText = status.Message ?? AppText.Get("Msg_GateUi_QrConfirmFailed");
            }
        }
        catch (Exception ex)
        {
            VietQrStatusText = AppText.Get("Msg_GateUi_ErrorDetail", ex.Message);
        }
        finally
        {
            IsVietQrLoading = false;
        }
    }

    private async Task ExecuteRefreshVietQrStatusAsync()
    {
        if (VietQrPaymentId <= 0 || _paymentService == null) return;
        VietQrStatusText = _localizationService.GetString("Msg_GateUi_QrChecking");

        var status = await _paymentService.RefreshFromGatewayAsync(VietQrPaymentId);
        if (status.Success && status.Status == PaymentStatus.Paid && !IsVietQrPaidSuccess)
        {
            _vietQrPollTimer.Stop();
            IsVietQrPaidSuccess = true;
            VietQrStatusText = _localizationService.GetString("Msg_GateUi_QrGatewayPaid");


            await LoadActiveSessionsAsync();
        }
        else
        {
            VietQrStatusText = _localizationService.GetString("Msg_GateUi_QrNotReceived");
        }
    }

    private async Task ExecuteCancelVietQrPaymentAsync()
    {
        if (IsVietQrPaidSuccess)
        {
            ExecuteCompletePayment();
            return;
        }

        _vietQrPollTimer.Stop();
        if (VietQrPaymentId > 0 && _paymentService != null)
        {
            var cancelResult = await _paymentService.CancelPaymentAsync(VietQrPaymentId);
            if (cancelResult.IsPermissionDenied)
            {
                // Không có quyền huỷ: giữ nguyên giao dịch đang chờ và tiếp tục theo dõi trạng thái
                _dialogService.ShowWarning(_localizationService.GetString("Msg_Auth_PermissionDenied"));
                _vietQrPollTimer.Start();
                return;
            }
        }

        IsVietQrModalOpen = false;
        IsVietQrLoading = false;
        OutStatusMessage = _localizationService.GetString("Msg_GateUi_QrCancelled");
    }

    private void ExecuteCompletePayment()
    {
        _vietQrPollTimer.Stop();
        IsVietQrModalOpen = false;
        IsVietQrPaidSuccess = false;
        IsVietQrLoading = false;

        VietQrImageSource = null;
        VietQrPaymentId = 0;
        OutStatusMessage = "Đã nhận tiền • xác nhận QR lấy xe";
        if (IsAutoModeEnabled && ExitCode.Length == 64) ScanExitCommand.Execute(null);
    }

    private static void CopyToClipboard(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        try
        {
            System.Windows.Clipboard.SetText(text);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[Clipboard error]: {ex.Message}");
        }
    }

    private static BitmapImage? LoadBitmapFromBytes(byte[]? bytes)
    {
        if (bytes == null || bytes.Length == 0) return null;
        try
        {
            using var stream = new MemoryStream(bytes);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch
        {
            return null;
        }
    }

    #endregion

    #region Mô Phỏng Tự Động Toàn Diện (Auto Simulation Loop)

    private async Task ExecuteAutoSimulationAsync()
    {
        if (IsSimulationRunning) return;

        try
        {
            IsSimulationRunning = true;
            _dialogService.ShowInfo(_localizationService.GetString("Msg_GateUi_DemoStart"));

            // BẬT CHẾ ĐỘ TỰ ĐỘNG
            IsAutoModeEnabled = true;

            var sampleImage = FindSampleImage();
            if (string.IsNullOrEmpty(sampleImage) || !File.Exists(sampleImage))
            {
                _dialogService.ShowWarning(_localizationService.GetString("Msg_GateUi_DemoNoImage"));
                return;
            }

            // --- BƯỚC 1: XE TIẾN VÀO LÀN VÀO ---
            InStatusMessage = _localizationService.GetString("Msg_GateUi_DemoInLane");
            InImagePath = sampleImage;
            InAnnotatedImagePath = null;
            InCropImagePath = null;

            await Task.Delay(1000);
            var inSuccess = await ProcessInLanePipelineAsync(isAutoTrigger: true);
            if (!inSuccess)
            {
                InStatusMessage = _localizationService.GetString("Msg_GateUi_DemoStopped");
                return;
            }

            // --- BƯỚC 2: XE ĐANG ĐỖ TRONG BÃI ---
            await Task.Delay(2500);

            // --- BƯỚC 3: XE TIẾN ĐẾN LÀN RA ---
            OutStatusMessage = _localizationService.GetString("Msg_GateUi_DemoOutLane");
            OutImagePath = sampleImage;
            OutAnnotatedImagePath = null;
            OutCropImagePath = null;

            await Task.Delay(1000);
            var outSuccess = await ProcessOutLanePipelineAsync(isAutoTrigger: true);

            if (outSuccess)
            {
                _dialogService.ShowSuccess(_localizationService.GetString("Msg_GateUi_DemoDone"));
            }
        }
        catch (Exception ex)
        {
            _dialogService.ShowError(_localizationService.GetString("Msg_GateUi_DemoError", ex.Message));
        }
        finally
        {
            IsSimulationRunning = false;
        }
    }

    private void PlayNotificationSound()
    {
        _audioAlertService.PlaySuccessAlert();
    }

    #endregion

    private static string? FindSampleImage()
    {
        var baseDir = AppContext.BaseDirectory;
        var dirInfo = new DirectoryInfo(baseDir);
        for (int i = 0; i < 5 && dirInfo != null; i++)
        {
            var p1 = Path.Combine(dirInfo.FullName, "Services", "OcrLisencePlate", "output", "requests", "interactive_check", "annotated.jpg");
            if (File.Exists(p1)) return p1;

            var p2 = Path.Combine(dirInfo.FullName, "Services", "OcrLisencePlate", "output", "requests", "test_image_1", "annotated.jpg");
            if (File.Exists(p2)) return p2;

            dirInfo = dirInfo.Parent;
        }

        var cur1 = Path.Combine(Directory.GetCurrentDirectory(), "Services", "OcrLisencePlate", "output", "requests", "interactive_check", "annotated.jpg");
        if (File.Exists(cur1)) return cur1;

        var cur2 = Path.Combine(Directory.GetCurrentDirectory(), "Services", "OcrLisencePlate", "output", "requests", "test_image_1", "annotated.jpg");
        if (File.Exists(cur2)) return cur2;

        return null;
    }
}
