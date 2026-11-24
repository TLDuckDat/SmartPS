using System.Globalization;
using SmartPS.Models.Auth;
using SmartPS.Models.Parking;
using SmartPS.Models.Shifts;
using SmartPS.ViewModels.Shifts;

namespace SmartPS.Tests.Unit;

public class ShiftItemViewModelTests
{
    private static readonly EchoLocalizationService Loc = new();

    // ---- ShiftHistoryItemViewModel ------------------------------------------------------------------------------

    [Fact]
    public void History_item_rejects_null_arguments()
    {
        Assert.Throws<ArgumentNullException>(() => new ShiftHistoryItemViewModel(null!, Loc));
        Assert.Throws<ArgumentNullException>(() => new ShiftHistoryItemViewModel(new Shift(), null!));
    }

    [Fact]
    public void History_item_uses_shift_code_or_falls_back_to_id_based_code()
    {
        Assert.Equal("CA-260101-0001", new ShiftHistoryItemViewModel(new Shift { ShiftId = 4, ShiftCode = "CA-260101-0001" }, Loc).ShiftCode);
        Assert.Equal("CA-#4", new ShiftHistoryItemViewModel(new Shift { ShiftId = 4 }, Loc).ShiftCode);
        Assert.Equal("CA-#4", new ShiftHistoryItemViewModel(new Shift { ShiftId = 4, ShiftCode = "  " }, Loc).ShiftCode);
    }

    [Fact]
    public void History_item_employee_name_falls_back_to_user_id()
    {
        var withUser = new Shift { ShiftId = 1, OpenedByUserId = 9, OpenedByUser = new User { FullName = "Lê Thu" } };
        Assert.Equal("Lê Thu", new ShiftHistoryItemViewModel(withUser, Loc).EmployeeName);
        Assert.Equal("User #9", new ShiftHistoryItemViewModel(new Shift { OpenedByUserId = 9 }, Loc).EmployeeName);
    }

    [Fact]
    public void History_item_shows_placeholders_for_cash_not_known_yet()
    {
        var vm = new ShiftHistoryItemViewModel(new Shift { ShiftId = 1, BeginningCash = 50_000m }, Loc);

        Assert.Equal("Str_Shifts_CurrencyFormat:50000", vm.BeginningCashFormatted);
        Assert.Equal("--", vm.ExpectedCashFormatted);
        Assert.Equal("--", vm.ActualCashFormatted);
        Assert.Equal("--", vm.DifferenceFormatted);
        Assert.Null(vm.ClosedAtLocal);
    }

    [Fact]
    public void History_item_formats_closed_shift_amounts_including_zero_and_negative_difference()
    {
        var shift = new Shift
        {
            ShiftId = 1, BeginningCash = 1m, ExpectedCash = 0m, ActualCash = 80_000m, Difference = -20_000m,
            ClosedAt = new DateTime(2026, 11, 10, 8, 0, 0, DateTimeKind.Utc)
        };
        var vm = new ShiftHistoryItemViewModel(shift, Loc);

        Assert.Equal("Str_Shifts_CurrencyFormat:0", vm.ExpectedCashFormatted);
        Assert.Equal("Str_Shifts_CurrencyFormat:80000", vm.ActualCashFormatted);
        Assert.Equal("Str_Shifts_CurrencyFormat:-20000", vm.DifferenceFormatted);
        Assert.Equal(shift.ClosedAt.Value.ToLocalTime(), vm.ClosedAtLocal);
    }

    [Theory]
    [InlineData(ShiftStatus.Active, "Str_Shifts_StatusActive")]
    [InlineData(ShiftStatus.Locked, "Str_Shifts_StatusLocked")]
    [InlineData(ShiftStatus.Reviewed, "Str_Shifts_StatusReviewed")]
    public void History_item_status_text_follows_status(ShiftStatus status, string expectedKey)
    {
        Assert.Equal(expectedKey, new ShiftHistoryItemViewModel(new Shift { Status = status }, Loc).StatusText);
    }

    [Fact]
    public void History_item_converts_utc_times_to_local_and_keeps_unspecified()
    {
        var utc = new DateTime(2026, 11, 10, 1, 0, 0, DateTimeKind.Utc);
        Assert.Equal(utc.ToLocalTime(), new ShiftHistoryItemViewModel(new Shift { OpenedAt = utc }, Loc).OpenedAtLocal);

        var unspecified = new DateTime(2026, 11, 10, 1, 0, 0, DateTimeKind.Unspecified);
        Assert.Equal(unspecified, new ShiftHistoryItemViewModel(new Shift { OpenedAt = unspecified }, Loc).OpenedAtLocal);
    }

    [Fact]
    public void History_item_RefreshLocalization_raises_text_properties()
    {
        var vm = new ShiftHistoryItemViewModel(new Shift(), Loc);
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        vm.RefreshLocalization();

        Assert.Equal(
            new[] { "BeginningCashFormatted", "ExpectedCashFormatted", "ActualCashFormatted", "DifferenceFormatted", "StatusText" },
            raised);
    }

    // ---- ShiftTransactionItemViewModel --------------------------------------------------------------------------

    private static FinancialTransaction Tx(FinancialTransactionType type = FinancialTransactionType.ParkingFee,
        PaymentMethod method = PaymentMethod.Cash, decimal amount = 5000m) => new()
    {
        TransactionId = 3,
        TransactionCode = "GD-261110-0003",
        Type = type,
        PaymentMethod = method,
        Amount = amount,
        CreatedByUserId = 8
    };

    [Fact]
    public void Transaction_item_rejects_null_transaction()
    {
        Assert.Throws<ArgumentNullException>(() => new ShiftTransactionItemViewModel(null!));
    }

    [Fact]
    public void Transaction_item_shows_placeholders_for_missing_optional_fields()
    {
        var vm = new ShiftTransactionItemViewModel(Tx());

        Assert.Equal("--", vm.LicensePlate);
        Assert.Equal("--", vm.ReferenceCode);
        Assert.Equal("--", vm.Note);
        Assert.Equal("User #8", vm.CreatedBy);
        Assert.Equal("GD-261110-0003", vm.TransactionCode);
    }

    [Fact]
    public void Transaction_item_shows_plate_user_reference_and_note_when_present()
    {
        var tx = Tx();
        tx.ParkingSession = new ParkingSession { LicensePlate = "51F12345" };
        tx.CreatedByUser = new User { FullName = "Trần An" };
        tx.ReferenceCode = "FT123";
        tx.Note = "ghi chú";

        var vm = new ShiftTransactionItemViewModel(tx);

        Assert.Equal("51F12345", vm.LicensePlate);
        Assert.Equal("Trần An", vm.CreatedBy);
        Assert.Equal("FT123", vm.ReferenceCode);
        Assert.Equal("ghi chú", vm.Note);
    }

    [Fact]
    public void Transaction_item_blank_reference_and_note_become_placeholders()
    {
        var tx = Tx();
        tx.ReferenceCode = "  ";
        tx.Note = "";
        var vm = new ShiftTransactionItemViewModel(tx);
        Assert.Equal("--", vm.ReferenceCode);
        Assert.Equal("--", vm.Note);
    }

    [Theory]
    [InlineData(FinancialTransactionType.ParkingFee, "Phí gửi xe")]
    [InlineData(FinancialTransactionType.Refund, "Hoàn tiền")]
    [InlineData(FinancialTransactionType.Adjustment, "Điều chỉnh")]
    [InlineData(FinancialTransactionType.Incident, "Liên quan sự cố")]
    public void Transaction_item_type_text_is_vietnamese(FinancialTransactionType type, string expected)
    {
        Assert.Equal(expected, new ShiftTransactionItemViewModel(Tx(type)).TypeText);
    }

    [Theory]
    [InlineData(PaymentMethod.Cash, "Tiền mặt")]
    [InlineData(PaymentMethod.VietQR, "VietQR")]
    [InlineData(PaymentMethod.Card, "Thẻ hoặc ví")]
    [InlineData(PaymentMethod.Free, "Miễn phí")]
    public void Transaction_item_payment_text_is_vietnamese(PaymentMethod method, string expected)
    {
        Assert.Equal(expected, new ShiftTransactionItemViewModel(Tx(method: method)).PaymentMethodText);
    }

    [Fact]
    public void Transaction_item_localized_texts_use_the_service_and_fall_back_without_it()
    {
        var withService = new ShiftTransactionItemViewModel(Tx(FinancialTransactionType.Refund, PaymentMethod.VietQR, 7000m), Loc);
        Assert.Equal("Str_Shifts_TypeRefund", withService.LocalizedTypeText);
        Assert.Equal("Str_Shifts_PaymentVietQr", withService.LocalizedPaymentMethodText);
        Assert.Equal("Str_Shifts_CurrencyFormat:7000", withService.LocalizedAmountFormatted);

        var without = new ShiftTransactionItemViewModel(Tx(FinancialTransactionType.Refund, PaymentMethod.VietQR, 7000m));
        Assert.Equal("Hoàn tiền", without.LocalizedTypeText);
        Assert.Equal("VietQR", without.LocalizedPaymentMethodText);
    }

    [Fact]
    public void Transaction_item_amount_text_is_grouped_with_currency_symbol()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("vi-VN");
            var vm = new ShiftTransactionItemViewModel(Tx(amount: 1_250_000m));
            Assert.Equal("1.250.000 đ", vm.AmountFormatted);
            Assert.Equal(1_250_000m, vm.Amount);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void Transaction_item_RefreshLocalization_raises_localized_properties()
    {
        var vm = new ShiftTransactionItemViewModel(Tx(), Loc);
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        vm.RefreshLocalization();

        Assert.Equal(new[] { "LocalizedAmountFormatted", "LocalizedTypeText", "LocalizedPaymentMethodText" }, raised);
    }

    // ---- filter options -----------------------------------------------------------------------------------------

    [Fact]
    public void Filter_options_raise_PropertyChanged_for_display_name()
    {
        var user = new ShiftUserFilterOption { UserId = 3 };
        var status = new ShiftStatusFilterOption { Status = ShiftStatus.Locked };
        var raised = new List<string?>();
        user.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        status.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        user.DisplayName = "A";
        user.DisplayName = "A";
        status.DisplayName = "B";

        Assert.Equal(new[] { "DisplayName", "DisplayName" }, raised);
        Assert.Equal(3, user.UserId);
        Assert.Equal(ShiftStatus.Locked, status.Status);
    }
}
