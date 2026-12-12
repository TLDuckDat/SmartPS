using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartPS.Migrations
{
    /// <inheritdoc />
    public partial class AddReportingPerformanceIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ParkingSessions_CreatedByUserId",
                table: "ParkingSessions");

            migrationBuilder.CreateIndex(
                name: "IX_ParkingSessions_CreatedByUserId_CheckInTime",
                table: "ParkingSessions",
                columns: new[] { "CreatedByUserId", "CheckInTime" });

            migrationBuilder.CreateIndex(
                name: "IX_ParkingSessions_Status_CheckInTime",
                table: "ParkingSessions",
                columns: new[] { "Status", "CheckInTime" });

            migrationBuilder.CreateIndex(
                name: "IX_ParkingSessions_Status_CheckOutTime",
                table: "ParkingSessions",
                columns: new[] { "Status", "CheckOutTime" });

            migrationBuilder.CreateIndex(
                name: "IX_FinancialTransactions_CreatedAt_Type_PaymentMethod",
                table: "FinancialTransactions",
                columns: new[] { "CreatedAt", "Type", "PaymentMethod" });

            migrationBuilder.CreateIndex(
                name: "IX_FinancialTransactions_CreatedByUserId_CreatedAt",
                table: "FinancialTransactions",
                columns: new[] { "CreatedByUserId", "CreatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ParkingSessions_CreatedByUserId_CheckInTime",
                table: "ParkingSessions");

            migrationBuilder.DropIndex(
                name: "IX_ParkingSessions_Status_CheckInTime",
                table: "ParkingSessions");

            migrationBuilder.DropIndex(
                name: "IX_ParkingSessions_Status_CheckOutTime",
                table: "ParkingSessions");

            migrationBuilder.DropIndex(
                name: "IX_FinancialTransactions_CreatedAt_Type_PaymentMethod",
                table: "FinancialTransactions");

            migrationBuilder.DropIndex(
                name: "IX_FinancialTransactions_CreatedByUserId_CreatedAt",
                table: "FinancialTransactions");

            migrationBuilder.CreateIndex(
                name: "IX_ParkingSessions_CreatedByUserId",
                table: "ParkingSessions",
                column: "CreatedByUserId");
        }
    }
}
