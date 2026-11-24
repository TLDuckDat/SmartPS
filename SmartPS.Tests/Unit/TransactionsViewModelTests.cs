using SmartPS.Models.Auth;
using SmartPS.Models.Parking;
using SmartPS.Models.Payment;
using SmartPS.Models.Shifts;
using SmartPS.Services.Authorization;
using SmartPS.Services.Payment;
using SmartPS.ViewModels.Transactions;
using PaymentEntity = SmartPS.Models.Payment.Payment;

namespace SmartPS.Tests.Unit;

/// <summary>
/// Sổ giao dịch: nạp theo nhân viên đăng nhập, thống kê, các bộ lọc (từ khoá, trạng thái, hình thức, nhân viên, ca),
/// xem chi tiết thanh toán và điều kiện bật nút hoàn tiền (Payment.Refund + giao dịch đã thanh toán).
/// </summary>
public class TransactionsViewModelTests
{
    private sealed record Harness(
        TransactionsViewModel Vm,
        FakeGateControlService Gate,
        FakePaymentService Payments,
        FakeShiftService Shifts,
        StubAuthService Auth,
        User User);

    private static Harness Create(User? user, Action<FakeGateControlService, FakePaymentService, FakeShiftService, StubAuthService>? seed = null)
    {
        var context = new CurrentUserContext();
        if (user is not null)
        {
            context.SetUser(user);
        }

        var gate = new FakeGateControlService();
        var payments = new FakePaymentService();
        var shifts = new FakeShiftService();
        var auth = new StubAuthService(context);
        seed?.Invoke(gate, payments, shifts, auth);
        var vm = new TransactionsViewModel(gate, payments, auth, shifts, new PermissionService(context), new EchoLocalizationService());
        return new Harness(vm, gate, payments, shifts, auth, user!);
    }

    private static ParkingSession Session(int id, string plate, SessionStatus status, decimal fee, PaymentMethod method,
        int createdBy, DateTime? checkIn = null, string? ticket = null) => new()
    {
        SessionId = id,
        LicensePlate = plate,
        TicketCode = ticket ?? $"VL-{id:D4}",
        Status = status,
        TotalFee = fee,
        PaymentMethod = method,
        CreatedByUserId = createdBy,
        CheckInTime = checkIn ?? new DateTime(2026, 11, 10, 1, 0, 0, DateTimeKind.Utc)
    };

    private static PaymentHistoryItem Pay(int id, PaymentStatus status, PaymentMethod method = PaymentMethod.VietQR,
        string reference = "SP0001", string plate = "51F12345", int? checkoutUser = null, int? shiftId = null) => new()
    {
        PaymentId = id,
        TransactionReference = reference,
        LicensePlate = plate,
        TicketCode = $"VL-{id:D4}",
        Amount = 10_000m,
        Status = status,
        PaymentMethod = method,
        CheckoutUserId = checkoutUser,
        ShiftId = shiftId
    };

    // ---- construction & loading ---------------------------------------------------------------------------------

    [Fact]
    public void Constructor_rejects_null_dependencies()
    {
        var context = new CurrentUserContext();
        var gate = new FakeGateControlService();
        var pay = new FakePaymentService();
        var auth = new StubAuthService(context);
        var shifts = new FakeShiftService();
        var perms = new PermissionService(context);
        var loc = new EchoLocalizationService();

        Assert.Throws<ArgumentNullException>(() => new TransactionsViewModel(null!, pay, auth, shifts, perms, loc));
        Assert.Throws<ArgumentNullException>(() => new TransactionsViewModel(gate, null!, auth, shifts, perms, loc));
        Assert.Throws<ArgumentNullException>(() => new TransactionsViewModel(gate, pay, null!, shifts, perms, loc));
        Assert.Throws<ArgumentNullException>(() => new TransactionsViewModel(gate, pay, auth, null!, perms, loc));
        Assert.Throws<ArgumentNullException>(() => new TransactionsViewModel(gate, pay, auth, shifts, null!, loc));
        Assert.Throws<ArgumentNullException>(() => new TransactionsViewModel(gate, pay, auth, shifts, perms, null!));
    }

    [Fact]
    public void Nobody_logged_in_loads_nothing()
    {
        var h = Create(null);

        Assert.Empty(h.Gate.HistoryRequests);
        Assert.Empty(h.Payments.HistoryRequests);
        Assert.Empty(h.Vm.FilteredSessions);
        Assert.False(h.Vm.IsLoading);
    }

    [Fact]
    public void Constructor_loads_data_scoped_to_the_logged_in_user()
    {
        var user = TestUsers.Operator();
        var h = Create(user);

        var gateRequest = Assert.Single(h.Gate.HistoryRequests);
        Assert.Equal(user.UserId, gateRequest.UserId);
        Assert.Equal(1000, gateRequest.Limit);
        var payRequest = Assert.Single(h.Payments.HistoryRequests)!;
        Assert.Equal(user.UserId, payRequest.CheckoutUserId);
        Assert.Equal(500, payRequest.Limit);
    }

    [Fact]
    public void Statistics_count_sessions_and_sum_only_completed_fees_by_method()
    {
        var user = TestUsers.Operator();
        var h = Create(user, (gate, pay, _, _) =>
        {
            gate.History.Add(Session(1, "51F11111", SessionStatus.Completed, 10_000m, PaymentMethod.Cash, user.UserId));
            gate.History.Add(Session(2, "51F22222", SessionStatus.Completed, 20_000m, PaymentMethod.VietQR, user.UserId));
            gate.History.Add(Session(3, "51F33333", SessionStatus.Completed, 5_000m, PaymentMethod.Cash, user.UserId));
            gate.History.Add(Session(4, "51F44444", SessionStatus.Active, 99_000m, PaymentMethod.Cash, user.UserId));
            gate.History.Add(Session(5, "51F55555", SessionStatus.Cancelled, 77_000m, PaymentMethod.Cash, user.UserId));
            pay.History.Add(Pay(1, PaymentStatus.Paid));
            pay.History.Add(Pay(2, PaymentStatus.Pending));
            pay.History.Add(Pay(3, PaymentStatus.Paid));
        });

        Assert.Equal(5, h.Vm.TotalTransactions);
        Assert.Equal(3, h.Vm.CompletedTransactions);
        Assert.Equal(1, h.Vm.ActiveTransactions);
        Assert.Equal(35_000m, h.Vm.TotalRevenue);
        Assert.Equal(15_000m, h.Vm.CashRevenue);
        Assert.Equal(20_000m, h.Vm.VietQrRevenue);
        Assert.Equal(3, h.Vm.TotalElectronicPayments);
        Assert.Equal(2, h.Vm.PaidElectronicPayments);
        Assert.EndsWith(" đ", h.Vm.TotalRevenueFormatted);
    }

    [Fact]
    public void Sessions_are_listed_newest_check_in_first()
    {
        var user = TestUsers.Operator();
        var h = Create(user, (gate, _, _, _) =>
        {
            gate.History.Add(Session(1, "A", SessionStatus.Completed, 0m, PaymentMethod.Cash, user.UserId, new DateTime(2026, 11, 8, 0, 0, 0, DateTimeKind.Utc)));
            gate.History.Add(Session(2, "B", SessionStatus.Completed, 0m, PaymentMethod.Cash, user.UserId, new DateTime(2026, 11, 10, 0, 0, 0, DateTimeKind.Utc)));
            gate.History.Add(Session(3, "C", SessionStatus.Completed, 0m, PaymentMethod.Cash, user.UserId, new DateTime(2026, 11, 9, 0, 0, 0, DateTimeKind.Utc)));
        });

        Assert.Equal(new[] { 2, 3, 1 }, h.Vm.FilteredSessions.Select(s => s.SessionId).ToArray());
    }

    [Fact]
    public async Task Failing_service_is_swallowed_and_loading_flag_reset()
    {
        var user = TestUsers.Operator();
        var h = Create(user, (gate, _, _, _) => gate.Failure = new InvalidOperationException("db down"));

        await h.Vm.LoadDataAsync();

        Assert.False(h.Vm.IsLoading);
        Assert.Empty(h.Vm.FilteredSessions);
        Assert.Equal(0, h.Vm.TotalTransactions);
    }

    [Fact]
    public async Task Date_range_is_sent_as_whole_vietnam_days_with_exclusive_end()
    {
        var h = Create(TestUsers.Operator());
        h.Vm.FromDate = new DateTime(2026, 11, 10, 15, 0, 0);
        h.Vm.ToDate = new DateTime(2026, 11, 12, 8, 0, 0);

        await h.Vm.ApplyDateFilterCommandForTest();

        var request = h.Gate.HistoryRequests.Last();
        Assert.Equal(new DateTime(2026, 11, 9, 17, 0, 0, DateTimeKind.Utc), request.FromUtc);
        Assert.Equal(new DateTime(2026, 11, 12, 17, 0, 0, DateTimeKind.Utc), request.ToUtc);
        var payRequest = h.Payments.HistoryRequests.Last()!;
        Assert.Equal(request.FromUtc, payRequest.FromUtc);
        Assert.Equal(request.ToUtc, payRequest.ToUtc);
    }

    // ---- filters ------------------------------------------------------------------------------------------------

    private static Harness Seeded(User? user = null, int otherUser = 77)
    {
        user ??= TestUsers.Operator();
        return Create(user, (gate, pay, shifts, auth) =>
        {
            gate.History.Add(Session(1, "51F11111", SessionStatus.Completed, 10_000m, PaymentMethod.Cash, user.UserId, ticket: "VL-AAA1"));
            gate.History.Add(Session(2, "51F22222", SessionStatus.Completed, 20_000m, PaymentMethod.VietQR, otherUser, ticket: "VL-BBB2"));
            gate.History.Add(Session(3, "30A33333", SessionStatus.Active, 0m, PaymentMethod.Cash, user.UserId, ticket: "VL-CCC3"));
            pay.History.Add(Pay(1, PaymentStatus.Paid, PaymentMethod.VietQR, "SPPAID01", "51F22222", user.UserId, shiftId: 1));
            pay.History.Add(Pay(2, PaymentStatus.Pending, PaymentMethod.VietQR, "SPPEND02", "30A33333", otherUser, shiftId: 2));
            pay.History.Add(Pay(3, PaymentStatus.Created, PaymentMethod.Cash, "SPNEW03", "51F11111", user.UserId));
            var s1 = shifts.AddShift(user.UserId, ShiftStatus.Active);
            s1.OpenedByUser = user;
            var s2 = shifts.AddShift(user.UserId, ShiftStatus.Locked);
            var s3 = shifts.AddShift(user.UserId, ShiftStatus.Reviewed);
            shifts.AddTransaction(s1, FinancialTransactionType.ParkingFee, PaymentMethod.Cash, 10_000m);
            var byOther = shifts.AddTransaction(s2, FinancialTransactionType.ParkingFee, PaymentMethod.VietQR, 20_000m);
            byOther.ReferenceCode = "FT-XYZ";
            byOther.CreatedByUserId = otherUser;
            shifts.AddTransaction(s3, FinancialTransactionType.Refund, PaymentMethod.Cash, -3_000m);
            auth.Users.Add(user);
            auth.Users.Add(new User { UserId = otherUser, FullName = "Người khác", Username = "other" });
        });
    }

    [Fact]
    public void Without_filters_everything_loaded_is_shown()
    {
        var h = Seeded();
        Assert.Equal(3, h.Vm.FilteredSessions.Count);
        Assert.Equal(3, h.Vm.FilteredPayments.Count);
        Assert.Equal(3, h.Vm.FilteredShifts.Count);
        Assert.Equal(3, h.Vm.FilteredFinancialTransactions.Count);
    }

    [Theory]
    [InlineData("51f11111", 1)]
    [InlineData("  vl-bbb2  ", 1)]
    [InlineData("51F", 2)]
    [InlineData("khong-co", 0)]
    public void Keyword_matches_plate_or_ticket_ignoring_case_and_spaces(string keyword, int expectedSessions)
    {
        var h = Seeded();

        h.Vm.SearchKeyword = keyword;

        Assert.Equal(expectedSessions, h.Vm.FilteredSessions.Count);
    }

    [Fact]
    public void Keyword_also_filters_payments_by_reference_plate_and_ticket()
    {
        var h = Seeded();

        h.Vm.SearchKeyword = "sppend";
        Assert.Equal(new[] { 2 }, h.Vm.FilteredPayments.Select(p => p.PaymentId).ToArray());

        h.Vm.SearchKeyword = "51F11111";
        Assert.Equal(new[] { 3 }, h.Vm.FilteredPayments.Select(p => p.PaymentId).ToArray());

        h.Vm.SearchKeyword = "VL-0001";
        Assert.Equal(new[] { 1 }, h.Vm.FilteredPayments.Select(p => p.PaymentId).ToArray());
    }

    [Fact]
    public void Keyword_filters_financial_transactions_by_code_or_reference()
    {
        var h = Seeded();

        h.Vm.SearchKeyword = "ft-xyz";

        var item = Assert.Single(h.Vm.FilteredFinancialTransactions);
        Assert.Equal("FT-XYZ", item.ReferenceCode);
    }

    [Fact]
    public void Keyword_filters_shifts_by_code()
    {
        var h = Seeded();

        h.Vm.SearchKeyword = "CA-#2";

        Assert.Equal(2, Assert.Single(h.Vm.FilteredShifts).ShiftId);
    }

    [Theory]
    [InlineData("Completed")]
    [InlineData("Paid")]
    public void Completed_or_paid_status_shows_completed_sessions_and_paid_payments_only(string status)
    {
        var h = Seeded();

        h.Vm.SelectedStatusFilter = status;

        Assert.All(h.Vm.FilteredSessions, s => Assert.Equal(SessionStatus.Completed, s.Status));
        Assert.Equal(2, h.Vm.FilteredSessions.Count);
        Assert.Equal(new[] { 1 }, h.Vm.FilteredPayments.Select(p => p.PaymentId).ToArray());
        Assert.Empty(h.Vm.FilteredShifts);
    }

    [Theory]
    [InlineData("Active")]
    [InlineData("Parked")]
    public void Active_or_parked_status_shows_only_sessions_still_in_the_lot(string status)
    {
        var h = Seeded();

        h.Vm.SelectedStatusFilter = status;

        Assert.Equal(new[] { 3 }, h.Vm.FilteredSessions.Select(s => s.SessionId).ToArray());
        Assert.Empty(h.Vm.FilteredPayments);
        if (status == "Parked")
        {
            Assert.Empty(h.Vm.FilteredShifts);
        }
    }

    [Fact]
    public void Pending_status_shows_unpaid_payments_and_parked_sessions()
    {
        var h = Seeded();

        h.Vm.SelectedStatusFilter = "Pending";

        Assert.Equal(new[] { 2, 3 }, h.Vm.FilteredPayments.Select(p => p.PaymentId).OrderBy(i => i).ToArray());
        Assert.Equal(new[] { 3 }, h.Vm.FilteredSessions.Select(s => s.SessionId).ToArray());
    }

    [Theory]
    [InlineData("Locked", ShiftStatus.Locked)]
    [InlineData("Reviewed", ShiftStatus.Reviewed)]
    public void Shift_statuses_filter_shifts_and_hide_sessions_and_payments(string status, ShiftStatus expected)
    {
        var h = Seeded();

        h.Vm.SelectedStatusFilter = status;

        Assert.Equal(expected, Assert.Single(h.Vm.FilteredShifts).Shift.Status);
        Assert.Empty(h.Vm.FilteredSessions);
        Assert.Empty(h.Vm.FilteredPayments);
    }

    [Fact]
    public void Payment_method_filter_applies_to_sessions_payments_and_transactions()
    {
        var h = Seeded();

        h.Vm.SelectedPaymentFilter = "Cash";
        Assert.All(h.Vm.FilteredSessions, s => Assert.Equal(PaymentMethod.Cash, s.PaymentMethod));
        Assert.All(h.Vm.FilteredPayments, p => Assert.Equal(PaymentMethod.Cash, p.PaymentMethod));
        Assert.All(h.Vm.FilteredFinancialTransactions, t => Assert.Equal(PaymentMethod.Cash, t.Transaction.PaymentMethod));
        Assert.Equal(2, h.Vm.FilteredSessions.Count);

        h.Vm.SelectedPaymentFilter = "VietQR";
        Assert.Equal(new[] { 2 }, h.Vm.FilteredSessions.Select(s => s.SessionId).ToArray());
        Assert.Equal(2, h.Vm.FilteredPayments.Count);
        Assert.Single(h.Vm.FilteredFinancialTransactions);
    }

    [Fact]
    public void Staff_filter_narrows_sessions_payments_and_transactions_to_that_user()
    {
        var user = TestUsers.Operator();
        var h = Seeded(user, otherUser: 77);

        h.Vm.SelectedStaffFilter = 77;

        Assert.Equal(new[] { 2 }, h.Vm.FilteredSessions.Select(s => s.SessionId).ToArray());
        Assert.Equal(new[] { 2 }, h.Vm.FilteredPayments.Select(p => p.PaymentId).ToArray());
        Assert.Equal(77, Assert.Single(h.Vm.FilteredFinancialTransactions).Transaction.CreatedByUserId);
        Assert.Equal(77, h.Vm.SelectedStaffOption!.Id);
    }

    [Fact]
    public void Selecting_a_staff_option_updates_the_staff_filter()
    {
        var h = Seeded();
        var option = h.Vm.StaffOptions.Single(o => o.Id == 77);

        h.Vm.SelectedStaffOption = option;

        Assert.Equal(77, h.Vm.SelectedStaffFilter);
        Assert.Equal(new[] { 2 }, h.Vm.FilteredSessions.Select(s => s.SessionId).ToArray());
    }

    [Fact]
    public void Shift_filter_narrows_payments_by_shift_and_sessions_by_their_payments()
    {
        var h = Seeded();
        var s1 = h.Gate.History[0];
        s1.Payments.Add(new PaymentEntity { ShiftId = 1 });
        h.Vm.RefreshCommand.Execute(null);
        h.Vm.SelectedShiftFilter = 1;

        Assert.Equal(new[] { 1 }, h.Vm.FilteredPayments.Select(p => p.PaymentId).ToArray());
        Assert.Equal(new[] { 1 }, h.Vm.FilteredSessions.Select(s => s.SessionId).ToArray());
        Assert.Equal(1, Assert.Single(h.Vm.FilteredFinancialTransactions).Transaction.ShiftId);
    }

    [Fact]
    public void Staff_and_shift_options_start_with_all_and_list_known_users_and_shifts()
    {
        var h = Seeded();

        Assert.Null(h.Vm.StaffOptions[0].Id);
        Assert.Equal("Tất cả", h.Vm.StaffOptions[0].Label);
        Assert.Equal(new int?[] { null, h.User.UserId, 77 }, h.Vm.StaffOptions.Select(o => o.Id).ToArray());
        Assert.Equal(new int?[] { null, 1, 2, 3 }, h.Vm.ShiftOptions.Select(o => o.Id).OrderBy(i => i ?? 0).ToArray());
        var s1 = h.Vm.ShiftOptions.Single(o => o.Id == 1);
        Assert.Contains(h.User.FullName, s1.Label);
        Assert.Contains("(N/A)", h.Vm.ShiftOptions.Single(o => o.Id == 2).Label);
        Assert.Same(h.Vm.StaffOptions[0], h.Vm.SelectedStaffOption);
    }

    [Fact]
    public async Task Selected_staff_survives_a_reload()
    {
        var h = Seeded();
        h.Vm.SelectedStaffFilter = 77;

        await h.Vm.LoadDataAsync();

        Assert.Equal(77, h.Vm.SelectedStaffFilter);
        Assert.Equal(77, h.Vm.SelectedStaffOption!.Id);
    }

    [Fact]
    public void Clear_filter_command_resets_all_filters()
    {
        var h = Seeded();
        h.Vm.SearchKeyword = "zzz";
        h.Vm.SelectedStatusFilter = "Paid";
        h.Vm.SelectedPaymentFilter = "Cash";
        h.Vm.SelectedStaffFilter = 77;
        h.Vm.FromDate = new DateTime(2026, 1, 1);
        h.Vm.ToDate = new DateTime(2026, 2, 1);

        h.Vm.ClearFilterCommand.Execute(null);

        Assert.Equal(string.Empty, h.Vm.SearchKeyword);
        Assert.Equal("All", h.Vm.SelectedStatusFilter);
        Assert.Equal("All", h.Vm.SelectedPaymentFilter);
        Assert.Null(h.Vm.SelectedStaffFilter);
        Assert.Null(h.Vm.FromDate);
        Assert.Null(h.Vm.ToDate);
        Assert.Equal(3, h.Vm.FilteredSessions.Count);
        Assert.Null(h.Gate.HistoryRequests.Last().FromUtc);
    }

    [Fact]
    public void Refresh_command_clears_filters_and_reloads()
    {
        var h = Seeded();
        h.Vm.SearchKeyword = "zzz";
        var loads = h.Gate.HistoryRequests.Count;

        h.Vm.RefreshCommand.Execute(null);

        Assert.Equal(string.Empty, h.Vm.SearchKeyword);
        Assert.Equal(loads + 1, h.Gate.HistoryRequests.Count);
        Assert.Equal(3, h.Vm.FilteredSessions.Count);
    }

    // ---- payment details ----------------------------------------------------------------------------------------

    [Fact]
    public void View_details_opens_panel_with_the_payment_for_item_or_id()
    {
        var h = Seeded();
        h.Payments.Details[1] = new PaymentDetailsResult { Payment = Pay(1, PaymentStatus.Paid) };
        h.Payments.Details[2] = new PaymentDetailsResult { Payment = Pay(2, PaymentStatus.Pending) };

        h.Vm.ViewPaymentDetailsCommand.Execute(h.Payments.History[0]);
        Assert.True(h.Vm.IsPaymentDetailsOpen);
        Assert.Equal(1, h.Vm.SelectedPaymentDetails!.Payment.PaymentId);
        Assert.False(h.Vm.IsLoadingDetails);

        h.Vm.ViewPaymentDetailsCommand.Execute(2);
        Assert.Equal(2, h.Vm.SelectedPaymentDetails!.Payment.PaymentId);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-4)]
    public void View_details_ignores_non_positive_ids(int id)
    {
        var h = Seeded();

        h.Vm.ViewPaymentDetailsCommand.Execute(id);

        Assert.False(h.Vm.IsPaymentDetailsOpen);
        Assert.Null(h.Vm.SelectedPaymentDetails);
    }

    [Fact]
    public void View_details_ignores_unsupported_parameter_types()
    {
        var h = Seeded();
        h.Vm.ViewPaymentDetailsCommand.Execute("abc");
        h.Vm.ViewPaymentDetailsCommand.Execute(null);
        Assert.False(h.Vm.IsPaymentDetailsOpen);
    }

    [Fact]
    public void Close_details_hides_panel_and_clears_selection()
    {
        var h = Seeded();
        h.Payments.Details[1] = new PaymentDetailsResult { Payment = Pay(1, PaymentStatus.Paid) };
        h.Vm.ViewPaymentDetailsCommand.Execute(1);

        h.Vm.ClosePaymentDetailsCommand.Execute(null);

        Assert.False(h.Vm.IsPaymentDetailsOpen);
        Assert.Null(h.Vm.SelectedPaymentDetails);
    }

    // ---- refund permission --------------------------------------------------------------------------------------

    [Fact]
    public void Refund_is_enabled_only_for_paid_payments_and_users_with_refund_permission()
    {
        var manager = Seeded(TestUsers.Manager());
        var paid = Pay(1, PaymentStatus.Paid);
        var pending = Pay(2, PaymentStatus.Pending);
        var refunded = Pay(3, PaymentStatus.Refunded);

        Assert.True(manager.Vm.RefundPaymentCommand.CanExecute(paid));
        Assert.False(manager.Vm.RefundPaymentCommand.CanExecute(pending));
        Assert.False(manager.Vm.RefundPaymentCommand.CanExecute(refunded));
        Assert.False(manager.Vm.RefundPaymentCommand.CanExecute(null));
        Assert.False(manager.Vm.RefundPaymentCommand.CanExecute("paid"));

        var op = Seeded(TestUsers.Operator());
        Assert.False(op.Vm.RefundPaymentCommand.CanExecute(paid));
    }

    [Fact]
    public void Refund_command_without_permission_does_nothing_even_when_executed()
    {
        var op = Seeded(TestUsers.Operator());

        op.Vm.RefundPaymentCommand.Execute(Pay(1, PaymentStatus.Paid));

        Assert.Empty(op.Payments.RefundCalls);
    }

    [Fact]
    public void Refund_command_ignores_non_paid_item_even_for_manager()
    {
        var manager = Seeded(TestUsers.Manager());

        manager.Vm.RefundPaymentCommand.Execute(Pay(2, PaymentStatus.Pending));

        Assert.Empty(manager.Payments.RefundCalls);
    }
}

internal static class TransactionsViewModelTestExtensions
{
    public static Task ApplyDateFilterCommandForTest(this TransactionsViewModel vm)
    {
        vm.ApplyDateFilterCommand.Execute(null);
        return Task.CompletedTask;
    }
}
