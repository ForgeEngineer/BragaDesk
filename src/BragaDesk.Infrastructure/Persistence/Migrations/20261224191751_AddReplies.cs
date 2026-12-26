using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BragaDesk.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddReplies : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "AnswersId",
                table: "SentEmails",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "BouncedUtc",
                table: "SentEmails",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ServerMessageId",
                table: "SentEmails",
                type: "character varying(320)",
                maxLength: 320,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "EmailFailedUtc",
                table: "People",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CheckProblem",
                table: "Mailboxes",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastCheckedUtc",
                table: "Mailboxes",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "EmailFailedUtc",
                table: "Companies",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsNoContact",
                table: "Activities",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "MailPositions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    MailboxId = table.Column<Guid>(type: "uuid", nullable: false),
                    Folder = table.Column<int>(type: "integer", nullable: false),
                    UidValidity = table.Column<long>(type: "bigint", nullable: false),
                    LastUid = table.Column<long>(type: "bigint", nullable: false),
                    CheckedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MailPositions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MailPositions_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MailPositions_Mailboxes_MailboxId",
                        column: x => x.MailboxId,
                        principalTable: "Mailboxes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ReceivedEmails",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    MessageKey = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    OccurredUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    FromName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    FromAddress = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: true),
                    Subject = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    References = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    NewText = table.Column<string>(type: "character varying(20000)", maxLength: 20000, nullable: false),
                    EarlierText = table.Column<string>(type: "character varying(20000)", maxLength: 20000, nullable: true),
                    Files = table.Column<string>(type: "jsonb", nullable: false),
                    IsCut = table.Column<bool>(type: "boolean", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uuid", nullable: true),
                    PersonId = table.Column<Guid>(type: "uuid", nullable: true),
                    SentEmailId = table.Column<Guid>(type: "uuid", nullable: true),
                    ActivityId = table.Column<Guid>(type: "uuid", nullable: true),
                    Question = table.Column<int>(type: "integer", nullable: true),
                    IsWrongAddress = table.Column<bool>(type: "boolean", nullable: false),
                    Refusal = table.Column<int>(type: "integer", nullable: false),
                    OptedOutCompanyId = table.Column<Guid>(type: "uuid", nullable: true),
                    OptedOutPersonId = table.Column<Guid>(type: "uuid", nullable: true),
                    ClosedTaskIds = table.Column<Guid[]>(type: "uuid[]", nullable: false),
                    OptedOutUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    OptOutUndoneUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    SeenUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ErasedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReceivedEmails", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ReceivedEmails_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ReceivedEmails_Activities_ActivityId",
                        column: x => x.ActivityId,
                        principalTable: "Activities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ReceivedEmails_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ReceivedEmails_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ReceivedEmails_People_PersonId",
                        column: x => x.PersonId,
                        principalTable: "People",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ReceivedEmails_SentEmails_SentEmailId",
                        column: x => x.SentEmailId,
                        principalTable: "SentEmails",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SentEmails_AnswersId",
                table: "SentEmails",
                column: "AnswersId");

            migrationBuilder.CreateIndex(
                name: "IX_MailPositions_AccountId",
                table: "MailPositions",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_MailPositions_MailboxId_Folder",
                table: "MailPositions",
                columns: new[] { "MailboxId", "Folder" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ReceivedEmails_AccountId",
                table: "ReceivedEmails",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_ReceivedEmails_ActivityId",
                table: "ReceivedEmails",
                column: "ActivityId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ReceivedEmails_CompanyId",
                table: "ReceivedEmails",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_ReceivedEmails_News",
                table: "ReceivedEmails",
                column: "UserId",
                filter: "\"SeenUtc\" IS NULL OR \"Question\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ReceivedEmails_PersonId",
                table: "ReceivedEmails",
                column: "PersonId");

            migrationBuilder.CreateIndex(
                name: "IX_ReceivedEmails_SentEmailId",
                table: "ReceivedEmails",
                column: "SentEmailId");

            migrationBuilder.CreateIndex(
                name: "IX_ReceivedEmails_UserId_MessageKey",
                table: "ReceivedEmails",
                columns: new[] { "UserId", "MessageKey" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_SentEmails_ReceivedEmails_AnswersId",
                table: "SentEmails",
                column: "AnswersId",
                principalTable: "ReceivedEmails",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_SentEmails_ReceivedEmails_AnswersId",
                table: "SentEmails");

            migrationBuilder.DropTable(
                name: "MailPositions");

            migrationBuilder.DropTable(
                name: "ReceivedEmails");

            migrationBuilder.DropIndex(
                name: "IX_SentEmails_AnswersId",
                table: "SentEmails");

            migrationBuilder.DropColumn(
                name: "AnswersId",
                table: "SentEmails");

            migrationBuilder.DropColumn(
                name: "BouncedUtc",
                table: "SentEmails");

            migrationBuilder.DropColumn(
                name: "ServerMessageId",
                table: "SentEmails");

            migrationBuilder.DropColumn(
                name: "EmailFailedUtc",
                table: "People");

            migrationBuilder.DropColumn(
                name: "CheckProblem",
                table: "Mailboxes");

            migrationBuilder.DropColumn(
                name: "LastCheckedUtc",
                table: "Mailboxes");

            migrationBuilder.DropColumn(
                name: "EmailFailedUtc",
                table: "Companies");

            migrationBuilder.DropColumn(
                name: "IsNoContact",
                table: "Activities");
        }
    }
}
