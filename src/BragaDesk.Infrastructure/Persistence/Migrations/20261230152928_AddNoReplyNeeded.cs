using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BragaDesk.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddNoReplyNeeded : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "NoReplyNeededByUserId",
                table: "Activities",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "NoReplyNeededUtc",
                table: "Activities",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Activities_NoReplyNeededByUserId",
                table: "Activities",
                column: "NoReplyNeededByUserId");

            migrationBuilder.AddForeignKey(
                name: "FK_Activities_AspNetUsers_NoReplyNeededByUserId",
                table: "Activities",
                column: "NoReplyNeededByUserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Activities_AspNetUsers_NoReplyNeededByUserId",
                table: "Activities");

            migrationBuilder.DropIndex(
                name: "IX_Activities_NoReplyNeededByUserId",
                table: "Activities");

            migrationBuilder.DropColumn(
                name: "NoReplyNeededByUserId",
                table: "Activities");

            migrationBuilder.DropColumn(
                name: "NoReplyNeededUtc",
                table: "Activities");
        }
    }
}
