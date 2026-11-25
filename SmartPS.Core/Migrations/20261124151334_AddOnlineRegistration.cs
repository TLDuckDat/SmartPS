using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartPS.Migrations
{
    /// <inheritdoc />
    public partial class AddOnlineRegistration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Cấu hình cổng khách: dòng ParkingSettings đã có nhận giá trị mặc định đã chốt (Q7: tự duyệt gia hạn bật, Q8: giữ 24 giờ, Q9: cho trả tại quầy)
            migrationBuilder.AddColumn<bool>(
                name: "AllowOnlineRegistration",
                table: "ParkingSettings",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "AllowPayAtCounter",
                table: "ParkingSettings",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "AutoApproveRenewals",
                table: "ParkingSettings",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<int>(
                name: "PaymentHoldHours",
                table: "ParkingSettings",
                type: "int",
                nullable: false,
                defaultValue: 24);

            migrationBuilder.AddColumn<int>(
                name: "RegistrationRequestId",
                table: "MonthlyTickets",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Source",
                table: "MonthlyTickets",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "PerformedByCustomerAccountId",
                table: "MonthlyTicketHistories",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "TicketRegistrationRequests",
                columns: table => new
                {
                    RequestId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    RequestCode = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    PublicId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CustomerAccountId = table.Column<int>(type: "int", nullable: false),
                    CustomerId = table.Column<int>(type: "int", nullable: true),
                    Type = table.Column<byte>(type: "tinyint", nullable: false),
                    Status = table.Column<byte>(type: "tinyint", nullable: false),
                    ApplicantFullName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ApplicantPhone = table.Column<string>(type: "nvarchar(15)", maxLength: 15, nullable: true),
                    IdentityCardEncrypted = table.Column<byte[]>(type: "varbinary(512)", maxLength: 512, nullable: true),
                    IdentityCardHash = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: true),
                    IdentityCardLast4 = table.Column<string>(type: "char(4)", unicode: false, fixedLength: true, maxLength: 4, nullable: true),
                    ApartmentCode = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    LicensePlate = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    VehicleTypeId = table.Column<int>(type: "int", nullable: false),
                    VehicleId = table.Column<int>(type: "int", nullable: true),
                    ExistingTicketId = table.Column<int>(type: "int", nullable: true),
                    DurationMonths = table.Column<int>(type: "int", nullable: false),
                    PricingPolicyVersionId = table.Column<int>(type: "int", nullable: true),
                    QuotedAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    PaymentPreference = table.Column<byte>(type: "tinyint", nullable: false),
                    CustomerNote = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    ReviewedByUserId = table.Column<int>(type: "int", nullable: true),
                    ReviewedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ReviewNote = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    RejectReasonCode = table.Column<string>(type: "varchar(50)", unicode: false, maxLength: 50, nullable: true),
                    AutoApproved = table.Column<bool>(type: "bit", nullable: false),
                    ResultTicketId = table.Column<int>(type: "int", nullable: true),
                    SubmittedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TicketRegistrationRequests", x => x.RequestId);
                    table.ForeignKey(
                        name: "FK_TicketRegistrationRequests_CustomerAccounts_CustomerAccountId",
                        column: x => x.CustomerAccountId,
                        principalTable: "CustomerAccounts",
                        principalColumn: "CustomerAccountId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TicketRegistrationRequests_Customers_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "Customers",
                        principalColumn: "CustomerId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TicketRegistrationRequests_MonthlyTickets_ExistingTicketId",
                        column: x => x.ExistingTicketId,
                        principalTable: "MonthlyTickets",
                        principalColumn: "TicketId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TicketRegistrationRequests_MonthlyTickets_ResultTicketId",
                        column: x => x.ResultTicketId,
                        principalTable: "MonthlyTickets",
                        principalColumn: "TicketId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TicketRegistrationRequests_PricingPolicyVersions_PricingPolicyVersionId",
                        column: x => x.PricingPolicyVersionId,
                        principalTable: "PricingPolicyVersions",
                        principalColumn: "VersionId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TicketRegistrationRequests_Users_ReviewedByUserId",
                        column: x => x.ReviewedByUserId,
                        principalTable: "Users",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TicketRegistrationRequests_VehicleTypes_VehicleTypeId",
                        column: x => x.VehicleTypeId,
                        principalTable: "VehicleTypes",
                        principalColumn: "VehicleTypeId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TicketRegistrationRequests_Vehicles_VehicleId",
                        column: x => x.VehicleId,
                        principalTable: "Vehicles",
                        principalColumn: "VehicleId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "TicketPayments",
                columns: table => new
                {
                    TicketPaymentId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    RequestId = table.Column<int>(type: "int", nullable: false),
                    OrderCode = table.Column<long>(type: "bigint", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    Method = table.Column<int>(type: "int", nullable: false),
                    GatewayReference = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ConfirmedByUserId = table.Column<int>(type: "int", nullable: true),
                    ShiftId = table.Column<int>(type: "int", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    PaidAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TicketPayments", x => x.TicketPaymentId);
                    table.ForeignKey(
                        name: "FK_TicketPayments_Shifts_ShiftId",
                        column: x => x.ShiftId,
                        principalTable: "Shifts",
                        principalColumn: "ShiftId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TicketPayments_TicketRegistrationRequests_RequestId",
                        column: x => x.RequestId,
                        principalTable: "TicketRegistrationRequests",
                        principalColumn: "RequestId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TicketPayments_Users_ConfirmedByUserId",
                        column: x => x.ConfirmedByUserId,
                        principalTable: "Users",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MonthlyTickets_RegistrationRequestId",
                table: "MonthlyTickets",
                column: "RegistrationRequestId");

            migrationBuilder.CreateIndex(
                name: "IX_MonthlyTicketHistories_PerformedByCustomerAccountId",
                table: "MonthlyTicketHistories",
                column: "PerformedByCustomerAccountId");

            migrationBuilder.CreateIndex(
                name: "IX_TicketPayments_ConfirmedByUserId",
                table: "TicketPayments",
                column: "ConfirmedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_TicketPayments_OrderCode",
                table: "TicketPayments",
                column: "OrderCode",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TicketPayments_RequestId",
                table: "TicketPayments",
                column: "RequestId");

            migrationBuilder.CreateIndex(
                name: "IX_TicketPayments_ShiftId",
                table: "TicketPayments",
                column: "ShiftId");

            migrationBuilder.CreateIndex(
                name: "IX_TicketRegistrationRequests_CustomerAccountId_SubmittedAt",
                table: "TicketRegistrationRequests",
                columns: new[] { "CustomerAccountId", "SubmittedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_TicketRegistrationRequests_CustomerId",
                table: "TicketRegistrationRequests",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_TicketRegistrationRequests_ExistingTicketId",
                table: "TicketRegistrationRequests",
                column: "ExistingTicketId");

            migrationBuilder.CreateIndex(
                name: "IX_TicketRegistrationRequests_LicensePlate",
                table: "TicketRegistrationRequests",
                column: "LicensePlate");

            migrationBuilder.CreateIndex(
                name: "IX_TicketRegistrationRequests_PricingPolicyVersionId",
                table: "TicketRegistrationRequests",
                column: "PricingPolicyVersionId");

            migrationBuilder.CreateIndex(
                name: "IX_TicketRegistrationRequests_PublicId",
                table: "TicketRegistrationRequests",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TicketRegistrationRequests_RequestCode",
                table: "TicketRegistrationRequests",
                column: "RequestCode",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TicketRegistrationRequests_ResultTicketId",
                table: "TicketRegistrationRequests",
                column: "ResultTicketId");

            migrationBuilder.CreateIndex(
                name: "IX_TicketRegistrationRequests_ReviewedByUserId",
                table: "TicketRegistrationRequests",
                column: "ReviewedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_TicketRegistrationRequests_Status_SubmittedAt",
                table: "TicketRegistrationRequests",
                columns: new[] { "Status", "SubmittedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_TicketRegistrationRequests_VehicleId",
                table: "TicketRegistrationRequests",
                column: "VehicleId");

            migrationBuilder.CreateIndex(
                name: "IX_TicketRegistrationRequests_VehicleTypeId",
                table: "TicketRegistrationRequests",
                column: "VehicleTypeId");

            migrationBuilder.AddForeignKey(
                name: "FK_MonthlyTicketHistories_CustomerAccounts_PerformedByCustomerAccountId",
                table: "MonthlyTicketHistories",
                column: "PerformedByCustomerAccountId",
                principalTable: "CustomerAccounts",
                principalColumn: "CustomerAccountId",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_MonthlyTickets_TicketRegistrationRequests_RegistrationRequestId",
                table: "MonthlyTickets",
                column: "RegistrationRequestId",
                principalTable: "TicketRegistrationRequests",
                principalColumn: "RequestId",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_MonthlyTicketHistories_CustomerAccounts_PerformedByCustomerAccountId",
                table: "MonthlyTicketHistories");

            migrationBuilder.DropForeignKey(
                name: "FK_MonthlyTickets_TicketRegistrationRequests_RegistrationRequestId",
                table: "MonthlyTickets");

            migrationBuilder.DropTable(
                name: "TicketPayments");

            migrationBuilder.DropTable(
                name: "TicketRegistrationRequests");

            migrationBuilder.DropIndex(
                name: "IX_MonthlyTickets_RegistrationRequestId",
                table: "MonthlyTickets");

            migrationBuilder.DropIndex(
                name: "IX_MonthlyTicketHistories_PerformedByCustomerAccountId",
                table: "MonthlyTicketHistories");

            migrationBuilder.DropColumn(
                name: "AllowOnlineRegistration",
                table: "ParkingSettings");

            migrationBuilder.DropColumn(
                name: "AllowPayAtCounter",
                table: "ParkingSettings");

            migrationBuilder.DropColumn(
                name: "AutoApproveRenewals",
                table: "ParkingSettings");

            migrationBuilder.DropColumn(
                name: "PaymentHoldHours",
                table: "ParkingSettings");

            migrationBuilder.DropColumn(
                name: "RegistrationRequestId",
                table: "MonthlyTickets");

            migrationBuilder.DropColumn(
                name: "Source",
                table: "MonthlyTickets");

            migrationBuilder.DropColumn(
                name: "PerformedByCustomerAccountId",
                table: "MonthlyTicketHistories");
        }
    }
}
