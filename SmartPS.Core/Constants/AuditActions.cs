using System.Reflection;

namespace SmartPS.Constants;

public static class AuditActions
{
    public const string AuthLoginSuccess = "AUTH_LOGIN_SUCCESS";
    public const string AuthLoginFailed = "AUTH_LOGIN_FAILED";
    public const string AuthLogout = "AUTH_LOGOUT";
    public const string AccessDenied = "ACCESS_DENIED";
    public const string UserCreate = "USER_CREATE";
    public const string UserUpdate = "USER_UPDATE";
    public const string UserDelete = "USER_DELETE";
    public const string RolePermissionsUpdate = "ROLE_PERMISSIONS_UPDATE";
    public const string ParkingCheckIn = "PARKING_CHECKIN";
    public const string ParkingCheckOut = "PARKING_CHECKOUT";
    public const string PaymentRefund = "PAYMENT_REFUND";
    public const string PaymentCancel = "PAYMENT_CANCEL";
    public const string ShiftOpen = "SHIFT_OPEN";
    public const string ShiftClose = "SHIFT_CLOSE";
    public const string ShiftReview = "SHIFT_REVIEW";
    public const string ShiftAdjustment = "SHIFT_ADJUSTMENT";
    public const string AuditVerify = "AUDIT_VERIFY";
    public const string GateBlacklistBlocked = "GATE_BLACKLIST_BLOCKED";
    public const string ZoneUpdate = "ZONE_UPDATE";
    public const string ReportExport = "REPORT_EXPORT";
    public const string IncidentReport = "INCIDENT_REPORT";
    public const string IncidentResolve = "INCIDENT_RESOLVE";
    public const string SettingsUpdate = "SETTINGS_UPDATE";
    public const string PricingUpdated = "PRICING_UPDATED";
    public const string HouseholdCreate = "HOUSEHOLD_CREATE";
    public const string HouseholdUpdate = "HOUSEHOLD_UPDATE";
    public const string HouseholdDelete = "HOUSEHOLD_DELETE";
    public const string CustomerCreate = "CUSTOMER_CREATE";
    public const string CustomerUpdate = "CUSTOMER_UPDATE";
    public const string CustomerDelete = "CUSTOMER_DELETE";
    public const string VehicleCreate = "VEHICLE_CREATE";
    public const string VehicleDelete = "VEHICLE_DELETE";
    public const string TicketIssue = "TICKET_ISSUE";
    public const string TicketRenew = "TICKET_RENEW";
    public const string TicketChangePlate = "TICKET_CHANGE_PLATE";
    public const string TicketLockToggle = "TICKET_LOCK_TOGGLE";
    public const string TicketCancel = "TICKET_CANCEL";
    public const string BlacklistAdd = "BLACKLIST_ADD";
    public const string BlacklistToggle = "BLACKLIST_TOGGLE";
    public const string BlacklistDelete = "BLACKLIST_DELETE";

    // Sơ đồ bãi: tạo khu, thêm / bảo trì / xoá ô đỗ
    public const string ZoneCreate = "ZONE_CREATE";
    public const string SlotCreate = "SLOT_CREATE";
    public const string SlotStatusUpdate = "SLOT_STATUS_UPDATE";
    public const string SlotDelete = "SLOT_DELETE";

    // Cổng web – đăng nhập nhân viên (docs/web/SECURITY.md SEC-70); đăng nhập thành công/thất bại dùng chung AUTH_LOGIN_*
    public const string AuthLockedOut = "AUTH_LOCKED_OUT";
    public const string AuthPasswordChanged = "AUTH_PASSWORD_CHANGED";
    public const string AuthMfaEnabled = "AUTH_MFA_ENABLED";
    public const string AuthMfaReset = "AUTH_MFA_RESET";
    public const string AuthRecoveryCodesRegenerated = "AUTH_RECOVERY_CODES_REGENERATED";
    public const string UserUnlocked = "USER_UNLOCKED";

    // Cổng khách hàng – tài khoản web của khách (đăng nhập thành công/thất bại dùng chung AUTH_LOGIN_*)
    public const string CustomerRegistered = "CUSTOMER_REGISTERED";
    public const string CustomerProfileLinked = "CUSTOMER_PROFILE_LINKED";
    public const string CustomerPasswordReset = "CUSTOMER_PASSWORD_RESET";
    public const string CustomerEmailChanged = "CUSTOMER_EMAIL_CHANGED";
    public const string CustomerSessionsRevoked = "CUSTOMER_SESSIONS_REVOKED";

    // Quản lý tài khoản khách và dữ liệu cá nhân (PLAN 5.7, ADR-012)
    public const string CustomerAccountLocked = "CUSTOMER_ACCOUNT_LOCKED";
    public const string CustomerAccountUnlocked = "CUSTOMER_ACCOUNT_UNLOCKED";
    public const string CustomerAccountUnlinked = "CUSTOMER_ACCOUNT_UNLINKED";
    public const string CustomerAccountErased = "CUSTOMER_ACCOUNT_ERASED";
    public const string CustomerIdentityViewed = "CUSTOMER_IDENTITY_VIEWED";

    // Đơn đăng ký/gia hạn vé tháng online (PLAN giai đoạn 4)
    public const string RegistrationSubmitted = "REGISTRATION_SUBMITTED";
    public const string RegistrationApproved = "REGISTRATION_APPROVED";
    public const string RegistrationRejected = "REGISTRATION_REJECTED";
    public const string RegistrationInfoRequested = "REGISTRATION_INFO_REQUESTED";
    public const string RegistrationResubmitted = "REGISTRATION_RESUBMITTED";
    public const string RegistrationCancelled = "REGISTRATION_CANCELLED";
    public const string RegistrationExpired = "REGISTRATION_EXPIRED";
    public const string RegistrationPaid = "REGISTRATION_PAID";
    public const string RegistrationCompleted = "REGISTRATION_COMPLETED";

    public static IReadOnlyList<string> All { get; } = typeof(AuditActions)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(fi => fi.IsLiteral && !fi.IsInitOnly && fi.FieldType == typeof(string))
        .OrderBy(fi => fi.MetadataToken)
        .Select(fi => (string)fi.GetRawConstantValue()!)
        .ToList();
}
