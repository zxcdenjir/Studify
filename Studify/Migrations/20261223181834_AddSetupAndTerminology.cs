using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Studify.Migrations
{
    /// <inheritdoc />
    public partial class AddSetupAndTerminology : Migration
    {
        private static readonly string[] SeededGroupNames =
        [
            "ИВ1-23-1", "ИВ1-23-2", "ИВ1-24-1", "ИВ1-24-2", "ИВ1-25", "ИВ1-26",
            "ИВ1К-24", "ИВ1К-25", "ИВ1К-26",
            "ИП1-23", "ИП2-24", "ИП2-25", "ИП2-26",
            "М1-25-1", "М1-25-2", "М1-25-3", "М1-25-4", "М1-26-1", "М1-26-2", "М2-26",
            "МТ1-23", "МТ1-24", "МТ1-25", "МТ1-26", "МТ1Ц-25", "МТ1Ц-26",
            "Н1-25",
            "РП1-24", "РП1-25", "РП1Ц-25", "РП1Ц-26",
            "С1-23", "С1-24", "С1-25", "С1-26", "С1К-25", "С1К-26"
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "SetupCompleted",
                table: "SystemSettings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "TerminologyMode",
                table: "SystemSettings",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            // Существующая установка уже настроена, если в ней есть администратор.
            migrationBuilder.Sql("""
                UPDATE "SystemSettings"
                SET "SetupCompleted" = EXISTS (
                    SELECT 1
                    FROM "AspNetUsers" u
                    JOIN "AspNetUserRoles" ur ON ur."UserId" = u."Id"
                    JOIN "AspNetRoles" r ON r."Id" = ur."RoleId"
                    WHERE r."Name" = 'Администратор'
                )
                WHERE "Id" = 1;
                """);

            // Убираем стартовые группы колледжа только из чистых установок;
            // используемые группы существующих баз остаются нетронутыми.
            migrationBuilder.Sql("""
                DELETE FROM "Groups" g
                WHERE EXISTS (
                    SELECT 1 FROM "SystemSettings" s
                    WHERE s."Id" = 1 AND s."SetupCompleted" = false
                )
                  AND g."Name" = ANY (ARRAY[
                    'ИВ1-23-1', 'ИВ1-23-2', 'ИВ1-24-1', 'ИВ1-24-2', 'ИВ1-25', 'ИВ1-26',
                    'ИВ1К-24', 'ИВ1К-25', 'ИВ1К-26',
                    'ИП1-23', 'ИП2-24', 'ИП2-25', 'ИП2-26',
                    'М1-25-1', 'М1-25-2', 'М1-25-3', 'М1-25-4', 'М1-26-1', 'М1-26-2', 'М2-26',
                    'МТ1-23', 'МТ1-24', 'МТ1-25', 'МТ1-26', 'МТ1Ц-25', 'МТ1Ц-26',
                    'Н1-25',
                    'РП1-24', 'РП1-25', 'РП1Ц-25', 'РП1Ц-26',
                    'С1-23', 'С1-24', 'С1-25', 'С1-26', 'С1К-25', 'С1К-26'
                ])
                  AND NOT EXISTS (SELECT 1 FROM "AspNetUsers" u WHERE u."GroupId" = g."Id")
                  AND NOT EXISTS (SELECT 1 FROM "SectionGroups" sg WHERE sg."GroupId" = g."Id")
                  AND NOT EXISTS (SELECT 1 FROM "TaskGroups" tg WHERE tg."GroupId" = g."Id");
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SetupCompleted",
                table: "SystemSettings");

            migrationBuilder.DropColumn(
                name: "TerminologyMode",
                table: "SystemSettings");

            migrationBuilder.Sql("""
                INSERT INTO "Groups" ("Id", "Name")
                SELECT v."Id", v."Name"
                FROM (VALUES
                    (1, 'ИВ1-23-1'), (2, 'ИВ1-23-2'), (3, 'ИВ1-24-1'), (4, 'ИВ1-24-2'),
                    (5, 'ИВ1-25'), (6, 'ИВ1-26'), (7, 'ИВ1К-24'), (8, 'ИВ1К-25'), (9, 'ИВ1К-26'),
                    (10, 'ИП1-23'), (11, 'ИП2-24'), (12, 'ИП2-25'), (13, 'ИП2-26'),
                    (14, 'М1-25-1'), (15, 'М1-25-2'), (16, 'М1-25-3'), (17, 'М1-25-4'),
                    (18, 'М1-26-1'), (19, 'М1-26-2'), (20, 'М2-26'),
                    (21, 'МТ1-23'), (22, 'МТ1-24'), (23, 'МТ1-25'), (24, 'МТ1-26'),
                    (25, 'МТ1Ц-25'), (26, 'МТ1Ц-26'), (27, 'Н1-25'),
                    (28, 'РП1-24'), (29, 'РП1-25'), (30, 'РП1Ц-25'), (31, 'РП1Ц-26'),
                    (32, 'С1-23'), (33, 'С1-24'), (34, 'С1-25'), (35, 'С1-26'),
                    (36, 'С1К-25'), (37, 'С1К-26')
                ) AS v("Id", "Name")
                WHERE NOT EXISTS (SELECT 1 FROM "Groups" g WHERE g."Id" = v."Id" OR g."Name" = v."Name");
                """);
        }
    }
}
