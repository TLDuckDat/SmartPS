using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Input;
using SmartPS.Models.Parking;
using SmartPS.Services.Customers;
using SmartPS.Services.Localization;
using SmartPS.Services.Validation;

namespace SmartPS.ViewModels.Customers;

public class VehicleDialogViewModel : ValidatableViewModelBase
{
    private readonly IVehiclesService? _vehiclesService;
    private CancellationTokenSource? _quotaCts;

    private Customer? _selectedCustomer;
    private VehicleType? _selectedVehicleType;
    private string _licensePlate = string.Empty;
    private string? _errorMessage;
    private string? _quotaStatusText;
    private bool _isOverQuotaWarning;

    public event Action<bool>? RequestClose;

    public ObservableCollection<Customer> Customers { get; } = new();
    public ObservableCollection<VehicleType> VehicleTypes { get; } = new();

    public Customer? SelectedCustomer
    {
        get => _selectedCustomer;
        set
        {
            if (SetProperty(ref _selectedCustomer, value))
            {
                ValidateCustomer();
                ErrorMessage = null;
                _ = RefreshHouseholdQuotaAsync();
            }
        }
    }

    public VehicleType? SelectedVehicleType
    {
        get => _selectedVehicleType;
        set
        {
            if (SetProperty(ref _selectedVehicleType, value))
            {
                ValidateVehicleType();
                ErrorMessage = null;
            }
        }
    }

    public string LicensePlate
    {
        get => _licensePlate;
        set
        {
            if (SetProperty(ref _licensePlate, value))
            {
                ValidateLicensePlate();
                ErrorMessage = null;
            }
        }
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

    public VehicleDialogViewModel(
        IEnumerable<Customer>? customers = null,
        IEnumerable<VehicleType>? vehicleTypes = null,
        int? preselectedCustomerId = null,
        IVehiclesService? vehiclesService = null)
    {
        _vehiclesService = vehiclesService;
        SaveCommand = new RelayCommand(OnSave);
        CancelCommand = new RelayCommand(() => RequestClose?.Invoke(false));

        if (customers != null)
        {
            foreach (var c in customers)
                Customers.Add(c);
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

        if (preselectedCustomerId.HasValue)
        {
            _selectedCustomer = Customers.FirstOrDefault(c => c.CustomerId == preselectedCustomerId.Value);
        }

        if (_selectedCustomer == null && Customers.Count > 0)
        {
            _selectedCustomer = Customers[0];
        }

        _selectedVehicleType = VehicleTypes.FirstOrDefault();

        _ = RefreshHouseholdQuotaAsync();
    }

    private string? ValidateLicensePlate()
    {
        var err = InputValidationRules.ValidateLicensePlate(LicensePlate, required: true);
        ValidateProperty(nameof(LicensePlate), err);
        return err;
    }

    private string? ValidateCustomer()
    {
        var err = SelectedCustomer == null ? AppText.Get("Msg_Customers_DlgChooseOwner") : null;
        ValidateProperty(nameof(SelectedCustomer), err);
        return err;
    }

    private string? ValidateVehicleType()
    {
        var err = SelectedVehicleType == null ? "Vui lòng chọn loại phương tiện." : null;
        ValidateProperty(nameof(SelectedVehicleType), err);
        return err;
    }

    public bool Validate()
    {
        var errors = new[]
        {
            ValidateLicensePlate(),
            ValidateCustomer(),
            ValidateVehicleType()
        };

        var firstError = errors.FirstOrDefault(e => !string.IsNullOrWhiteSpace(e));
        ErrorMessage = firstError;
        return firstError is null;
    }

    private async Task RefreshHouseholdQuotaAsync()
    {
        _quotaCts?.Cancel();
        _quotaCts?.Dispose();

        if (_vehiclesService is null || SelectedCustomer?.HouseholdId is not { } householdId)
        {
            QuotaStatusText = null;
            IsOverQuotaWarning = false;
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
                QuotaStatusText = $"Cảnh báo vượt hạn mức: Hộ {status.ApartmentCode} đã có {status.CurrentActiveVehicles}/{status.MaxVehicles} xe. Xe đăng ký thêm sẽ vượt định mức của hộ.";
            }
            else
            {
                IsOverQuotaWarning = false;
                QuotaStatusText = $"Hộ {status.ApartmentCode}: đang đăng ký {status.CurrentActiveVehicles}/{status.MaxVehicles} xe (còn {status.MaxVehicles - status.CurrentActiveVehicles} suất).";
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            QuotaStatusText = null;
            IsOverQuotaWarning = false;
        }
    }

    private void OnSave()
    {
        if (!Validate()) return;
        RequestClose?.Invoke(true);
    }

    public CreateVehicleRequest ToRequest()
    {
        var cleanPlate = Regex.Replace(LicensePlate?.Trim() ?? string.Empty, @"[^a-zA-Z0-9]", "").ToUpperInvariant();
        return new CreateVehicleRequest(
            SelectedCustomer!.CustomerId,
            cleanPlate,
            SelectedVehicleType!.VehicleTypeId
        );
    }
}
