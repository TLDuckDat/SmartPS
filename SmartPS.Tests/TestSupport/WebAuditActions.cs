namespace SmartPS.Tests.TestSupport;

/// <summary>
/// Audit actions produced only by the web portal (staff sign-in). They are covered by SmartPS.Web.Tests,
/// not by the desktop R14 catalogue.
/// </summary>
public static class WebAuditActions
{
    public static readonly IReadOnlyList<string> All = new[]
    {
        AuditActions.AuthLockedOut,
        AuditActions.AuthPasswordChanged,
        AuditActions.AuthMfaEnabled,
        AuditActions.AuthMfaReset,
        AuditActions.AuthRecoveryCodesRegenerated,
        AuditActions.UserUnlocked,
        AuditActions.CustomerRegistered,
        AuditActions.CustomerProfileLinked,
        AuditActions.CustomerPasswordReset,
        AuditActions.CustomerEmailChanged,
        AuditActions.CustomerSessionsRevoked,
        AuditActions.CustomerAccountLocked,
        AuditActions.CustomerAccountUnlocked,
        AuditActions.CustomerAccountUnlinked,
        AuditActions.CustomerAccountErased,
        AuditActions.CustomerIdentityViewed,
        AuditActions.RegistrationSubmitted,
        AuditActions.RegistrationApproved,
        AuditActions.RegistrationRejected,
        AuditActions.RegistrationInfoRequested,
        AuditActions.RegistrationResubmitted,
        AuditActions.RegistrationCancelled,
        AuditActions.RegistrationExpired,
        AuditActions.RegistrationPaid,
        AuditActions.RegistrationCompleted
    };
}
