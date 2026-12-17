using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Juple.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddLegalRetention : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "retention");

            migrationBuilder.AddColumn<bool>(
                name: "IsConsumerDispute",
                schema: "support",
                table: "SupportInquiries",
                type: "bit",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "StoreOrderReference",
                schema: "billing",
                table: "StorePurchases",
                type: "varchar(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "LegalHolds",
                schema: "retention",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    RecordType = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    RecordId = table.Column<long>(type: "bigint", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    CreatedByAdminUserId = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ReleasedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ReleasedByAdminUserId = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LegalHolds", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "LegalRecords",
                schema: "retention",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Category = table.Column<byte>(type: "tinyint", nullable: false),
                    SourceType = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    SourceId = table.Column<long>(type: "bigint", nullable: false),
                    SubjectPublicCode = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    PayloadJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RetainUntilUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LegalRecords", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "UX_LegalHolds_OpenRecord",
                schema: "retention",
                table: "LegalHolds",
                columns: new[] { "RecordType", "RecordId" },
                unique: true,
                filter: "[ReleasedAtUtc] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_LegalRecords_RetainUntilUtc",
                schema: "retention",
                table: "LegalRecords",
                column: "RetainUntilUtc");

            migrationBuilder.CreateIndex(
                name: "IX_LegalRecords_SubjectPublicCode",
                schema: "retention",
                table: "LegalRecords",
                column: "SubjectPublicCode");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LegalHolds",
                schema: "retention");

            migrationBuilder.DropTable(
                name: "LegalRecords",
                schema: "retention");

            migrationBuilder.DropColumn(
                name: "IsConsumerDispute",
                schema: "support",
                table: "SupportInquiries");

            migrationBuilder.DropColumn(
                name: "StoreOrderReference",
                schema: "billing",
                table: "StorePurchases");
        }
    }
}
