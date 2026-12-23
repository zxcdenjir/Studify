using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Studify.Migrations
{
    /// <inheritdoc />
    public partial class AddRegistrationControl : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "RegistrationInviteCode",
                table: "SystemSettings",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "RegistrationMode",
                table: "SystemSettings",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.UpdateData(
                table: "SystemSettings",
                keyColumn: "Id",
                keyValue: 1,
                columns: new[] { "RegistrationInviteCode", "RegistrationMode" },
                values: new object[] { "", 0 });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "RegistrationInviteCode",
                table: "SystemSettings");

            migrationBuilder.DropColumn(
                name: "RegistrationMode",
                table: "SystemSettings");
        }
    }
}
