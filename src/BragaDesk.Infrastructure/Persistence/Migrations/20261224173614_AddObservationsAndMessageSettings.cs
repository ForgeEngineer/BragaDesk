using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BragaDesk.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddObservationsAndMessageSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Nobody has an observation yet, no template is "Use exactly as written", and every account gets the standard opt-out
            // sentence. Existing templates are not touched. Literals on purpose: they must not change when the code does.
            migrationBuilder.AddColumn<string>(
                name: "Observation",
                table: "People",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ObservationUsedUtc",
                table: "People",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ObservationUsedWith",
                table: "People",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ObservationWrittenUtc",
                table: "People",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "UseAsWritten",
                table: "MessageTemplates",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "Observation",
                table: "Companies",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ObservationUsedUtc",
                table: "Companies",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ObservationUsedWith",
                table: "Companies",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ObservationWrittenUtc",
                table: "Companies",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OptOutSentence",
                table: "Accounts",
                type: "character varying(300)",
                maxLength: 300,
                nullable: false,
                defaultValue: "Not interested? Reply \"no thanks\" and I won't write again.");

            migrationBuilder.AddColumn<string>(
                name: "Website",
                table: "Accounts",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WhatWeDo",
                table: "Accounts",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Observation",
                table: "People");

            migrationBuilder.DropColumn(
                name: "ObservationUsedUtc",
                table: "People");

            migrationBuilder.DropColumn(
                name: "ObservationUsedWith",
                table: "People");

            migrationBuilder.DropColumn(
                name: "ObservationWrittenUtc",
                table: "People");

            migrationBuilder.DropColumn(
                name: "UseAsWritten",
                table: "MessageTemplates");

            migrationBuilder.DropColumn(
                name: "Observation",
                table: "Companies");

            migrationBuilder.DropColumn(
                name: "ObservationUsedUtc",
                table: "Companies");

            migrationBuilder.DropColumn(
                name: "ObservationUsedWith",
                table: "Companies");

            migrationBuilder.DropColumn(
                name: "ObservationWrittenUtc",
                table: "Companies");

            migrationBuilder.DropColumn(
                name: "OptOutSentence",
                table: "Accounts");

            migrationBuilder.DropColumn(
                name: "Website",
                table: "Accounts");

            migrationBuilder.DropColumn(
                name: "WhatWeDo",
                table: "Accounts");
        }
    }
}
