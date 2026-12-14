using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Juple.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAppleLifecycleAndMemberDeletion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "EmailEventAtUtc",
                schema: "identity",
                table: "SocialIdentities",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "EmailForwardingDisabled",
                schema: "identity",
                table: "SocialIdentities",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ProviderAccountDeletedAtUtc",
                schema: "identity",
                table: "SocialIdentities",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LastRevocationErrorCode",
                schema: "identity",
                table: "ProviderTokens",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "NextRevocationAttemptAtUtc",
                schema: "identity",
                table: "ProviderTokens",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "RevocationAbandonedAtUtc",
                schema: "identity",
                table: "ProviderTokens",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RevocationAttemptCount",
                schema: "identity",
                table: "ProviderTokens",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<byte[]>(
                name: "SubjectHash",
                schema: "identity",
                table: "ProviderTokens",
                type: "binary(32)",
                nullable: true);

            migrationBuilder.AddColumn<byte>(
                name: "Purpose",
                schema: "identity",
                table: "AuthFlows",
                type: "tinyint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "MemberDeletionRequests",
                schema: "admin",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TargetUserId = table.Column<long>(type: "bigint", nullable: false),
                    RequestedByAdminUserId = table.Column<long>(type: "bigint", nullable: false),
                    Reference = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    CodeHash = table.Column<byte[]>(type: "binary(32)", nullable: false),
                    FailedAttempts = table.Column<int>(type: "int", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ExpiresAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CompletedByAdminUserId = table.Column<long>(type: "bigint", nullable: true),
                    CompletedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MemberDeletionRequests", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ProviderEvents",
                schema: "identity",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Provider = table.Column<byte>(type: "tinyint", nullable: false),
                    EventId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Type = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    EventAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ReceivedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Outcome = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProviderEvents", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ProviderTokens_SubjectHash",
                schema: "identity",
                table: "ProviderTokens",
                column: "SubjectHash",
                filter: "[SubjectHash] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_MemberDeletionRequests_TargetUserId",
                schema: "admin",
                table: "MemberDeletionRequests",
                column: "TargetUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ProviderEvents_ReceivedAtUtc",
                schema: "identity",
                table: "ProviderEvents",
                column: "ReceivedAtUtc");

            migrationBuilder.CreateIndex(
                name: "UX_ProviderEvents_Provider_EventId",
                schema: "identity",
                table: "ProviderEvents",
                columns: new[] { "Provider", "EventId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MemberDeletionRequests",
                schema: "admin");

            migrationBuilder.DropTable(
                name: "ProviderEvents",
                schema: "identity");

            migrationBuilder.DropIndex(
                name: "IX_ProviderTokens_SubjectHash",
                schema: "identity",
                table: "ProviderTokens");

            migrationBuilder.DropColumn(
                name: "EmailEventAtUtc",
                schema: "identity",
                table: "SocialIdentities");

            migrationBuilder.DropColumn(
                name: "EmailForwardingDisabled",
                schema: "identity",
                table: "SocialIdentities");

            migrationBuilder.DropColumn(
                name: "ProviderAccountDeletedAtUtc",
                schema: "identity",
                table: "SocialIdentities");

            migrationBuilder.DropColumn(
                name: "LastRevocationErrorCode",
                schema: "identity",
                table: "ProviderTokens");

            migrationBuilder.DropColumn(
                name: "NextRevocationAttemptAtUtc",
                schema: "identity",
                table: "ProviderTokens");

            migrationBuilder.DropColumn(
                name: "RevocationAbandonedAtUtc",
                schema: "identity",
                table: "ProviderTokens");

            migrationBuilder.DropColumn(
                name: "RevocationAttemptCount",
                schema: "identity",
                table: "ProviderTokens");

            migrationBuilder.DropColumn(
                name: "SubjectHash",
                schema: "identity",
                table: "ProviderTokens");

            migrationBuilder.DropColumn(
                name: "Purpose",
                schema: "identity",
                table: "AuthFlows");
        }
    }
}
