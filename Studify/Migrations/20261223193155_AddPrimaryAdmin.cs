using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Studify.Migrations
{
    /// <inheritdoc />
    public partial class AddPrimaryAdmin : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsPrimaryAdmin",
                table: "AspNetUsers",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            // На существующей установке главным администратором становится admin@studify.local,
            // а если такого пользователя нет — первый по имени администратор.
            migrationBuilder.Sql("""
                UPDATE "AspNetUsers" u
                SET "IsPrimaryAdmin" = true
                WHERE u."Id" = (
                    SELECT a."Id"
                    FROM "AspNetUsers" a
                    JOIN "AspNetUserRoles" ur ON ur."UserId" = a."Id"
                    JOIN "AspNetRoles" r ON r."Id" = ur."RoleId"
                    WHERE r."Name" = 'Администратор'
                    ORDER BY CASE WHEN a."Email" = 'admin@studify.local' THEN 0 ELSE 1 END, a."UserName"
                    LIMIT 1
                );
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsPrimaryAdmin",
                table: "AspNetUsers");
        }
    }
}
