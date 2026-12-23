using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Studify.Migrations
{
    /// <inheritdoc />
    public partial class AddTaskPostLink : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "PostId",
                table: "CourseTasks",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_CourseTasks_PostId",
                table: "CourseTasks",
                column: "PostId");

            migrationBuilder.AddForeignKey(
                name: "FK_CourseTasks_Posts_PostId",
                table: "CourseTasks",
                column: "PostId",
                principalTable: "Posts",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_CourseTasks_Posts_PostId",
                table: "CourseTasks");

            migrationBuilder.DropIndex(
                name: "IX_CourseTasks_PostId",
                table: "CourseTasks");

            migrationBuilder.DropColumn(
                name: "PostId",
                table: "CourseTasks");
        }
    }
}
