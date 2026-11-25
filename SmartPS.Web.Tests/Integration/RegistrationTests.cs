using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SmartPS.Constants;
using SmartPS.Models.Parking;
using SmartPS.Models.Portal;
using SmartPS.Web.Application.Features.Registrations;
using SmartPS.Web.Tests.Support;

namespace SmartPS.Web.Tests.Integration;

/// <summary>Đơn đăng ký/gia hạn vé tháng online (PLAN giai đoạn 4): gửi đơn → duyệt → thu tiền tại quầy → vé có hiệu lực.</summary>
[Trait("Category", "Integration")]
public sealed class RegistrationTests(WebAppFactory factory) : IClassFixture<WebAppFactory>
{
    private static string NewIdentity() => "0" + Random.Shared.NextInt64(10_000_000_000, 99_999_999_999);

    private static string NewPlate() => $"51K-{Random.Shared.Next(100, 999)}.{Random.Shared.Next(10, 99)}";

    private async Task<int> VehicleTypeIdAsync()
    {
        await using var db = factory.CreateDbContext();
        return await db.PricingRules.Where(r => r.Monthly1Price > 0).OrderBy(r => r.VehicleTypeId).Select(r => r.VehicleTypeId).FirstAsync();
    }

    /// <summary>Khách có hồ sơ ở quầy (kèm một vé) đã đăng ký và liên kết tài khoản web.</summary>
    private async Task<(SmartPsClient Client, SampleCustomer Sample, string Email)> LinkedCustomerAsync()
    {
        var phone = CustomerSession.UniquePhone();
        var identity = NewIdentity();
        var sample = await CustomerSession.CreateCounterCustomerAsync(factory, phone, identity);
        var email = CustomerSession.UniqueEmail();
        var client = await CustomerSession.RegisterAndSignInAsync(factory, email, phone);
        (await client.PostAsync("/api/v1/auth/customer/link-profile", new { ProofType = "IdentityCard", Value = identity })).Dispose();
        return (client, sample, email);
    }

    private static async Task<JsonElement> SubmitAsync(SmartPsClient client, object body, HttpStatusCode expected = HttpStatusCode.Created)
    {
        using var response = await client.PostAsync("/api/v1/portal/registrations", body);
        response.StatusCode.ShouldBe(expected, await response.Content.ReadAsStringAsync());
        return await response.JsonAsync();
    }

    private static async Task<JsonElement> DetailAsync(SmartPsClient staff, string code)
        => await (await staff.GetAsync($"/api/v1/admin/registrations/{code}")).JsonAsync();

    private static async Task<HttpResponseMessage> ReviewAsync(SmartPsClient staff, string code, string decision, string? reason = null, string? note = null)
    {
        var detail = await DetailAsync(staff, code);
        return await staff.PostAsync($"/api/v1/admin/registrations/{code}/review", new
        {
            Decision = decision, ReasonCode = reason, Note = note, RowVersion = detail.GetProperty("rowVersion").GetString(),
        });
    }

    private static async Task<HttpResponseMessage> ConfirmPaymentAsync(SmartPsClient staff, string code)
    {
        var detail = await DetailAsync(staff, code);
        return await staff.PostAsync($"/api/v1/admin/registrations/{code}/confirm-payment",
            new { RowVersion = detail.GetProperty("rowVersion").GetString() });
    }

    [Fact]
    public async Task New_ticket_is_reviewed_paid_at_the_counter_and_becomes_active()
    {
        var (customer, _, email) = await LinkedCustomerAsync();
        var plate = NewPlate();
        var submitted = await SubmitAsync(customer, new
        {
            Type = "NewTicket", DurationMonths = 3, PaymentPreference = "AtCounter", LicensePlate = plate, VehicleTypeId = await VehicleTypeIdAsync(),
        });
        var code = submitted.GetProperty("requestCode").GetString()!;
        code.ShouldStartWith("DK-");
        submitted.GetProperty("status").GetString().ShouldBe("Submitted");

        using var staff = await AdminSession.SignInAsync(factory, "Manager");
        var detail = await DetailAsync(staff, code);
        detail.GetProperty("checks").EnumerateArray().ShouldNotContain(c => c.GetProperty("level").GetString() == "Blocking");

        using (var approve = await ReviewAsync(staff, code, "Approve"))
        {
            approve.StatusCode.ShouldBe(HttpStatusCode.OK);
            (await approve.JsonAsync()).GetProperty("status").GetString().ShouldBe("AwaitingPayment");
        }

        factory.Emails.To(email)[^1].TemplateKey.ShouldBe("customer.registration.update");

        string ticketCode;
        using (var pay = await ConfirmPaymentAsync(staff, code))
        {
            pay.StatusCode.ShouldBe(HttpStatusCode.OK, await pay.Content.ReadAsStringAsync());
            var result = await pay.JsonAsync();
            result.GetProperty("status").GetString().ShouldBe("Completed");
            ticketCode = result.GetProperty("ticketCode").GetString()!;
        }

        ticketCode.ShouldStartWith("VT-");
        var mine = await (await customer.GetAsync("/api/v1/portal/monthly-tickets")).JsonAsync();
        mine.EnumerateArray().Select(t => t.GetProperty("ticketCode").GetString()).ShouldContain(ticketCode);

        var view = await (await customer.GetAsync($"/api/v1/portal/registrations/{code}")).JsonAsync();
        view.GetProperty("status").GetString().ShouldBe("Completed");
        view.GetProperty("resultTicketCode").GetString().ShouldBe(ticketCode);

        await using var db = factory.CreateDbContext();
        var ticket = await db.MonthlyTickets.SingleAsync(t => t.TicketCode == ticketCode);
        ticket.Source.ShouldBe(TicketSource.Online);
        ticket.Status.ShouldBe(MonthlyTicketStatus.Active);
        (await db.TicketPayments.SingleAsync(p => p.Request!.RequestCode == code)).Method.ShouldBe(PaymentMethod.Cash);
        var history = await db.MonthlyTicketHistories.SingleAsync(h => h.TicketId == ticket.TicketId);
        history.PerformedByCustomerAccountId.ShouldNotBeNull();
        var actions = await db.AuditLogs.Where(a => a.EntityType == "RegistrationRequest" && a.Details.Contains(code)).Select(a => a.Action).ToListAsync();
        actions.ShouldBe([AuditActions.RegistrationSubmitted, AuditActions.RegistrationApproved, AuditActions.RegistrationPaid,
            AuditActions.RegistrationCompleted], ignoreOrder: true);
    }

    [Fact]
    public async Task Renewal_is_auto_approved_and_extends_the_existing_ticket_after_payment()
    {
        var (customer, sample, _) = await LinkedCustomerAsync();
        var submitted = await SubmitAsync(customer, new { Type = "Renew", DurationMonths = 1, PaymentPreference = "AtCounter", sample.TicketCode });
        submitted.GetProperty("status").GetString().ShouldBe("AwaitingPayment");
        var code = submitted.GetProperty("requestCode").GetString()!;

        DateTime oldEnd;
        await using (var db = factory.CreateDbContext())
        {
            oldEnd = await db.MonthlyTickets.Where(t => t.TicketId == sample.TicketId).Select(t => t.EndDate).SingleAsync();
        }

        using var staff = await AdminSession.SignInAsync(factory, "Manager");
        using (var pay = await ConfirmPaymentAsync(staff, code))
        {
            (await pay.JsonAsync()).GetProperty("ticketCode").GetString().ShouldBe(sample.TicketCode);
        }

        await using var after = factory.CreateDbContext();
        (await after.MonthlyTickets.Where(t => t.TicketId == sample.TicketId).Select(t => t.EndDate).SingleAsync())
            .ShouldBe(oldEnd.AddMonths(1), TimeSpan.FromSeconds(1));
        var notifications = await (await customer.GetAsync("/api/v1/portal/notifications")).JsonAsync();
        notifications.GetProperty("page").GetProperty("items").EnumerateArray().Select(n => n.GetProperty("type").GetString())
            .ShouldContain("RegistrationCompleted");
    }

    [Fact]
    public async Task A_new_customer_application_creates_and_links_the_profile_with_an_encrypted_identity()
    {
        var email = CustomerSession.UniqueEmail();
        using var client = await CustomerSession.RegisterAndSignInAsync(factory, email, CustomerSession.UniquePhone());
        var identity = NewIdentity();
        var plate = NewPlate();

        using (var asLinkedOnly = await client.PostAsync("/api/v1/portal/registrations", new
               { Type = "NewTicket", DurationMonths = 1, PaymentPreference = "AtCounter", LicensePlate = plate, VehicleTypeId = await VehicleTypeIdAsync() }))
        {
            (await asLinkedOnly.ProblemCodeAsync()).ShouldBe("Registration.NotLinked");
        }

        var code = (await SubmitAsync(client, new
        {
            Type = "NewCustomer", DurationMonths = 1, PaymentPreference = "AtCounter", LicensePlate = plate,
            VehicleTypeId = await VehicleTypeIdAsync(), FullName = "Trần Thị Mới", IdentityCard = identity,
        })).GetProperty("requestCode").GetString()!;

        using var staff = await AdminSession.SignInAsync(factory, "Manager");
        var detail = await DetailAsync(staff, code);
        detail.GetProperty("identityCardMasked").GetString().ShouldBe("********" + identity[^4..]);
        detail.ToString().ShouldNotContain(identity);
        (await ReviewAsync(staff, code, "Approve")).Dispose();
        (await ConfirmPaymentAsync(staff, code)).StatusCode.ShouldBe(HttpStatusCode.OK);

        var me = await (await client.GetAsync("/api/v1/portal/me")).JsonAsync();
        me.GetProperty("isLinked").GetBoolean().ShouldBeTrue();
        me.GetProperty("customerName").GetString().ShouldBe("Trần Thị Mới");

        await using var db = factory.CreateDbContext();
        var request = await db.RegistrationRequests.SingleAsync(r => r.RequestCode == code);
        var customer = await db.Customers.SingleAsync(c => c.CustomerId == request.CustomerId);
        customer.IdentityCardLast4.ShouldBe(identity[^4..]);
        customer.IdentityCardEncrypted.ShouldNotBeNull();
    }

    [Fact]
    public async Task Stale_reviews_get_409_and_blacklisted_plates_cannot_be_approved()
    {
        var (customer, _, _) = await LinkedCustomerAsync();
        var plate = NewPlate();
        var code = (await SubmitAsync(customer, new
        {
            Type = "NewTicket", DurationMonths = 1, PaymentPreference = "AtCounter", LicensePlate = plate, VehicleTypeId = await VehicleTypeIdAsync(),
        })).GetProperty("requestCode").GetString()!;

        using var staff = await AdminSession.SignInAsync(factory, "Manager");
        var stale = (await DetailAsync(staff, code)).GetProperty("rowVersion").GetString();

        await using (var db = factory.CreateDbContext())
        {
            db.BlacklistedVehicles.Add(new BlacklistedVehicle { LicensePlate = plate.Replace(".", "", StringComparison.Ordinal), Reason = "Test" });
            await db.SaveChangesAsync();
        }

        using (var blocked = await ReviewAsync(staff, code, "Approve"))
        {
            (await blocked.ProblemCodeAsync()).ShouldBe("Registration.ChecksFailed");
        }

        using (var reject = await ReviewAsync(staff, code, "RequestInfo", note: "Vui lòng mang giấy đăng ký xe"))
        {
            reject.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using var conflict = await staff.PostAsync($"/api/v1/admin/registrations/{code}/review",
            new { Decision = "Reject", ReasonCode = "Blacklisted", RowVersion = stale });
        conflict.StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Customers_only_see_and_cancel_their_own_applications()
    {
        var (owner, _, _) = await LinkedCustomerAsync();
        var code = (await SubmitAsync(owner, new
        {
            Type = "NewTicket", DurationMonths = 1, PaymentPreference = "AtCounter", LicensePlate = NewPlate(), VehicleTypeId = await VehicleTypeIdAsync(),
        })).GetProperty("requestCode").GetString()!;

        var (stranger, _, _) = await LinkedCustomerAsync();
        (await stranger.GetAsync($"/api/v1/portal/registrations/{code}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await stranger.PostAsync($"/api/v1/portal/registrations/{code}/cancel")).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        (await owner.PostAsync($"/api/v1/portal/registrations/{code}/cancel")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        using var staff = await AdminSession.SignInAsync(factory, "Manager");
        (await ReviewAsync(staff, code, "Approve")).StatusCode.ShouldBe(HttpStatusCode.Conflict);
        owner.Dispose();
        stranger.Dispose();
    }

    [Fact]
    public async Task A_second_open_application_for_the_same_ticket_is_refused()
    {
        var (customer, sample, _) = await LinkedCustomerAsync();
        await SubmitAsync(customer, new { Type = "Renew", DurationMonths = 1, PaymentPreference = "AtCounter", sample.TicketCode });

        var again = await SubmitAsync(customer, new { Type = "Renew", DurationMonths = 3, PaymentPreference = "AtCounter", sample.TicketCode },
            HttpStatusCode.BadRequest);
        again.GetProperty("code").GetString().ShouldBe("Registration.DuplicateOpen");
    }

    [Fact]
    public async Task Online_payment_is_not_offered_while_the_flag_is_off()
    {
        var (customer, sample, _) = await LinkedCustomerAsync();
        var refused = await SubmitAsync(customer, new { Type = "Renew", DurationMonths = 1, PaymentPreference = "Online", sample.TicketCode },
            HttpStatusCode.BadRequest);
        refused.GetProperty("code").GetString().ShouldBe("Registration.PayAtCounterDisabled");
    }

    [Fact]
    public async Task Starting_an_online_payment_is_404_while_the_flag_is_off()
    {
        var (customer, sample, _) = await LinkedCustomerAsync();
        var code = (await SubmitAsync(customer, new { Type = "Renew", DurationMonths = 1, PaymentPreference = "AtCounter", sample.TicketCode }))
            .GetProperty("requestCode").GetString()!;

        (await customer.PostAsync($"/api/v1/portal/registrations/{code}/pay")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        customer.Dispose();
    }

    [Fact]
    public async Task Approved_applications_expire_after_the_payment_hold()
    {
        var (customer, sample, email) = await LinkedCustomerAsync();
        var code = (await SubmitAsync(customer, new { Type = "Renew", DurationMonths = 1, PaymentPreference = "AtCounter", sample.TicketCode }))
            .GetProperty("requestCode").GetString()!;

        using (var scope = factory.Services.CreateScope())
        {
            var later = new FixedTimeProvider(DateTimeOffset.UtcNow.AddHours(25));
            var maintenance = ActivatorUtilities.CreateInstance<RegistrationMaintenance>(scope.ServiceProvider, (TimeProvider)later);
            (await maintenance.ExpireOverdueAsync(CancellationToken.None)).ShouldBeGreaterThanOrEqualTo(1);
        }

        (await (await customer.GetAsync($"/api/v1/portal/registrations/{code}")).JsonAsync()).GetProperty("status").GetString().ShouldBe("Expired");
        factory.Emails.To(email)[^1].TemplateKey.ShouldBe("customer.registration.update");

        using var staff = await AdminSession.SignInAsync(factory, "Manager");
        (await ConfirmPaymentAsync(staff, code)).StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Paid_applications_have_a_private_pdf_receipt_and_count_as_online_revenue()
    {
        var (customer, sample, _) = await LinkedCustomerAsync();
        var code = (await SubmitAsync(customer, new { Type = "Renew", DurationMonths = 1, PaymentPreference = "AtCounter", sample.TicketCode }))
            .GetProperty("requestCode").GetString()!;

        using var staff = await AdminSession.SignInAsync(factory, "Manager");
        var before = await (await staff.PostAsync("/api/v1/admin/reports/monthly-tickets", new { Preset = "Today", CustomerGroup = "All" })).JsonAsync();
        (await customer.GetAsync($"/api/v1/portal/registrations/{code}/receipt")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await ConfirmPaymentAsync(staff, code)).Dispose();

        using (var receipt = await customer.GetAsync($"/api/v1/portal/registrations/{code}/receipt"))
        {
            receipt.StatusCode.ShouldBe(HttpStatusCode.OK);
            receipt.Content.Headers.ContentType!.MediaType.ShouldBe("application/pdf");
            var bytes = await receipt.Content.ReadAsByteArrayAsync();
            System.Text.Encoding.ASCII.GetString(bytes, 0, 4).ShouldBe("%PDF");
        }

        var (stranger, _, _) = await LinkedCustomerAsync();
        (await stranger.GetAsync($"/api/v1/portal/registrations/{code}/receipt")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await staff.GetAsync($"/api/v1/admin/registrations/{code}/receipt?lang=en")).StatusCode.ShouldBe(HttpStatusCode.OK);

        var after = await (await staff.PostAsync("/api/v1/admin/reports/monthly-tickets", new { Preset = "Today", CustomerGroup = "All" })).JsonAsync();
        (after.GetProperty("onlineCount").GetInt32() - before.GetProperty("onlineCount").GetInt32()).ShouldBe(1);
        after.GetProperty("onlineTotal").GetDecimal().ShouldBeGreaterThan(before.GetProperty("onlineTotal").GetDecimal());
        customer.Dispose();
        stranger.Dispose();
    }

    [Fact]
    public async Task Renewal_reminders_are_sent_once_per_milestone()
    {
        var (customer, sample, email) = await LinkedCustomerAsync();
        DateTime endDate;
        await using (var db = factory.CreateDbContext())
        {
            endDate = await db.MonthlyTickets.Where(t => t.TicketId == sample.TicketId).Select(t => t.EndDate).SingleAsync();
        }

        // Đúng ngày còn 3 ngày theo giờ Việt Nam
        var threeDaysBefore = new DateTimeOffset(endDate.AddDays(-3), TimeSpan.Zero);
        for (var run = 0; run < 2; run++)
        {
            using var scope = factory.Services.CreateScope();
            var maintenance = ActivatorUtilities.CreateInstance<RegistrationMaintenance>(scope.ServiceProvider, (TimeProvider)new FixedTimeProvider(threeDaysBefore));
            await maintenance.RemindExpiringTicketsAsync(CancellationToken.None);
        }

        factory.Emails.To(email).Count(m => m.TemplateKey == "customer.ticket.expiring").ShouldBe(1);
        var notifications = await (await customer.GetAsync("/api/v1/portal/notifications")).JsonAsync();
        var reminder = notifications.GetProperty("page").GetProperty("items").EnumerateArray()
            .Single(n => n.GetProperty("type").GetString() == "TicketExpiring");
        reminder.GetProperty("data").GetProperty("ticketCode").GetString().ShouldBe(sample.TicketCode);
        customer.Dispose();
    }

    [Fact]
    public async Task Identity_numbers_of_unsuccessful_applications_are_purged_after_30_days()
    {
        using var client = await CustomerSession.RegisterAndSignInAsync(factory, CustomerSession.UniqueEmail(), CustomerSession.UniquePhone());
        var code = (await SubmitAsync(client, new
        {
            Type = "NewCustomer", DurationMonths = 1, PaymentPreference = "AtCounter", LicensePlate = NewPlate(),
            VehicleTypeId = await VehicleTypeIdAsync(), FullName = "Khách Huỷ", IdentityCard = NewIdentity(),
        })).GetProperty("requestCode").GetString()!;
        (await client.PostAsync($"/api/v1/portal/registrations/{code}/cancel")).Dispose();

        using (var scope = factory.Services.CreateScope())
        {
            var later = new FixedTimeProvider(DateTimeOffset.UtcNow.AddDays(31));
            await ActivatorUtilities.CreateInstance<RegistrationMaintenance>(scope.ServiceProvider, (TimeProvider)later).CleanupAsync(CancellationToken.None);
        }

        await using var db = factory.CreateDbContext();
        var request = await db.RegistrationRequests.AsNoTracking().SingleAsync(r => r.RequestCode == code);
        request.IdentityCardEncrypted.ShouldBeNull();
        request.IdentityCardHash.ShouldBeNull();
    }

    [Fact]
    public async Task Vehicle_papers_can_be_attached_safely_and_only_seen_by_the_owner_and_staff()
    {
        var (customer, _, _) = await LinkedCustomerAsync();
        var code = (await SubmitAsync(customer, new
        {
            Type = "NewTicket", DurationMonths = 1, PaymentPreference = "AtCounter", LicensePlate = NewPlate(), VehicleTypeId = await VehicleTypeIdAsync(),
        })).GetProperty("requestCode").GetString()!;
        var jpeg = Unit.UploadSanitizerTests.Image(SkiaSharp.SKEncodedImageFormat.Jpeg);

        async Task<HttpResponseMessage> UploadAsync(byte[] content, string name, string contentType)
        {
            using var form = new MultipartFormDataContent();
            var file = new ByteArrayContent(content);
            file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType);
            form.Add(file, "file", name);
            return await customer.SendContentAsync(HttpMethod.Post, $"/api/v1/portal/registrations/{code}/attachments", form);
        }

        using (var fake = await UploadAsync(System.Text.Encoding.ASCII.GetBytes("<script>alert(1)</script>"), "cavet.jpg", "image/jpeg"))
        {
            (await fake.ProblemCodeAsync()).ShouldBe("Attachment.InvalidType");
        }

        int attachmentId;
        using (var ok = await UploadAsync(jpeg, "../../cavet.jpg", "image/jpeg"))
        {
            ok.StatusCode.ShouldBe(HttpStatusCode.Created, await ok.Content.ReadAsStringAsync());
            attachmentId = (await ok.JsonAsync()).GetProperty("attachmentId").GetInt32();
        }

        (await UploadAsync(jpeg, "2.jpg", "image/jpeg")).Dispose();
        (await UploadAsync(jpeg, "3.jpg", "image/jpeg")).Dispose();
        using (var fourth = await UploadAsync(jpeg, "4.jpg", "image/jpeg"))
        {
            (await fourth.ProblemCodeAsync()).ShouldBe("Attachment.TooMany");
        }

        var (stranger, _, _) = await LinkedCustomerAsync();
        (await stranger.GetAsync($"/api/v1/portal/registrations/{code}/attachments/{attachmentId}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        using var staff = await AdminSession.SignInAsync(factory, "Manager");
        (await (await staff.GetAsync($"/api/v1/admin/registrations/{code}/attachments")).JsonAsync()).GetArrayLength().ShouldBe(3);
        using (var download = await staff.GetAsync($"/api/v1/admin/registrations/{code}/attachments/{attachmentId}"))
        {
            download.StatusCode.ShouldBe(HttpStatusCode.OK);
            download.Content.Headers.ContentType!.MediaType.ShouldBe("image/jpeg");
            download.Content.Headers.ContentDisposition!.DispositionType.ShouldBe("attachment");
            download.Headers.GetValues("X-Content-Type-Options").ShouldContain("nosniff");
        }

        (await customer.SendJsonAsync(HttpMethod.Delete, $"/api/v1/portal/registrations/{code}/attachments/{attachmentId}"))
            .StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await (await customer.GetAsync($"/api/v1/portal/registrations/{code}/attachments")).JsonAsync()).GetArrayLength().ShouldBe(2);
        customer.Dispose();
        stranger.Dispose();
    }

    [Fact]
    public async Task Staff_without_registration_permissions_are_refused()
    {
        var operatorLike = await AdminSession.CreateStaffWithPermissionsAsync(factory, Permissions.WebAdminPortal, Permissions.ParkingView);
        using var staff = await AdminSession.SignInAsync(factory, operatorLike);

        (await staff.GetAsync("/api/v1/admin/registrations")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await staff.GetAsync("/api/v1/admin/registrations/pending-count")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Parallel_counter_payments_never_issue_the_same_ticket_code()
    {
        var codes = new List<string>();
        var typeId = await VehicleTypeIdAsync();
        using var staff = await AdminSession.SignInAsync(factory, "Manager");
        for (var i = 0; i < 3; i++)
        {
            var (customer, _, _) = await LinkedCustomerAsync();
            var code = (await SubmitAsync(customer, new
            {
                Type = "NewTicket", DurationMonths = 1, PaymentPreference = "AtCounter", LicensePlate = NewPlate(), VehicleTypeId = typeId,
            })).GetProperty("requestCode").GetString()!;
            (await ReviewAsync(staff, code, "Approve")).Dispose();
            codes.Add(code);
            customer.Dispose();
        }

        var responses = await Task.WhenAll(codes.Select(async code =>
        {
            using var response = await ConfirmPaymentAsync(staff, code);
            return (await response.JsonAsync()).GetProperty("ticketCode").GetString();
        }));

        responses.Distinct().Count().ShouldBe(3);
    }
}
