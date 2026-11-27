using SmartPS.Models.Payment;
using SmartPS.Services.Authorization;
using SmartPS.Services.Payment;
using SmartPS.ViewModels.Transactions;

namespace SmartPS.Tests.Unit;

/// <summary>
/// Sổ giao dịch, nút "Chi tiết": chỉ mở khung chi tiết khi có dữ liệu; lỗi hoặc không tìm thấy thì báo lỗi và không mở khung rỗng.
/// </summary>
public class TransactionsDetailsModalTests
{
    private static (TransactionsViewModel Vm, FakePaymentService Payments, FakeDialogService Dialogs) Create()
    {
        var context = new CurrentUserContext();
        context.SetUser(TestUsers.Operator());
        var payments = new FakePaymentService();
        var dialogs = new FakeDialogService();
        var vm = new TransactionsViewModel(
            new FakeGateControlService(), payments, new StubAuthService(context), new FakeShiftService(),
            new PermissionService(context), new EchoLocalizationService(), dialogs);
        return (vm, payments, dialogs);
    }

    private static async Task ExecuteAsync(TransactionsViewModel vm, object parameter)
    {
        vm.ViewPaymentDetailsCommand.Execute(parameter);
        await Task.Delay(100);
    }

    [Fact]
    public async Task Details_button_opens_the_modal_with_the_loaded_data()
    {
        var (vm, payments, dialogs) = Create();
        var item = new PaymentHistoryItem { PaymentId = 7, TransactionReference = "SP0007" };
        payments.Details[7] = new PaymentDetailsResult { Payment = item };

        await ExecuteAsync(vm, item);

        Assert.True(vm.IsPaymentDetailsOpen);
        Assert.Equal(7, vm.SelectedPaymentDetails!.Payment.PaymentId);
        Assert.False(vm.IsLoadingDetails);
        Assert.Empty(dialogs.Errors);
    }

    [Fact]
    public async Task A_service_failure_shows_an_error_and_does_not_open_an_empty_modal()
    {
        var (vm, payments, dialogs) = Create();
        payments.DetailsFailure = new InvalidOperationException("db down");

        await ExecuteAsync(vm, 7);

        Assert.False(vm.IsPaymentDetailsOpen);
        Assert.Null(vm.SelectedPaymentDetails);
        Assert.False(vm.IsLoadingDetails);
        Assert.Equal("Msg_Tx_DetailsLoadError", Assert.Single(dialogs.Errors));
    }

    [Fact]
    public async Task A_permission_denial_is_reported_as_such()
    {
        var (vm, payments, dialogs) = Create();
        payments.DetailsFailure = new PermissionDeniedException(new[] { "Report.View" }, "tester");

        await ExecuteAsync(vm, 7);

        Assert.False(vm.IsPaymentDetailsOpen);
        Assert.Equal("Msg_Auth_PermissionDenied", Assert.Single(dialogs.Errors));
    }

    [Fact]
    public async Task A_payment_that_cannot_be_found_shows_an_error_and_leaves_the_modal_closed()
    {
        var (vm, _, dialogs) = Create();

        await ExecuteAsync(vm, 99);

        Assert.False(vm.IsPaymentDetailsOpen);
        Assert.Equal("Msg_Tx_DetailsNotFound", Assert.Single(dialogs.Errors));
    }

    [Fact]
    public void The_details_button_binds_to_the_view_model_command_through_the_user_control_data_context()
    {
        // Binding nằm trong DataGrid thuộc UserControl của sổ giao dịch: DataContext của UserControl chính là TransactionsViewModel.
        var xaml = File.ReadAllText(Path.Combine(RepoPaths.AppProject, "Views", "Transactions", "TransactionsView.xaml"));

        Assert.Contains("DataContext.ViewPaymentDetailsCommand, RelativeSource={RelativeSource AncestorType=UserControl}", xaml, StringComparison.Ordinal);
        Assert.Contains("Visibility=\"{Binding IsPaymentDetailsOpen", xaml, StringComparison.Ordinal);
    }
}
