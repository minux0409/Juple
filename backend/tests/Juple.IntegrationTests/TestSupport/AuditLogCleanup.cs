using Juple.Domain.Admin;
using Juple.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Juple.IntegrationTests.TestSupport;

/// <summary>Test cleanup only: audit records are append-only, so a delete has to say it is a purge, as the retention Job does.</summary>
internal static class AuditLogCleanup
{
    public static async Task PurgeAsync(this IQueryable<AdminAuditLog> logs, JupleDbContext db)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlRawAsync("EXEC sys.sp_set_session_context @key = N'juple.audit_purge', @value = 1;");
        try
        {
            await logs.ExecuteDeleteAsync();
            await transaction.CommitAsync();
        }
        finally
        {
            await db.Database.ExecuteSqlRawAsync("EXEC sys.sp_set_session_context @key = N'juple.audit_purge', @value = NULL;");
        }
    }
}
