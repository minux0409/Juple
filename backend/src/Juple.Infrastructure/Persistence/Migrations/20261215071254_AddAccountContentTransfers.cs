using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Juple.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAccountContentTransfers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AccountContentTransferChanges",
                schema: "users",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TransferId = table.Column<long>(type: "bigint", nullable: false),
                    TableName = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    RowId = table.Column<long>(type: "bigint", nullable: false),
                    ColumnName = table.Column<string>(type: "varchar(48)", unicode: false, maxLength: 48, nullable: false),
                    Kind = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false),
                    PreviousValue = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    NewValue = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AccountContentTransferChanges", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AccountContentTransfers",
                schema: "users",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SourceUserId = table.Column<long>(type: "bigint", nullable: false),
                    SourcePublicCode = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: false),
                    TargetUserId = table.Column<long>(type: "bigint", nullable: false),
                    TargetPublicCode = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: false),
                    Status = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false),
                    OperatorNote = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    PlanHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true),
                    SourceRestrictedByTransfer = table.Column<bool>(type: "bit", nullable: false),
                    StartedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    LeaseExpiresAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CompletedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    FailureCode = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true),
                    SummaryJson = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AccountContentTransfers", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AccountContentTransferChanges_Transfer_Kind_Table",
                schema: "users",
                table: "AccountContentTransferChanges",
                columns: new[] { "TransferId", "Kind", "TableName" });

            migrationBuilder.CreateIndex(
                name: "UX_AccountContentTransfers_Source_Active",
                schema: "users",
                table: "AccountContentTransfers",
                column: "SourceUserId",
                unique: true,
                filter: "[Status] IN ('Running', 'Completed')");

            migrationBuilder.CreateIndex(
                name: "UX_AccountContentTransfers_Target_Active",
                schema: "users",
                table: "AccountContentTransfers",
                column: "TargetUserId",
                unique: true,
                filter: "[Status] IN ('Running', 'Completed')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AccountContentTransferChanges",
                schema: "users");

            migrationBuilder.DropTable(
                name: "AccountContentTransfers",
                schema: "users");
        }
    }
}
