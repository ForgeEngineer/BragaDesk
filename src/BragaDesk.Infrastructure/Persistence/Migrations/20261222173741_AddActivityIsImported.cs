using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BragaDesk.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddActivityIsImported : Migration
    {
        /// <summary>
        /// Marks the notes that imports have already written. Only an import saves a note together with its new company, so
        /// both rows carry exactly the same CreatedUtc. (Type 4 = Note, Direction 3 = Internal.)
        /// </summary>
        public const string Backfill =
            """
            UPDATE "Activities" AS a SET "IsImported" = TRUE
            FROM "Companies" AS c
            WHERE c."Id" = a."CompanyId" AND c."CreatedUtc" = a."CreatedUtc" AND a."Type" = 4 AND a."Direction" = 3
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsImported",
                table: "Activities",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.Sql(Backfill);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsImported",
                table: "Activities");
        }
    }
}
