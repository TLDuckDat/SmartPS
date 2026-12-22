using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartPS.Migrations
{
    /// <inheritdoc />
    public partial class AddChatQuestionLog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ChatQuestionLogs",
                columns: table => new
                {
                    ChatQuestionLogId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AskedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CustomerAccountId = table.Column<int>(type: "int", nullable: true),
                    Language = table.Column<string>(type: "varchar(2)", unicode: false, maxLength: 2, nullable: false),
                    Source = table.Column<byte>(type: "tinyint", nullable: false),
                    Question = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    Intent = table.Column<string>(type: "varchar(40)", unicode: false, maxLength: 40, nullable: false),
                    AnsweredBy = table.Column<byte>(type: "tinyint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChatQuestionLogs", x => x.ChatQuestionLogId);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ChatQuestionLogs_AskedAt",
                table: "ChatQuestionLogs",
                column: "AskedAt");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ChatQuestionLogs");
        }
    }
}
