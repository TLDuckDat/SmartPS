using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartPS.Migrations
{
    /// <inheritdoc />
    public partial class AddMonthlyTicketShiftLedger : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "MonthlyTicketHistoryId",
                table: "FinancialTransactions",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_FinancialTransactions_MonthlyTicketHistoryId",
                table: "FinancialTransactions",
                column: "MonthlyTicketHistoryId",
                unique: true,
                filter: "[MonthlyTicketHistoryId] IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_FinancialTransactions_MonthlyTicketHistories_MonthlyTicketHistoryId",
                table: "FinancialTransactions",
                column: "MonthlyTicketHistoryId",
                principalTable: "MonthlyTicketHistories",
                principalColumn: "HistoryId",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_FinancialTransactions_MonthlyTicketHistories_MonthlyTicketHistoryId",
                table: "FinancialTransactions");

            migrationBuilder.DropIndex(
                name: "IX_FinancialTransactions_MonthlyTicketHistoryId",
                table: "FinancialTransactions");

            migrationBuilder.DropColumn(
                name: "MonthlyTicketHistoryId",
                table: "FinancialTransactions");
        }
    }
}
