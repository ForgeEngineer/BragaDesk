using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BragaDesk.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPrimaryContactAndProposalUrl : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsPrimaryContact",
                table: "People",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "ProposalUrl",
                table: "Deals",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "UX_People_CompanyId_PrimaryContact",
                table: "People",
                column: "CompanyId",
                unique: true,
                filter: "\"IsPrimaryContact\" AND NOT \"IsDeleted\"");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UX_People_CompanyId_PrimaryContact",
                table: "People");

            migrationBuilder.DropColumn(
                name: "IsPrimaryContact",
                table: "People");

            migrationBuilder.DropColumn(
                name: "ProposalUrl",
                table: "Deals");
        }
    }
}
