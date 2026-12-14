using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Juple.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAppleNotificationReview : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ReviewResolution",
                schema: "identity",
                table: "ProviderEvents",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ReviewResolvedAtUtc",
                schema: "identity",
                table: "ProviderEvents",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "ReviewUserId",
                schema: "identity",
                table: "ProviderEvents",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProviderEvents_ReviewUserId",
                schema: "identity",
                table: "ProviderEvents",
                column: "ReviewUserId",
                filter: "[ReviewUserId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ProviderEvents_ReviewUserId",
                schema: "identity",
                table: "ProviderEvents");

            migrationBuilder.DropColumn(
                name: "ReviewResolution",
                schema: "identity",
                table: "ProviderEvents");

            migrationBuilder.DropColumn(
                name: "ReviewResolvedAtUtc",
                schema: "identity",
                table: "ProviderEvents");

            migrationBuilder.DropColumn(
                name: "ReviewUserId",
                schema: "identity",
                table: "ProviderEvents");
        }
    }
}
