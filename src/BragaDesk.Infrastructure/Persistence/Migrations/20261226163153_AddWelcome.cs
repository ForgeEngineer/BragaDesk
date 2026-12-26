using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BragaDesk.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddWelcome : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "CheckedUtc",
                table: "MessageTemplates",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "GettingStartedHiddenUtc",
                table: "AspNetUsers",
                type: "timestamp with time zone",
                nullable: true);

            // A template somebody already changed has been looked at.
            migrationBuilder.Sql("""UPDATE "MessageTemplates" SET "CheckedUtc" = "UpdatedUtc" WHERE "UpdatedUtc" > "CreatedUtc";""");

            migrationBuilder.AddColumn<DateTime>(
                name: "IntroductionSeenUtc",
                table: "AspNetUsers",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CheckedUtc",
                table: "MessageTemplates");

            migrationBuilder.DropColumn(
                name: "GettingStartedHiddenUtc",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "IntroductionSeenUtc",
                table: "AspNetUsers");
        }
    }
}
