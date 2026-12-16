using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Juple.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAdminIdentities : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AdminIdentities",
                schema: "admin",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ObjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AdminIdentities", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AdminIdentities_Users_UserId",
                        column: x => x.UserId,
                        principalSchema: "users",
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AdminIdentities_UserId",
                schema: "admin",
                table: "AdminIdentities",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "UX_AdminIdentities_TenantId_ObjectId",
                schema: "admin",
                table: "AdminIdentities",
                columns: new[] { "TenantId", "ObjectId" },
                unique: true);

            // One-time copy of TODAY's mapping, so the Admin API (which no longer reads identity.ExternalIdentities) keeps accepting exactly the
            // operators it accepts now: for each user that already holds an admin grant, every Entra sign-in stored for that user. Exact
            // (tenant id, object id) values only - nothing is matched by email - and a Juple (Google / Apple) sign-in is never copied.
            migrationBuilder.Sql(@"
INSERT INTO [admin].[AdminIdentities] ([UserId], [TenantId], [ObjectId], [CreatedAtUtc])
SELECT e.[UserId], e.[TenantId], e.[ObjectId], TODATETIMEOFFSET(SYSUTCDATETIME(), '+00:00')
FROM [identity].[ExternalIdentities] e
WHERE e.[TenantId] <> '6a75706c-6500-4a75-9000-000000000001'
  AND EXISTS (SELECT 1 FROM [admin].[AdminUsers] a WHERE a.[UserId] = e.[UserId]);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AdminIdentities",
                schema: "admin");
        }
    }
}
