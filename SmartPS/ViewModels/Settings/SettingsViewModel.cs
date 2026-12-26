using System.IO;
using System.Reflection;
using SmartPS.Constants;
using SmartPS.Services.Authorization;
using SmartPS.Services.Common;
using SmartPS.Services.Dialog;
using SmartPS.Services.OcrLisencePlate;
using SmartPS.Services.Payment;
using SmartPS.Services.Payment.Mock;
using SmartPS.Services.Payment.Webhook;
using SmartPS.Services.Settings;
using SmartPS.Services.Localization;

namespace SmartPS.ViewModels.Settings;

public class SettingsViewModel : ViewModelBase
{
    private readonly ISystemSettingsService _settingsService;
    private readonly IOcrLicensePlateService _ocrService;
    private readonly IPaymentGateway _paymentGateway;
    private readonly PaymentWebhookServer _webhookServer;
    private readonly IDialogService _dialogService;
    private readonly IPermissionService _permissionService;
    private readonly IDatabaseBackupService? _backupService;
    private readonly IFileDialogService? _fileDialogService;

    private bool _isBackupBusy;
    public bool IsBackupBusy
    {
        get => _isBackupBusy;
        private set
        {
            if (SetProperty(ref _isBackupBusy, value))
            {
                BackupDatabaseCommand?.RaiseCanExecuteChanged();
                RestoreDatabaseCommand?.RaiseCanExecuteChanged();
            }
        }
    }

    private string _backupStatusMessage = string.Empty;
    public string BackupStatusMessage
    {
        get => _backupStatusMessage;
        private set => SetProperty(ref _backupStatusMessage, value);
    }

    public bool CanManageBackup => CanManage && _backupService is not null && !IsBackupBusy;

    #region Tham số vận hành

    private int _overstayThresholdHours;
    public int OverstayThresholdHours
    {
        get => _overstayThresholdHours;
        set => SetProperty(ref _overstayThresholdHours, value);
    }

    public int ExternalMaxTickets { get; set; }
    public int ExtraPricePercent { get; set; }
    public int ExternalPricePercent { get; set; }
    public string? TicketPortalUrl { get; set; }
    public IReadOnlyList<TypeQuota> Quotas { get; set; } = [];
    private int _maxVehiclesPerHousehold;
    public int MaxVehiclesPerHousehold
    {
        get => _maxVehiclesPerHousehold;
        set => SetProperty(ref _maxVehiclesPerHousehold, value);
    }

    public string OverstayRangeHint => AppText.Get("Str_SetUi_OverstayRange", OperationalSettings.MinOverstayHours, OperationalSettings.MaxOverstayHours);
    public string VehiclesRangeHint => AppText.Get("Str_SetUi_VehiclesRange", OperationalSettings.MinVehiclesPerHousehold, OperationalSettings.MaxVehiclesPerHouseholdLimit);

    public bool CanManage => _permissionService.HasPermission(Permissions.SettingsManage);

    #endregion

    #region Tình trạng hệ thống

    private bool _isDatabaseOnline;
    public bool IsDatabaseOnline
    {
        get => _isDatabaseOnline;
        set => SetProperty(ref _isDatabaseOnline, value);
    }

    private string _databaseSummary = AppText.Get("Str_SetUi_Checking");
    public string DatabaseSummary
    {
        get => _databaseSummary;
        set => SetProperty(ref _databaseSummary, value);
    }

    private string _databaseDetail = string.Empty;
    public string DatabaseDetail
    {
        get => _databaseDetail;
        set => SetProperty(ref _databaseDetail, value);
    }

    private bool _isOcrAvailable;
    public bool IsOcrAvailable
    {
        get => _isOcrAvailable;
        set => SetProperty(ref _isOcrAvailable, value);
    }

    private string _ocrSummary = AppText.Get("Str_SetUi_Checking");
    public string OcrSummary
    {
        get => _ocrSummary;
        set => SetProperty(ref _ocrSummary, value);
    }

    private string _ocrDetail = string.Empty;
    public string OcrDetail
    {
        get => _ocrDetail;
        set => SetProperty(ref _ocrDetail, value);
    }

    private string _ocrTestResult = string.Empty;
    public string OcrTestResult
    {
        get => _ocrTestResult;
        set => SetProperty(ref _ocrTestResult, value);
    }

    private bool _isOcrTesting;
    public bool IsOcrTesting
    {
        get => _isOcrTesting;
        set => SetProperty(ref _isOcrTesting, value);
    }

    public bool IsPaymentLive => _paymentGateway is not MockPaymentGateway;

    public string PaymentSummary => SmartPS.Services.Common.AppMode.IsDeveloperMode
        ? (IsPaymentLive ? AppText.Get("Str_SetUi_PayOsLive") : AppText.Get("Str_SetUi_PayOsDemo"))
        : (IsPaymentLive ? AppText.Get("Str_SetUi_StatusOk") : AppText.Get("Str_SetUi_PaymentTrial"));

    public string PaymentDetail => IsPaymentLive
        ? AppText.Get("Str_SetUi_PayOsLiveDetail")
        : AppText.Get("Str_SetUi_PayOsDemoDetail");

    private bool _isWebhookRunning;
    public bool IsWebhookRunning
    {
        get => _isWebhookRunning;
        set => SetProperty(ref _isWebhookRunning, value);
    }

    private string _webhookSummary = string.Empty;
    public string WebhookSummary
    {
        get => _webhookSummary;
        set => SetProperty(ref _webhookSummary, value);
    }

    public string CaptureStoragePath { get; } = Path.Combine(AppContext.BaseDirectory, "Storage", "Captures");

    public string AppVersion { get; } = Assembly.GetEntryAssembly()?.GetName().Version?.ToString(3) ?? "1.0.0";

    #endregion

    public AsyncRelayCommand RefreshCommand { get; }
    public AsyncRelayCommand SaveCommand { get; }
    public AsyncRelayCommand TestOcrCommand { get; }
    public AsyncRelayCommand BackupDatabaseCommand { get; }
    public AsyncRelayCommand RestoreDatabaseCommand { get; }

    public SettingsViewModel(
        ISystemSettingsService settingsService,
        IOcrLicensePlateService ocrService,
        IPaymentGateway paymentGateway,
        PaymentWebhookServer webhookServer,
        IDialogService dialogService,
        IPermissionService permissionService,
        IDatabaseBackupService? backupService = null,
        IFileDialogService? fileDialogService = null)
    {
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _ocrService = ocrService ?? throw new ArgumentNullException(nameof(ocrService));
        _paymentGateway = paymentGateway ?? throw new ArgumentNullException(nameof(paymentGateway));
        _webhookServer = webhookServer ?? throw new ArgumentNullException(nameof(webhookServer));
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
        _permissionService = permissionService ?? throw new ArgumentNullException(nameof(permissionService));
        _backupService = backupService;
        _fileDialogService = fileDialogService;

        RefreshCommand = new AsyncRelayCommand(LoadDataAsync);
        SaveCommand = new AsyncRelayCommand(SaveAsync, () => CanManage);
        TestOcrCommand = new AsyncRelayCommand(TestOcrAsync, () => IsOcrAvailable && !IsOcrTesting);
        BackupDatabaseCommand = new AsyncRelayCommand(BackupDatabaseAsync, () => CanManageBackup);
        RestoreDatabaseCommand = new AsyncRelayCommand(RestoreDatabaseAsync, () => CanManageBackup);

        AppText.Changed += OnLanguageChanged;

        _ = LoadDataAsync();
    }

    private DatabaseStatus? _lastDatabaseStatus;

    private void OnLanguageChanged()
    {
        OnPropertyChanged(nameof(OverstayRangeHint));
        OnPropertyChanged(nameof(VehiclesRangeHint));
        OnPropertyChanged(nameof(PaymentSummary));
        OnPropertyChanged(nameof(PaymentDetail));
        OcrTestResult = LiveText.Again(OcrTestResult);
        BackupStatusMessage = LiveText.Again(BackupStatusMessage);
        ApplyStatusTexts();
    }

    public async Task LoadDataAsync()
    {
        var settings = await _settingsService.GetOperationalSettingsAsync();
        OverstayThresholdHours = settings.OverstayThresholdHours;
        MaxVehiclesPerHousehold = settings.MaxVehiclesPerHousehold;
        ExternalMaxTickets = settings.ExternalMaxTickets;
        ExtraPricePercent = settings.ExtraPricePercent;
        ExternalPricePercent = settings.ExternalPricePercent;
        TicketPortalUrl = settings.TicketPortalUrl;
        Quotas = settings.Quotas ?? [];
        OnPropertyChanged(nameof(ExternalMaxTickets));
        OnPropertyChanged(nameof(ExtraPricePercent));
        OnPropertyChanged(nameof(ExternalPricePercent));
        OnPropertyChanged(nameof(TicketPortalUrl));
        OnPropertyChanged(nameof(Quotas));

        _lastDatabaseStatus = await _settingsService.GetDatabaseStatusAsync();
        IsDatabaseOnline = _lastDatabaseStatus.IsOnline;
        IsOcrAvailable = await _ocrService.EnsureEngineStartedAsync();
        IsWebhookRunning = _webhookServer.IsRunning;
        ApplyStatusTexts();
    }

    private void ApplyStatusTexts()
    {
        var db = _lastDatabaseStatus;
        if (db is null)
            return;

        var developerMode = SmartPS.Services.Common.AppMode.IsDeveloperMode;
        if (!developerMode)
        {
            // Bản cho khách hàng: chỉ cần biết hệ thống ổn hay không, chi tiết kỹ thuật xem ở môi trường phát triển
            DatabaseSummary = AppText.Get(db.IsOnline ? "Str_SetUi_StatusOk" : "Str_SetUi_StatusError");
            DatabaseDetail = string.Empty;
            OcrSummary = AppText.Get(IsOcrAvailable ? "Str_SetUi_StatusOk" : "Str_SetUi_StatusError");
            OcrDetail = string.Empty;
            WebhookSummary = string.Empty;
            return;
        }

        if (db.IsOnline)
        {
            DatabaseSummary = db.PendingMigrations == 0
                ? AppText.Get("Str_SetUi_DbOnlineApplied", db.AppliedMigrations)
                : AppText.Get("Str_SetUi_DbOnlinePending", db.PendingMigrations);
            DatabaseDetail = AppText.Get("Str_SetUi_DbDetail", db.Server, db.Database, db.ServerVersion, db.LastMigration);
        }
        else
        {
            DatabaseSummary = AppText.Get("Str_SetUi_DbOffline");
            DatabaseDetail = $"{db.Server} / {db.Database} · {db.Error}";
        }

        OcrSummary = IsOcrAvailable ? AppText.Get("Str_SetUi_OcrReady") : AppText.Get("Str_SetUi_OcrMissing");
        OcrDetail = IsOcrAvailable
            ? _ocrService.EngineExecutablePath ?? string.Empty
            : AppText.Get("Str_SetUi_OcrMissingHint");

        WebhookSummary = IsWebhookRunning
            ? AppText.Get("Str_SetUi_WebhookListening", _webhookServer.ListeningUrl)
            : AppText.Get("Str_SetUi_WebhookStopped", _webhookServer.ListeningUrl);
    }

    private async Task SaveAsync()
    {
        var result = await _settingsService.UpdateOperationalSettingsAsync(
            new OperationalSettings(OverstayThresholdHours, MaxVehiclesPerHousehold, ExternalMaxTickets, ExtraPricePercent, ExternalPricePercent, TicketPortalUrl, Quotas));

        if (result.Success)
        {
            _dialogService.ShowSuccess(AppText.Get("Msg_SetUi_Saved"));
            await LoadDataAsync();
        }
        else if (result.IsPermissionDenied)
        {
            _dialogService.ShowWarning(AppText.Get("Msg_SetUi_NoPermission"));
        }
        else if (result.Error == OperationError.Validation)
        {
            _dialogService.ShowWarning(result.Message);
        }
        else
        {
            _dialogService.ShowError(AppText.Get("Msg_SetUi_SaveFailed", result.Message));
        }
    }

    private async Task TestOcrAsync()
    {
        var imagePath = _dialogService.ShowOpenFileDialog(title: AppText.Get("Str_SetUi_PickTestImage"));
        if (string.IsNullOrEmpty(imagePath)) return;

        IsOcrTesting = true;
        OcrTestResult = AppText.Get("Str_SetUi_Recognizing");
        try
        {
            var response = await _ocrService.RecognizePlateAsync(imagePath);
            OcrTestResult = response.IsSuccess
                ? AppText.Get("Str_SetUi_OcrResult", response.PrimaryPlateText, response.PrimaryOcrConfidence, response.TotalMilliseconds / 1000)
                : AppText.Get("Str_SetUi_OcrFailed", response.Error?.Message ?? AppText.Get("Str_GateUi_NoPlateDetected"));
        }
        finally
        {
            IsOcrTesting = false;
        }
    }

    private async Task BackupDatabaseAsync()
    {
        if (_backupService is null || !CanManage) return;

        var defaultName = $"SmartPS_Backup_{DateTime.Now:yyyyMMdd_HHmmss}.bak";
        string? targetPath = _fileDialogService?.ShowSaveFileDialog("SQL Server Backup (*.bak)|*.bak", defaultName, AppText.Get("Str_UI_ChooseBackup"));
        if (targetPath is null && _fileDialogService is null)
        {
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                FileName = defaultName,
                Filter = "SQL Server Backup (*.bak)|*.bak",
                Title = AppText.Get("Str_UI_ChooseBackup")
            };
            if (dlg.ShowDialog() == true)
            {
                targetPath = dlg.FileName;
            }
        }

        if (string.IsNullOrWhiteSpace(targetPath)) return;

        IsBackupBusy = true;
        BackupStatusMessage = AppText.Get("Str_UI_BackingUp");
        try
        {
            var result = await _backupService.BackupAsync(targetPath);
            BackupStatusMessage = result.Message;
            if (result.Success)
            {
                _dialogService.ShowSuccess(result.Message, AppText.Get("Str_UI_BackupDb"));
            }
            else
            {
                _dialogService.ShowError(result.Message, AppText.Get("Str_UI_BackupFailed"));
            }
        }
        finally
        {
            IsBackupBusy = false;
        }
    }

    private async Task RestoreDatabaseAsync()
    {
        if (_backupService is null || !CanManage) return;

        var sourcePath = _dialogService.ShowOpenFileDialog(
            "SQL Server Backup (*.bak)|*.bak|All Files (*.*)|*.*",
            AppText.Get("Str_UI_ChooseRestore"));
        if (string.IsNullOrWhiteSpace(sourcePath)) return;

        var confirmed = _dialogService.ShowConfirm(
            AppText.Get("Str_UI_ConfirmRestore", sourcePath),
            AppText.Get("Str_UI_RestoreTitle"),
            AppText.Get("Str_UI_RestoreNow"),
            AppText.Get("Str_Btn_Cancel"));
        if (!confirmed) return;

        IsBackupBusy = true;
        BackupStatusMessage = AppText.Get("Str_UI_Restoring");
        try
        {
            var result = await _backupService.RestoreAsync(sourcePath);
            BackupStatusMessage = result.Message;
            if (result.Success)
            {
                _dialogService.ShowSuccess(result.Message, AppText.Get("Str_UI_RestoreDb"));
                await LoadDataAsync();
            }
            else
            {
                _dialogService.ShowError(result.Message, AppText.Get("Str_UI_RestoreFailed"));
            }
        }
        finally
        {
            IsBackupBusy = false;
        }
    }
}
