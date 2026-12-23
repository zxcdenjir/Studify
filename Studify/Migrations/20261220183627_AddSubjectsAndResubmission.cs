using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Studify.Migrations
{
    /// <inheritdoc />
    public partial class AddSubjectsAndResubmission : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsAfterRevision",
                table: "TaskSubmissions",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "OwnerId",
                table: "Sections",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "VisibleToAllGroups",
                table: "Sections",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<int>(
                name: "Kind",
                table: "CourseTasks",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "SectionGroups",
                columns: table => new
                {
                    SectionId = table.Column<int>(type: "integer", nullable: false),
                    GroupId = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SectionGroups", x => new { x.SectionId, x.GroupId });
                    table.ForeignKey(
                        name: "FK_SectionGroups_Groups_GroupId",
                        column: x => x.GroupId,
                        principalTable: "Groups",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SectionGroups_Sections_SectionId",
                        column: x => x.SectionId,
                        principalTable: "Sections",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Sections_OwnerId",
                table: "Sections",
                column: "OwnerId");

            migrationBuilder.CreateIndex(
                name: "IX_SectionGroups_GroupId",
                table: "SectionGroups",
                column: "GroupId");

            migrationBuilder.AddForeignKey(
                name: "FK_Sections_AspNetUsers_OwnerId",
                table: "Sections",
                column: "OwnerId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Sections_AspNetUsers_OwnerId",
                table: "Sections");

            migrationBuilder.DropTable(
                name: "SectionGroups");

            migrationBuilder.DropIndex(
                name: "IX_Sections_OwnerId",
                table: "Sections");

            migrationBuilder.DropColumn(
                name: "IsAfterRevision",
                table: "TaskSubmissions");

            migrationBuilder.DropColumn(
                name: "OwnerId",
                table: "Sections");

            migrationBuilder.DropColumn(
                name: "VisibleToAllGroups",
                table: "Sections");

            migrationBuilder.DropColumn(
                name: "Kind",
                table: "CourseTasks");
        }
    }
}
