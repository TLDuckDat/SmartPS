using System.Collections.ObjectModel;
using SmartPS.Constants;
using SmartPS.Data.Configurations.Incidents;
using SmartPS.Models.Incidents;
using SmartPS.Services.Authorization;
using SmartPS.Services.Common;
using SmartPS.Services.Dialog;
using SmartPS.Services.Incidents;
using SmartPS.Services.Localization;

namespace SmartPS.ViewModels.Incidents;

public sealed record IncidentTypeOption(IncidentType Type, string Name);

public class IncidentsViewModel : ValidatableViewModelBase
{
    public static IReadOnlyList<string> StatusFilters => new[]
    {
        AppText.Get("Str_Inc_AllStatuses"), IncidentItemViewModel.OpenStatusText, IncidentItemViewModel.ResolvedStatusText
    };

    private readonly IIncidentService _incidentService;
    private readonly IPermissionService _permissionService;
    private readonly IDialogService _dialogService;
    private List<IncidentItemViewModel> _allIncidents = new();

    private int _totalIncidents;
    public int TotalIncidents
    {
        get => _totalIncidents;
        set => SetProperty(ref _totalIncidents, value);
    }

    private int _pendingIncidents;
    public int PendingIncidents
    {
        get => _pendingIncidents;
        set => SetProperty(ref _pendingIncidents, value);
    }

    private int _resolvedIncidents;
    public int ResolvedIncidents
    {
        get => _resolvedIncidents;
        set => SetProperty(ref _resolvedIncidents, value);
    }

    private string _searchKeyword = string.Empty;
    public string SearchKeyword
    {
        get => _searchKeyword;
        set
        {
            if (SetProperty(ref _searchKeyword, value))
            {
                ApplyFilter();
            }
        }
    }

    public IReadOnlyList<string> StatusFilterOptions => StatusFilters;

    private int _selectedStatusFilterIndex;
    public int SelectedStatusFilterIndex
    {
        get => _selectedStatusFilterIndex;
        set
        {
            if (SetProperty(ref _selectedStatusFilterIndex, value))
            {
                ApplyFilter();
            }
        }
    }

    private bool _isBusy;
    public bool IsBusy
    {
        get => _isBusy;
        set => SetProperty(ref _isBusy, value);
    }

    public ObservableCollection<IncidentItemViewModel> FilteredIncidents { get; } = new();

    private IncidentItemViewModel? _selectedIncident;
    public IncidentItemViewModel? SelectedIncident
    {
        get => _selectedIncident;
        set => SetProperty(ref _selectedIncident, value);
    }

    public bool CanReport => _permissionService.HasPermission(Permissions.IncidentManage) ||
                             _permissionService.HasPermission(Permissions.ParkingCheckIn) ||
                             _permissionService.HasPermission(Permissions.ParkingCheckOut);

    public bool CanManage => _permissionService.HasPermission(Permissions.IncidentManage);

    #region Lập biên bản

    private IReadOnlyList<IncidentTypeOption> _typeOptions = BuildTypeOptions();
    public IReadOnlyList<IncidentTypeOption> TypeOptions
    {
        get => _typeOptions;
        private set => SetProperty(ref _typeOptions, value);
    }

    private static IReadOnlyList<IncidentTypeOption> BuildTypeOptions() => IncidentItemViewModel.Types
        .Select(t => new IncidentTypeOption(t, IncidentItemViewModel.GetTypeName(t)))
        .ToList();

    private bool _isReportFormOpen;
    public bool IsReportFormOpen
    {
        get => _isReportFormOpen;
        set => SetProperty(ref _isReportFormOpen, value);
    }

    private IncidentTypeOption? _newType;
    public IncidentTypeOption? NewType
    {
        get => _newType;
        set
        {
            if (SetProperty(ref _newType, value))
            {
                ValidateNewType();
            }
        }
    }

    private string _newLicensePlate = string.Empty;
    public string NewLicensePlate
    {
        get => _newLicensePlate;
        set
        {
            if (SetProperty(ref _newLicensePlate, value))
            {
                ValidateNewPlate();
            }
        }
    }

    private string _newDescription = string.Empty;
    public string NewDescription
    {
        get => _newDescription;
        set
        {
            if (SetProperty(ref _newDescription, value))
            {
                ValidateNewDescription();
            }
        }
    }

    #endregion

    #region Xử lý biên bản

    private IncidentItemViewModel? _resolvingIncident;
    public IncidentItemViewModel? ResolvingIncident
    {
        get => _resolvingIncident;
        set
        {
            if (SetProperty(ref _resolvingIncident, value))
            {
                OnPropertyChanged(nameof(IsResolvePanelOpen));
            }
        }
    }

    public bool IsResolvePanelOpen => ResolvingIncident != null;

    private string _resolutionText = string.Empty;
    public string ResolutionText
    {
        get => _resolutionText;
        set
        {
            if (SetProperty(ref _resolutionText, value))
            {
                ValidateResolution();
            }
        }
    }

    // Kiểm tra tại ô nhập, dùng đúng giới hạn và câu thông báo của IncidentService
    private string? ValidateNewType()
    {
        var err = NewType == null ? AppText.Get("Msg_Inc_ChooseType") : null;
        ValidateProperty(nameof(NewType), err);
        return err;
    }

    private string? ValidateNewPlate()
    {
        var plate = NewLicensePlate?.Trim() ?? string.Empty;
        var err = plate.Length > IncidentConfiguration.LicensePlateMaxLength
            ? AppText.Get("Msg_IncSvc_PlateTooLong", IncidentConfiguration.LicensePlateMaxLength)
            : null;
        ValidateProperty(nameof(NewLicensePlate), err);
        return err;
    }

    private string? ValidateNewDescription()
    {
        var text = NewDescription?.Trim() ?? string.Empty;
        var err = text.Length == 0
            ? AppText.Get("Msg_IncSvc_DescriptionRequired")
            : text.Length > IncidentConfiguration.TextMaxLength
                ? AppText.Get("Msg_IncSvc_DescriptionTooLong", IncidentConfiguration.TextMaxLength)
                : null;
        ValidateProperty(nameof(NewDescription), err);
        return err;
    }

    private string? ValidateResolution()
    {
        var text = ResolutionText?.Trim() ?? string.Empty;
        var err = text.Length == 0
            ? AppText.Get("Msg_IncSvc_ResolutionRequired")
            : text.Length > IncidentConfiguration.TextMaxLength
                ? AppText.Get("Msg_IncSvc_ResolutionTooLong", IncidentConfiguration.TextMaxLength)
                : null;
        ValidateProperty(nameof(ResolutionText), err);
        return err;
    }

    private bool ValidateReportForm()
    {
        var errors = new[] { ValidateNewType(), ValidateNewPlate(), ValidateNewDescription() };
        return errors.All(e => e is null);
    }

    #endregion

    public AsyncRelayCommand RefreshCommand { get; }
    public RelayCommand OpenReportFormCommand { get; }
    public RelayCommand CancelReportCommand { get; }
    public AsyncRelayCommand SubmitReportCommand { get; }
    public RelayCommand<IncidentItemViewModel> ResolveCommand { get; }
    public RelayCommand CancelResolveCommand { get; }
    public AsyncRelayCommand ConfirmResolveCommand { get; }
    public AsyncRelayCommand ScanOverstayCommand { get; }

    public IncidentsViewModel(IIncidentService incidentService, IPermissionService permissionService, IDialogService dialogService)
    {
        _incidentService = incidentService ?? throw new ArgumentNullException(nameof(incidentService));
        _permissionService = permissionService ?? throw new ArgumentNullException(nameof(permissionService));
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));

        RefreshCommand = new AsyncRelayCommand(LoadDataAsync);
        OpenReportFormCommand = new RelayCommand(OpenReportForm, () => CanReport);
        CancelReportCommand = new RelayCommand(() => IsReportFormOpen = false);
        SubmitReportCommand = new AsyncRelayCommand(SubmitReportAsync, () => CanReport && !IsBusy);
        ResolveCommand = new RelayCommand<IncidentItemViewModel>(item =>
        {
            if (item == null || item.IsResolved) return;
            ResolutionText = string.Empty;
            ResolvingIncident = item;
        }, item => CanManage && item is { IsResolved: false });
        CancelResolveCommand = new RelayCommand(() => ResolvingIncident = null);
        ConfirmResolveCommand = new AsyncRelayCommand(ConfirmResolveAsync, () => CanManage && !IsBusy);
        ScanOverstayCommand = new AsyncRelayCommand(ScanOverstayAsync, () => CanReport && !IsBusy);

        AppText.Changed += OnLanguageChanged;

        _ = LoadDataAsync();
    }

    private void OnLanguageChanged()
    {
        var statusIndex = SelectedStatusFilterIndex;
        var newType = NewType?.Type;

        OnPropertyChanged(nameof(StatusFilterOptions));
        SelectedStatusFilterIndex = statusIndex;
        OnPropertyChanged(nameof(SelectedStatusFilterIndex));

        TypeOptions = BuildTypeOptions();
        NewType = newType is { } t ? TypeOptions.FirstOrDefault(o => o.Type == t) : null;

        foreach (var item in _allIncidents)
            item.RefreshTexts();
    }

    public async Task LoadDataAsync()
    {
        var incidents = await _incidentService.GetIncidentsAsync();
        _allIncidents = incidents.Select(IncidentItemViewModel.FromInfo).ToList();

        TotalIncidents = _allIncidents.Count;
        PendingIncidents = _allIncidents.Count(i => !i.IsResolved);
        ResolvedIncidents = _allIncidents.Count(i => i.IsResolved);

        var selectedId = SelectedIncident?.IncidentId;
        ApplyFilter();
        SelectedIncident = FilteredIncidents.FirstOrDefault(i => i.IncidentId == selectedId);
    }

    private void ApplyFilter()
    {
        var kw = SearchKeyword?.Trim().ToUpperInvariant() ?? string.Empty;
        FilteredIncidents.Clear();

        foreach (var item in _allIncidents)
        {
            var statusMatch = SelectedStatusFilterIndex switch
            {
                1 => !item.IsResolved,
                2 => item.IsResolved,
                _ => true
            };

            var keywordMatch = string.IsNullOrEmpty(kw) ||
                               item.IncidentCode.ToUpperInvariant().Contains(kw) ||
                               item.LicensePlate.ToUpperInvariant().Contains(kw) ||
                               item.IncidentType.ToUpperInvariant().Contains(kw) ||
                               item.ReportedBy.ToUpperInvariant().Contains(kw);

            if (statusMatch && keywordMatch)
            {
                FilteredIncidents.Add(item);
            }
        }
    }

    private void OpenReportForm()
    {
        NewType = TypeOptions.FirstOrDefault();
        NewLicensePlate = string.Empty;
        NewDescription = string.Empty;
        // Mở form mới: chưa nhập gì thì chưa báo lỗi
        ClearErrors(nameof(NewType));
        ClearErrors(nameof(NewLicensePlate));
        ClearErrors(nameof(NewDescription));
        IsReportFormOpen = true;
    }

    private async Task SubmitReportAsync()
    {
        if (!ValidateReportForm())
        {
            return;
        }

        IsBusy = true;
        try
        {
            var result = await _incidentService.ReportAsync(NewType!.Type, NewLicensePlate, NewDescription);
            if (!ShowFailure(result, AppText.Get("Str_Inc_ReportFailedTitle")))
            {
                IsReportFormOpen = false;
                _dialogService.ShowSuccess(AppText.Get("Msg_Inc_Reported", result.Message));
                await LoadDataAsync();
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ConfirmResolveAsync()
    {
        var item = ResolvingIncident;
        if (item == null) return;
        if (ValidateResolution() is not null) return;

        IsBusy = true;
        try
        {
            var result = await _incidentService.ResolveAsync(item.IncidentId, ResolutionText);
            if (!ShowFailure(result, AppText.Get("Str_Inc_ResolveFailedTitle")))
            {
                ResolvingIncident = null;
                _dialogService.ShowSuccess(AppText.Get("Msg_Inc_Resolved", result.Message));
                await LoadDataAsync();
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ScanOverstayAsync()
    {
        IsBusy = true;
        try
        {
            var result = await _incidentService.ScanOverstayAsync();
            if (!ShowFailure(result, AppText.Get("Str_Inc_ScanFailedTitle")))
            {
                var created = int.TryParse(result.Message, out var n) ? n : 0;
                _dialogService.ShowInfo(created == 0
                    ? AppText.Get("Msg_Inc_ScanNone")
                    : AppText.Get("Msg_Inc_ScanCreated", created));
                await LoadDataAsync();
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Hiển thị lỗi của thao tác; trả về true nếu thao tác thất bại.</summary>
    private bool ShowFailure(OperationResult result, string title)
    {
        if (result.Success) return false;

        if (result.IsPermissionDenied)
            _dialogService.ShowWarning(AppText.Get("Msg_Inc_NoPermission"), title);
        else if (result.Error == OperationError.Validation || result.Error == OperationError.NotFound)
            _dialogService.ShowWarning(result.Message, title);
        else
            _dialogService.ShowError($"{title}: {result.Message}", title);

        return true;
    }
}
