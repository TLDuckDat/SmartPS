using Microsoft.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using System.Net.Mail;
using System.Text.RegularExpressions;
using SmartPS.Constants;
using SmartPS.Data;
using SmartPS.DTOs.Auth;
using SmartPS.Models.Audit;
using SmartPS.Models.Auth;
using SmartPS.Services.Audit;
using SmartPS.Services.Authorization;
using SmartPS.Services.Localization;
using SmartPS.Services.Security;

namespace SmartPS.Services.Auth
{
    public class AuthService : IAuthService
    {
        public const int DefaultMaxFailedAttempts = 5;
        private static readonly int[] DefaultLockoutMinutesByLevel = { 5, 15, 30 };

        private readonly IDbContextFactory<SmartPsDbContext> _contextFactory;
        private readonly ICurrentUserContext _currentUser;
        private readonly IAuthorizationGuard _guard;
        private readonly IAuditService _audit;
        private readonly int _maxFailedAttempts;
        private readonly int[] _lockoutMinutesByLevel;

        public User? CurrentUser => _currentUser.User;
        public bool IsLoggedIn => CurrentUser is not null;

        public AuthService(
            IDbContextFactory<SmartPsDbContext> contextFactory,
            ICurrentUserContext currentUser,
            IAuthorizationGuard guard,
            IAuditService audit,
            int maxFailedAttempts = DefaultMaxFailedAttempts,
            int[]? lockoutMinutesByLevel = null)
        {
            _contextFactory = contextFactory;
            _currentUser = currentUser;
            _guard = guard;
            _audit = audit;
            _maxFailedAttempts = Math.Max(1, maxFailedAttempts);
            _lockoutMinutesByLevel = lockoutMinutesByLevel is { Length: > 0 }
                ? lockoutMinutesByLevel
                : DefaultLockoutMinutesByLevel;
        }

        public async Task<User?> LoginAsync(LoginRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.Username))
            {
                throw new ArgumentException(AppText.Get("Msg_Auth_UsernameRequired"), nameof(request.Username));
            }

            if (string.IsNullOrWhiteSpace(request.Password))
            {
                throw new ArgumentException(AppText.Get("Msg_Auth_PasswordRequired"), nameof(request.Password));
            }

            var userName = CredentialNormalizer.NormalizeUsername(request.Username);
            var nowUtc = DateTime.UtcNow;

            await using var db = await _contextFactory.CreateDbContextAsync().ConfigureAwait(false);

            // Truy vấn nhẹ trước (chưa nạp RolePermissions) để phản hồi nhanh nếu tài khoản sai/bị khoá
            var authRow = await db.Users
                .Include(x => x.Role)
                .FirstOrDefaultAsync(x => x.Username == userName || x.Username.ToLower() == userName)
                .ConfigureAwait(false);

            if (authRow is null)
            {
                await LogLoginFailedAsync(null, userName, "UnknownUser").ConfigureAwait(false);
                throw new UnauthorizedAccessException(AppText.Get("Msg_Auth_InvalidCredentials"));
            }

            if (!authRow.IsActive)
            {
                await LogLoginFailedAsync(authRow, userName, "Inactive").ConfigureAwait(false);
                throw new InvalidOperationException(AppText.Get("Msg_Auth_AccountLocked"));
            }

            if (authRow.LockoutEndUtc.HasValue && authRow.LockoutEndUtc.Value > nowUtc)
            {
                var remainingMinutes = Math.Max(1, (int)Math.Ceiling((authRow.LockoutEndUtc.Value - nowUtc).TotalMinutes));
                await LogLoginFailedAsync(authRow, userName, "TemporarilyLocked").ConfigureAwait(false);
                throw new InvalidOperationException(
                    $"Tài khoản đang bị tạm khoá do nhập sai mật khẩu nhiều lần. Vui lòng thử lại sau khoảng {remainingMinutes} phút.");
            }

            // Đẩy BCrypt sang thread nền để không chặn UI; chỉ fallback legacy khi hash chưa từng nâng cấp
            var allowLegacyFallback = authRow.PasswordChangedAt is null;
            var (passwordValid, needsRehash) = await Task.Run(() =>
            {
                var valid = CredentialNormalizer.VerifyPassword(
                    request.Password,
                    authRow.PasswordHash,
                    out var rehash,
                    allowLegacyFallback);
                return (valid, rehash);
            }).ConfigureAwait(false);

            if (!passwordValid)
            {
                authRow.FailedLoginCount++;
                if (authRow.FailedLoginCount >= _maxFailedAttempts)
                {
                    var levelIndex = Math.Min(authRow.LockoutLevel, _lockoutMinutesByLevel.Length - 1);
                    var lockMinutes = _lockoutMinutesByLevel[levelIndex];
                    authRow.LockoutLevel = (byte)Math.Min(authRow.LockoutLevel + 1, _lockoutMinutesByLevel.Length - 1);
                    authRow.LockoutEndUtc = nowUtc.AddMinutes(lockMinutes);
                    authRow.FailedLoginCount = 0;
                    await db.SaveChangesAsync().ConfigureAwait(false);

                    await _audit.LogAsync(new AuditEntry(
                        AuditActions.AuthLockedOut,
                        AuditOutcome.Failed,
                        "User",
                        authRow.UserId.ToString(),
                        new { Username = userName, LockoutMinutes = lockMinutes, LockoutEndUtc = authRow.LockoutEndUtc },
                        AuditActor.FromUser(authRow))).ConfigureAwait(false);

                    throw new InvalidOperationException(
                        $"Bạn đã nhập sai mật khẩu {_maxFailedAttempts} lần liên tiếp. Tài khoản bị tạm khoá trong {lockMinutes} phút.");
                }

                await db.SaveChangesAsync().ConfigureAwait(false);
                await LogLoginFailedAsync(authRow, userName, "InvalidPassword").ConfigureAwait(false);
                var remainingAttempts = _maxFailedAttempts - authRow.FailedLoginCount;
                throw new UnauthorizedAccessException(
                    $"{AppText.Get("Msg_Auth_InvalidCredentials")} (Còn {remainingAttempts} lần thử trước khi tài khoản bị tạm khoá).");
            }

            // Đăng nhập đúng: xoá bộ đếm sai, nâng cấp hash nếu cần
            var needsSave = authRow.FailedLoginCount != 0 || authRow.LockoutEndUtc != null || authRow.LockoutLevel != 0;
            authRow.FailedLoginCount = 0;
            authRow.LockoutEndUtc = null;
            authRow.LockoutLevel = 0;

            if (needsRehash)
            {
                authRow.PasswordHash = await Task.Run(() =>
                    BCrypt.Net.BCrypt.HashPassword(CredentialNormalizer.NormalizePassword(request.Password)))
                    .ConfigureAwait(false);
                needsSave = true;
            }

            if (needsSave)
            {
                await db.SaveChangesAsync().ConfigureAwait(false);
            }

            // Chỉ nạp đầy đủ quyền sau khi xác thực thành công
            var user = await db.Users
                .AsNoTracking()
                .Include(x => x.Role)
                    .ThenInclude(x => x.RolePermissions)
                        .ThenInclude(x => x.Permission)
                .FirstAsync(x => x.UserId == authRow.UserId)
                .ConfigureAwait(false);

            _currentUser.SetUser(user);
            await _audit.LogAsync(new AuditEntry(
                AuditActions.AuthLoginSuccess,
                AuditOutcome.Success,
                "User",
                user.UserId.ToString(),
                null,
                AuditActor.FromUser(user))).ConfigureAwait(false);

            return user;
        }

        public async Task<bool> RegisterAsync(RegisterRequest request)
        {
            await _guard.DemandAsync(Permissions.UserCreate, "User");

            if (string.IsNullOrWhiteSpace(request.Username))
            {
                throw new ArgumentException(AppText.Get("Msg_Auth_UsernameRequired"));
            }

            if (string.IsNullOrWhiteSpace(request.FullName))
            {
                throw new ArgumentException(AppText.Get("Msg_Auth_FullNameRequired"));
            }

            var normalizedPassword = CredentialNormalizer.NormalizePassword(request.Password);
            if (normalizedPassword.Length < 6)
            {
                throw new ArgumentException(AppText.Get("Msg_Auth_PasswordTooShort"));
            }

            if (request.RoleId <= 0)
            {
                throw new ArgumentException(AppText.Get("Msg_Auth_RoleRequired"));
            }

            var userName = CredentialNormalizer.NormalizeUsername(request.Username);
            var fullName = request.FullName.Trim();

            await using var db = await _contextFactory.CreateDbContextAsync();

            var exists = await db.Users.AnyAsync(x => x.Username.ToLower() == userName);
            if (exists)
            {
                throw new InvalidOperationException(AppText.Get("Msg_Auth_UsernameTaken", userName));
            }

            var role = await db.Roles.AsNoTracking().FirstOrDefaultAsync(x => x.RoleId == request.RoleId);
            if (role is null)
            {
                throw new ArgumentException(AppText.Get("Msg_Auth_RoleNotFound"));
            }

            // Chỉ Admin mới được tạo tài khoản mang vai trò Admin
            if (SystemRoles.IsSystemAdmin(role.RoleName))
            {
                await DemandSystemAdminAsync(null);
            }

            var passwordHash = BCrypt.Net.BCrypt.HashPassword(normalizedPassword);
            var user = new User
            {
                Username = userName,
                PasswordHash = passwordHash,
                FullName = fullName,
                RoleId = request.RoleId,
                IsActive = true
            };

            await using (var transaction = await _audit.BeginAuditedTransactionAsync(db))
            {
                db.Users.Add(user);
                await db.SaveChangesAsync();

                await _audit.AppendAsync(db, new AuditEntry(
                    AuditActions.UserCreate,
                    AuditOutcome.Success,
                    "User",
                    user.UserId.ToString(),
                    new
                    {
                        Username = user.Username,
                        FullName = user.FullName,
                        RoleId = role.RoleId,
                        RoleName = role.RoleName,
                        IsActive = user.IsActive
                    }));
                await db.SaveChangesAsync();
                await transaction.CommitAsync();
            }

            return true;
        }

        public async Task<List<Role>> GetRolesAsync()
        {
            await using var db = await _contextFactory.CreateDbContextAsync();
            return await db.Roles.AsNoTracking().OrderBy(r => r.RoleId).ToListAsync();
        }

        public async Task<List<User>> GetUsersAsync()
        {
            await using var db = await _contextFactory.CreateDbContextAsync();
            return await db.Users
                .AsNoTracking()
                .Include(u => u.Role)
                .OrderByDescending(u => u.UserId)
                .ToListAsync();
        }

        public async Task<bool> UpdateUserAsync(UpdateUserRequest request)
        {
            await _guard.DemandAsync(Permissions.UserEdit, "User", request.UserId > 0 ? request.UserId.ToString() : null);

            if (request.UserId <= 0)
            {
                throw new ArgumentException(AppText.Get("Msg_Auth_InvalidUserId"));
            }

            if (string.IsNullOrWhiteSpace(request.FullName))
            {
                throw new ArgumentException(AppText.Get("Msg_Auth_FullNameRequired"));
            }

            if (request.RoleId <= 0)
            {
                throw new ArgumentException(AppText.Get("Msg_Auth_RoleRequired"));
            }

            var normalizedNewPassword = string.IsNullOrEmpty(request.NewPassword)
                ? null
                : CredentialNormalizer.NormalizePassword(request.NewPassword);
            if (!string.IsNullOrEmpty(request.NewPassword) && (normalizedNewPassword is null || normalizedNewPassword.Length < 6))
            {
                throw new ArgumentException(AppText.Get("Msg_Auth_NewPasswordTooShort"));
            }

            var entityId = request.UserId.ToString();
            var isSelf = CurrentUser is not null && CurrentUser.UserId == request.UserId;

            await using var db = await _contextFactory.CreateDbContextAsync();

            // Tiền kiểm tra (chưa giữ khoá nhật ký): tải mục tiêu và vai trò mới, không theo dõi thay đổi
            var existing = await db.Users.AsNoTracking().Include(u => u.Role).FirstOrDefaultAsync(u => u.UserId == request.UserId);
            if (existing is null)
            {
                throw new KeyNotFoundException(AppText.Get("Msg_Auth_UserToUpdateNotFound"));
            }

            var newRole = await db.Roles.AsNoTracking().FirstOrDefaultAsync(r => r.RoleId == request.RoleId);
            if (newRole is null)
            {
                throw new ArgumentException(AppText.Get("Msg_Auth_RoleNotFound"));
            }

            var roleChanged = existing.RoleId != request.RoleId;

            // Mọi thay đổi trên tài khoản Admin (hoặc biến tài khoản thành Admin) chỉ do Admin thực hiện
            if (SystemRoles.IsSystemAdmin(existing.Role?.RoleName) || SystemRoles.IsSystemAdmin(newRole.RoleName))
            {
                await DemandSystemAdminAsync(entityId);
            }

            if (isSelf)
            {
                if (!request.IsActive)
                {
                    await FailAdminProtectionAsync(
                        AuditActions.UserUpdate, entityId, AdminProtectionReason.SelfDeactivate,
                        AppText.Get("Msg_Auth_CannotLockSelf"));
                }

                if (roleChanged)
                {
                    await FailAdminProtectionAsync(
                        AuditActions.UserUpdate, entityId, AdminProtectionReason.SelfRoleChange,
                        AppText.Get("Msg_Auth_CannotChangeOwnRole"));
                }
            }

            var newFullName = request.FullName.Trim();
            var passwordChanged = !string.IsNullOrEmpty(normalizedNewPassword);
            var newPasswordHash = passwordChanged ? BCrypt.Net.BCrypt.HashPassword(normalizedNewPassword!) : null;
            var lastAdminViolation = false;
            var notFound = false;
            var adminRequired = false;

            await using (var transaction = await _audit.BeginAuditedTransactionAsync(db))
            {
                var user = await db.Users.Include(u => u.Role).FirstOrDefaultAsync(u => u.UserId == request.UserId);
                if (user is null)
                {
                    notFound = true;
                }
                else if (!_currentUser.IsSystemAdmin
                         && (SystemRoles.IsSystemAdmin(user.Role?.RoleName) || SystemRoles.IsSystemAdmin(newRole.RoleName)))
                {
                    // Kiểm tra lại trên thực thể đang theo dõi (vai trò có thể đổi sau tiền kiểm tra)
                    adminRequired = true;
                }
                else
                {
                    var wasActiveAdmin = user.IsActive && SystemRoles.IsSystemAdmin(user.Role?.RoleName);
                    var staysActiveAdmin = request.IsActive && SystemRoles.IsSystemAdmin(newRole.RoleName);

                    if (wasActiveAdmin && !staysActiveAdmin && !await HasOtherActiveAdminAsync(db, user.UserId))
                    {
                        lastAdminViolation = true;
                    }
                    else
                    {
                        var before = new { FullName = user.FullName, RoleId = user.RoleId, RoleName = user.Role?.RoleName, IsActive = user.IsActive };

                        user.FullName = newFullName;
                        user.RoleId = request.RoleId;
                        user.IsActive = request.IsActive;

                        // Đổi mật khẩu nếu admin có nhập mật khẩu mới
                        if (newPasswordHash is not null)
                        {
                            user.PasswordHash = newPasswordHash;
                            // Mật khẩu do người khác đặt: buộc tự đổi ở lần đăng nhập web kế tiếp (SEC-14)
                            user.PasswordChangedAt = null;
                        }

                        // Đổi vai trò, khoá hay đặt lại mật khẩu: mọi phiên web đang mở của người này bị huỷ (SEC-23)
                        if (roleChanged || !request.IsActive || passwordChanged)
                        {
                            user.SecurityStamp = Guid.NewGuid().ToString("N");
                        }

                        await db.SaveChangesAsync();

                        await _audit.AppendAsync(db, new AuditEntry(
                            AuditActions.UserUpdate,
                            AuditOutcome.Success,
                            "User",
                            entityId,
                            new
                            {
                                Before = before,
                                After = new { FullName = newFullName, RoleId = newRole.RoleId, RoleName = newRole.RoleName, IsActive = request.IsActive },
                                PasswordChanged = passwordChanged
                            }));
                        await db.SaveChangesAsync();
                        await transaction.CommitAsync();
                    }
                }
            }

            if (notFound)
            {
                throw new KeyNotFoundException(AppText.Get("Msg_Auth_UserToUpdateNotFound"));
            }

            if (adminRequired)
            {
                await DemandSystemAdminAsync(entityId);
            }

            if (lastAdminViolation)
            {
                await FailAdminProtectionAsync(
                    AuditActions.UserUpdate, entityId, AdminProtectionReason.LastActiveAdmin,
                    AppText.Get("Msg_Auth_LastAdminDemote"));
            }

            // Nạp lại người dùng hiện tại cùng vai trò và quyền để không mất quyền sau khi tự sửa tài khoản
            if (isSelf)
            {
                await ReloadCurrentUserAsync();
            }

            return true;
        }

        public async Task<bool> UpdateOwnProfileAsync(UpdateOwnProfileRequest request, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);

            var current = CurrentUser ?? throw new UnauthorizedAccessException(AppText.Get("Msg_Profile_NotAuthenticated"));
            var fullName = request.FullName?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(fullName))
            {
                throw new ArgumentException(AppText.Get("Msg_Profile_RequiredFullName"), nameof(request.FullName));
            }

            if (fullName.Length > 100)
            {
                throw new ArgumentException(AppText.Get("Msg_Profile_FullNameTooLong"), nameof(request.FullName));
            }

            var phoneNumber = string.IsNullOrWhiteSpace(request.PhoneNumber) ? null : request.PhoneNumber.Trim();
            if (phoneNumber is not null &&
                (phoneNumber.Length > 20 || !Regex.IsMatch(phoneNumber, @"^\+?[0-9 ()-]{7,20}$")))
            {
                throw new ArgumentException(AppText.Get("Msg_Profile_InvalidPhone"), nameof(request.PhoneNumber));
            }

            var email = string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim();
            if (email is not null && (email.Length > 100 || !IsValidEmail(email)))
            {
                throw new ArgumentException(AppText.Get("Msg_Profile_InvalidEmail"), nameof(request.Email));
            }

            var hasPasswordChange = !string.IsNullOrEmpty(request.CurrentPassword) ||
                                    !string.IsNullOrEmpty(request.NewPassword);
            string? newPasswordHash = null;
            if (hasPasswordChange)
            {
                if (string.IsNullOrEmpty(request.CurrentPassword))
                {
                    throw new ArgumentException(AppText.Get("Msg_Profile_CurrentPasswordRequired"), nameof(request.CurrentPassword));
                }

                if (string.IsNullOrEmpty(request.NewPassword))
                {
                    throw new ArgumentException(AppText.Get("Msg_Profile_NewPasswordRequired"), nameof(request.NewPassword));
                }

                var normalizedNewPassword = CredentialNormalizer.NormalizePassword(request.NewPassword);
                if (normalizedNewPassword.Length < 6)
                {
                    throw new ArgumentException(AppText.Get("Msg_Profile_PasswordTooShort"), nameof(request.NewPassword));
                }

                if (!CredentialNormalizer.VerifyPassword(request.CurrentPassword, current.PasswordHash, out _))
                {
                    await _audit.LogAsync(new AuditEntry(
                        AuditActions.UserUpdate,
                        AuditOutcome.Failed,
                        "User",
                        current.UserId.ToString(),
                        new { Reason = "InvalidCurrentPassword", PasswordChanged = true },
                        AuditActor.FromUser(current)),
                        cancellationToken);
                    throw new UnauthorizedAccessException(AppText.Get("Msg_Profile_InvalidCurrentPassword"));
                }

                if (CredentialNormalizer.VerifyPassword(normalizedNewPassword, current.PasswordHash, out _))
                {
                    throw new ArgumentException(AppText.Get("Msg_Profile_NewPasswordSame"), nameof(request.NewPassword));
                }

                newPasswordHash = BCrypt.Net.BCrypt.HashPassword(normalizedNewPassword);
            }

            await using var db = await _contextFactory.CreateDbContextAsync(cancellationToken);
            await using (var transaction = await _audit.BeginAuditedTransactionAsync(
                db,
                System.Data.IsolationLevel.ReadCommitted,
                cancellationToken))
            {
                var user = await db.Users
                    .Include(x => x.Role)
                    .FirstOrDefaultAsync(x => x.UserId == current.UserId, cancellationToken);
                if (user is null)
                {
                    throw new KeyNotFoundException(AppText.Get("Msg_Auth_UserToUpdateNotFound"));
                }

                var before = new
                {
                    user.FullName,
                    user.PhoneNumber,
                    user.Email
                };

                user.FullName = fullName;
                user.PhoneNumber = phoneNumber;
                user.Email = email;
                if (newPasswordHash is not null)
                {
                    user.PasswordHash = newPasswordHash;
                    user.PasswordChangedAt = DateTime.UtcNow;
                    user.SecurityStamp = Guid.NewGuid().ToString("N");
                }

                await db.SaveChangesAsync(cancellationToken);
                await _audit.AppendAsync(db, new AuditEntry(
                    AuditActions.UserUpdate,
                    AuditOutcome.Success,
                    "User",
                    user.UserId.ToString(),
                    new
                    {
                        Before = before,
                        After = new { user.FullName, user.PhoneNumber, user.Email },
                        PasswordChanged = hasPasswordChange
                    },
                    AuditActor.FromUser(user)),
                    cancellationToken);
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }

            await ReloadCurrentUserAsync(cancellationToken);
            return true;
        }

        public async Task<bool> DeleteUserAsync(int userId)
        {
            await _guard.DemandAsync(Permissions.UserDelete, "User", userId > 0 ? userId.ToString() : null);

            if (userId <= 0)
            {
                throw new ArgumentException(AppText.Get("Msg_Auth_InvalidUserId"));
            }

            var entityId = userId.ToString();

            if (CurrentUser != null && CurrentUser.UserId == userId)
            {
                await FailAdminProtectionAsync(
                    AuditActions.UserDelete, entityId, AdminProtectionReason.SelfDelete,
                    AppText.Get("Msg_Auth_CannotDeleteSelf"));
            }

            await using var db = await _contextFactory.CreateDbContextAsync();

            var existing = await db.Users.AsNoTracking().Include(u => u.Role).FirstOrDefaultAsync(u => u.UserId == userId);
            if (existing is null)
            {
                throw new KeyNotFoundException(AppText.Get("Msg_Auth_UserToDeleteNotFound"));
            }

            // Xóa tài khoản mang vai trò Admin chỉ do Admin thực hiện
            if (SystemRoles.IsSystemAdmin(existing.Role?.RoleName))
            {
                await DemandSystemAdminAsync(entityId);
            }

            var lastAdminViolation = false;
            var notFound = false;
            var hasHistory = false;
            var adminRequired = false;

            try
            {
                await using (var transaction = await _audit.BeginAuditedTransactionAsync(db))
                {
                    var user = await db.Users.Include(u => u.Role).FirstOrDefaultAsync(u => u.UserId == userId);
                    if (user is null)
                    {
                        notFound = true;
                    }
                    else if (!_currentUser.IsSystemAdmin && SystemRoles.IsSystemAdmin(user.Role?.RoleName))
                    {
                        adminRequired = true;
                    }
                    else if (user.IsActive && SystemRoles.IsSystemAdmin(user.Role?.RoleName)
                             && !await HasOtherActiveAdminAsync(db, user.UserId))
                    {
                        lastAdminViolation = true;
                    }
                    else
                    {
                        var deleted = new { Username = user.Username, FullName = user.FullName, RoleName = user.Role?.RoleName };

                        db.Users.Remove(user);
                        await db.SaveChangesAsync();

                        await _audit.AppendAsync(db, new AuditEntry(AuditActions.UserDelete, AuditOutcome.Success, "User", entityId, deleted));
                        await db.SaveChangesAsync();
                        await transaction.CommitAsync();
                    }
                }
            }
            // 547: vi phạm khoá ngoại (tài khoản đã có lịch sử nghiệp vụ)
            catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 547 })
            {
                hasHistory = true;
            }

            if (notFound)
            {
                throw new KeyNotFoundException(AppText.Get("Msg_Auth_UserToDeleteNotFound"));
            }

            if (adminRequired)
            {
                await DemandSystemAdminAsync(entityId);
            }

            if (lastAdminViolation)
            {
                await FailAdminProtectionAsync(
                    AuditActions.UserDelete, entityId, AdminProtectionReason.LastActiveAdmin,
                    AppText.Get("Msg_Auth_LastAdminDelete"));
            }

            if (hasHistory)
            {
                await _audit.LogAsync(new AuditEntry(
                    AuditActions.UserDelete, AuditOutcome.Failed, "User", entityId,
                    new { Reason = "HasHistory", Username = existing.Username }));
                throw new UserHasHistoryException(
                    userId,
                    AppText.Get("Msg_Auth_HasHistory"));
            }

            return true;
        }

        public async Task LogoutAsync(CancellationToken cancellationToken = default)
        {
            var user = _currentUser.User;
            if (user is not null)
            {
                await _audit.LogAsync(new AuditEntry(
                    AuditActions.AuthLogout,
                    AuditOutcome.Success,
                    "User",
                    user.UserId.ToString(),
                    null,
                    AuditActor.FromUser(user)), cancellationToken);
            }

            _currentUser.SetUser(null);
        }

        public async Task ReloadCurrentUserAsync(CancellationToken cancellationToken = default)
        {
            var current = _currentUser.User;
            if (current is null)
            {
                return;
            }

            await using var db = await _contextFactory.CreateDbContextAsync(cancellationToken);
            var reloaded = await db.Users
                .AsNoTracking()
                .Include(u => u.Role)
                    .ThenInclude(r => r.RolePermissions)
                        .ThenInclude(rp => rp.Permission)
                .FirstOrDefaultAsync(u => u.UserId == current.UserId, cancellationToken);

            if (reloaded is not null)
            {
                _currentUser.SetUser(reloaded);
            }
        }

        public async Task<bool> CanConnectToDatabaseAsync(CancellationToken cancellationToken = default)
        {
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                cts.CancelAfter(TimeSpan.FromSeconds(4));

                await using var db = await _contextFactory.CreateDbContextAsync(cts.Token);
                return await db.Database.CanConnectAsync(cts.Token);
            }
            catch
            {
                return false;
            }
        }

        public async Task<bool> EnsureDatabaseInitializedAsync()
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                await using var db = await _contextFactory.CreateDbContextAsync(cts.Token);
                await DbInitializer.InitializeAsync(db, cts.Token);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private Task LogLoginFailedAsync(User? user, string attemptedUsername, string reason)
        {
            var actor = new AuditActor(user?.UserId, attemptedUsername, user?.Role?.RoleName ?? string.Empty);
            if (attemptedUsername.Length > AuditRecordFactory.MaxUsernameLength)
            {
                attemptedUsername = attemptedUsername[..AuditRecordFactory.MaxUsernameLength];
            }
            return _audit.LogAsync(new AuditEntry(
                AuditActions.AuthLoginFailed,
                AuditOutcome.Failed,
                null,
                null,
                new { AttemptedUsername = attemptedUsername, Reason = reason },
                actor));
        }

        /// <summary>Gán, gỡ hoặc xóa vai trò Admin chỉ do Admin hệ thống thực hiện (ACCESS_DENIED nếu không phải).</summary>
        private async Task DemandSystemAdminAsync(string? entityId)
        {
            if (_currentUser.IsSystemAdmin)
            {
                return;
            }

            await _guard.DenyAsync(new[] { SystemRoles.AdminRoleRequirement }, "AdminRoleRequired", "User", entityId);
        }

        private async Task FailAdminProtectionAsync(string action, string entityId, AdminProtectionReason reason, string message)
        {
            await _audit.LogAsync(new AuditEntry(action, AuditOutcome.Failed, "User", entityId, new { Reason = reason.ToString() }));
            throw new AdminProtectionException(reason, message);
        }

        private static bool IsValidEmail(string email)
        {
            try
            {
                var address = new MailAddress(email);
                return string.Equals(address.Address, email, StringComparison.OrdinalIgnoreCase);
            }
            catch (FormatException)
            {
                return false;
            }
        }

        private static Task<bool> HasOtherActiveAdminAsync(SmartPsDbContext db, int excludedUserId)
        {
            return db.Users.AnyAsync(u => u.UserId != excludedUserId && u.IsActive
                && EF.Functions.Collate(u.Role.RoleName, SmartPsDbContext.CaseInsensitiveCollation) == SystemRoles.Admin);
        }
    }
}
