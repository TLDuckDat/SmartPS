using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartPS.Migrations
{
    /// <inheritdoc />
    public partial class ExitAndMonthlyPolicy : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ExternalPercent",
                table: "VehicleTypes",
                type: "int",
                nullable: false,
                defaultValue: 10);

            migrationBuilder.AddColumn<int>(
                name: "MonthlyPercent",
                table: "VehicleTypes",
                type: "int",
                nullable: false,
                defaultValue: 90);

            migrationBuilder.AddColumn<int>(
                name: "AppliedPercent",
                table: "TicketRegistrationRequests",
                type: "int",
                nullable: false,
                defaultValue: 100);

            migrationBuilder.AddColumn<bool>(
                name: "IsWaitlisted",
                table: "TicketRegistrationRequests",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "PriceGroup",
                table: "TicketRegistrationRequests",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "QuotaHouseholdId",
                table: "TicketRegistrationRequests",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ExternalMaxTickets",
                table: "ParkingSettings",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "ExternalPricePercent",
                table: "ParkingSettings",
                type: "int",
                nullable: false,
                defaultValue: 200);

            migrationBuilder.AddColumn<int>(
                name: "ExtraPricePercent",
                table: "ParkingSettings",
                type: "int",
                nullable: false,
                defaultValue: 150);

            migrationBuilder.AddColumn<string>(
                name: "TicketPortalUrl",
                table: "ParkingSettings",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ApprovalExpiresUtc",
                table: "ParkingSessions",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ApprovedBy",
                table: "ParkingSessions",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ExceptionReason",
                table: "ParkingSessions",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ExitTokenHash",
                table: "ParkingSessions",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "FailedScans",
                table: "ParkingSessions",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "IsClaimToken",
                table: "ParkingSessions",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "LockedAtUtc",
                table: "ParkingSessions",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RequestedBy",
                table: "ParkingSessions",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "RetryAfterUtc",
                table: "ParkingSessions",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SecurityHold",
                table: "ParkingSessions",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "TokenExpiresUtc",
                table: "ParkingSessions",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "AppliedPercent",
                table: "MonthlyTickets",
                type: "int",
                nullable: false,
                defaultValue: 100);

            migrationBuilder.AddColumn<string>(
                name: "PriceGroup",
                table: "MonthlyTickets",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ParkingSessions_ExitTokenHash",
                table: "ParkingSessions",
                column: "ExitTokenHash",
                unique: true,
                filter: "[ExitTokenHash] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ParkingSessions_ExitTokenHash",
                table: "ParkingSessions");

            migrationBuilder.DropColumn(
                name: "ExternalPercent",
                table: "VehicleTypes");

            migrationBuilder.DropColumn(
                name: "MonthlyPercent",
                table: "VehicleTypes");

            migrationBuilder.DropColumn(
                name: "AppliedPercent",
                table: "TicketRegistrationRequests");

            migrationBuilder.DropColumn(
                name: "IsWaitlisted",
                table: "TicketRegistrationRequests");

            migrationBuilder.DropColumn(
                name: "PriceGroup",
                table: "TicketRegistrationRequests");

            migrationBuilder.DropColumn(
                name: "QuotaHouseholdId",
                table: "TicketRegistrationRequests");

            migrationBuilder.DropColumn(
                name: "ExternalMaxTickets",
                table: "ParkingSettings");

            migrationBuilder.DropColumn(
                name: "ExternalPricePercent",
                table: "ParkingSettings");

            migrationBuilder.DropColumn(
                name: "ExtraPricePercent",
                table: "ParkingSettings");

            migrationBuilder.DropColumn(
                name: "TicketPortalUrl",
                table: "ParkingSettings");

            migrationBuilder.DropColumn(
                name: "ApprovalExpiresUtc",
                table: "ParkingSessions");

            migrationBuilder.DropColumn(
                name: "ApprovedBy",
                table: "ParkingSessions");

            migrationBuilder.DropColumn(
                name: "ExceptionReason",
                table: "ParkingSessions");

            migrationBuilder.DropColumn(
                name: "ExitTokenHash",
                table: "ParkingSessions");

            migrationBuilder.DropColumn(
                name: "FailedScans",
                table: "ParkingSessions");

            migrationBuilder.DropColumn(
                name: "IsClaimToken",
                table: "ParkingSessions");

            migrationBuilder.DropColumn(
                name: "LockedAtUtc",
                table: "ParkingSessions");

            migrationBuilder.DropColumn(
                name: "RequestedBy",
                table: "ParkingSessions");

            migrationBuilder.DropColumn(
                name: "RetryAfterUtc",
                table: "ParkingSessions");

            migrationBuilder.DropColumn(
                name: "SecurityHold",
                table: "ParkingSessions");

            migrationBuilder.DropColumn(
                name: "TokenExpiresUtc",
                table: "ParkingSessions");

            migrationBuilder.DropColumn(
                name: "AppliedPercent",
                table: "MonthlyTickets");

            migrationBuilder.DropColumn(
                name: "PriceGroup",
                table: "MonthlyTickets");
        }
    }
}
