using SmartPS.DTOs.Customers;
using SmartPS.Models.Auth;
using SmartPS.Services.Customers;
using SmartPS.Services.Dialog;
using SmartPS.Services.Localization;
using SmartPS.ViewModels.Customers;

namespace SmartPS.Tests.Unit;

/// <summary>Hộp thoại nhập danh sách cư dân: chọn tệp, xem trước, lưu, huỷ khi đang chạy, đóng hộp thoại.</summary>
public class CustomerImportViewModelTests
{
    private sealed class FakeImportService : ICustomerImportService
    {
        public CustomerImportPreview Preview { get; set; } = new();
        public CustomerImportSaveResult SaveResult { get; set; } = new() { CreatedHouseholds = 1, CreatedCustomers = 1, CreatedVehicles = 2, SkippedVehicles = 0 };
        public Exception? PreviewFailure { get; set; }
        public Exception? SaveFailure { get; set; }
        public TaskCompletionSource? Gate { get; set; }
        public List<string> PreviewedPaths { get; } = new();
        public int SaveCalls { get; private set; }
        public CustomerImportPreview? SavedPreview { get; private set; }

        public async Task<CustomerImportPreview> PreviewAsync(string filePath, IProgress<CustomerImportProgress>? progress = null, CancellationToken cancellationToken = default)
        {
            PreviewedPaths.Add(filePath);
            if (Gate is not null)
            {
                await Gate.Task.WaitAsync(cancellationToken);
            }

            if (PreviewFailure is not null)
            {
                throw PreviewFailure;
            }

            return Preview;
        }

        public async Task<CustomerImportSaveResult> SaveAsync(CustomerImportPreview preview, IProgress<CustomerImportProgress>? progress = null, CancellationToken cancellationToken = default)
        {
            SaveCalls++;
            SavedPreview = preview;
            if (Gate is not null)
            {
                await Gate.Task.WaitAsync(cancellationToken);
            }

            if (SaveFailure is not null)
            {
                throw SaveFailure;
            }

            return SaveResult;
        }
    }

    private sealed class PickingDialog : IDialogService
    {
        public string? Picked { get; set; }
        public List<string> Errors { get; } = new();
        public void ShowSuccess(string message, string? title = null) { }
        public void ShowInfo(string message, string? title = null) { }
        public void ShowWarning(string message, string? title = null) { }
        public void ShowError(string message, string? title = null) => Errors.Add(message);
        public bool ShowConfirm(string message, string? title = null, string? confirmText = null, string? cancelText = null) => true;
        public bool ShowYesNo(string message, string? title = null, string? yesText = null, string? noText = null) => true;
        public Task<bool> ShowEditUserDialogAsync(User user, IEnumerable<Role> availableRoles) => Task.FromResult(false);
        public Task<bool> ShowUserProfileDialogAsync() => Task.FromResult(false);
        public string? ShowOpenFileDialog(string filter = "", string? title = null, string? initialDirectory = null) => Picked;
    }

    private sealed record Harness(CustomerImportViewModel Vm, FakeImportService Service, PickingDialog Dialog, List<bool> Closed);

    private static Harness Create()
    {
        var service = new FakeImportService();
        var dialog = new PickingDialog();
        var vm = new CustomerImportViewModel(service, dialog);
        var closed = new List<bool>();
        vm.RequestClose += closed.Add;
        return new Harness(vm, service, dialog, closed);
    }

    private static CustomerImportRowResult Row(int n, CustomerImportRowStatus status) => new()
    {
        RowNumber = n,
        ApartmentCode = "A-" + n,
        OwnerName = "Chủ " + n,
        LicensePlate = "51F1234" + n,
        VehicleTypeName = "Xe máy",
        Status = status,
        Message = status == CustomerImportRowStatus.Error ? "lỗi" : string.Empty
    };

    private static CustomerImportPreview PreviewOf(params CustomerImportRowStatus[] statuses)
        => new() { Rows = statuses.Select((s, i) => Row(i + 2, s)).ToList() };

    private static void Choose(Harness h, string path = @"C:\data\cu-dan.csv")
    {
        h.Dialog.Picked = path;
        h.Vm.ChooseFileCommand.Execute(null);
    }

    private static async Task<Harness> PreviewedAsync(params CustomerImportRowStatus[] statuses)
    {
        var h = Create();
        h.Service.Preview = PreviewOf(statuses);
        Choose(h);
        h.Vm.PreviewCommand.Execute(null);
        await TestWait.UntilAsync(() => !h.Vm.IsBusy, "preview finished");
        return h;
    }

    [Fact]
    public void Constructor_rejects_null_dependencies()
    {
        Assert.Throws<ArgumentNullException>(() => new CustomerImportViewModel(null!, new PickingDialog()));
        Assert.Throws<ArgumentNullException>(() => new CustomerImportViewModel(new FakeImportService(), null!));
    }

    [Fact]
    public void Initial_state_allows_choosing_a_file_only()
    {
        var h = Create();

        Assert.True(h.Vm.ChooseFileCommand.CanExecute(null));
        Assert.False(h.Vm.PreviewCommand.CanExecute(null));
        Assert.False(h.Vm.SaveCommand.CanExecute(null));
        Assert.False(h.Vm.CancelCommand.CanExecute(null));
        Assert.False(h.Vm.HasPreview);
        Assert.False(h.Vm.CanSave);
        Assert.True(h.Vm.CanClose);
    }

    [Fact]
    public void Choosing_a_file_enables_preview()
    {
        var h = Create();

        Choose(h);

        Assert.Equal(@"C:\data\cu-dan.csv", h.Vm.FilePath);
        Assert.True(h.Vm.PreviewCommand.CanExecute(null));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Cancelling_the_file_dialog_keeps_the_previous_selection(string? picked)
    {
        var h = Create();
        Choose(h, @"C:\old.csv");

        Choose(h, picked!);

        Assert.Equal(@"C:\old.csv", h.Vm.FilePath);
    }

    [Fact]
    public async Task Preview_fills_rows_and_counters()
    {
        var h = await PreviewedAsync(CustomerImportRowStatus.Valid, CustomerImportRowStatus.Warning, CustomerImportRowStatus.Valid);

        Assert.Equal(new[] { @"C:\data\cu-dan.csv" }, h.Service.PreviewedPaths);
        Assert.Equal(3, h.Vm.Rows.Count);
        Assert.True(h.Vm.HasPreview);
        Assert.Equal(3, h.Vm.ValidRows);
        Assert.Equal(1, h.Vm.WarningRows);
        Assert.Equal(0, h.Vm.ErrorRows);
        Assert.True(h.Vm.CanSave);
        Assert.True(h.Vm.SaveCommand.CanExecute(null));
        Assert.Equal(100, h.Vm.ProgressPercent);
    }

    [Fact]
    public async Task Preview_with_error_rows_cannot_be_saved()
    {
        var h = await PreviewedAsync(CustomerImportRowStatus.Valid, CustomerImportRowStatus.Error);

        Assert.Equal(1, h.Vm.ErrorRows);
        Assert.False(h.Vm.CanSave);
        Assert.False(h.Vm.SaveCommand.CanExecute(null));
    }

    [Fact]
    public async Task Preview_with_no_rows_cannot_be_saved()
    {
        var h = await PreviewedAsync();

        Assert.True(h.Vm.HasPreview);
        Assert.False(h.Vm.CanSave);
    }

    [Fact]
    public async Task Preview_failure_shows_error_and_leaves_no_preview()
    {
        var h = Create();
        h.Service.PreviewFailure = new FormatException("Thiếu cột");
        Choose(h);

        h.Vm.PreviewCommand.Execute(null);
        await TestWait.UntilAsync(() => !h.Vm.IsBusy && h.Dialog.Errors.Count > 0, "failure reported");

        Assert.Equal(AppText.Get("Msg_Customers_ImportFailed", "Thiếu cột"), Assert.Single(h.Dialog.Errors));
        Assert.False(h.Vm.HasPreview);
        Assert.Empty(h.Vm.Rows);
        Assert.False(h.Vm.SaveCommand.CanExecute(null));
    }

    [Fact]
    public async Task Choosing_another_file_discards_the_previous_preview()
    {
        var h = await PreviewedAsync(CustomerImportRowStatus.Valid);

        Choose(h, @"C:\other.csv");

        Assert.False(h.Vm.HasPreview);
        Assert.Empty(h.Vm.Rows);
        Assert.False(h.Vm.CanSave);
        Assert.False(h.Vm.SaveCommand.CanExecute(null));
        Assert.Equal(0, h.Vm.ProgressPercent);
    }

    [Fact]
    public async Task Save_sends_the_previewed_data_exposes_the_result_and_closes_with_true()
    {
        var h = await PreviewedAsync(CustomerImportRowStatus.Valid);

        h.Vm.SaveCommand.Execute(null);
        await TestWait.UntilAsync(() => h.Closed.Count > 0, "dialog closed");

        Assert.Equal(1, h.Service.SaveCalls);
        Assert.Same(h.Service.Preview, h.Service.SavedPreview);
        Assert.Same(h.Service.SaveResult, h.Vm.SaveResult);
        Assert.Equal(new[] { true }, h.Closed);
    }

    [Fact]
    public async Task Save_failure_is_reported_and_the_dialog_stays_open()
    {
        var h = await PreviewedAsync(CustomerImportRowStatus.Valid);
        h.Service.SaveFailure = new InvalidOperationException("biển số vừa được thêm");

        h.Vm.SaveCommand.Execute(null);
        await TestWait.UntilAsync(() => !h.Vm.IsBusy && h.Dialog.Errors.Count > 0, "failure reported");

        Assert.Equal(AppText.Get("Msg_Customers_ImportFailed", "biển số vừa được thêm"), Assert.Single(h.Dialog.Errors));
        Assert.Empty(h.Closed);
        Assert.Null(h.Vm.SaveResult);
    }

    [Fact]
    public async Task While_busy_commands_are_locked_and_cancel_stops_the_operation()
    {
        var h = Create();
        h.Service.Gate = new TaskCompletionSource();
        Choose(h);

        h.Vm.PreviewCommand.Execute(null);

        Assert.True(h.Vm.IsBusy);
        Assert.False(h.Vm.CanClose);
        Assert.False(h.Vm.ChooseFileCommand.CanExecute(null));
        Assert.False(h.Vm.PreviewCommand.CanExecute(null));
        Assert.False(h.Vm.SaveCommand.CanExecute(null));
        Assert.True(h.Vm.CancelCommand.CanExecute(null));

        h.Vm.CancelCommand.Execute(null);
        await TestWait.UntilAsync(() => !h.Vm.IsBusy, "cancelled");

        Assert.Equal(AppText.Get("Msg_Customers_ImportCanceled"), h.Vm.ProgressMessage);
        Assert.Empty(h.Dialog.Errors);
        Assert.False(h.Vm.HasPreview);
    }

    [Fact]
    public async Task Close_while_busy_cancels_instead_of_closing()
    {
        var h = Create();
        h.Service.Gate = new TaskCompletionSource();
        Choose(h);
        h.Vm.PreviewCommand.Execute(null);

        h.Vm.Close();
        await TestWait.UntilAsync(() => !h.Vm.IsBusy, "cancelled");

        Assert.Empty(h.Closed);
    }

    [Fact]
    public void Close_when_idle_closes_with_false()
    {
        var h = Create();
        h.Vm.Close();
        Assert.Equal(new[] { false }, h.Closed);
    }

    [Fact]
    public async Task Disposing_cancels_a_running_operation()
    {
        var h = Create();
        h.Service.Gate = new TaskCompletionSource();
        Choose(h);
        h.Vm.PreviewCommand.Execute(null);

        h.Vm.Dispose();
        await TestWait.UntilAsync(() => !h.Vm.IsBusy, "cancelled after dispose");

        Assert.Empty(h.Dialog.Errors);
    }

    [Fact]
    public async Task Preview_command_is_ignored_while_an_operation_is_running()
    {
        var h = Create();
        h.Service.Gate = new TaskCompletionSource();
        Choose(h);
        h.Vm.PreviewCommand.Execute(null);

        h.Vm.PreviewCommand.Execute(null);

        Assert.Single(h.Service.PreviewedPaths);
        h.Vm.CancelCommand.Execute(null);
        await TestWait.UntilAsync(() => !h.Vm.IsBusy, "cancelled");
    }
}
