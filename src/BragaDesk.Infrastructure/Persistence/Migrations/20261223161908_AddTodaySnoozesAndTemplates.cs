using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BragaDesk.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Snoozes, message templates and the new account settings. Existing accounts get the defaults of today, as literals:
    /// 5 new contacts a day, no focus tags, no postal address.
    /// </summary>
    public partial class AddTodaySnoozesAndTemplates : Migration
    {
        /// <summary>
        /// Marks the reminders "Remind me to follow up" made before this column existed. The reminder and its contact were
        /// saved together, so they have the same creation time to the microsecond, and the same links.
        /// </summary>
        public const string Backfill = """
            UPDATE "Tasks" AS t SET "IsFollowUp" = TRUE
            FROM "Activities" AS a
            WHERE a."AccountId" = t."AccountId"
              AND a."CreatedUtc" = t."CreatedUtc"
              AND a."CompanyId" IS NOT DISTINCT FROM t."CompanyId"
              AND a."PersonId" IS NOT DISTINCT FROM t."PersonId"
              AND a."DealId" IS NOT DISTINCT FROM t."DealId";
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsFollowUp",
                table: "Tasks",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "DailyNewContacts",
                table: "Accounts",
                type: "integer",
                nullable: false,
                defaultValue: 5);

            migrationBuilder.AddColumn<string>(
                name: "FocusTags",
                table: "Accounts",
                type: "jsonb",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "PostalAddress",
                table: "Accounts",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "MessageTemplates",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Channel = table.Column<int>(type: "integer", nullable: false),
                    Subject = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Body = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    DeletedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MessageTemplates", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MessageTemplates_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Snoozes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uuid", nullable: true),
                    PersonId = table.Column<Guid>(type: "uuid", nullable: true),
                    Reason = table.Column<int>(type: "integer", nullable: false),
                    UntilOn = table.Column<DateOnly>(type: "date", nullable: false),
                    SnoozedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Snoozes", x => x.Id);
                    table.CheckConstraint("CK_Snoozes_OneSubject", "(\"CompanyId\" IS NULL) <> (\"PersonId\" IS NULL)");
                    table.ForeignKey(
                        name: "FK_Snoozes_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Snoozes_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Snoozes_People_PersonId",
                        column: x => x.PersonId,
                        principalTable: "People",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MessageTemplates_AccountId_Name",
                table: "MessageTemplates",
                columns: new[] { "AccountId", "Name" });

            migrationBuilder.CreateIndex(
                name: "IX_Snoozes_AccountId_UntilOn",
                table: "Snoozes",
                columns: new[] { "AccountId", "UntilOn" });

            migrationBuilder.CreateIndex(
                name: "IX_Snoozes_CompanyId",
                table: "Snoozes",
                column: "CompanyId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Snoozes_PersonId",
                table: "Snoozes",
                column: "PersonId",
                unique: true);

            migrationBuilder.Sql(Backfill);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MessageTemplates");

            migrationBuilder.DropTable(
                name: "Snoozes");

            migrationBuilder.DropColumn(
                name: "IsFollowUp",
                table: "Tasks");

            migrationBuilder.DropColumn(
                name: "DailyNewContacts",
                table: "Accounts");

            migrationBuilder.DropColumn(
                name: "FocusTags",
                table: "Accounts");

            migrationBuilder.DropColumn(
                name: "PostalAddress",
                table: "Accounts");
        }
    }
}
