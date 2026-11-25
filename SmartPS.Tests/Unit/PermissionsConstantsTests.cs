namespace SmartPS.Tests.Unit;

/// <summary>R2 (5 new permissions), R9 (module grouping), R14 (action catalogue), AC-15 (23 permissions).</summary>
public class PermissionsConstantsTests
{
    [Fact]
    public void GetAll_returns_28_distinct_permissions_including_web_ones()
    {
        var all = Permissions.GetAll();

        Assert.Equal(28, all.Count);
        Assert.Equal(all.Count, all.Distinct(StringComparer.Ordinal).Count());
        foreach (var p in TestUsers.LegacyPermissions.Concat(TestUsers.NewPermissions))
        {
            Assert.Contains(p, all);
        }
    }

    [Fact]
    public void New_permission_constants_have_spec_values()
    {
        Assert.Equal("Payment.Refund", Permissions.PaymentRefund);
        Assert.Equal("Audit.View", Permissions.AuditView);
        Assert.Equal("Audit.Verify", Permissions.AuditVerify);
        Assert.Equal("Settings.Manage", Permissions.SettingsManage);
        Assert.Equal("Incident.Manage", Permissions.IncidentManage);
    }

    [Fact]
    public void ModuleOrder_is_the_R9_grouping()
    {
        Assert.Equal(
            new[] { "User", "Role", "Parking", "Pricing", "Report", "Shift", "Payment", "Audit", "Settings", "Incident", "Web", "Registration" },
            Permissions.ModuleOrder);
    }

    [Fact]
    public void Every_permission_belongs_to_a_known_module()
    {
        foreach (var p in Permissions.GetAll())
        {
            Assert.Contains(Permissions.GetModule(p), Permissions.ModuleOrder);
        }
    }

    [Theory]
    [InlineData("Audit.View", "Audit")]
    [InlineData("Parking.CheckIn", "Parking")]
    [InlineData("Shift.Adjust", "Shift")]
    [InlineData("Settings.Manage", "Settings")]
    public void GetModule_returns_prefix_before_first_dot(string permission, string module)
    {
        Assert.Equal(module, Permissions.GetModule(permission));
    }

    [Theory]
    [InlineData("NoDot")]
    [InlineData("")]
    public void GetModule_without_dot_throws(string permission)
    {
        Assert.Throws<ArgumentException>(() => Permissions.GetModule(permission));
    }

    [Fact]
    public void AuditActions_All_is_the_R14_catalogue_in_declaration_order()
    {
        Assert.Equal(new[]
        {
            "AUTH_LOGIN_SUCCESS", "AUTH_LOGIN_FAILED", "AUTH_LOGOUT", "ACCESS_DENIED",
            "USER_CREATE", "USER_UPDATE", "USER_DELETE",
            "ROLE_PERMISSIONS_UPDATE", "PARKING_CHECKIN", "PARKING_CHECKOUT",
            "PAYMENT_REFUND", "PAYMENT_CANCEL", "SHIFT_OPEN", "SHIFT_CLOSE", "SHIFT_REVIEW", "SHIFT_ADJUSTMENT", "AUDIT_VERIFY",
            // Gate flow (Task 1) appends exactly these two after AUDIT_VERIFY.
            "GATE_BLACKLIST_BLOCKED", "ZONE_UPDATE",
            "REPORT_EXPORT",
            // Incidents and system settings
            "INCIDENT_REPORT", "INCIDENT_RESOLVE", "SETTINGS_UPDATE",
            // Bảng giá (KAN-29b)
            "PRICING_UPDATED",
            // Customers / tickets / vehicles / blacklist (KAN-33b)
            "HOUSEHOLD_CREATE", "HOUSEHOLD_DELETE", "CUSTOMER_CREATE", "CUSTOMER_DELETE", "VEHICLE_CREATE", "VEHICLE_DELETE",
            "TICKET_ISSUE", "TICKET_RENEW", "TICKET_CHANGE_PLATE", "TICKET_LOCK_TOGGLE", "TICKET_CANCEL",
            "BLACKLIST_ADD", "BLACKLIST_TOGGLE", "BLACKLIST_DELETE",
            // Sơ đồ bãi: tạo khu, thêm / bảo trì / xoá ô
            "ZONE_CREATE", "SLOT_CREATE", "SLOT_STATUS_UPDATE", "SLOT_DELETE",
            // Cổng web – đăng nhập nhân viên
            "AUTH_LOCKED_OUT", "AUTH_PASSWORD_CHANGED", "AUTH_MFA_ENABLED", "AUTH_MFA_RESET", "AUTH_RECOVERY_CODES_REGENERATED", "USER_UNLOCKED",
            // Cổng khách hàng
            "CUSTOMER_REGISTERED", "CUSTOMER_PROFILE_LINKED", "CUSTOMER_PASSWORD_RESET",
            "CUSTOMER_EMAIL_CHANGED", "CUSTOMER_SESSIONS_REVOKED",
            "CUSTOMER_ACCOUNT_LOCKED", "CUSTOMER_ACCOUNT_UNLOCKED", "CUSTOMER_ACCOUNT_UNLINKED", "CUSTOMER_ACCOUNT_ERASED", "CUSTOMER_IDENTITY_VIEWED",
            // Đơn đăng ký online
            "REGISTRATION_SUBMITTED", "REGISTRATION_APPROVED", "REGISTRATION_REJECTED", "REGISTRATION_INFO_REQUESTED", "REGISTRATION_RESUBMITTED", "REGISTRATION_CANCELLED", "REGISTRATION_EXPIRED", "REGISTRATION_PAID", "REGISTRATION_COMPLETED"
        }, AuditActions.All);
    }

    [Fact]
    public void AuditActions_fit_the_Action_column()
    {
        Assert.All(AuditActions.All, a => Assert.InRange(a.Length, 1, AuditRecordFactory.MaxActionLength));
    }

    [Fact]
    public void AuditOutcome_values_are_stable()
    {
        Assert.Equal(0, (int)AuditOutcome.Success);
        Assert.Equal(1, (int)AuditOutcome.Denied);
        Assert.Equal(2, (int)AuditOutcome.Failed);
        Assert.Equal(3, Enum.GetValues<AuditOutcome>().Length);
    }
}
