using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Juple.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ScopeCollectionNameUniquenessToActive : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UX_Collections_UserId_NameNormalized",
                schema: "collections",
                table: "Collections");

            migrationBuilder.CreateIndex(
                name: "UX_Collections_UserId_NameNormalized",
                schema: "collections",
                table: "Collections",
                columns: new[] { "UserId", "NameNormalized" },
                unique: true,
                filter: "[DeletedAtUtc] IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UX_Collections_UserId_NameNormalized",
                schema: "collections",
                table: "Collections");

            migrationBuilder.CreateIndex(
                name: "UX_Collections_UserId_NameNormalized",
                schema: "collections",
                table: "Collections",
                columns: new[] { "UserId", "NameNormalized" },
                unique: true);
        }
    }
}
