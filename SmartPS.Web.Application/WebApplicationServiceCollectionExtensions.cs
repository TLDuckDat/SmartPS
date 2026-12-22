using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using SmartPS.Web.Application.Features.Admin.Audit;
using SmartPS.Web.Application.Features.Admin.Blacklist;
using SmartPS.Web.Application.Features.Admin.Customers;
using SmartPS.Web.Application.Features.Admin.Operations;
using SmartPS.Web.Application.Features.Admin.Reports;
using SmartPS.Web.Application.Features.Admin.Sessions;
using SmartPS.Web.Application.Features.Admin.Shifts;
using SmartPS.Web.Application.Features.Admin.Tickets;
using SmartPS.Web.Application.Features.Auth.Customer;
using SmartPS.Web.Application.Features.Auth.Staff;
using SmartPS.Web.Application.Features.Chatbot;
using SmartPS.Web.Application.Features.Portal;
using SmartPS.Web.Application.Features.Public;
using SmartPS.Web.Application.Features.Registrations;

namespace SmartPS.Web.Application;

/// <summary>Đăng ký use case và validator của cổng web. Handler là Scoped: mỗi request một instance.</summary>
public static class WebApplicationServiceCollectionExtensions
{
    public static IServiceCollection AddWebApplication(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddValidatorsFromAssemblyContaining<StaffLoginValidator>(ServiceLifetime.Singleton);

        services.AddScoped<StaffLoginHandler>();
        services.AddScoped<ChangeStaffPasswordHandler>();
        services.AddScoped<BeginStaffMfaSetupHandler>();
        services.AddScoped<EnableStaffMfaHandler>();
        services.AddScoped<VerifyStaffMfaHandler>();
        services.AddScoped<RescanStaffMfaHandler>();
        services.AddScoped<StaffLogoutHandler>();
        services.AddScoped<StaffSessionReader>();

        // Khu quản trị – đọc dữ liệu (giai đoạn 2)
        services.AddScoped<OperationsQueries>();
        services.AddScoped<CustomerQueries>();
        services.AddScoped<TicketQueries>();
        services.AddScoped<SessionQueries>();
        services.AddScoped<BlacklistQueries>();
        services.AddScoped<ShiftQueries>();
        services.AddScoped<ReportQueries>();
        services.AddScoped<AuditQueries>();

        // Cổng khách hàng + trang công khai (giai đoạn 3)
        services.AddScoped<OtpService>();
        services.AddScoped<RegisterCustomerHandler>();
        services.AddScoped<VerifyCustomerEmailHandler>();
        services.AddScoped<CustomerLoginHandler>();
        services.AddScoped<ForgotCustomerPasswordHandler>();
        services.AddScoped<ResetCustomerPasswordHandler>();
        services.AddScoped<VerifyResetCodeHandler>();
        services.AddScoped<ChangeCustomerPasswordHandler>();
        services.AddScoped<LinkCustomerProfileHandler>();
        services.AddScoped<RequestEmailChangeHandler>();
        services.AddScoped<ConfirmEmailChangeHandler>();
        services.AddScoped<RevokeCustomerSessionsHandler>();
        services.AddScoped<UpdateCustomerPreferencesHandler>();
        services.AddScoped<PortalNotifications>();
        services.AddScoped<SubmitRegistrationHandler>();
        services.AddScoped<PortalRegistrations>();
        services.AddScoped<AdminRegistrations>();
        services.AddScoped<RegistrationMaintenance>();
        services.AddScoped<RegistrationReceipts>();
        services.AddScoped<OnlineTicketPayments>();
        services.AddScoped<RegistrationAttachments>();
        services.AddScoped<Features.Admin.Commands.AdminCommands>();
        services.AddScoped<Features.Admin.Staff.StaffAdministration>();
        services.AddScoped<CustomerAccountAdministration>();
        services.AddScoped<Features.Admin.Commands.OperationsAdministration>();
        services.AddScoped<PortalQueries>();
        services.AddScoped<PublicQueries>();
        services.AddScoped<ChatbotService>();
        services.AddScoped<SmartPS.Web.Application.Features.Admin.Chatbot.ChatbotLogQueries>();

        return services;
    }
}
