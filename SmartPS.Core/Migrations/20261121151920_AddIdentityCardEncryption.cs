using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartPS.Migrations
{
    /// <inheritdoc />
    public partial class AddIdentityCardEncryption : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<byte[]>(
                name: "IdentityCardEncrypted",
                table: "Customers",
                type: "varbinary(512)",
                maxLength: 512,
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "IdentityCardHash",
                table: "Customers",
                type: "binary(32)",
                fixedLength: true,
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "IdentityCardLast4",
                table: "Customers",
                type: "varchar(4)",
                unicode: false,
                maxLength: 4,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Customers_IdentityCardHash",
                table: "Customers",
                column: "IdentityCardHash",
                filter: "[IdentityCardHash] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Customers_IdentityCardHash",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "IdentityCardEncrypted",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "IdentityCardHash",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "IdentityCardLast4",
                table: "Customers");
        }
    }
}
