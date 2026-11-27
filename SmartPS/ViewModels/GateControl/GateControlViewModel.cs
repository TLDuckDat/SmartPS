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

public class GateControlViewModel : ViewModelBase, IPendingWorkGuard, IDisposable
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
    public string AutoModeBadgeBackground => IsAutoModeEnabled ? "#E6F9F0" : "#28204D";
    public string AutoModeBadgeBorder => IsAutoModeEnabled ? "#9AE6C1" : "#4D3B6E";
    public string AutoModeBadgeForeground => IsAutoModeEnabled ? "#168A5B" : "#C8B6CC";

    private bool _isAutoCheckoutAllVehicles = true;
    public bool IsAutoCheckoutAllVehicles
    {
        get => _isAutoCheckoutAllVehicles;
        set => SetProperty(ref _isAutoCheckoutAllVehicles, value);
    }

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
    public string InPlateText
    {
        get => _inPlateText;
        set
        {
            if (SetProperty(ref _inPlateText, value))
            {
                _ = CheckMonthlyPassInAsync(value);
            }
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
            }
        }
    }
    public string InConfidenceFormatted => _inConfidence > 0 ? $"{_inConfidence * 100:0.0}%" : "0%";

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
                OnPropertyChanged(nameof(IsInBicycle));
                _ = SuggestSlotInAsync();
            }
        }
    }

    /// <summary>Loại xe đã chọn là xe đạp (loại 3): cho phép gửi không biển số, kèm ghi chú mô tả xe.</summary>
    public bool IsInBicycle => InSelectedVehicleType != null && VehicleTypeIds.IsBicycle(InSelectedVehicleType.VehicleTypeId);

    private string _inVehicleNote = string.Empty;
    public string InVehicleNote
    {
        get => _inVehicleNote;
        set => SetProperty(ref _inVehicleNote, value ?? string.Empty);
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
    public string OutPlateText
    {
        get => _outPlateText;
        set
        {
            if (SetProperty(ref _outPlateText, value))
            {
                _ = MatchSessionOutAsync(value);
            }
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
            }
        }
    }
    public string OutConfidenceFormatted => _outConfidence > 0 ? $"{_outConfidence * 100:0.0}%" : "0%";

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
        _ => "#7A667C"       // Warm Plum Gray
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
    public string CalculatedFeeFormatted => $"{CalculatedFee:N0} đ";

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

    private PaymentMethod _selectedPaymentMethod = PaymentMethod.VietQR;
    public PaymentMethod SelectedPaymentMethod
    {
        get => _selectedPaymentMethod;
        set => SetProperty(ref _selectedPaymentMethod, value);
    }

    public ObservableCollection<PaymentMethod> AvailablePaymentMethods { get; } = new()
    {
        PaymentMethod.Cash,
        PaymentMethod.VietQR,
        PaymentMethod.Card
    };

    private bool _isBarrierOutOpen;
    public bool IsBarrierOutOpen
    {
        get => _isBarrierOutOpen;
        set => SetProperty(ref _isBarrierOutOpen, value);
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
    public string VietQrAmountFormatted => $"{VietQrAmount:N0} đ";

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
            if (SetProperty(ref _selectedActiveSession, value) && value != null)
            {
                LoadSessionToOutLane(value);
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
    public AsyncRelayCommand QuickTestOutCommand { get; }
    public AsyncRelayCommand RunOutOcrCommand { get; }
    public AsyncRelayCommand ConfirmCheckOutCommand { get; }
    public RelayCommand ToggleBarrierOutCommand { get; }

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
        IUserPreferencesStore? preferences = null)
    {
        _preferences = preferences;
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
        _localizationService.LanguageChanged += OnLanguageChanged;

        // Lắng nghe sự kiện kết thúc phiên gửi xe (qua Webhook hoặc thanh toán)
        _gateControlService.SessionCompleted += OnSessionCompleted;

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
        ConfirmCheckInCommand = new AsyncRelayCommand(ExecuteConfirmCheckInAsync,
            () => _permissionService.HasPermission(Permissions.ParkingCheckIn) && InSelectedVehicleType != null);
        ToggleBarrierInCommand = new RelayCommand(() => IsBarrierInOpen = !IsBarrierInOpen);

        // Commands Làn Ra
        SelectOutImageCommand = new RelayCommand(ExecuteSelectOutImage);
        QuickTestOutCommand = new AsyncRelayCommand(ExecuteQuickTestOutAsync);
        RunOutOcrCommand = new AsyncRelayCommand(ExecuteRunOutOcrAsync);
        ConfirmCheckOutCommand = new AsyncRelayCommand(ExecuteConfirmCheckOutAsync, () => _permissionService.HasPermission(Permissions.ParkingCheckOut));
        ToggleBarrierOutCommand = new RelayCommand(() => IsBarrierOutOpen = !IsBarrierOutOpen);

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
        if (saved.GateAutoCheckoutAllVehicles is { } autoCheckoutAll) IsAutoCheckoutAllVehicles = autoCheckoutAll;
        if (saved.GateCameraWatcher is { } cameraWatcher) IsCameraWatcherActive = cameraWatcher;

        PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(IsAutoModeEnabled):
                    _preferences.Update(p => p.GateAutoMode = IsAutoModeEnabled);
                    break;
                case nameof(IsAutoCheckoutAllVehicles):
                    _preferences.Update(p => p.GateAutoCheckoutAllVehicles = IsAutoCheckoutAllVehicles);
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
            // Không mặc định loại đầu tiên: biển lạ buộc bảo vệ chọn loại xe (biển đã đăng ký tự điền theo xe/vé)
            InSelectedVehicleType = null;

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
            InStatusMessage = _localizationService.GetString("Msg_GateUi_InOcrRunning");

            var response = await _ocrService.RecognizePlateAsync(InImagePath);
            if (response.IsSuccess && response.Plates.Any())
            {
                var plate = response.Plates.First();
                InPlateText = plate.PlateText;
                InConfidence = plate.OcrConfidence > 0 ? plate.OcrConfidence : plate.DetectionConfidence;
                InProcessingTimeMs = response.TotalMilliseconds;

                InAnnotatedImagePath = !string.IsNullOrEmpty(response.OutputImage) && File.Exists(response.OutputImage)
                    ? response.OutputImage
                    : InImagePath;

                InCropImagePath = !string.IsNullOrEmpty(plate.CropPath) && File.Exists(plate.CropPath)
                    ? plate.CropPath
                    : null;

                InStatusMessage = _localizationService.GetString("Msg_GateUi_InRecognized", InPlateText, InConfidenceFormatted, InProcessingTimeMs);

                // NẾU BẬT CHẾ ĐỘ TỰ ĐỘNG -> TỰ ĐỘNG XÁC NHẬN XE VÀO & MỞ BARRIER!
                if (isAutoTrigger || IsAutoModeEnabled)
                {
                    InStatusMessage = _localizationService.GetString("Msg_GateUi_InAutoSaving", InPlateText);
                    await Task.Delay(200); // Đệm mượt hiệu ứng
                    var checkInSuccess = await PerformCheckInAsync(silent: true);
                    return checkInSuccess;
                }
                return true;
            }
            else
            {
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
            : " · " + _localizationService.GetString("Str_Gate_Badge_TicketUntil", ticket.EndDateUtc.ToLocalTime().ToString("dd/MM/yyyy"));

        switch (classification.Category)
        {
            case VehicleCategory.Blacklisted:
                InCustomerBadge = _localizationService.GetString("Str_Gate_Badge_Blacklisted", classification.Blacklist?.Reason ?? string.Empty);
                return;
            case VehicleCategory.Resident:
                InCustomerBadge = _localizationService.GetString("Str_Gate_Badge_Resident", name, owner?.ApartmentCode ?? string.Empty) + ticketUntil;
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
            InCustomerBadge += " (" + _localizationService.GetString("Str_Gate_Badge_CustomerLocked") + ")";
        }
        else if (classification.Warning == ClassificationWarning.TicketVehicleTypeMismatch)
        {
            InCustomerBadge += " (" + _localizationService.GetString("Str_Gate_Badge_TicketVehicleTypeMismatch") + ")";
        }

        var typeId = ticket?.VehicleTypeId ?? owner?.VehicleTypeId ?? 0;
        if (typeId > 0 && VehicleTypes.Any(v => v.VehicleTypeId == typeId))
        {
            InSelectedVehicleType = VehicleTypes.First(v => v.VehicleTypeId == typeId);
        }
    }

    private async Task SuggestSlotInAsync()
    {
        if (InSelectedVehicleType == null) return;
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
            CheckInRejectReason.NoOpenShift or CheckInRejectReason.VehicleTypeRequired
                or CheckInRejectReason.NoZoneForVehicleType or CheckInRejectReason.VehicleNoteRequired => result.Message,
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

        if (result.VehicleTypeForced)
        {
            parts.Add(_localizationService.GetString("Msg_GateSvc_VehicleTypeForced", result.ForcedVehicleTypeName ?? string.Empty));
        }

        return string.Join("; ", parts);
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
        var platelessBicycle = string.IsNullOrWhiteSpace(InPlateText) && IsInBicycle && !string.IsNullOrWhiteSpace(InVehicleNote);
        if (string.IsNullOrWhiteSpace(InPlateText) && !platelessBicycle)
        {
            if (!silent) _dialogService.ShowWarning(_localizationService.GetString(IsInBicycle ? "Msg_GateUi_EnterPlateOrBicycleNote" : "Msg_GateUi_EnterPlateIn"));
            return false;
        }

        if (!silent && InSelectedVehicleType == null)
        {
            _dialogService.ShowWarning(_localizationService.GetString("Msg_GateUi_PickVehicleTypeFirst"));
            return false;
        }

        // Loại xe 0 = chưa chọn: dịch vụ tự ép theo xe/vé đã đăng ký, còn biển lạ thì từ chối và yêu cầu chọn loại xe
        var request = new GateCheckInRequest
        {
            LicensePlate = InPlateText.Trim(),
            ImagePath = InAnnotatedImagePath ?? InImagePath,
            CropImagePath = InCropImagePath,
            VehicleTypeId = InSelectedVehicleType?.VehicleTypeId ?? 0,
            VehicleNote = string.IsNullOrWhiteSpace(InVehicleNote) ? null : InVehicleNote.Trim(),
            CreatedByUserId = _authService.CurrentUser?.UserId
        };

        var result = await _gateControlService.ProcessCheckInAsync(request);
        if (result.Success)
        {
            var checkInLocalTime = result.Session?.CheckInTimeLocal ?? DateTime.Now;
            LastInTimeFormatted = checkInLocalTime.ToString("dd/MM/yyyy HH:mm:ss");
            LastInTicketCode = result.Session?.TicketCode ?? string.Empty;
            LastInSlotCode = result.AssignedSlotCode ?? _localizationService.GetString("Str_GateUi_FreeSlot");

            InStatusMessage = _localizationService.GetString("Msg_GateUi_InSuccess", result.Session?.LicensePlate ?? InPlateText, LastInTimeFormatted, LastInTicketCode, LastInSlotCode);
            InVehicleNote = string.Empty;

            // Xe kế tiếp phải được chọn/nhận loại xe lại: không mang loại xe của xe trước sang biển lạ
            InSelectedVehicleType = null;

            var warning = BuildCheckInWarning(result);
            if (warning.Length > 0)
            {
                InStatusMessage += $" | ⚠ {warning}";
            }

            // Mở barrier làn vào 3 giây
            IsBarrierInOpen = true;
            _barrierInTimer.Stop();
            _barrierInTimer.Start();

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
            InStatusMessage = $"🔴 [{_localizationService.GetString("Str_GateUi_TagInDenied")}] {denyMessage}";
            if (!silent) _dialogService.ShowError(denyMessage);
            return false;
        }
    }

    #endregion

    #region Làn Ra Methods & Auto Pipeline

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
                OutConfidence = plate.OcrConfidence > 0 ? plate.OcrConfidence : plate.DetectionConfidence;
                OutProcessingTimeMs = response.TotalMilliseconds;

                OutAnnotatedImagePath = !string.IsNullOrEmpty(response.OutputImage) && File.Exists(response.OutputImage)
                    ? response.OutputImage
                    : OutImagePath;

                OutCropImagePath = !string.IsNullOrEmpty(plate.CropPath) && File.Exists(plate.CropPath)
                    ? plate.CropPath
                    : null;

                OutStatusMessage = _localizationService.GetString("Msg_GateUi_OutRecognized", OutPlateText, OutConfidenceFormatted, OutProcessingTimeMs);

                // Đối soát phiên gửi
                await MatchSessionOutAsync(OutPlateText);

                // NẾU BẬT CHẾ ĐỘ TỰ ĐỘNG:
                // 1. Nếu là Vé Tháng (Cước = 0đ): TỰ ĐỘNG CHO RA KHÔNG DỪNG!
                // 2. Hoặc nếu IsAutoCheckoutAllVehicles == true: TỰ ĐỘNG CHO RA TOÀN BỘ!
                if ((isAutoTrigger || IsAutoModeEnabled) && MatchedSession != null)
                {
                    var requiresPayment = SelectedPaymentMethod == PaymentMethod.VietQR &&
                                          CalculatedFee > 0 &&
                                          !IsMonthlyTicketOut;

                    if ((IsMonthlyTicketOut || IsAutoCheckoutAllVehicles) && !requiresPayment)
                    {
                        OutStatusMessage = _localizationService.GetString("Msg_GateUi_OutAutoCompleting", OutPlateText);
                        await Task.Delay(200); // Đệm mượt
                        var checkOutSuccess = await PerformCheckOutAsync(silent: true);
                        return checkOutSuccess;
                    }

                    if (requiresPayment)
                    {
                        OutStatusMessage = _localizationService.GetString("Msg_GateUi_OutAwaitingPayment", OutPlateText, CalculatedFee);
                    }
                }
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

    private async Task MatchSessionOutAsync(string plate)
    {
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
        if (calcResult.Success && calcResult.ActiveSession != null)
        {
            MatchedSession = calcResult.ActiveSession;
            DurationFormatted = calcResult.DurationFormatted;
            CalculatedFee = calcResult.TotalFee;
            IsMonthlyTicketOut = calcResult.IsMonthlyTicket;
            FeeDetails = calcResult.FeeDetails;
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

    private async void LoadSessionToOutLane(ParkingSession session)
    {
        // Chỉ nạp xe được chọn làm xe cần đối soát.
        // Không ghi đè OutPlateText vì đây phải là biển số thực tế nhận từ OCR làn ra.
        MatchedSession = session;

        var calcResult = await _gateControlService.CalculateCheckOutAsync(session.LicensePlate);
        if (calcResult.Success && calcResult.ActiveSession != null)
        {
            MatchedSession = calcResult.ActiveSession;
            DurationFormatted = calcResult.DurationFormatted;
            CalculatedFee = calcResult.TotalFee;
            IsMonthlyTicketOut = calcResult.IsMonthlyTicket;
            FeeDetails = calcResult.FeeDetails;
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
    }

    private async Task ExecuteConfirmCheckOutAsync()
    {
        await PerformCheckOutAsync(silent: false);
    }

    private async Task<bool> PerformCheckOutAsync(bool silent)
    {
        if (MatchedSession == null)
        {
            if (!silent) _dialogService.ShowWarning(_localizationService.GetString("Msg_GateUi_NoSessionToCheckOut"));
            return false;
        }

        // Nếu đã có biển số OCR thì bắt buộc phải khớp với biển số lúc vào.
        if (!string.IsNullOrWhiteSpace(OutPlateText) && IsPlateMatched != true)
        {
            var message = _localizationService.GetString("Msg_GateUi_PlateMismatchBlock", MatchedSession.LicensePlate, OutPlateText);
            OutStatusMessage = $"🔴 [{_localizationService.GetString("Str_GateUi_TagOutDenied")}] {message}";
            if (!silent) _dialogService.ShowWarning(message);
            return false;
        }

        var targetPlate = MatchedSession.LicensePlate;
        var inTimeStr = MatchedSession.CheckInTimeLocal.ToString("dd/MM/yyyy HH:mm:ss");
        var outTimeStr = DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss");
        var durationStr = DurationFormatted;
        var feeStr = CalculatedFeeFormatted;
        var paymentStr = SelectedPaymentMethod.ToString();

        if (SelectedPaymentMethod == PaymentMethod.VietQR && CalculatedFee > 0 && !IsMonthlyTicketOut)
        {
            return await InitiateVietQrPaymentAsync(silent);
        }

        var request = new GateCheckOutRequest
        {
            SessionId = MatchedSession.SessionId,
            ActorUserId = _authService.CurrentUser?.UserId ?? 0,
            CheckOutImagePath = OutAnnotatedImagePath ?? OutImagePath,
            PaymentMethod = SelectedPaymentMethod,
            TotalFee = CalculatedFee
        };

        var result = await _gateControlService.CompleteCheckOutAsync(request);
        if (result.Success)
        {
            OutStatusMessage = _localizationService.GetString("Msg_GateUi_OutSuccess", targetPlate, inTimeStr, outTimeStr, durationStr, feeStr, paymentStr);

            // Mở barrier làn ra 3 giây
            IsBarrierOutOpen = true;
            _barrierOutTimer.Stop();
            _barrierOutTimer.Start();

            // Âm báo xuất bãi
            PlayNotificationSound();

            await LoadActiveSessionsAsync();

            if (!silent)
            {
                _dialogService.ShowSuccess(_localizationService.GetString("Msg_GateUi_OutSuccessDialog", targetPlate, CalculatedFeeFormatted));
            }

            // Reset Làn Ra
            MatchedSession = null;
            OutPlateText = string.Empty;
            OutImagePath = null;
            OutAnnotatedImagePath = null;
            OutCropImagePath = null;
            IsPlateMatched = null;
            CalculatedFee = 0;
            DurationFormatted = "--:--";

            return true;
        }
        else
        {
            var denyMessage = result.IsPermissionDenied ? _localizationService.GetString("Msg_Auth_PermissionDenied") : result.Message;
            OutStatusMessage = $"🔴 [{_localizationService.GetString("Str_GateUi_TagOutDenied")}] {denyMessage}";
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
                OutStatusMessage = $"🔴 [{_localizationService.GetString("Str_GateUi_TagQrCreateError")}] {denyMessage}";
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
            OutStatusMessage = $"🔴 [{_localizationService.GetString("Str_GateUi_TagPaymentError")}] {ex.Message}";
            if (!silent) _dialogService.ShowError(ex.Message);
            return false;
        }
    }

    /// <summary>
    /// Đổi ngôn ngữ: làm mới các chuỗi tự ghép; dòng trạng thái còn là câu mặc định của ngôn ngữ cũ thì đổi sang ngôn ngữ mới
    /// (thông báo của các thao tác đã xảy ra giữ nguyên như lúc ghi).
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

        OnPropertyChanged(nameof(AutoModeStatusText));
        OnPropertyChanged(nameof(CameraWatcherStatusText));
        OnPropertyChanged(nameof(OcrEngineStatusText));
        OnPropertyChanged(nameof(PlateMatchStatusText));
    }

    private string _inReadyDefault = string.Empty;
    private string _outReadyDefault = string.Empty;
    private string _visitorBadgeDefault = string.Empty;

    private void OnSessionCompleted(object? sender, ParkingSession session)
    {
        if (session == null) return;

        Application.Current?.Dispatcher?.InvokeAsync(async () =>
        {
            if (MatchedSession != null && MatchedSession.SessionId == session.SessionId)
            {
                if (IsVietQrModalOpen)
                {
                    _vietQrPollTimer.Stop();
                    IsVietQrPaidSuccess = true;
                    VietQrStatusText = _localizationService.GetString("Msg_GateUi_QrPaidOpening");

                    IsBarrierOutOpen = true;
                    _barrierOutTimer.Stop();
                    _barrierOutTimer.Start();
                    PlayNotificationSound();

                    OutStatusMessage = _localizationService.GetString("Msg_GateUi_OutPaidQr", session.LicensePlate, session.TotalFee);

                    }
            }

            await LoadActiveSessionsAsync();
        });
    }

    /// <summary>Có thanh toán QR/VietQR đang chờ (Created/Pending): không được đăng xuất, thoát hay đóng thẻ cổng.</summary>
    public bool HasPendingQrPayment => !_disposed && IsVietQrModalOpen && !IsVietQrPaidSuccess;

    bool IPendingWorkGuard.HasPendingWork => HasPendingQrPayment;

    private bool _disposed;

    /// <summary>Dừng timer VietQR và huỷ đăng ký sự kiện: sau đăng xuất không còn tick nào gọi cổng thanh toán.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _vietQrPollTimer.Stop();
        _vietQrPollTimer.Tick -= OnVietQrPollTick;
        _barrierInTimer.Stop();
        _barrierOutTimer.Stop();
        _gateControlService.SessionCompleted -= OnSessionCompleted;
        _cameraWatcherService.ImageArrivedAtInLane -= OnCameraImageIn;
        _cameraWatcherService.ImageArrivedAtOutLane -= OnCameraImageOut;
        _localizationService.LanguageChanged -= OnLanguageChanged;
    }

    private async void OnVietQrPollTick(object? sender, EventArgs e)
    {
        if (_disposed || !IsVietQrModalOpen || VietQrPaymentId <= 0 || _paymentService == null)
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
            if (_disposed) return;
            if (status.Success && status.Status == PaymentStatus.Paid && !IsVietQrPaidSuccess)
            {
                _vietQrPollTimer.Stop();
                IsVietQrPaidSuccess = true;
                VietQrStatusText = _localizationService.GetString("Msg_GateUi_QrPaidOpening");

                IsBarrierOutOpen = true;
                _barrierOutTimer.Stop();
                _barrierOutTimer.Start();
                PlayNotificationSound();

                if (MatchedSession != null)
                {
                    OutStatusMessage = _localizationService.GetString("Msg_GateUi_OutPaid", MatchedSession.LicensePlate, status.Amount);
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
                IsBarrierOutOpen = true;
                _barrierOutTimer.Stop();
                _barrierOutTimer.Start();
                PlayNotificationSound();

                if (MatchedSession != null)
                {
                    OutStatusMessage = _localizationService.GetString("Msg_GateUi_OutPaid", MatchedSession.LicensePlate, status.Amount);
                }

                await LoadActiveSessionsAsync();
            }
            else
            {
                VietQrStatusText = status.Message ?? _localizationService.GetString("Msg_GateUi_QrConfirmFailed");
            }
        }
        catch (Exception ex)
        {
            VietQrStatusText = _localizationService.GetString("Msg_GateUi_QrStatusError", ex.Message);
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
            IsBarrierOutOpen = true;
            _barrierOutTimer.Stop();
            _barrierOutTimer.Start();
            PlayNotificationSound();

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
            try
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
            catch (Exception ex)
            {
                // Mất kết nối khi huỷ: giao dịch tự hết hạn sau 15 phút. Vẫn đóng khung QR để không chặn đăng xuất/thoát.
                System.Diagnostics.Debug.WriteLine($"Cancel VietQR payment failed: {ex.Message}");
                _dialogService.ShowWarning(_localizationService.GetString("Msg_GateUi_QrCancelFailed"));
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

        MatchedSession = null;
        OutPlateText = string.Empty;
        OutImagePath = null;
        OutAnnotatedImagePath = null;
        OutCropImagePath = null;
        IsPlateMatched = null;
        DurationFormatted = string.Empty;
        CalculatedFee = 0;
        FeeDetails = string.Empty;
        VietQrImageSource = null;
        VietQrPaymentId = 0;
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
