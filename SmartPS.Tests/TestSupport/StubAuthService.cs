using SmartPS.DTOs.Auth;
using SmartPS.Models.Auth;
using SmartPS.Services.Auth;
using SmartPS.Services.Authorization;

namespace SmartPS.Tests.TestSupport;

/// <summary>Auth service for ViewModel tests: current user from the context, configurable user list and profile update.</summary>
public sealed class StubAuthService : IAuthService
{
    private readonly ICurrentUserContext _currentUser;

    public StubAuthService(ICurrentUserContext currentUser)
    {
        _currentUser = currentUser;
    }

    public User? CurrentUser => _currentUser.User;

    public bool IsLoggedIn => _currentUser.User is not null;

    public List<User> Users { get; } = new();

    public List<Role> Roles { get; } = new();

    public List<UpdateOwnProfileRequest> ProfileUpdates { get; } = new();

    /// <summary>Thrown by UpdateOwnProfileAsync / GetUsersAsync when set.</summary>
    public Exception? ProfileFailure { get; set; }

    public Exception? UsersFailure { get; set; }

    public Task<User?> LoginAsync(LoginRequest request) => throw new NotImplementedException();
    public Task<bool> RegisterAsync(RegisterRequest request) => throw new NotImplementedException();
    public Task<List<Role>> GetRolesAsync() => Task.FromResult(Roles.ToList());

    public Task<List<User>> GetUsersAsync()
        => UsersFailure is null ? Task.FromResult(Users.ToList()) : Task.FromException<List<User>>(UsersFailure);

    public Task<bool> UpdateUserAsync(UpdateUserRequest request) => throw new NotImplementedException();

    public Task<bool> UpdateOwnProfileAsync(UpdateOwnProfileRequest request, CancellationToken cancellationToken = default)
    {
        ProfileUpdates.Add(request);
        return ProfileFailure is null ? Task.FromResult(true) : Task.FromException<bool>(ProfileFailure);
    }

    public Task<bool> DeleteUserAsync(int userId) => throw new NotImplementedException();
    public Task LogoutAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task ReloadCurrentUserAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task<bool> CanConnectToDatabaseAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);
    public Task<bool> EnsureDatabaseInitializedAsync() => Task.FromResult(true);
}
