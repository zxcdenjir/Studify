using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Studify.Migrations
{
    /// <inheritdoc />
    public partial class AddUploadLimitSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "MaxPostImageSizeMb",
                table: "SystemSettings",
                type: "integer",
                nullable: false,
                defaultValue: 10);

            migrationBuilder.AddColumn<int>(
                name: "MaxPostImagesPerStep",
                table: "SystemSettings",
                type: "integer",
                nullable: false,
                defaultValue: 6);

            migrationBuilder.AddColumn<int>(
                name: "MaxTaskFiles",
                table: "SystemSettings",
                type: "integer",
                nullable: false,
                defaultValue: 10);

            migrationBuilder.AddColumn<int>(
                name: "MaxTaskFilesTotalMb",
                table: "SystemSettings",
                type: "integer",
                nullable: false,
                defaultValue: 1024);

            migrationBuilder.AddColumn<int>(
                name: "MaxVideoSizeMb",
                table: "SystemSettings",
                type: "integer",
                nullable: false,
                defaultValue: 1024);

            migrationBuilder.UpdateData(
                table: "SystemSettings",
                keyColumn: "Id",
                keyValue: 1,
                columns: new[] { "MaxPostImageSizeMb", "MaxPostImagesPerStep", "MaxTaskFiles", "MaxTaskFilesTotalMb", "MaxVideoSizeMb" },
                values: new object[] { 10, 6, 10, 1024, 1024 });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "MaxPostImageSizeMb",
                table: "SystemSettings");

            migrationBuilder.DropColumn(
                name: "MaxPostImagesPerStep",
                table: "SystemSettings");

            migrationBuilder.DropColumn(
                name: "MaxTaskFiles",
                table: "SystemSettings");

            migrationBuilder.DropColumn(
                name: "MaxTaskFilesTotalMb",
                table: "SystemSettings");

            migrationBuilder.DropColumn(
                name: "MaxVideoSizeMb",
                table: "SystemSettings");
        }
    }
}
