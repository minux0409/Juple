using System.Data;
using System.Globalization;
using Juple.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Juple.Infrastructure.Users.ContentTransfer;

/// <summary>
/// One SQL Server application lock per account, owned by the database SESSION of the given context. Every changing request holds it SHARED
/// for as long as it runs; an operator-run Execute / Rollback / Recover takes it EXCLUSIVE for both accounts, so it starts only after the
/// requests already running have finished and nothing new starts until it is done. The server releases it by itself when the session ends,
/// so a dead process leaves nothing behind. The context's connection stays open while a lease lives, which puts the lock, the queries and the
/// transactions on one session: if that session is lost, the work on it is lost with the lock.
/// </summary>
public sealed class AccountWriteLease : IAsyncDisposable
{
    private readonly JupleDbContext _db;
    private readonly List<long> _held = [];

    private AccountWriteLease(JupleDbContext db) => _db = db;

    private static string Resource(long userId) => "juple-account-writes:" + userId.ToString(CultureInfo.InvariantCulture);

    /// <summary>All of the accounts' locks, or null (and none of them) when they were not granted within the timeout.</summary>
    public static async Task<AccountWriteLease?> TryAcquireAsync(
        JupleDbContext db, IEnumerable<long> userIds, bool exclusive, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        await db.Database.OpenConnectionAsync(cancellationToken);
        var lease = new AccountWriteLease(db);
        var previousCommandTimeout = db.Database.GetCommandTimeout();
        try
        {
            db.Database.SetCommandTimeout((int)timeout.TotalSeconds + 30);
            // Always in the same order, so two holders cannot wait on each other.
            foreach (var userId in userIds.Distinct().Order())
            {
                var result = new SqlParameter("@r", SqlDbType.Int) { Direction = ParameterDirection.Output };
                await db.Database.ExecuteSqlRawAsync(
                    "EXEC @r = sp_getapplock @Resource = @res, @LockMode = @mode, @LockOwner = 'Session', @LockTimeout = @ms",
                    [result, new SqlParameter("@res", Resource(userId)), new SqlParameter("@mode", exclusive ? "Exclusive" : "Shared"), new SqlParameter("@ms", (int)timeout.TotalMilliseconds)],
                    cancellationToken);
                if ((int)result.Value < 0)
                {
                    await lease.DisposeAsync();
                    return null;
                }

                lease._held.Add(userId);
            }

            return lease;
        }
        catch
        {
            await lease.DisposeAsync();
            throw;
        }
        finally
        {
            db.Database.SetCommandTimeout(previousCommandTimeout);
        }
    }

    /// <summary>True only when this session still holds every one of the accounts exclusively.</summary>
    public static async Task<bool> HoldsExclusiveAsync(JupleDbContext db, IEnumerable<long> userIds, CancellationToken cancellationToken)
    {
        foreach (var userId in userIds)
        {
            var mode = (await db.Database.SqlQueryRaw<string>(
                "SELECT APPLOCK_MODE('public', @res, 'Session') AS Value", new SqlParameter("@res", Resource(userId))).ToListAsync(cancellationToken)).Single();
            if (mode != "Exclusive")
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>True when this session holds the account's lock: a transfer is then waiting for this change, not running beside it.</summary>
    public static async Task<bool> HoldsAsync(JupleDbContext db, long userId, CancellationToken cancellationToken) =>
        (await db.Database.SqlQueryRaw<string>(
            "SELECT APPLOCK_MODE('public', @res, 'Session') AS Value", new SqlParameter("@res", Resource(userId))).ToListAsync(cancellationToken)).Single() != "NoLock";

    /// <summary>True while another session holds the account exclusively (a rollback or a transfer at work).</summary>
    public static async Task<bool> IsHeldExclusivelyElsewhereAsync(JupleDbContext db, long userId, CancellationToken cancellationToken) =>
        (await db.Database.SqlQueryRaw<int>(
            "SELECT APPLOCK_TEST('public', @res, 'Shared', 'Session') AS Value", new SqlParameter("@res", Resource(userId))).ToListAsync(cancellationToken)).Single() == 0;

    public async ValueTask DisposeAsync()
    {
        try
        {
            foreach (var userId in _held)
            {
                await _db.Database.ExecuteSqlRawAsync(
                    "EXEC sp_releaseapplock @Resource = @res, @LockOwner = 'Session'", [new SqlParameter("@res", Resource(userId))], CancellationToken.None);
            }
        }
        catch (Exception exception) when (exception is SqlException or InvalidOperationException)
        {
            // A connection that could not release must not go back into the pool still holding the lock.
            SqlConnection.ClearPool((SqlConnection)_db.Database.GetDbConnection());
        }
        finally
        {
            _held.Clear();
            await _db.Database.CloseConnectionAsync();
        }
    }
}
