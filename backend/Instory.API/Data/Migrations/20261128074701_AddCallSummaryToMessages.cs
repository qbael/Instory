using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Instory.API.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddCallSummaryToMessages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "is_call_summary",
                table: "messages",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "is_call_summary",
                table: "messages");
        }
    }
}
