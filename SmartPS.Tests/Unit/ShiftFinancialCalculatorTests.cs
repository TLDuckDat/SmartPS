using SmartPS.Models.Parking;
using SmartPS.Models.Shifts;
using SmartPS.Services.Shifts;

namespace SmartPS.Tests.Unit;

public class ShiftFinancialCalculatorTests
{
    private static FinancialTransaction Tx(FinancialTransactionType type, PaymentMethod method, decimal amount)
        => new() { Type = type, PaymentMethod = method, Amount = amount };

    private static Shift NewShift(decimal beginning = 0m) => new() { ShiftId = 1, BeginningCash = beginning };

    [Fact]
    public void Null_arguments_are_rejected()
    {
        Assert.Throws<ArgumentNullException>(() => ShiftFinancialCalculator.BuildDashboard(null!, new List<FinancialTransaction>()));
        Assert.Throws<ArgumentNullException>(() => ShiftFinancialCalculator.BuildDashboard(NewShift(), null!));
    }

    [Fact]
    public void Empty_shift_expects_only_the_beginning_cash()
    {
        var d = ShiftFinancialCalculator.BuildDashboard(NewShift(500_000m), new List<FinancialTransaction>());
        Assert.Equal(0m, d.TotalRevenue);
        Assert.Equal(0, d.TransactionCount);
        Assert.Equal(500_000m, d.ExpectedCash);
        Assert.Equal(0m, d.RefundTotal);
        Assert.Equal(0m, d.AdjustmentTotal);
    }

    [Fact]
    public void Revenue_is_split_by_payment_method()
    {
        var list = new List<FinancialTransaction>
        {
            Tx(FinancialTransactionType.ParkingFee, PaymentMethod.Cash, 10_000m),
            Tx(FinancialTransactionType.ParkingFee, PaymentMethod.Cash, 5_000m),
            Tx(FinancialTransactionType.ParkingFee, PaymentMethod.VietQR, 20_000m),
            Tx(FinancialTransactionType.ParkingFee, PaymentMethod.Card, 7_000m),
        };
        var d = ShiftFinancialCalculator.BuildDashboard(NewShift(), list);
        Assert.Equal(15_000m, d.CashRevenue);
        Assert.Equal(20_000m, d.QrRevenue);
        Assert.Equal(7_000m, d.CardRevenue);
        Assert.Equal(42_000m, d.TotalRevenue);
        Assert.Equal(4, d.TransactionCount);
    }

    [Fact]
    public void Free_and_zero_amount_fees_are_not_revenue_but_are_counted()
    {
        var list = new List<FinancialTransaction>
        {
            Tx(FinancialTransactionType.ParkingFee, PaymentMethod.Free, 0m),
            Tx(FinancialTransactionType.ParkingFee, PaymentMethod.Cash, 0m),
            Tx(FinancialTransactionType.ParkingFee, PaymentMethod.Cash, 8_000m),
        };
        var d = ShiftFinancialCalculator.BuildDashboard(NewShift(), list);
        Assert.Equal(8_000m, d.TotalRevenue);
        Assert.Equal(3, d.TransactionCount);
    }

    [Fact]
    public void Refunds_and_adjustments_are_not_revenue()
    {
        var list = new List<FinancialTransaction>
        {
            Tx(FinancialTransactionType.ParkingFee, PaymentMethod.Cash, 30_000m),
            Tx(FinancialTransactionType.Refund, PaymentMethod.Cash, -10_000m),
            Tx(FinancialTransactionType.Adjustment, PaymentMethod.Cash, 2_000m),
            Tx(FinancialTransactionType.Incident, PaymentMethod.Cash, 50_000m),
        };
        var d = ShiftFinancialCalculator.BuildDashboard(NewShift(), list);
        Assert.Equal(30_000m, d.TotalRevenue);
        Assert.Equal(30_000m, d.CashRevenue);
    }

    [Fact]
    public void Refund_total_is_reported_as_positive_whatever_the_stored_sign()
    {
        var negative = ShiftFinancialCalculator.BuildDashboard(NewShift(),
            new List<FinancialTransaction> { Tx(FinancialTransactionType.Refund, PaymentMethod.Cash, -12_000m) });
        var positive = ShiftFinancialCalculator.BuildDashboard(NewShift(),
            new List<FinancialTransaction> { Tx(FinancialTransactionType.Refund, PaymentMethod.Cash, 12_000m) });
        Assert.Equal(12_000m, negative.RefundTotal);
        Assert.Equal(12_000m, positive.RefundTotal);
    }

    [Fact]
    public void Adjustment_total_keeps_sign()
    {
        var list = new List<FinancialTransaction>
        {
            Tx(FinancialTransactionType.Adjustment, PaymentMethod.Cash, 5_000m),
            Tx(FinancialTransactionType.Adjustment, PaymentMethod.Cash, -2_000m),
        };
        Assert.Equal(3_000m, ShiftFinancialCalculator.BuildDashboard(NewShift(), list).AdjustmentTotal);
    }

    [Fact]
    public void Expected_cash_is_beginning_plus_all_cash_movements_only()
    {
        var list = new List<FinancialTransaction>
        {
            Tx(FinancialTransactionType.ParkingFee, PaymentMethod.Cash, 40_000m),
            Tx(FinancialTransactionType.ParkingFee, PaymentMethod.VietQR, 99_000m),
            Tx(FinancialTransactionType.ParkingFee, PaymentMethod.Card, 11_000m),
            Tx(FinancialTransactionType.Refund, PaymentMethod.Cash, -10_000m),
            Tx(FinancialTransactionType.Adjustment, PaymentMethod.Cash, -3_000m),
        };
        var d = ShiftFinancialCalculator.BuildDashboard(NewShift(100_000m), list);
        Assert.Equal(127_000m, d.ExpectedCash);
    }

    [Fact]
    public void Dashboard_exposes_the_same_shift_and_transactions()
    {
        var shift = NewShift();
        IReadOnlyList<FinancialTransaction> list = new List<FinancialTransaction>
            { Tx(FinancialTransactionType.ParkingFee, PaymentMethod.Cash, 1m) };
        var d = ShiftFinancialCalculator.BuildDashboard(shift, list);
        Assert.Same(shift, d.Shift);
        Assert.Same(list, d.Transactions);
    }
}
