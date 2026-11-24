using SmartPS.Models.Auth;
using SmartPS.Services.Authorization;
using SmartPS.ViewModels.Dashboard;

namespace SmartPS.Tests.Unit;

public class UserProfileViewModelTests
{
    private sealed record Harness(UserProfileViewModel Vm, StubAuthService Auth, FakeDialogService Dialogs, List<bool> Closed);

    private static Harness Create(User? user = null)
    {
        var context = new CurrentUserContext();
        if (user is not null)
        {
            context.SetUser(user);
        }

        var auth = new StubAuthService(context);
        var dialogs = new FakeDialogService();
        var loc = new EchoLocalizationService();
        if (user is null)
        {
            throw new InvalidOperationException("use CreateAnonymous");
        }

        var vm = new UserProfileViewModel(auth, dialogs, loc);
        var closed = new List<bool>();
        vm.RequestClose += closed.Add;
        return new Harness(vm, auth, dialogs, closed);
    }

    private static User Person() => new()
    {
        UserId = 5,
        Username = "an",
        FullName = "Nguyễn An",
        PhoneNumber = "0912345678",
        Email = "an@example.com",
        IsActive = true
    };

    private static void Save(Harness h) => h.Vm.SaveCommand.Execute(null);

    [Fact]
    public void Constructor_rejects_null_dependencies()
    {
        var context = new CurrentUserContext();
        context.SetUser(Person());
        var auth = new StubAuthService(context);
        var dialogs = new FakeDialogService();
        var loc = new EchoLocalizationService();

        Assert.Throws<ArgumentNullException>(() => new UserProfileViewModel(null!, dialogs, loc));
        Assert.Throws<ArgumentNullException>(() => new UserProfileViewModel(auth, null!, loc));
        Assert.Throws<ArgumentNullException>(() => new UserProfileViewModel(auth, dialogs, null!));
    }

    [Fact]
    public void Constructor_fails_with_localized_message_when_nobody_is_logged_in()
    {
        var auth = new StubAuthService(new CurrentUserContext());

        var ex = Assert.Throws<InvalidOperationException>(
            () => new UserProfileViewModel(auth, new FakeDialogService(), new EchoLocalizationService()));

        Assert.Equal("Msg_Profile_NotAuthenticated", ex.Message);
    }

    [Fact]
    public void Form_is_prefilled_from_current_user_and_null_contacts_become_empty()
    {
        var h = Create(Person());
        Assert.Equal("an", h.Vm.Username);
        Assert.Equal("Nguyễn An", h.Vm.FullName);
        Assert.Equal("0912345678", h.Vm.PhoneNumber);
        Assert.Equal("an@example.com", h.Vm.Email);

        var bare = Person();
        bare.PhoneNumber = null;
        bare.Email = null;
        var h2 = Create(bare);
        Assert.Equal(string.Empty, h2.Vm.PhoneNumber);
        Assert.Equal(string.Empty, h2.Vm.Email);
    }

    [Fact]
    public void Saving_without_password_changes_only_the_profile()
    {
        var h = Create(Person());
        h.Vm.FullName = "Nguyễn Văn An";
        h.Vm.PhoneNumber = "0987654321";

        Save(h);

        var request = Assert.Single(h.Auth.ProfileUpdates);
        Assert.Equal("Nguyễn Văn An", request.FullName);
        Assert.Equal("0987654321", request.PhoneNumber);
        Assert.Equal("an@example.com", request.Email);
        Assert.Null(request.CurrentPassword);
        Assert.Null(request.NewPassword);
        Assert.Equal(new[] { true }, h.Closed);
        Assert.Empty(h.Dialogs.Warnings);
        Assert.False(h.Vm.IsBusy);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Full_name_is_required(string name)
    {
        var h = Create(Person());
        h.Vm.FullName = name;

        Save(h);

        Assert.Equal("Msg_Profile_RequiredFullName", Assert.Single(h.Dialogs.Warnings));
        Assert.Empty(h.Auth.ProfileUpdates);
        Assert.Empty(h.Closed);
    }

    [Fact]
    public void Changing_password_requires_current_password()
    {
        var h = Create(Person());
        h.Vm.NewPassword = "Abcdef1!";
        h.Vm.ConfirmPassword = "Abcdef1!";

        Save(h);

        Assert.Equal("Msg_Profile_CurrentPasswordRequired", Assert.Single(h.Dialogs.Warnings));
        Assert.Empty(h.Auth.ProfileUpdates);
    }

    [Fact]
    public void Entering_only_current_password_asks_for_the_new_one()
    {
        var h = Create(Person());
        h.Vm.CurrentPassword = "old";

        Save(h);

        Assert.Equal("Msg_Profile_NewPasswordRequired", Assert.Single(h.Dialogs.Warnings));
        Assert.Empty(h.Auth.ProfileUpdates);
    }

    [Fact]
    public void Confirmation_must_match_exactly()
    {
        var h = Create(Person());
        h.Vm.CurrentPassword = "old";
        h.Vm.NewPassword = "Abcdef1!";
        h.Vm.ConfirmPassword = "abcdef1!";

        Save(h);

        Assert.Equal("Msg_Profile_PasswordMismatch", Assert.Single(h.Dialogs.Warnings));
        Assert.Empty(h.Auth.ProfileUpdates);
    }

    [Fact]
    public void New_password_shorter_than_six_characters_is_rejected()
    {
        var h = Create(Person());
        h.Vm.CurrentPassword = "old";
        h.Vm.NewPassword = "Ab1!x";
        h.Vm.ConfirmPassword = "Ab1!x";

        Save(h);

        Assert.Equal("Msg_Profile_PasswordTooShort", Assert.Single(h.Dialogs.Warnings));
        Assert.Empty(h.Auth.ProfileUpdates);
    }

    [Fact]
    public void Weak_password_of_one_class_is_rejected()
    {
        var h = Create(Person());
        h.Vm.CurrentPassword = "old";
        h.Vm.NewPassword = "abcdef";
        h.Vm.ConfirmPassword = "abcdef";

        Save(h);

        Assert.Equal("Msg_Profile_PasswordWeak", Assert.Single(h.Dialogs.Warnings));
        Assert.Empty(h.Auth.ProfileUpdates);
    }

    [Fact]
    public void Acceptable_password_is_sent_with_current_password()
    {
        var h = Create(Person());
        h.Vm.CurrentPassword = "old-pass";
        h.Vm.NewPassword = "abcdef1";
        h.Vm.ConfirmPassword = "abcdef1";

        Save(h);

        var request = Assert.Single(h.Auth.ProfileUpdates);
        Assert.Equal("old-pass", request.CurrentPassword);
        Assert.Equal("abcdef1", request.NewPassword);
        Assert.Equal(new[] { true }, h.Closed);
    }

    [Fact]
    public void Wrong_current_password_is_reported_and_dialog_stays_open()
    {
        var h = Create(Person());
        h.Auth.ProfileFailure = new UnauthorizedAccessException("bad");
        h.Vm.CurrentPassword = "wrong";
        h.Vm.NewPassword = "abcdef1";
        h.Vm.ConfirmPassword = "abcdef1";

        Save(h);

        Assert.Equal("Msg_Profile_InvalidCurrentPassword", Assert.Single(h.Dialogs.Warnings));
        Assert.Empty(h.Closed);
        Assert.False(h.Vm.IsBusy);
    }

    [Fact]
    public void Validation_error_from_service_is_shown_as_its_own_message()
    {
        var h = Create(Person());
        h.Auth.ProfileFailure = new ArgumentException("Số điện thoại không hợp lệ.");

        Save(h);

        Assert.Equal("Số điện thoại không hợp lệ.", Assert.Single(h.Dialogs.Warnings));
        Assert.Empty(h.Closed);
    }

    [Fact]
    public void Unexpected_failure_is_shown_as_error_and_command_is_usable_again()
    {
        var h = Create(Person());
        h.Auth.ProfileFailure = new InvalidOperationException("db");

        Save(h);

        Assert.Equal("Msg_Profile_SaveError:db", Assert.Single(h.Dialogs.Errors));
        Assert.Empty(h.Closed);
        Assert.False(h.Vm.IsBusy);
        Assert.True(h.Vm.SaveCommand.CanExecute(null));
    }

    [Fact]
    public void Cancel_closes_with_false_without_saving()
    {
        var h = Create(Person());

        h.Vm.CancelCommand.Execute(null);

        Assert.Equal(new[] { false }, h.Closed);
        Assert.Empty(h.Auth.ProfileUpdates);
    }

    [Theory]
    [InlineData("", 0)]
    [InlineData("abcde", 0)]
    [InlineData("abcdef", 1)]
    [InlineData("abcdefghij", 2)]
    [InlineData("Abcdef", 2)]
    [InlineData("Abcdef1", 3)]
    [InlineData("Abcdef1!", 4)]
    [InlineData("Abcdefghij1!", 4)]
    public void Password_strength_score_counts_length_case_digit_and_symbol(string password, int score)
    {
        var h = Create(Person());
        h.Vm.NewPassword = password;
        Assert.Equal(score, h.Vm.PasswordStrengthScore);
    }

    [Theory]
    [InlineData("", "Str_Profile_PasswordStrengthNone")]
    [InlineData("abcdef", "Str_Profile_PasswordStrengthWeak")]
    [InlineData("Abcdef", "Str_Profile_PasswordStrengthMedium")]
    [InlineData("Abcdef1", "Str_Profile_PasswordStrengthMedium")]
    [InlineData("Abcdef1!", "Str_Profile_PasswordStrengthStrong")]
    public void Password_strength_text_follows_score(string password, string key)
    {
        var h = Create(Person());
        h.Vm.NewPassword = password;
        Assert.Equal(key, h.Vm.PasswordStrengthText);
    }

    [Fact]
    public void Changing_new_password_raises_strength_notifications()
    {
        var h = Create(Person());
        var raised = new List<string?>();
        h.Vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        h.Vm.NewPassword = "abc";

        Assert.Contains(nameof(UserProfileViewModel.PasswordStrengthScore), raised);
        Assert.Contains(nameof(UserProfileViewModel.PasswordStrengthText), raised);
    }
}
