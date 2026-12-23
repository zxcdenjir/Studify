using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Studify.Migrations
{
    /// <inheritdoc />
    public partial class AddCourseTaskMaxScore : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "MaxScore",
                table: "CourseTasks",
                type: "integer",
                nullable: false,
                defaultValue: 100);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "MaxScore",
                table: "CourseTasks");
        }
    }
}
