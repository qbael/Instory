using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Instory.API.Data.Migrations
{
    /// <inheritdoc />
    public partial class MakeCallHistoryIdempotent : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "call_id",
                table: "messages",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_messages_call_id",
                table: "messages",
                column: "call_id",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_messages_call_id",
                table: "messages");

            migrationBuilder.DropColumn(
                name: "call_id",
                table: "messages");
        }
    }
}
