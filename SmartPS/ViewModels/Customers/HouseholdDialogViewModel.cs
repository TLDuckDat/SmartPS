using System;
using System.Globalization;
using System.Windows.Input;
using SmartPS.Services.Customers;
using SmartPS.Services.Localization;

namespace SmartPS.ViewModels.Customers;

public class HouseholdDialogViewModel : ValidatableViewModelBase
{
    private string _apartmentCode = string.Empty;
    private int? _maxVehicles;
    private string _maxVehiclesText = string.Empty;
    private string? _notes;
    private string? _errorMessage;

    public event Action<bool>? RequestClose;

    public string ApartmentCode
    {
        get => _apartmentCode;
        set
        {
            if (SetProperty(ref _apartmentCode, value))
            {
                ValidateApartmentCode();
                ErrorMessage = null;
            }
        }
    }

    public int? MaxVehicles
    {
        get => _maxVehicles;
        set
        {
            if (SetProperty(ref _maxVehicles, value))
            {
                _maxVehiclesText = value?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
                OnPropertyChanged(nameof(MaxVehiclesText));
                ValidateMaxVehicles();
                ErrorMessage = null;
            }
        }
    }

    public string MaxVehiclesText
    {
        get => _maxVehiclesText;
        set
        {
            if (SetProperty(ref _maxVehiclesText, value))
            {
                if (string.IsNullOrWhiteSpace(value))
                {
                    _maxVehicles = null;
                    OnPropertyChanged(nameof(MaxVehicles));
                }
                else if (int.TryParse(value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                {
                    _maxVehicles = parsed;
                    OnPropertyChanged(nameof(MaxVehicles));
                }
                ValidateMaxVehicles();
                ErrorMessage = null;
            }
        }
    }

    public string? Notes
    {
        get => _notes;
        set => SetProperty(ref _notes, value);
    }

    public string? ErrorMessage
    {
        get => _errorMessage;
        set => SetProperty(ref _errorMessage, value);
    }

    public ICommand SaveCommand { get; }
    public ICommand CancelCommand { get; }

    public bool IsEditing { get; }
    public int? EditingHouseholdId { get; }

    public HouseholdDialogViewModel(SmartPS.Models.Parking.Household? existing = null)
    {
        SaveCommand = new RelayCommand(OnSave);
        CancelCommand = new RelayCommand(() => RequestClose?.Invoke(false));

        if (existing != null)
        {
            IsEditing = true;
            EditingHouseholdId = existing.HouseholdId;
            _apartmentCode = existing.ApartmentCode;
            _maxVehicles = existing.MaxVehicles;
            _maxVehiclesText = existing.MaxVehicles?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
            _notes = existing.Notes;
        }
    }

    private string? ValidateApartmentCode()
    {
        var err = string.IsNullOrWhiteSpace(ApartmentCode)
            ? AppText.Get("Msg_Customers_DlgAptRequired")
            : null;
        ValidateProperty(nameof(ApartmentCode), err);
        return err;
    }

    private string? ValidateMaxVehicles()
    {
        string? err = null;
        if (!string.IsNullOrWhiteSpace(MaxVehiclesText))
        {
            if (!int.TryParse(MaxVehiclesText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) || parsed < 1 || parsed > 50)
            {
                err = AppText.Get("Msg_Customers_DlgAptMaxVehicles");
            }
        }
        else if (MaxVehicles.HasValue && (MaxVehicles.Value < 1 || MaxVehicles.Value > 50))
        {
            err = AppText.Get("Msg_Customers_DlgAptMaxVehicles");
        }

        ValidateProperty(nameof(MaxVehiclesText), err);
        return err;
    }

    public bool Validate()
    {
        var err1 = ValidateApartmentCode();
        var err2 = ValidateMaxVehicles();
        ErrorMessage = err1 ?? err2;
        return ErrorMessage is null;
    }

    private void OnSave()
    {
        if (!Validate()) return;
        RequestClose?.Invoke(true);
    }

    public UpdateHouseholdRequest ToUpdateRequest() => new(
        EditingHouseholdId ?? 0,
        ApartmentCode.Trim(),
        MaxVehicles,
        string.IsNullOrWhiteSpace(Notes) ? null : Notes.Trim());

    public CreateHouseholdRequest ToRequest()
    {
        return new CreateHouseholdRequest(
            ApartmentCode.Trim(),
            MaxVehicles,
            string.IsNullOrWhiteSpace(Notes) ? null : Notes.Trim()
        );
    }
}
