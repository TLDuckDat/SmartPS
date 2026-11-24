using SmartPS.Models.Auth;
using SmartPS.Models.Parking;
using SmartPS.Models.Shifts;
using SmartPS.Services.Authorization;
using SmartPS.ViewModels;
using SmartPS.ViewModels.Shifts;

namespace SmartPS.Tests.Unit;

/// <summary>
/// ShiftsViewModel: mở/đóng ca, lịch sử và bộ lọc, duyệt ca, giao dịch thủ công, điều chỉnh, và quyền
/// (nút khoá theo Shift.Open/Close/Review/Adjust, người không có quyền xem tất cả chỉ thấy ca của mình).
/// </summary>
public class ShiftsViewModelTests
{
    private sealed record Harness(
        ShiftsViewModel Vm,
        FakeShiftService Shifts,
        StubAuthService Auth,
        FakeDialogService Dialogs,
        EchoLocalizationService Loc,
        User User);

    private static Harness Create(User? user)
    {
        var context = new CurrentUserContext();
        if (user is not null)
        {
            context.SetUser(user);
        }

        var shifts = new FakeShiftService();
        var auth = new StubAuthService(context);
        var dialogs = new FakeDialogService();
        var loc = new EchoLocalizationService();
        var vm = new ShiftsViewModel(shifts, auth, new PermissionService(context), dialogs, loc);
        return new Harness(vm, shifts, auth, dialogs, loc, user!);
    }

    private static Harness Operator() => Create(TestUsers.Operator());

    private static Harness Manager() => Create(TestUsers.Manager());

    private static void Run(AsyncRelayCommand command) => command.Execute(null);

    // ---- construction -------------------------------------------------------------------------------------------

    [Fact]
    public void Constructor_rejects_null_dependencies()
    {
        var context = new CurrentUserContext();
        var shifts = new FakeShiftService();
        var auth = new StubAuthService(context);
        var perms = new PermissionService(context);
        var dialogs = new FakeDialogService();
        var loc = new EchoLocalizationService();

        Assert.Throws<ArgumentNullException>(() => new ShiftsViewModel(null!, auth, perms, dialogs, loc));
        Assert.Throws<ArgumentNullException>(() => new ShiftsViewModel(shifts, null!, perms, dialogs, loc));
        Assert.Throws<ArgumentNullException>(() => new ShiftsViewModel(shifts, auth, null!, dialogs, loc));
        Assert.Throws<ArgumentNullException>(() => new ShiftsViewModel(shifts, auth, perms, null!, loc));
        Assert.Throws<ArgumentNullException>(() => new ShiftsViewModel(shifts, auth, perms, dialogs, null!));
    }

    [Fact]
    public void Initial_state_has_status_options_and_no_shift()
    {
        var h = Operator();

        Assert.Equal(new ShiftStatus?[] { null, ShiftStatus.Active, ShiftStatus.Locked, ShiftStatus.Reviewed },
            h.Vm.StatusFilterOptions.Select(o => o.Status).ToArray());
        Assert.Same(h.Vm.StatusFilterOptions[0], h.Vm.SelectedStatusFilter);
        Assert.Equal(new[] { AdjustmentDirection.Increase, AdjustmentDirection.Decrease },
            h.Vm.AdjustmentDirectionOptions.Select(o => o.Direction).ToArray());
        Assert.False(h.Vm.HasActiveShift);
        Assert.Equal("--", h.Vm.CurrentShiftCode);
        Assert.Equal("--", h.Vm.CurrentShiftOpenedAt);
        Assert.Equal("0", h.Vm.BeginningCashInput);
        Assert.Equal(new[] { FinancialTransactionType.Refund, FinancialTransactionType.Adjustment, FinancialTransactionType.Incident },
            h.Vm.ManualTransactionTypes);
        Assert.DoesNotContain(PaymentMethod.Free, h.Vm.AdjustmentPaymentMethods);
    }

    // ---- loading ------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Load_without_logged_in_user_does_nothing()
    {
        var h = Create(null);

        await h.Vm.LoadDataAsync();

        Assert.Empty(h.Shifts.HistoryRequests);
        Assert.Empty(h.Dialogs.Errors);
        Assert.False(h.Vm.IsLoading);
        Assert.Empty(h.Vm.UserFilterOptions);
    }

    [Fact]
    public async Task Load_shows_active_shift_dashboard_and_transactions()
    {
        var h = Operator();
        var shift = h.Shifts.AddShift(h.User.UserId, beginningCash: 100_000m);
        h.Shifts.AddTransaction(shift, FinancialTransactionType.ParkingFee, PaymentMethod.Cash, 20_000m);
        h.Shifts.AddTransaction(shift, FinancialTransactionType.ParkingFee, PaymentMethod.VietQR, 30_000m);

        await h.Vm.LoadDataAsync();

        Assert.True(h.Vm.HasActiveShift);
        Assert.Equal(shift.DisplayCode, h.Vm.CurrentShiftCode);
        Assert.Equal(2, h.Vm.TransactionCount);
        Assert.Equal(2, h.Vm.CurrentTransactions.Count);
        Assert.Equal("Str_Shifts_CurrencyFormat:100000", h.Vm.BeginningCashFormatted);
        Assert.Equal("Str_Shifts_CurrencyFormat:20000", h.Vm.CashRevenueFormatted);
        Assert.Equal("Str_Shifts_CurrencyFormat:30000", h.Vm.QrRevenueFormatted);
        Assert.Equal("Str_Shifts_CurrencyFormat:50000", h.Vm.TotalRevenueFormatted);
        Assert.Equal("Str_Shifts_CurrencyFormat:120000", h.Vm.ExpectedCashFormatted);
        Assert.False(h.Vm.IsLoading);
    }

    [Fact]
    public async Task Load_without_active_shift_clears_current_dashboard()
    {
        var h = Operator();
        var shift = h.Shifts.AddShift(h.User.UserId);
        await h.Vm.LoadDataAsync();
        Assert.True(h.Vm.HasActiveShift);

        shift.Status = ShiftStatus.Locked;
        await h.Vm.LoadDataAsync();

        Assert.False(h.Vm.HasActiveShift);
        Assert.Null(h.Vm.CurrentDashboard);
        Assert.Empty(h.Vm.CurrentTransactions);
        Assert.Equal(0, h.Vm.TransactionCount);
        Assert.Equal("Str_Shifts_CurrencyFormat:0", h.Vm.ExpectedCashFormatted);
    }

    [Fact]
    public async Task Load_failure_is_reported_and_loading_flag_reset()
    {
        var h = Operator();
        h.Shifts.AddShift(h.User.UserId);
        h.Shifts.DashboardFailure = new InvalidOperationException("db down");

        await h.Vm.LoadDataAsync();

        Assert.Equal("Msg_Shifts_LoadError:db down", Assert.Single(h.Dialogs.Errors));
        Assert.False(h.Vm.IsLoading);
    }

    [Fact]
    public async Task History_failure_is_reported_with_history_message()
    {
        var h = Operator();
        h.Shifts.HistoryFailure = new InvalidOperationException("boom");

        await h.Vm.LoadDataAsync();

        Assert.Equal("Msg_Shifts_HistoryLoadError:boom", Assert.Single(h.Dialogs.Errors));
    }

    // ---- who can see which shifts -------------------------------------------------------------------------------

    [Fact]
    public async Task Operator_only_sees_own_shifts_even_if_others_exist()
    {
        var h = Operator();
        var other = TestUsers.Manager();
        h.Shifts.AddShift(h.User.UserId, ShiftStatus.Locked);
        h.Shifts.AddShift(other.UserId, ShiftStatus.Locked);

        await h.Vm.LoadDataAsync();

        Assert.False(h.Vm.CanViewAllShifts);
        var option = Assert.Single(h.Vm.UserFilterOptions);
        Assert.Equal(h.User.UserId, option.UserId);
        Assert.Equal(h.User.FullName, option.DisplayName);
        Assert.All(h.Vm.ShiftHistory, s => Assert.Equal(h.User.UserId, s.Shift.OpenedByUserId));
        Assert.Equal(h.User.UserId, h.Shifts.HistoryRequests.Last().UserId);
        Assert.Equal(300, h.Shifts.HistoryRequests.Last().Limit);
    }

    [Fact]
    public async Task Operator_cannot_widen_history_by_selecting_another_user_filter()
    {
        var h = Operator();
        var other = TestUsers.Manager();
        h.Shifts.AddShift(h.User.UserId, ShiftStatus.Locked);
        h.Shifts.AddShift(other.UserId, ShiftStatus.Locked);
        await h.Vm.LoadDataAsync();

        h.Vm.SelectedUserFilter = new ShiftUserFilterOption { UserId = other.UserId, DisplayName = "x" };
        Run(h.Vm.ApplyHistoryFilterCommand);

        Assert.Equal(h.User.UserId, h.Shifts.HistoryRequests.Last().UserId);
        Assert.All(h.Vm.ShiftHistory, s => Assert.Equal(h.User.UserId, s.Shift.OpenedByUserId));
    }

    [Fact]
    public async Task Manager_gets_all_employees_option_plus_active_users_sorted_by_name()
    {
        var h = Manager();
        h.Auth.Users.Add(new User { UserId = 11, Username = "zed", FullName = "Zed", IsActive = true });
        h.Auth.Users.Add(new User { UserId = 12, Username = "amy", FullName = "Amy", IsActive = true });
        h.Auth.Users.Add(new User { UserId = 13, Username = "gone", FullName = "Gone", IsActive = false });

        await h.Vm.LoadDataAsync();

        Assert.True(h.Vm.CanViewAllShifts);
        Assert.Equal(new int?[] { null, 12, 11 }, h.Vm.UserFilterOptions.Select(o => o.UserId).ToArray());
        Assert.Equal("Amy (amy)", h.Vm.UserFilterOptions[1].DisplayName);
        Assert.Same(h.Vm.UserFilterOptions[0], h.Vm.SelectedUserFilter);
        Assert.Null(h.Shifts.HistoryRequests.Last().UserId);
    }

    [Fact]
    public async Task Manager_filtering_by_employee_passes_that_user_id()
    {
        var h = Manager();
        h.Auth.Users.Add(new User { UserId = 12, Username = "amy", FullName = "Amy", IsActive = true });
        h.Shifts.AddShift(12, ShiftStatus.Locked);
        h.Shifts.AddShift(99, ShiftStatus.Locked);
        await h.Vm.LoadDataAsync();
        Assert.Equal(2, h.Vm.ShiftHistory.Count);

        h.Vm.SelectedUserFilter = h.Vm.UserFilterOptions.Single(o => o.UserId == 12);
        Run(h.Vm.ApplyHistoryFilterCommand);

        Assert.Equal(12, h.Shifts.HistoryRequests.Last().UserId);
        Assert.Equal(12, Assert.Single(h.Vm.ShiftHistory).Shift.OpenedByUserId);
    }

    [Fact]
    public async Task User_filters_are_built_only_once()
    {
        var h = Manager();
        await h.Vm.LoadDataAsync();
        var count = h.Vm.UserFilterOptions.Count;

        await h.Vm.LoadDataAsync();

        Assert.Equal(count, h.Vm.UserFilterOptions.Count);
    }

    // ---- history filter -----------------------------------------------------------------------------------------

    [Fact]
    public async Task Status_filter_is_sent_to_the_service()
    {
        var h = Manager();
        h.Shifts.AddShift(h.User.UserId, ShiftStatus.Locked);
        h.Shifts.AddShift(h.User.UserId, ShiftStatus.Reviewed);
        await h.Vm.LoadDataAsync();

        h.Vm.SelectedStatusFilter = h.Vm.StatusFilterOptions.Single(o => o.Status == ShiftStatus.Reviewed);
        Run(h.Vm.ApplyHistoryFilterCommand);

        Assert.Equal(ShiftStatus.Reviewed, h.Shifts.HistoryRequests.Last().Status);
        Assert.Equal(ShiftStatus.Reviewed, Assert.Single(h.Vm.ShiftHistory).Shift.Status);
    }

    [Fact]
    public async Task Date_filter_covers_whole_local_days_with_exclusive_end()
    {
        var h = Manager();
        await h.Vm.LoadDataAsync();

        h.Vm.FilterFromDate = new DateTime(2026, 11, 10, 15, 30, 0);
        h.Vm.FilterToDate = new DateTime(2026, 11, 12, 8, 0, 0);
        Run(h.Vm.ApplyHistoryFilterCommand);

        var request = h.Shifts.HistoryRequests.Last();
        Assert.Equal(new DateTime(2026, 11, 10, 0, 0, 0, DateTimeKind.Local).ToUniversalTime(), request.OpenedFromUtc);
        Assert.Equal(new DateTime(2026, 11, 13, 0, 0, 0, DateTimeKind.Local).ToUniversalTime(), request.OpenedToUtc);
    }

    [Fact]
    public async Task Clear_filter_resets_dates_status_and_user_and_reloads()
    {
        var h = Manager();
        h.Auth.Users.Add(new User { UserId = 12, Username = "amy", FullName = "Amy", IsActive = true });
        await h.Vm.LoadDataAsync();
        h.Vm.FilterFromDate = new DateTime(2026, 1, 1);
        h.Vm.FilterToDate = new DateTime(2026, 2, 1);
        h.Vm.SelectedStatusFilter = h.Vm.StatusFilterOptions[2];
        h.Vm.SelectedUserFilter = h.Vm.UserFilterOptions[1];
        var requestsBefore = h.Shifts.HistoryRequests.Count;

        h.Vm.ClearHistoryFilterCommand.Execute(null);

        Assert.Null(h.Vm.FilterFromDate);
        Assert.Null(h.Vm.FilterToDate);
        Assert.Same(h.Vm.StatusFilterOptions[0], h.Vm.SelectedStatusFilter);
        Assert.Same(h.Vm.UserFilterOptions[0], h.Vm.SelectedUserFilter);
        Assert.Equal(requestsBefore + 1, h.Shifts.HistoryRequests.Count);
        var last = h.Shifts.HistoryRequests.Last();
        Assert.Null(last.OpenedFromUtc);
        Assert.Null(last.OpenedToUtc);
        Assert.Null(last.Status);
        Assert.Null(last.UserId);
    }

    // ---- open shift ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task Open_shift_with_valid_cash_calls_service_and_refreshes()
    {
        var h = Operator();
        await h.Vm.LoadDataAsync();
        h.Vm.BeginningCashInput = "250000";

        Run(h.Vm.OpenShiftCommand);

        Assert.Equal((h.User.UserId, 250_000m), Assert.Single(h.Shifts.OpenCalls));
        Assert.Equal("Msg_Shifts_OpenSuccess", Assert.Single(h.Dialogs.Successes));
        Assert.Equal("0", h.Vm.BeginningCashInput);
        Assert.True(h.Vm.HasActiveShift);
        Assert.Equal("Str_Shifts_CurrencyFormat:250000", h.Vm.BeginningCashFormatted);
    }

    [Theory]
    [InlineData("250000 đ", 250_000)]
    [InlineData("  500000  ", 500_000)]
    [InlineData("0", 0)]
    public void Open_shift_accepts_plain_numbers_zero_and_currency_suffix(string input, int expected)
    {
        var h = Operator();
        h.Vm.BeginningCashInput = input;

        Run(h.Vm.OpenShiftCommand);

        Assert.Equal(((decimal)expected, 1), (h.Shifts.OpenCalls.Single().Cash, h.Shifts.OpenCalls.Count));
        Assert.Empty(h.Dialogs.Warnings);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("abc")]
    [InlineData("-1")]
    [InlineData("12x")]
    public void Open_shift_rejects_invalid_or_negative_cash(string input)
    {
        var h = Operator();
        h.Vm.BeginningCashInput = input;

        Run(h.Vm.OpenShiftCommand);

        Assert.Empty(h.Shifts.OpenCalls);
        Assert.Equal("Msg_Shifts_BeginningCashInvalid", Assert.Single(h.Dialogs.Warnings));
    }

    [Fact]
    public void Open_shift_is_blocked_without_Shift_Open_permission()
    {
        var h = Create(TestUsers.Build("Viewer", Permissions.ShiftView));
        h.Vm.BeginningCashInput = "100000";

        Assert.False(h.Vm.OpenShiftCommand.CanExecute(null));
        Run(h.Vm.OpenShiftCommand);

        Assert.Empty(h.Shifts.OpenCalls);
        Assert.Empty(h.Dialogs.Successes);
    }

    [Fact]
    public void Open_shift_is_blocked_when_nobody_is_logged_in()
    {
        var h = Create(null);
        Assert.False(h.Vm.OpenShiftCommand.CanExecute(null));
        Run(h.Vm.OpenShiftCommand);
        Assert.Empty(h.Shifts.OpenCalls);
    }

    [Fact]
    public void Open_shift_denied_by_service_shows_permission_warning()
    {
        var h = Operator();
        h.Shifts.OpenFailure = new PermissionDeniedException(new[] { Permissions.ShiftOpen }, "op");
        h.Vm.BeginningCashInput = "1000";

        Run(h.Vm.OpenShiftCommand);

        Assert.Equal("Msg_Auth_PermissionDenied", Assert.Single(h.Dialogs.Warnings));
        Assert.Empty(h.Dialogs.Successes);
        Assert.Equal("1000", h.Vm.BeginningCashInput);
    }

    [Fact]
    public void Open_shift_other_failure_shows_its_message_as_error()
    {
        var h = Operator();
        h.Shifts.OpenFailure = new InvalidOperationException("Đã có ca đang mở");
        h.Vm.BeginningCashInput = "1000";

        Run(h.Vm.OpenShiftCommand);

        Assert.Equal("Đã có ca đang mở", Assert.Single(h.Dialogs.Errors));
        Assert.Empty(h.Dialogs.Successes);
    }

    // ---- close shift --------------------------------------------------------------------------------------------

    private static async Task<Harness> WithActiveShiftAsync(Harness h, decimal cashFee = 20_000m)
    {
        var shift = h.Shifts.AddShift(h.User.UserId, beginningCash: 100_000m);
        if (cashFee > 0)
        {
            h.Shifts.AddTransaction(shift, FinancialTransactionType.ParkingFee, PaymentMethod.Cash, cashFee);
        }

        await h.Vm.LoadDataAsync();
        return h;
    }

    [Fact]
    public async Task Close_shift_sends_actual_cash_and_current_user()
    {
        var h = await WithActiveShiftAsync(Operator());
        h.Vm.ActualCashInput = "115000";

        Run(h.Vm.CloseShiftCommand);

        var call = Assert.Single(h.Shifts.CloseCalls);
        Assert.Equal((h.User.UserId, 115_000m), (call.ActorId, call.Actual));
        Assert.Equal("Msg_Shifts_CloseSuccess:Str_Shifts_CurrencyFormat:-5000", Assert.Single(h.Dialogs.Successes));
        Assert.Equal(string.Empty, h.Vm.ActualCashInput);
        Assert.False(h.Vm.HasActiveShift);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("-10")]
    public async Task Close_shift_rejects_invalid_actual_cash(string input)
    {
        var h = await WithActiveShiftAsync(Operator());
        h.Vm.ActualCashInput = input;

        Run(h.Vm.CloseShiftCommand);

        Assert.Empty(h.Shifts.CloseCalls);
        Assert.Equal("Msg_Shifts_ActualCashInvalid", Assert.Single(h.Dialogs.Warnings));
        Assert.True(h.Vm.HasActiveShift);
    }

    [Fact]
    public void Close_shift_without_open_shift_does_nothing()
    {
        var h = Operator();
        h.Vm.ActualCashInput = "1000";

        Run(h.Vm.CloseShiftCommand);

        Assert.Empty(h.Shifts.CloseCalls);
        Assert.Empty(h.Dialogs.Warnings);
    }

    [Fact]
    public async Task Close_shift_is_blocked_without_Shift_Close_permission()
    {
        var user = TestUsers.Build("NoClose", Permissions.ShiftView, Permissions.ShiftOpen);
        var h = Create(user);
        await WithActiveShiftAsync(h);
        h.Vm.ActualCashInput = "120000";

        Assert.False(h.Vm.CloseShiftCommand.CanExecute(null));
        Run(h.Vm.CloseShiftCommand);

        Assert.Empty(h.Shifts.CloseCalls);
        Assert.True(h.Vm.HasActiveShift);
    }

    [Fact]
    public async Task Close_shift_denied_by_service_shows_permission_warning_and_keeps_shift()
    {
        var h = await WithActiveShiftAsync(Operator());
        h.Shifts.CloseFailure = new PermissionDeniedException(new[] { Permissions.ShiftClose }, "op");
        h.Vm.ActualCashInput = "120000";

        Run(h.Vm.CloseShiftCommand);

        Assert.Equal("Msg_Auth_PermissionDenied", Assert.Single(h.Dialogs.Warnings));
        Assert.True(h.Vm.HasActiveShift);
        Assert.Equal("120000", h.Vm.ActualCashInput);
    }

    [Fact]
    public async Task Difference_preview_follows_actual_cash_input()
    {
        var h = await WithActiveShiftAsync(Operator()); // kỳ vọng 120.000
        Assert.Equal("--", h.Vm.DifferencePreviewFormatted);

        h.Vm.ActualCashInput = "125000";
        Assert.Equal("Str_Shifts_CurrencyFormat:5000", h.Vm.DifferencePreviewFormatted);

        h.Vm.ActualCashInput = "100000";
        Assert.Equal("Str_Shifts_CurrencyFormat:-20000", h.Vm.DifferencePreviewFormatted);

        h.Vm.ActualCashInput = "not a number";
        Assert.Equal("--", h.Vm.DifferencePreviewFormatted);
    }

    [Fact]
    public void Difference_preview_is_empty_without_current_shift()
    {
        var h = Operator();
        h.Vm.ActualCashInput = "1000";
        Assert.Equal("--", h.Vm.DifferencePreviewFormatted);
    }

    // ---- selected history shift & permissions -------------------------------------------------------------------

    private static async Task<Harness> WithHistoryAsync(Harness h, ShiftStatus status, int? ownerId = null)
    {
        var shift = h.Shifts.AddShift(ownerId ?? h.User.UserId, status, beginningCash: 100_000m,
            actual: status == ShiftStatus.Active ? null : 110_000m, expected: status == ShiftStatus.Active ? null : 120_000m);
        h.Shifts.AddTransaction(shift, FinancialTransactionType.ParkingFee, PaymentMethod.Cash, 20_000m);
        await h.Vm.LoadDataAsync();
        return h;
    }

    [Fact]
    public async Task Selecting_a_history_shift_loads_its_dashboard_and_transactions()
    {
        var h = await WithHistoryAsync(Manager(), ShiftStatus.Locked);

        h.Vm.SelectedHistoryShift = h.Vm.ShiftHistory.Single();

        Assert.True(h.Vm.HasSelectedHistoryShift);
        Assert.Single(h.Vm.SelectedShiftTransactions);
        Assert.Equal("Str_Shifts_CurrencyFormat:100000", h.Vm.SelectedBeginningCashFormatted);
        Assert.Equal("Str_Shifts_CurrencyFormat:120000", h.Vm.SelectedExpectedCashFormatted);
        Assert.Equal("Str_Shifts_CurrencyFormat:110000", h.Vm.SelectedActualCashFormatted);
        Assert.Equal("Str_Shifts_CurrencyFormat:-10000", h.Vm.SelectedDifferenceFormatted);
        Assert.Equal("Str_Shifts_CurrencyFormat:20000", h.Vm.SelectedCashRevenueFormatted);
        Assert.Equal("Str_Shifts_CurrencyFormat:0", h.Vm.SelectedQrRevenueFormatted);
        Assert.Equal("Str_Shifts_CurrencyFormat:20000", h.Vm.SelectedTotalRevenueFormatted);
    }

    [Fact]
    public void Selected_shift_summaries_show_placeholder_when_nothing_selected()
    {
        var h = Manager();
        Assert.Equal("--", h.Vm.SelectedBeginningCashFormatted);
        Assert.Equal("--", h.Vm.SelectedExpectedCashFormatted);
        Assert.Equal("--", h.Vm.SelectedActualCashFormatted);
        Assert.Equal("--", h.Vm.SelectedDifferenceFormatted);
        Assert.Equal("--", h.Vm.AdjustmentExpectedCashBeforeFormatted);
        Assert.Equal("--", h.Vm.AdjustmentExpectedCashAfterFormatted);
        Assert.Equal("--", h.Vm.AdjustmentCashImpactFormatted);
    }

    [Fact]
    public async Task Selected_shift_with_failing_dashboard_reports_detail_error()
    {
        var h = await WithHistoryAsync(Manager(), ShiftStatus.Locked);
        h.Shifts.DashboardFailure = new InvalidOperationException("nope");

        h.Vm.SelectedHistoryShift = h.Vm.ShiftHistory.Single();

        Assert.Equal("Msg_Shifts_DetailLoadError:nope", Assert.Single(h.Dialogs.Errors));
        Assert.Null(h.Vm.SelectedShiftDashboard);
    }

    [Theory]
    [InlineData(ShiftStatus.Active, false, false, true)]
    [InlineData(ShiftStatus.Locked, true, true, false)]
    [InlineData(ShiftStatus.Reviewed, false, false, false)]
    public async Task Manager_capabilities_depend_on_selected_shift_status(
        ShiftStatus status, bool canReview, bool canAdjust, bool canManual)
    {
        var h = await WithHistoryAsync(Manager(), status);

        h.Vm.SelectedHistoryShift = h.Vm.ShiftHistory.Single();

        Assert.Equal(canReview, h.Vm.CanReviewSelectedShift);
        Assert.Equal(canAdjust, h.Vm.CanAdjustSelectedShift);
        Assert.Equal(canManual, h.Vm.CanCreateManualTransaction);
        Assert.Equal(canReview, h.Vm.ReviewShiftCommand.CanExecute(null));
        Assert.Equal(canAdjust, h.Vm.AddAdjustmentCommand.CanExecute(null));
        Assert.Equal(canManual, h.Vm.CreateManualTransactionCommand.CanExecute(null));
    }

    [Theory]
    [InlineData(ShiftStatus.Active)]
    [InlineData(ShiftStatus.Locked)]
    [InlineData(ShiftStatus.Reviewed)]
    public async Task Operator_can_never_review_adjust_or_add_manual_transactions(ShiftStatus status)
    {
        var h = await WithHistoryAsync(Operator(), status);

        h.Vm.SelectedHistoryShift = h.Vm.ShiftHistory.Single();

        Assert.False(h.Vm.CanReviewSelectedShift);
        Assert.False(h.Vm.CanAdjustSelectedShift);
        Assert.False(h.Vm.CanCreateManualTransaction);
        Assert.False(h.Vm.ReviewShiftCommand.CanExecute(null));
        Assert.False(h.Vm.AddAdjustmentCommand.CanExecute(null));
        Assert.False(h.Vm.CreateManualTransactionCommand.CanExecute(null));
    }

    [Fact]
    public async Task Clearing_selection_clears_selected_shift_data()
    {
        var h = await WithHistoryAsync(Manager(), ShiftStatus.Locked);
        h.Vm.SelectedHistoryShift = h.Vm.ShiftHistory.Single();

        h.Vm.SelectedHistoryShift = null;

        Assert.False(h.Vm.HasSelectedHistoryShift);
        Assert.Empty(h.Vm.SelectedShiftTransactions);
        Assert.Null(h.Vm.SelectedShiftDashboard);
        Assert.False(h.Vm.CanReviewSelectedShift);
    }

    [Fact]
    public async Task Selection_is_dropped_when_the_shift_disappears_from_a_refreshed_history()
    {
        var h = await WithHistoryAsync(Manager(), ShiftStatus.Locked);
        h.Vm.SelectedHistoryShift = h.Vm.ShiftHistory.Single();

        h.Vm.SelectedStatusFilter = h.Vm.StatusFilterOptions.Single(o => o.Status == ShiftStatus.Active);
        Run(h.Vm.ApplyHistoryFilterCommand);

        Assert.Null(h.Vm.SelectedHistoryShift);
        Assert.Empty(h.Vm.ShiftHistory);
    }

    // ---- review -------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Review_locked_shift_sends_note_and_reselects_reviewed_shift()
    {
        var h = await WithHistoryAsync(Manager(), ShiftStatus.Locked, ownerId: 77);
        h.Vm.SelectedHistoryShift = h.Vm.ShiftHistory.Single();
        h.Vm.ReviewNote = "Đã đối chiếu";

        Run(h.Vm.ReviewShiftCommand);

        var call = Assert.Single(h.Shifts.ReviewCalls);
        Assert.Equal((h.Vm.SelectedHistoryShift!.ShiftId, h.User.UserId, "Đã đối chiếu"), (call.ShiftId, call.ManagerId, call.Note));
        Assert.Equal("Msg_Shifts_ReviewSuccess", Assert.Single(h.Dialogs.Successes));
        Assert.Equal(ShiftStatus.Reviewed, h.Vm.SelectedHistoryShift.Shift.Status);
        Assert.False(h.Vm.CanReviewSelectedShift);
        Assert.Equal("Đã đối chiếu", h.Vm.ReviewNote);
    }

    [Fact]
    public async Task Review_denied_by_service_shows_permission_warning()
    {
        var h = await WithHistoryAsync(Manager(), ShiftStatus.Locked);
        h.Vm.SelectedHistoryShift = h.Vm.ShiftHistory.Single();
        h.Shifts.ReviewFailure = new PermissionDeniedException(new[] { Permissions.ShiftReview }, "m");

        Run(h.Vm.ReviewShiftCommand);

        Assert.Equal("Msg_Auth_PermissionDenied", Assert.Single(h.Dialogs.Warnings));
        Assert.Empty(h.Dialogs.Successes);
    }

    [Fact]
    public async Task Review_other_failure_shows_error()
    {
        var h = await WithHistoryAsync(Manager(), ShiftStatus.Locked);
        h.Vm.SelectedHistoryShift = h.Vm.ShiftHistory.Single();
        h.Shifts.ReviewFailure = new InvalidOperationException("Ca đã duyệt");

        Run(h.Vm.ReviewShiftCommand);

        Assert.Equal("Ca đã duyệt", Assert.Single(h.Dialogs.Errors));
    }

    // ---- manual transactions ------------------------------------------------------------------------------------

    [Fact]
    public async Task Manual_transaction_is_sent_with_selected_type_method_and_cleared_afterwards()
    {
        var h = await WithHistoryAsync(Manager(), ShiftStatus.Active);
        h.Vm.SelectedHistoryShift = h.Vm.ShiftHistory.Single();
        h.Vm.SelectedManualTransactionType = FinancialTransactionType.Refund;
        h.Vm.SelectedManualPaymentMethod = PaymentMethod.Cash;
        h.Vm.ManualAmountInput = "-5000";
        h.Vm.ManualReferenceCode = "REF1";
        h.Vm.ManualNote = "Hoàn tiền nhầm";

        Run(h.Vm.CreateManualTransactionCommand);

        var call = Assert.Single(h.Shifts.ManualCalls);
        Assert.Equal(new FakeShiftService.ManualCall(h.Vm.SelectedHistoryShift!.ShiftId, h.User.UserId,
            FinancialTransactionType.Refund, PaymentMethod.Cash, -5000m, "REF1", "Hoàn tiền nhầm"), call);
        Assert.Equal("Msg_Shifts_ManualSuccess", Assert.Single(h.Dialogs.Successes));
        Assert.Equal(string.Empty, h.Vm.ManualAmountInput);
        Assert.Equal(string.Empty, h.Vm.ManualReferenceCode);
        Assert.Equal(string.Empty, h.Vm.ManualNote);
        Assert.Equal(2, h.Vm.SelectedShiftTransactions.Count);
    }

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("abc")]
    public async Task Manual_transaction_rejects_empty_zero_or_invalid_amount(string amount)
    {
        var h = await WithHistoryAsync(Manager(), ShiftStatus.Active);
        h.Vm.SelectedHistoryShift = h.Vm.ShiftHistory.Single();
        h.Vm.ManualAmountInput = amount;
        h.Vm.ManualNote = "ghi chú";

        Run(h.Vm.CreateManualTransactionCommand);

        Assert.Empty(h.Shifts.ManualCalls);
        Assert.Equal("Msg_Shifts_ManualAmountInvalid", Assert.Single(h.Dialogs.Warnings));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Manual_transaction_requires_a_note(string note)
    {
        var h = await WithHistoryAsync(Manager(), ShiftStatus.Active);
        h.Vm.SelectedHistoryShift = h.Vm.ShiftHistory.Single();
        h.Vm.ManualAmountInput = "5000";
        h.Vm.ManualNote = note;

        Run(h.Vm.CreateManualTransactionCommand);

        Assert.Empty(h.Shifts.ManualCalls);
        Assert.Equal("Msg_Shifts_ManualNoteRequired", Assert.Single(h.Dialogs.Warnings));
    }

    [Fact]
    public async Task Manual_transaction_failure_keeps_inputs_and_reports_error()
    {
        var h = await WithHistoryAsync(Manager(), ShiftStatus.Active);
        h.Vm.SelectedHistoryShift = h.Vm.ShiftHistory.Single();
        h.Vm.ManualAmountInput = "5000";
        h.Vm.ManualNote = "n";
        h.Shifts.ManualFailure = new InvalidOperationException("Ca đã khoá");

        Run(h.Vm.CreateManualTransactionCommand);

        Assert.Equal("Ca đã khoá", Assert.Single(h.Dialogs.Errors));
        Assert.Equal("5000", h.Vm.ManualAmountInput);
        Assert.Equal("n", h.Vm.ManualNote);
    }

    [Fact]
    public async Task Manual_transaction_denied_by_service_shows_permission_warning()
    {
        var h = await WithHistoryAsync(Manager(), ShiftStatus.Active);
        h.Vm.SelectedHistoryShift = h.Vm.ShiftHistory.Single();
        h.Vm.ManualAmountInput = "5000";
        h.Vm.ManualNote = "n";
        h.Shifts.ManualFailure = new PermissionDeniedException(new[] { Permissions.ShiftAdjust }, "m");

        Run(h.Vm.CreateManualTransactionCommand);

        Assert.Equal("Msg_Auth_PermissionDenied", Assert.Single(h.Dialogs.Warnings));
    }

    // ---- adjustments --------------------------------------------------------------------------------------------

    private static async Task<Harness> WithLockedSelectedAsync()
    {
        var h = await WithHistoryAsync(Manager(), ShiftStatus.Locked); // kỳ vọng 120.000, thực tế 110.000
        h.Vm.SelectedHistoryShift = h.Vm.ShiftHistory.Single();
        return h;
    }

    [Fact]
    public async Task Increase_adjustment_is_sent_as_positive_amount()
    {
        var h = await WithLockedSelectedAsync();
        h.Vm.AdjustmentAmountInput = "3000";
        h.Vm.SelectedAdjustmentDirection = AdjustmentDirection.Increase;
        h.Vm.AdjustmentReferenceCode = "R";
        h.Vm.AdjustmentNote = "Bù thiếu";

        Run(h.Vm.AddAdjustmentCommand);

        var call = Assert.Single(h.Shifts.ManualCalls);
        Assert.Equal(FinancialTransactionType.Adjustment, call.Type);
        Assert.Equal(3000m, call.Amount);
        Assert.Equal(PaymentMethod.Cash, call.Method);
        Assert.Equal("R", call.Reference);
        Assert.Equal("Msg_Shifts_AdjustmentSuccess", Assert.Single(h.Dialogs.Successes));
        Assert.Equal(string.Empty, h.Vm.AdjustmentAmountInput);
        Assert.Equal(string.Empty, h.Vm.AdjustmentNote);
        Assert.Equal(string.Empty, h.Vm.AdjustmentReferenceCode);
    }

    [Fact]
    public async Task Decrease_adjustment_is_sent_as_negative_amount_even_if_user_types_a_sign()
    {
        var h = await WithLockedSelectedAsync();
        h.Vm.AdjustmentAmountInput = "3000";
        h.Vm.SelectedAdjustmentDirection = AdjustmentDirection.Decrease;
        h.Vm.AdjustmentNote = "Trừ";

        Run(h.Vm.AddAdjustmentCommand);

        Assert.Equal(-3000m, Assert.Single(h.Shifts.ManualCalls).Amount);
    }

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("-500")]
    [InlineData("abc")]
    public async Task Adjustment_rejects_non_positive_amounts(string amount)
    {
        var h = await WithLockedSelectedAsync();
        h.Vm.AdjustmentAmountInput = amount;
        h.Vm.AdjustmentNote = "n";

        Run(h.Vm.AddAdjustmentCommand);

        Assert.Empty(h.Shifts.ManualCalls);
        Assert.Equal("Msg_Shifts_AdjustmentAmountInvalid", Assert.Single(h.Dialogs.Warnings));
    }

    [Fact]
    public async Task Adjustment_requires_a_note()
    {
        var h = await WithLockedSelectedAsync();
        h.Vm.AdjustmentAmountInput = "1000";
        h.Vm.AdjustmentNote = " ";

        Run(h.Vm.AddAdjustmentCommand);

        Assert.Empty(h.Shifts.ManualCalls);
        Assert.Equal("Msg_Shifts_AdjustmentNoteRequired", Assert.Single(h.Dialogs.Warnings));
    }

    [Fact]
    public async Task Cash_adjustment_preview_moves_expected_cash_and_difference()
    {
        var h = await WithLockedSelectedAsync();
        h.Vm.SelectedAdjustmentPaymentMethod = PaymentMethod.Cash;
        h.Vm.SelectedAdjustmentDirection = AdjustmentDirection.Decrease;
        h.Vm.AdjustmentAmountInput = "10000";

        Assert.Equal("Str_Shifts_CurrencyFormat:120000", h.Vm.AdjustmentExpectedCashBeforeFormatted);
        Assert.Equal("Str_Shifts_CurrencyFormat:110000", h.Vm.AdjustmentExpectedCashAfterFormatted);
        Assert.Equal("Str_Shifts_CurrencyFormat:-10000", h.Vm.AdjustmentDifferenceBeforeFormatted);
        Assert.Equal("Str_Shifts_CurrencyFormat:0", h.Vm.AdjustmentDifferenceAfterFormatted);
        Assert.Equal("Str_Shifts_CurrencyFormat:-10000", h.Vm.AdjustmentCashImpactFormatted);
    }

    [Fact]
    public async Task Non_cash_adjustment_has_no_cash_impact()
    {
        var h = await WithLockedSelectedAsync();
        h.Vm.SelectedAdjustmentPaymentMethod = PaymentMethod.VietQR;
        h.Vm.AdjustmentAmountInput = "10000";

        Assert.Equal("Str_Shifts_AdjustmentNoCashImpact", h.Vm.AdjustmentCashImpactFormatted);
        Assert.Equal("Str_Shifts_CurrencyFormat:120000", h.Vm.AdjustmentExpectedCashAfterFormatted);
        Assert.Equal("Str_Shifts_CurrencyFormat:-10000", h.Vm.AdjustmentDifferenceAfterFormatted);
    }

    [Fact]
    public async Task Adjustment_preview_raises_property_changes_when_inputs_change()
    {
        var h = await WithLockedSelectedAsync();
        var raised = new List<string?>();
        h.Vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        h.Vm.AdjustmentAmountInput = "100";
        h.Vm.SelectedAdjustmentDirection = AdjustmentDirection.Decrease;
        h.Vm.SelectedAdjustmentPaymentMethod = PaymentMethod.Card;

        Assert.Contains(nameof(ShiftsViewModel.AdjustmentExpectedCashAfterFormatted), raised);
        Assert.Contains(nameof(ShiftsViewModel.AdjustmentCashImpactFormatted), raised);
        Assert.Contains(nameof(ShiftsViewModel.AdjustmentDifferenceAfterFormatted), raised);
    }

    // ---- localisation refresh -----------------------------------------------------------------------------------

    [Fact]
    public async Task Language_change_refreshes_items_and_summary_properties()
    {
        var h = await WithHistoryAsync(Manager(), ShiftStatus.Locked);
        h.Vm.SelectedHistoryShift = h.Vm.ShiftHistory.Single();
        var raised = new List<string?>();
        h.Vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        var itemRaised = new List<string?>();
        h.Vm.ShiftHistory.Single().PropertyChanged += (_, e) => itemRaised.Add(e.PropertyName);

        h.Loc.RaiseLanguageChanged();

        Assert.Contains(nameof(ShiftsViewModel.TotalRevenueFormatted), raised);
        Assert.Contains(nameof(ShiftsViewModel.SelectedExpectedCashFormatted), raised);
        Assert.Contains(nameof(ShiftHistoryItemViewModel.StatusText), itemRaised);
        Assert.Contains(nameof(ShiftHistoryItemViewModel.BeginningCashFormatted), itemRaised);
    }
}
