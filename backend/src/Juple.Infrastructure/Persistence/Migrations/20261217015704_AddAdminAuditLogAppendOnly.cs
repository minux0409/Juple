using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Juple.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAdminAuditLogAppendOnly : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Audit records can never be changed; they are deleted only by the retention purge, which says so in its session. Inserts
            // are unaffected, also by an API revision that predates the trigger. This guards against application bugs and ad-hoc
            // statements, not against a database administrator.
            migrationBuilder.Sql(
                """
                EXEC(N'CREATE TRIGGER [admin].[TR_AdminAuditLogs_AppendOnly] ON [admin].[AdminAuditLogs] AFTER UPDATE, DELETE AS
                BEGIN
                    SET NOCOUNT ON;
                    IF NOT EXISTS (SELECT 1 FROM deleted) RETURN;
                    IF EXISTS (SELECT 1 FROM inserted) OR ISNULL(CAST(SESSION_CONTEXT(N''juple.audit_purge'') AS int), 0) <> 1
                        THROW 51200, ''Admin audit records are append-only.'', 1;
                END');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder) =>
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS [admin].[TR_AdminAuditLogs_AppendOnly];");
    }
}
