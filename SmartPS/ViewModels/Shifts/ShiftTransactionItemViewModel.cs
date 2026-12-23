using SmartPS.Models.Parking;
using SmartPS.Models.Shifts;
using SmartPS.Services.Localization;
using SmartPS.ViewModels;

namespace SmartPS.ViewModels.Shifts;

public class ShiftTransactionItemViewModel : ViewModelBase
{
    private readonly ILocalizationService? _localizationService;
    public FinancialTransaction Transaction { get; }

    public int TransactionId => Transaction.TransactionId;
    public string TransactionCode => Transaction.TransactionCode;
    public DateTime CreatedAtLocal => Transaction.CreatedAt.Kind == DateTimeKind.Utc
        ? Transaction.CreatedAt.ToLocalTime()
        : Transaction.CreatedAt;
    public string LicensePlate => Transaction.ParkingSession?.LicensePlate ?? "--";
    public string CreatedBy => SeededLabels.Display(Transaction.CreatedByUser?.FullName ?? $"User #{Transaction.CreatedByUserId}");
    public string ReferenceCode => string.IsNullOrWhiteSpace(Transaction.ReferenceCode) ? "--" : Transaction.ReferenceCode!;
    public string Note => Transaction.Type == FinancialTransactionType.MonthlyTicketFee
        ? AppText.Get(Transaction.Note == nameof(TicketHistoryAction.Renew) ? "Str_Shifts_Renew" : "Str_Shifts_Issue")
        : string.IsNullOrWhiteSpace(Transaction.Note) ? "--" : Transaction.Note!;
    public decimal Amount => Transaction.Amount;
    public string AmountFormatted => Money.Format(Transaction.Amount);
    public string LocalizedAmountFormatted => _localizationService?.GetString("Str_Shifts_CurrencyFormat", Transaction.Amount) ?? AmountFormatted;

    public string LocalizedTypeText => _localizationService?.GetString(Transaction.Type switch
    {
        FinancialTransactionType.MonthlyTicketFee => "Str_Shifts_MonthlyFee",
        FinancialTransactionType.ParkingFee => "Str_Shifts_TypeParkingFee",
        FinancialTransactionType.Refund => "Str_Shifts_TypeRefund",
        FinancialTransactionType.Adjustment => "Str_Shifts_TypeAdjustment",
        FinancialTransactionType.Incident => "Str_Shifts_TypeIncident",
        _ => string.Empty
    }) ?? TypeText;

    public string LocalizedPaymentMethodText => _localizationService?.GetString(Transaction.PaymentMethod switch
    {
        PaymentMethod.Cash => "Str_Shifts_PaymentCash",
        PaymentMethod.VietQR => "Str_Shifts_PaymentVietQr",
        PaymentMethod.Card => "Str_Shifts_PaymentCard",
        PaymentMethod.Free => "Str_Shifts_PaymentFree",
        _ => string.Empty
    }) ?? PaymentMethodText;

    public string TypeText => Transaction.Type switch
    {
        FinancialTransactionType.MonthlyTicketFee => AppText.Get("Str_Shifts_MonthlyFee"),
        FinancialTransactionType.ParkingFee => AppText.Get("Str_Shift_TxParkingFee"),
        FinancialTransactionType.Refund => AppText.Get("Str_Shift_TxRefund"),
        FinancialTransactionType.Adjustment => AppText.Get("Str_Shift_TxAdjustment"),
        FinancialTransactionType.Incident => AppText.Get("Str_Shift_TxIncident"),
        _ => Transaction.Type.ToString()
    };

    public string PaymentMethodText => Transaction.PaymentMethod switch
    {
        PaymentMethod.Cash => AppText.Get("Str_Shift_PayCash"),
        PaymentMethod.VietQR => "VietQR",
        PaymentMethod.Card => AppText.Get("Str_Shift_PayCard"),
        PaymentMethod.Free => AppText.Get("Str_Shift_PayFree"),
        _ => Transaction.PaymentMethod.ToString()
    };

    public ShiftTransactionItemViewModel(FinancialTransaction transaction, ILocalizationService? localizationService = null)
    {
        Transaction = transaction ?? throw new ArgumentNullException(nameof(transaction));
        _localizationService = localizationService;
    }

    public void RefreshLocalization()
    {
        OnPropertyChanged(nameof(CreatedBy));
        OnPropertyChanged(nameof(AmountFormatted));
        OnPropertyChanged(nameof(LocalizedAmountFormatted));
        OnPropertyChanged(nameof(LocalizedTypeText));
        OnPropertyChanged(nameof(LocalizedPaymentMethodText));
    }
}
