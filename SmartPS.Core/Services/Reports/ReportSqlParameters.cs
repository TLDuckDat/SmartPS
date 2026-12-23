using System.Data;
using Microsoft.Data.SqlClient;
using SmartPS.Models.Parking;
using SmartPS.Models.Reports;
using SmartPS.Models.Shifts;

namespace SmartPS.Services.Reports;

internal static class ReportSqlParameters
{
    /// <summary>Fresh typed parameters for one query (a parameter instance can only belong to one command).</summary>
    public static SqlParameter[] Create(DateTime fromUtc, DateTime toUtc, ReportFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);

        return new[]
        {
            new SqlParameter("from", SqlDbType.DateTime2) { Value = DateTime.SpecifyKind(fromUtc, DateTimeKind.Utc) },
            new SqlParameter("to", SqlDbType.DateTime2) { Value = DateTime.SpecifyKind(toUtc, DateTimeKind.Utc) },
            Integer("vt", filter.VehicleTypeId),
            Integer("zone", filter.ZoneId),
            Integer("grp", (int)filter.CustomerGroup),
            Integer("res", ReportCustomerGroupRules.ResidentCustomerTypeValue),
            Integer("active", (int)SessionStatus.Active),
            Integer("completed", (int)SessionStatus.Completed),
            Integer("cancelled", (int)SessionStatus.Cancelled),
            Integer("free", (int)PaymentMethod.Free),
            Integer("monthlyFee", (int)FinancialTransactionType.MonthlyTicketFee),
            Integer("fee", (int)FinancialTransactionType.ParkingFee),
            Integer("refund", (int)FinancialTransactionType.Refund),
            Integer("adjust", (int)FinancialTransactionType.Adjustment),
            Integer("staff", filter.StaffUserId),
            Integer("shift", filter.ShiftId),
            Integer("method", filter.PaymentMethod.HasValue ? (int)filter.PaymentMethod.Value : null),
            new SqlParameter("sessionFiltered", SqlDbType.Bit) { Value = filter.VehicleTypeId.HasValue || filter.ZoneId.HasValue || filter.CustomerGroup != ReportCustomerGroup.All }
        };
    }

    private static SqlParameter Integer(string name, int? value)
        => new(name, SqlDbType.Int) { Value = value.HasValue ? value.Value : DBNull.Value };
}
