using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SmartPS.Models.Auth;
using SmartPS.Models.Parking;
using SmartPS.Services.Security;

namespace SmartPS.Web.Tests.Support;

/// <summary>Đăng nhập nhân viên đầy đủ (mật khẩu + TOTP) và dữ liệu mẫu cho test khu quản trị.</summary>
public static class AdminSession
{
    public static async Task<SmartPsClient> SignInAsync(WebAppFactory factory, string roleName)
    {
        var staff = await StaffSeed.CreateAsync(factory, roleName, withMfa: true);
        return await SignInAsync(factory, staff);
    }

    public static async Task<SmartPsClient> SignInAsync(WebAppFactory factory, StaffSeed.SeededStaff staff)
    {
        var client = factory.CreateSmartPsClient();
        await client.GetSessionAsync();
        using (var login = await client.PostAsync("/api/v1/auth/staff/login", new { staff.Username, StaffSeed.Password }))
        {
            login.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using (var verify = await client.PostAsync("/api/v1/auth/staff/mfa/verify", new { Code = StaffSeed.CurrentCode(staff.MfaSecret!) }))
        {
            verify.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        return client;
    }

    /// <summary>Vai trò tuỳ biến chỉ có các permission chỉ định (luôn kèm Web.AdminPortal để vào được khu quản trị).</summary>
    public static async Task<StaffSeed.SeededStaff> CreateStaffWithPermissionsAsync(WebAppFactory factory, params string[] permissions)
    {
        await using var db = factory.CreateDbContext();
        var role = new Role { RoleName = $"Test_{Guid.NewGuid():N}"[..20], Description = "Test role" };
        db.Roles.Add(role);
        await db.SaveChangesAsync();

        var names = permissions.Append(SmartPS.Constants.Permissions.WebAdminPortal).Distinct().ToList();
        var ids = await db.Permissions.Where(p => names.Contains(p.PermissionName)).Select(p => p.PermissionId).ToListAsync();
        db.RolePermissions.AddRange(ids.Select(id => new RolePermission { RoleId = role.RoleId, PermissionId = id }));
        await db.SaveChangesAsync();

        return await StaffSeed.CreateAsync(factory, role.RoleName, withMfa: true);
    }
}

/// <summary>Khách hàng + xe + vé tháng + lượt gửi dùng cho test đọc dữ liệu.</summary>
public sealed record SampleCustomer(int CustomerId, string FullName, string Plate, int TicketId, string TicketCode, int SessionId);

public static class AdminTestData
{
    public static async Task<SampleCustomer> CreateCustomerWithTicketAsync(WebAppFactory factory, string identityCard = "001203004567")
    {
        await using var db = factory.CreateDbContext();
        var vehicleTypeId = await db.VehicleTypes.OrderBy(v => v.VehicleTypeId).Select(v => v.VehicleTypeId).FirstAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

        var customer = new Customer
        {
            FullName = $"Nguyễn Văn Test {suffix}",
            PhoneNumber = "09" + Random.Shared.Next(10_000_000, 99_999_999),
            Type = CustomerType.External,
        };
        customer.SetIdentityCard(factory.Services.GetRequiredService<IdentityCardProtector>().Protect(identityCard));
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        var plate = $"30A-{suffix}";
        var vehicle = new Vehicle { LicensePlate = plate, VehicleTypeId = vehicleTypeId, OwnerCustomerId = customer.CustomerId };
        db.Vehicles.Add(vehicle);
        await db.SaveChangesAsync();

        var ticket = new MonthlyTicket
        {
            TicketCode = $"VT-T-{suffix}",
            CustomerId = customer.CustomerId,
            VehicleId = vehicle.VehicleId,
            RegisteredLicensePlate = plate,
            VehicleTypeId = vehicleTypeId,
            DurationMonths = 1,
            StartDate = DateTime.UtcNow.AddDays(-25),
            EndDate = DateTime.UtcNow.AddDays(5),
            MonthlyPrice = 150_000m,
            Status = MonthlyTicketStatus.Active,
        };
        db.MonthlyTickets.Add(ticket);
        await db.SaveChangesAsync();

        db.MonthlyTicketHistories.Add(new MonthlyTicketHistory
        {
            TicketId = ticket.TicketId,
            Action = TicketHistoryAction.Issue,
            NewLicensePlate = plate,
            NewEndDate = ticket.EndDate,
            Amount = 150_000m,
            PaymentMethod = PaymentMethod.Cash,
        });

        var session = new ParkingSession
        {
            TicketCode = $"VL-T-{suffix}",
            LicensePlate = plate,
            VehicleTypeId = vehicleTypeId,
            CheckInTime = DateTime.UtcNow.AddHours(-3),
            CheckOutTime = DateTime.UtcNow.AddHours(-1),
            TotalFee = 0m,
            Status = SessionStatus.Completed,
            PaymentMethod = PaymentMethod.Free,
            CustomerId = customer.CustomerId,
            IsMonthlyPass = true,
            CustomerType = CustomerType.External,
        };
        db.ParkingSessions.Add(session);
        await db.SaveChangesAsync();

        return new SampleCustomer(customer.CustomerId, customer.FullName, plate, ticket.TicketId, ticket.TicketCode, session.SessionId);
    }
}
