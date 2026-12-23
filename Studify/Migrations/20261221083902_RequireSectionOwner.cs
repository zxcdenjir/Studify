using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Studify.Migrations
{
    /// <inheritdoc />
    public partial class RequireSectionOwner : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Sections_AspNetUsers_OwnerId",
                table: "Sections");

            migrationBuilder.Sql(
                """
                UPDATE "Sections" AS s
                SET "OwnerId" = COALESCE(
                    (
                        SELECT p."AuthorId"
                        FROM "Posts" AS p
                        WHERE p."SectionId" = s."Id"
                        ORDER BY p."Id"
                        LIMIT 1
                    ),
                    (
                        SELECT ur."UserId"
                        FROM "AspNetUserRoles" AS ur
                        INNER JOIN "AspNetRoles" AS r ON r."Id" = ur."RoleId"
                        WHERE r."Name" = 'Преподаватель'
                        ORDER BY ur."UserId"
                        LIMIT 1
                    ),
                    (
                        SELECT u."Id"
                        FROM "AspNetUsers" AS u
                        ORDER BY u."Id"
                        LIMIT 1
                    )
                )
                WHERE s."OwnerId" IS NULL;
                """);

            migrationBuilder.AlterColumn<string>(
                name: "OwnerId",
                table: "Sections",
                type: "text",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Sections_AspNetUsers_OwnerId",
                table: "Sections",
                column: "OwnerId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Sections_AspNetUsers_OwnerId",
                table: "Sections");

            migrationBuilder.AlterColumn<string>(
                name: "OwnerId",
                table: "Sections",
                type: "text",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "text");

            migrationBuilder.AddForeignKey(
                name: "FK_Sections_AspNetUsers_OwnerId",
                table: "Sections",
                column: "OwnerId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }
    }
}
