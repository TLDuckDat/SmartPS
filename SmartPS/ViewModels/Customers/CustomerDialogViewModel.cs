using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;
using SmartPS.Models.Parking;
using SmartPS.Services.Customers;
using SmartPS.Services.Localization;
using SmartPS.Services.Validation;

namespace SmartPS.ViewModels.Customers;

public class CustomerDialogViewModel : ValidatableViewModelBase
{
    private readonly IVehiclesService? _vehiclesService;
    private CancellationTokenSource? _quotaCts;

    private string _fullName = string.Empty;
    private string _phoneNumber = string.Empty;
    private string? _identityCard;
    private bool _isResident;
    private Household? _selectedHousehold;
    private string? _initialPlate;
    private VehicleType? _selectedVehicleType;
    private bool _isEditing;
    private string? _errorMessage;
    private string? _quotaStatusText;
    private bool _isOverQuotaWarning;

    public event Action<bool>? RequestClose;

    public ObservableCollection<Household> Households { get; } = new();
    public ObservableCollection<VehicleType> VehicleTypes { get; } = new();

    public string FullName
    {
        get => _fullName;
        set
        {
            if (SetProperty(ref _fullName, value))
            {
                ValidateFullName();
                ErrorMessage = null;
            }
        }
    }

    public string PhoneNumber
    {
        get => _phoneNumber;
        set
        {
            if (SetProperty(ref _phoneNumber, value))
            {
                ValidatePhoneNumber();
                ErrorMessage = null;
            }
        }
    }

    public string? IdentityCard
    {
        get => _identityCard;
        set
        {
            if (SetProperty(ref _identityCard, value))
            {
                ValidateIdentityCard();
                ErrorMessage = null;
            }
        }
    }

    public bool IsResident
    {
        get => _isResident;
        set
        {
            if (SetProperty(ref _isResident, value))
            {
                OnPropertyChanged(nameof(IsExternal));
                if (!value)
                {
                    var external = Households.FirstOrDefault(h => h.HouseholdId == -1);
                    if (external != null && _selectedHousehold?.HouseholdId != -1)
                    {
                        _selectedHousehold = external;
                        OnPropertyChanged(nameof(SelectedHousehold));
                    }
                    ClearQuotaStatus();
                }
                else if (_selectedHousehold == null || _selectedHousehold.HouseholdId == -1)
                {
                    // Khi chuyển sang Cư dân, tự bỏ tùy chọn Khách ngoài để buộc chọn hộ hợp lệ
                    _selectedHousehold = null;
                    OnPropertyChanged(nameof(SelectedHousehold));
                }

                ValidateHousehold();
                ErrorMessage = null;
                _ = RefreshHouseholdQuotaAsync();
            }
        }
    }

    public bool IsExternal
    {
        get => !IsResident;
        set
        {
            if (value == IsResident)
            {
                IsResident = !value;
            }
        }
    }

    public Household? SelectedHousehold
    {
        get => _selectedHousehold;
        set
        {
            if (SetProperty(ref _selectedHousehold, value))
            {
                if (value is { HouseholdId: > 0 } && !_isResident)
                {
                    _isResident = true;
                    OnPropertyChanged(nameof(IsResident));
                    OnPropertyChanged(nameof(IsExternal));
                }
                else if (value is { HouseholdId: -1 } && _isResident)
                {
                    _isResident = false;
                    OnPropertyChanged(nameof(IsResident));
                    OnPropertyChanged(nameof(IsExternal));
                }

                ValidateHousehold();
                ErrorMessage = null;
                _ = RefreshHouseholdQuotaAsync();
            }
        }
    }

    public int? SelectedHouseholdId =>
        (!IsResident || _selectedHousehold == null || _selectedHousehold.HouseholdId <= 0)
            ? null
            : _selectedHousehold.HouseholdId;

    public string? InitialPlate
    {
        get => _initialPlate;
        set
        {
            if (SetProperty(ref _initialPlate, value))
            {
                ValidateInitialPlate();
                ErrorMessage = null;
            }
        }
    }

    public VehicleType? SelectedVehicleType
    {
        get => _selectedVehicleType;
        set => SetProperty(ref _selectedVehicleType, value);
    }

    public bool IsEditing
    {
        get => _isEditing;
        set => SetProperty(ref _isEditing, value);
    }

    public string? ErrorMessage
    {
        get => _errorMessage;
        set => SetProperty(ref _errorMessage, value);
    }

    public string? QuotaStatusText
    {
        get => _quotaStatusText;
        private set
        {
            if (SetProperty(ref _quotaStatusText, value))
            {
                OnPropertyChanged(nameof(HasQuotaStatus));
            }
        }
    }

    public bool HasQuotaStatus => !string.IsNullOrWhiteSpace(QuotaStatusText);

    public bool IsOverQuotaWarning
    {
        get => _isOverQuotaWarning;
        private set => SetProperty(ref _isOverQuotaWarning, value);
    }

    public ICommand SaveCommand { get; }
    public ICommand CancelCommand { get; }

    public CustomerDialogViewModel(
        IEnumerable<Household>? households = null,
        IEnumerable<VehicleType>? vehicleTypes = null,
        Customer? existing = null,
        IVehiclesService? vehiclesService = null)
    {
        _vehiclesService = vehiclesService;
        SaveCommand = new RelayCommand(OnSave);
        CancelCommand = new RelayCommand(() => RequestClose?.Invoke(false));

        var externalHousehold = new Household
        {
            HouseholdId = -1,
            ApartmentCode = AppText.Get("Str_Customers_DlgExternalOption")
        };
        Households.Add(externalHousehold);

        if (households != null)
        {
            foreach (var h in households)
            {
                if (h.HouseholdId != -1)
                    Households.Add(h);
            }
        }

        if (vehicleTypes != null)
        {
            foreach (var vt in vehicleTypes)
                VehicleTypes.Add(vt);
        }

        if (VehicleTypes.Count == 0)
        {
            VehicleTypes.Add(new VehicleType { VehicleTypeId = 1, TypeName = "Xe máy" });
            VehicleTypes.Add(new VehicleType { VehicleTypeId = 2, TypeName = "Xe ô tô" });
            VehicleTypes.Add(new VehicleType { VehicleTypeId = 3, TypeName = "Xe đạp / Xe điện" });
        }

        _isResident = false;
        _selectedHousehold = externalHousehold;
        SelectedVehicleType = VehicleTypes.FirstOrDefault();

        if (existing != null)
        {
            IsEditing = true;
            EditingCustomerId = existing.CustomerId;
            _fullName = existing.FullName;
            _phoneNumber = existing.PhoneNumber;
            _identityCard = existing.HasIdentityCard
                ? SmartPS.Services.Security.IdentityCardProtector.Mask(existing.IdentityCardLast4)
                : null;

            if (existing.HouseholdId.HasValue)
            {
                _isResident = true;
                _selectedHousehold = Households.FirstOrDefault(h => h.HouseholdId == existing.HouseholdId.Value);
            }
        }
    }

    private string? ValidateFullName()
    {
        var err = string.IsNullOrWhiteSpace(FullName) ? AppText.Get("Msg_Customers_DlgNameRequired") : null;
        ValidateProperty(nameof(FullName), err);
        return err;
    }

    private string? ValidatePhoneNumber()
    {
        var err = InputValidationRules.ValidatePhoneNumber(PhoneNumber, required: true);
        ValidateProperty(nameof(PhoneNumber), err);
        return err;
    }

    private string? ValidateIdentityCard()
    {
        var err = InputValidationRules.ValidateIdentityCard(IdentityCard, required: false, allowMasked: IsEditing);
        ValidateProperty(nameof(IdentityCard), err);
        return err;
    }

    private string? ValidateHousehold()
    {
        var err = InputValidationRules.ValidateResidentHousehold(IsResident, SelectedHouseholdId);
        ValidateProperty(nameof(SelectedHousehold), err);
        return err;
    }

    private string? ValidateInitialPlate()
    {
        var err = string.IsNullOrWhiteSpace(InitialPlate)
            ? null
            : InputValidationRules.ValidateLicensePlate(InitialPlate, required: false);
        ValidateProperty(nameof(InitialPlate), err);
        return err;
    }

    public bool Validate()
    {
        var errors = new[]
        {
            ValidateFullName(),
            ValidatePhoneNumber(),
            ValidateIdentityCard(),
            ValidateHousehold(),
            ValidateInitialPlate()
        };

        var firstError = errors.FirstOrDefault(e => !string.IsNullOrWhiteSpace(e));
        ErrorMessage = firstError;
        return firstError is null;
    }

    private void ClearQuotaStatus()
    {
        QuotaStatusText = null;
        IsOverQuotaWarning = false;
    }

    private async Task RefreshHouseholdQuotaAsync()
    {
        _quotaCts?.Cancel();
        _quotaCts?.Dispose();

        if (_vehiclesService is null || SelectedHouseholdId is not { } householdId)
        {
            ClearQuotaStatus();
            return;
        }

        _quotaCts = new CancellationTokenSource();
        var ct = _quotaCts.Token;

        try
        {
            var status = await _vehiclesService.GetHouseholdQuotaStatusAsync(householdId, ct);
            if (ct.IsCancellationRequested || status is null) return;

            if (status.IsAtOrOverLimit)
            {
                IsOverQuotaWarning = true;
                QuotaStatusText = $"Hộ {status.ApartmentCode} đã đăng ký {status.CurrentActiveVehicles}/{status.MaxVehicles} xe (đạt hạn mức). Xe thêm mới sẽ bị chặn hoặc tính giá vượt định mức.";
            }
            else
            {
                IsOverQuotaWarning = false;
                QuotaStatusText = $"Hộ {status.ApartmentCode}: đang đăng ký {status.CurrentActiveVehicles}/{status.MaxVehicles} xe.";
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            ClearQuotaStatus();
        }
    }

    private void OnSave()
    {
        if (!Validate()) return;
        RequestClose?.Invoke(true);
    }

    public int? EditingCustomerId { get; private set; }

    public UpdateCustomerRequest ToUpdateRequest() => new(
        EditingCustomerId ?? 0,
        FullName.Trim(),
        InputValidationRules.NormalizePhone(PhoneNumber),
        string.IsNullOrWhiteSpace(IdentityCard) ? null : IdentityCard.Trim(),
        SelectedHouseholdId);

    public CreateCustomerRequest ToRequest()
    {
        return new CreateCustomerRequest(
            FullName.Trim(),
            InputValidationRules.NormalizePhone(PhoneNumber),
            string.IsNullOrWhiteSpace(IdentityCard) ? null : IdentityCard.Trim(),
            SelectedHouseholdId,
            string.IsNullOrWhiteSpace(InitialPlate) ? null : InitialPlate.Trim(),
            SelectedVehicleType?.VehicleTypeId
        );
    }
}
