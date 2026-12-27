using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BragaDesk.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddWhoDidItAndInCharge : Migration
    {
        /// <summary>
        /// Who did what there already is. An account with exactly one user: that user did everything, except the notes an import
        /// wrote. Any other account: nothing is filled in, because it would be a guess. In charge is whoever really contacted them
        /// first, so with one user that user, and nobody where there was no contact of ours (imported companies). As in the app, an
        /// activity counts for its company, for its person's company or the person alone, and for whoever its deal is with.
        /// "UpdatedUtc" stays as it is. (Direction 1 = Outbound.)
        /// </summary>
        public static readonly IReadOnlyList<string> Backfill =
        [
            """
            CREATE TEMPORARY TABLE "OnlyUsers" ON COMMIT DROP AS
            SELECT "AccountId", (array_agg("Id"))[1] AS "UserId" FROM "AspNetUsers" GROUP BY "AccountId" HAVING COUNT(*) = 1
            """,
            """
            UPDATE "Activities" AS a SET "ByUserId" = o."UserId"
            FROM "OnlyUsers" AS o WHERE o."AccountId" = a."AccountId" AND NOT a."IsImported"
            """,
            """
            UPDATE "Tasks" AS t SET "CreatedByUserId" = o."UserId", "AssignedToUserId" = o."UserId",
                "CompletedByUserId" = CASE WHEN t."CompletedUtc" IS NOT NULL THEN o."UserId" END
            FROM "OnlyUsers" AS o WHERE o."AccountId" = t."AccountId"
            """,
            """
            UPDATE "Snoozes" AS s SET "UserId" = o."UserId"
            FROM "OnlyUsers" AS o WHERE o."AccountId" = s."AccountId"
            """,
            """
            CREATE TEMPORARY TABLE "OurContacts" ON COMMIT DROP AS
            SELECT a."CompanyId", a."PersonId", a."ByUserId" FROM "Activities" AS a
            WHERE a."ByUserId" IS NOT NULL AND a."Direction" = 1 AND NOT a."IsNoContact" AND NOT a."IsDeleted"
            UNION
            SELECT d."CompanyId", CASE WHEN d."CompanyId" IS NULL THEN d."PersonId" END, a."ByUserId"
            FROM "Activities" AS a JOIN "Deals" AS d ON d."Id" = a."DealId"
            WHERE a."ByUserId" IS NOT NULL AND a."Direction" = 1 AND NOT a."IsNoContact" AND NOT a."IsDeleted"
            """,
            """
            UPDATE "Companies" AS c SET "InChargeUserId" = x."ByUserId"
            FROM (
                SELECT "CompanyId", "ByUserId" FROM "OurContacts" WHERE "CompanyId" IS NOT NULL
                UNION
                SELECT p."CompanyId", o."ByUserId" FROM "OurContacts" AS o JOIN "People" AS p ON p."Id" = o."PersonId" WHERE p."CompanyId" IS NOT NULL
            ) AS x WHERE x."CompanyId" = c."Id"
            """,
            """
            UPDATE "People" AS p SET "InChargeUserId" = o."ByUserId"
            FROM "OurContacts" AS o WHERE o."PersonId" = p."Id" AND p."CompanyId" IS NULL
            """,
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Snoozes_CompanyId",
                table: "Snoozes");

            migrationBuilder.DropIndex(
                name: "IX_Snoozes_PersonId",
                table: "Snoozes");

            migrationBuilder.AddColumn<Guid>(
                name: "AssignedToUserId",
                table: "Tasks",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CompletedByUserId",
                table: "Tasks",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CreatedByUserId",
                table: "Tasks",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "UserId",
                table: "Snoozes",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "InChargeUserId",
                table: "People",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "InChargeUserId",
                table: "Companies",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "TodayShowsEverybody",
                table: "AspNetUsers",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "ByUserId",
                table: "Activities",
                type: "uuid",
                nullable: true);

            foreach (var sql in Backfill)
            {
                migrationBuilder.Sql(sql);
            }

            migrationBuilder.CreateIndex(
                name: "IX_Tasks_AssignedToUserId",
                table: "Tasks",
                column: "AssignedToUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Tasks_CompletedByUserId",
                table: "Tasks",
                column: "CompletedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Tasks_CreatedByUserId",
                table: "Tasks",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Snoozes_CompanyId_UserId",
                table: "Snoozes",
                columns: new[] { "CompanyId", "UserId" },
                unique: true,
                filter: "\"CompanyId\" IS NOT NULL")
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "IX_Snoozes_PersonId_UserId",
                table: "Snoozes",
                columns: new[] { "PersonId", "UserId" },
                unique: true,
                filter: "\"PersonId\" IS NOT NULL")
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "IX_Snoozes_UserId",
                table: "Snoozes",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_People_InChargeUserId",
                table: "People",
                column: "InChargeUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Companies_InChargeUserId",
                table: "Companies",
                column: "InChargeUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Activities_ByUserId",
                table: "Activities",
                column: "ByUserId");

            migrationBuilder.AddForeignKey(
                name: "FK_Activities_AspNetUsers_ByUserId",
                table: "Activities",
                column: "ByUserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Companies_AspNetUsers_InChargeUserId",
                table: "Companies",
                column: "InChargeUserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_People_AspNetUsers_InChargeUserId",
                table: "People",
                column: "InChargeUserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Snoozes_AspNetUsers_UserId",
                table: "Snoozes",
                column: "UserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Tasks_AspNetUsers_AssignedToUserId",
                table: "Tasks",
                column: "AssignedToUserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Tasks_AspNetUsers_CompletedByUserId",
                table: "Tasks",
                column: "CompletedByUserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Tasks_AspNetUsers_CreatedByUserId",
                table: "Tasks",
                column: "CreatedByUserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Activities_AspNetUsers_ByUserId",
                table: "Activities");

            migrationBuilder.DropForeignKey(
                name: "FK_Companies_AspNetUsers_InChargeUserId",
                table: "Companies");

            migrationBuilder.DropForeignKey(
                name: "FK_People_AspNetUsers_InChargeUserId",
                table: "People");

            migrationBuilder.DropForeignKey(
                name: "FK_Snoozes_AspNetUsers_UserId",
                table: "Snoozes");

            migrationBuilder.DropForeignKey(
                name: "FK_Tasks_AspNetUsers_AssignedToUserId",
                table: "Tasks");

            migrationBuilder.DropForeignKey(
                name: "FK_Tasks_AspNetUsers_CompletedByUserId",
                table: "Tasks");

            migrationBuilder.DropForeignKey(
                name: "FK_Tasks_AspNetUsers_CreatedByUserId",
                table: "Tasks");

            migrationBuilder.DropIndex(
                name: "IX_Tasks_AssignedToUserId",
                table: "Tasks");

            migrationBuilder.DropIndex(
                name: "IX_Tasks_CompletedByUserId",
                table: "Tasks");

            migrationBuilder.DropIndex(
                name: "IX_Tasks_CreatedByUserId",
                table: "Tasks");

            migrationBuilder.DropIndex(
                name: "IX_Snoozes_CompanyId_UserId",
                table: "Snoozes");

            migrationBuilder.DropIndex(
                name: "IX_Snoozes_PersonId_UserId",
                table: "Snoozes");

            migrationBuilder.DropIndex(
                name: "IX_Snoozes_UserId",
                table: "Snoozes");

            migrationBuilder.DropIndex(
                name: "IX_People_InChargeUserId",
                table: "People");

            migrationBuilder.DropIndex(
                name: "IX_Companies_InChargeUserId",
                table: "Companies");

            migrationBuilder.DropIndex(
                name: "IX_Activities_ByUserId",
                table: "Activities");

            migrationBuilder.DropColumn(
                name: "AssignedToUserId",
                table: "Tasks");

            migrationBuilder.DropColumn(
                name: "CompletedByUserId",
                table: "Tasks");

            migrationBuilder.DropColumn(
                name: "CreatedByUserId",
                table: "Tasks");

            migrationBuilder.DropColumn(
                name: "UserId",
                table: "Snoozes");

            migrationBuilder.DropColumn(
                name: "InChargeUserId",
                table: "People");

            migrationBuilder.DropColumn(
                name: "InChargeUserId",
                table: "Companies");

            migrationBuilder.DropColumn(
                name: "TodayShowsEverybody",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "ByUserId",
                table: "Activities");

            // One per company or person again: the newest of each stays.
            migrationBuilder.Sql(
                """
                DELETE FROM "Snoozes" AS s USING "Snoozes" AS newer
                WHERE (newer."CompanyId" = s."CompanyId" OR newer."PersonId" = s."PersonId")
                    AND (newer."SnoozedUtc", newer."Id") > (s."SnoozedUtc", s."Id")
                """);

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
        }
    }
}
