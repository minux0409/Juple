using System.Security.Claims;
using Juple.Api.Authentication;
using Juple.Application.Admin;
using Juple.Domain.Admin;
using Juple.Domain.Identity;
using Juple.Domain.Users;
using Juple.Infrastructure.Admin;
using Juple.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Juple.IntegrationTests.Admin;

/// <summary>
/// The operator's identity mapping (admin.AdminIdentities), the migration that copies today's mapping, and the four operator procedures that
/// hand the Admin Owner role to a new account (infra/sql/admin) - run exactly as written against a freshly migrated database of their own.
/// </summary>
public sealed class AdminIdentityHandoverTests : IAsyncLifetime
{
    private static readonly Guid EntraTenant = Guid.NewGuid();
    private string _connectionString = null!;

    public async Task InitializeAsync()
    {
        var builder = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("ConnectionStrings__JupleDatabase")
            ?? throw new InvalidOperationException("ConnectionStrings__JupleDatabase must be set."));
        builder.InitialCatalog = $"{builder.InitialCatalog}_AdminHandover_{Guid.NewGuid():N}";
        _connectionString = builder.ConnectionString;
        await using var db = NewContext();
        await db.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        await using var db = NewContext();
        await db.Database.EnsureDeletedAsync();
    }

    private JupleDbContext NewContext() => new(new DbContextOptionsBuilder<JupleDbContext>().UseSqlServer(_connectionString).Options);

    private sealed record Handover(User Old, User New, Guid OldObject, Guid CustomerObject, User Customer);

    /// <summary>The PROD shape: the old account is an Entra member who is the Owner (with its operator identity); the new one is a Google account.</summary>
    private async Task<Handover> SeedAsync(JupleDbContext? existing = null)
    {
        await using var owned = existing is null ? NewContext() : null;
        var db = existing ?? owned!;
        var now = DateTimeOffset.UtcNow;
        var old = new User("ko-KR", "Asia/Seoul", null, now, now);
        var @new = new User("ko-KR", "Asia/Seoul", null, now, now);
        var customer = new User("en-US", "UTC", null, now, now);
        db.Users.AddRange(old, @new, customer);
        await db.SaveChangesAsync();
        var oldObject = Guid.NewGuid();
        var customerObject = Guid.NewGuid();
        db.ExternalIdentities.AddRange(
            new ExternalIdentity(old.Id, EntraTenant, oldObject, now),
            new ExternalIdentity(customer.Id, EntraTenant, customerObject, now),
            new ExternalIdentity(@new.Id, JupleIdentity.TenantId, Guid.NewGuid(), now));
        db.SocialIdentities.Add(new SocialIdentity(@new.Id, IdentityProvider.Google, "s-" + Guid.NewGuid().ToString("N"), null, now));
        db.AdminUsers.Add(new AdminUser(old.Id, AdminRole.Owner, null, now));
        db.AdminIdentities.Add(new AdminIdentity(old.Id, EntraTenant, oldObject, now));
        await db.SaveChangesAsync();
        return new Handover(old, @new, oldObject, customerObject, customer);
    }

    private async Task RunAsync(string script, params (string Name, string Value)[] variables)
    {
        var text = await File.ReadAllTextAsync(ScriptPath(script));
        foreach (var (name, value) in variables)
        {
            // Exactly what sqlcmd does with -v Name=Value: a textual substitution.
            text = text.Replace($"$({name})", value.Replace("'", "''", StringComparison.Ordinal), StringComparison.Ordinal);
        }

        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = text;
        await command.ExecuteNonQueryAsync();
    }

    private Task Run(string script, string from, string to) => RunAsync(script, ("FromJupleId", from), ("ToJupleId", to));

    private static string ScriptPath(string name)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "infra", "sql", "admin", name);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException(name);
    }

    private async Task<long?> AuthorizedUserAsync(Guid tenant, Guid objectId)
    {
        await using var db = NewContext();
        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        var handler = new ActiveAdminAuthorizationHandler(new AdminIdentityStore(db), new AdminAccessStore(db), accessor);
        var user = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("http://schemas.microsoft.com/identity/claims/tenantid", tenant.ToString()), new Claim("http://schemas.microsoft.com/identity/claims/objectidentifier", objectId.ToString())], "test"));
        var context = new AuthorizationHandlerContext([new ActiveAdminRequirement()], user, null);
        await handler.HandleAsync(context);
        return context.HasSucceeded ? AdminRequestContext.GetRequired(accessor.HttpContext!).UserId : null;
    }

    [Fact]
    public async Task TheMigrationCopiesTodaysOperatorMapping_ExactlyAndNothingElse()
    {
        await using var db = NewContext();
        // The database as it was before this change: no operator identity table.
        await db.Database.ExecuteSqlRawAsync("DROP TABLE admin.AdminIdentities");
        await db.Database.ExecuteSqlRawAsync("DELETE FROM [__EFMigrationsHistory] WHERE MigrationId LIKE '%[_]AddAdminIdentities'");
        var now = DateTimeOffset.UtcNow;
        var @operator = new User("ko-KR", "Asia/Seoul", null, now, now);
        var customer = new User("en-US", "UTC", null, now, now);
        var operatorWithoutSignIn = new User("en-US", "UTC", null, now, now);
        db.Users.AddRange(@operator, customer, operatorWithoutSignIn);
        await db.SaveChangesAsync();
        var operatorObject = Guid.NewGuid();
        db.ExternalIdentities.AddRange(
            new ExternalIdentity(@operator.Id, EntraTenant, operatorObject, now),
            new ExternalIdentity(@operator.Id, JupleIdentity.TenantId, Guid.NewGuid(), now),   // an operator who also has a Google sign-in: never copied
            new ExternalIdentity(customer.Id, EntraTenant, Guid.NewGuid(), now));
        db.AdminUsers.AddRange(new AdminUser(@operator.Id, AdminRole.Owner, null, now), new AdminUser(operatorWithoutSignIn.Id, AdminRole.Admin, null, now));
        await db.SaveChangesAsync();

        await db.Database.MigrateAsync();

        var row = Assert.Single(await NewContext().AdminIdentities.AsNoTracking().ToListAsync());
        Assert.Equal((@operator.Id, EntraTenant, operatorObject), (row.UserId, row.TenantId, row.ObjectId));
    }

    [Fact]
    public async Task OnlyARegisteredOperatorIdentityAuthorizes_AndTheCustomerIdentityNeverDoes()
    {
        var seed = await SeedAsync();

        Assert.Equal(seed.Old.Id, await AuthorizedUserAsync(EntraTenant, seed.OldObject));
        // A customer's Entra sign-in, a registered object in the wrong tenant and a Juple identity: no.
        Assert.Null(await AuthorizedUserAsync(EntraTenant, seed.CustomerObject));
        Assert.Null(await AuthorizedUserAsync(Guid.NewGuid(), seed.OldObject));
        Assert.Null(await AuthorizedUserAsync(JupleIdentity.TenantId, seed.OldObject));

        // No fallback: the customer sign-in of a user holding an ACTIVE grant is not enough once the operator mapping is gone.
        await using (var db = NewContext())
        {
            await db.Database.ExecuteSqlRawAsync("DELETE FROM admin.AdminIdentities");
        }

        Assert.Null(await AuthorizedUserAsync(EntraTenant, seed.OldObject));
        Assert.True(await NewContext().AdminUsers.AnyAsync(grant => grant.UserId == seed.Old.Id && grant.IsActive));

        // A deactivated grant stops a registered identity.
        await using (var db = NewContext())
        {
            db.AdminIdentities.Add(new AdminIdentity(seed.Old.Id, EntraTenant, seed.OldObject, DateTimeOffset.UtcNow));
            await db.SaveChangesAsync();
            Assert.Equal(seed.Old.Id, await AuthorizedUserAsync(EntraTenant, seed.OldObject));
            await db.Database.ExecuteSqlRawAsync("UPDATE admin.AdminUsers SET IsActive = 0");
        }

        Assert.Null(await AuthorizedUserAsync(EntraTenant, seed.OldObject));
    }

    [Fact]
    public async Task RegisteringAnOperatorIdentity_IsExactAndRefusesEveryUnsafeCase()
    {
        var seed = await SeedAsync();
        await ExecAsync("DELETE FROM admin.AdminIdentities");
        var oid = Guid.NewGuid();
        Task Register(string code, string tenant, string objectId) => RunAsync("register-admin-identity.sql", ("JupleId", code), ("TenantId", tenant), ("ObjectId", objectId));

        Assert.Equal(51141, (await Assert.ThrowsAsync<SqlException>(() => Register(seed.Old.PublicCode, "not-a-guid", oid.ToString()))).Number);
        Assert.Equal(51142, (await Assert.ThrowsAsync<SqlException>(() => Register(seed.Old.PublicCode, JupleIdentity.TenantId.ToString(), oid.ToString()))).Number);
        Assert.Equal(51143, (await Assert.ThrowsAsync<SqlException>(() => Register("ZZZZ2222", EntraTenant.ToString(), oid.ToString()))).Number);
        Assert.Equal(51144, (await Assert.ThrowsAsync<SqlException>(() => Register(seed.Customer.PublicCode, EntraTenant.ToString(), oid.ToString()))).Number);   // no grant
        Assert.Empty(await NewContext().AdminIdentities.ToListAsync());
        Assert.Null(await AuthorizedUserAsync(EntraTenant, oid));

        await Register("@" + seed.Old.PublicCode[..4].ToLowerInvariant() + "-" + seed.Old.PublicCode[4..], EntraTenant.ToString(), oid.ToString());
        Assert.Equal(seed.Old.Id, await AuthorizedUserAsync(EntraTenant, oid));
        await Register(seed.Old.PublicCode, EntraTenant.ToString(), oid.ToString());   // idempotent
        Assert.Single(await NewContext().AdminIdentities.ToListAsync());
        await ExecAsync($"INSERT INTO admin.AdminUsers (UserId, Role, IsActive, CreatedAtUtc, UpdatedAtUtc) VALUES ({seed.New.Id}, 'Admin', 1, SYSUTCDATETIME(), SYSUTCDATETIME())");
        Assert.Equal(51145, (await Assert.ThrowsAsync<SqlException>(() => Register(seed.New.PublicCode, EntraTenant.ToString(), oid.ToString()))).Number);   // already another account's
    }

    [Fact]
    public async Task AJupleIdentityCanNeverBeRegisteredAsAnOperatorIdentity()
    {
        var seed = await SeedAsync();

        Assert.Throws<ArgumentException>(() => new AdminIdentity(seed.Old.Id, JupleIdentity.TenantId, Guid.NewGuid(), DateTimeOffset.UtcNow));
        Assert.Throws<ArgumentException>(() => new AdminIdentity(seed.Old.Id, Guid.Empty, Guid.NewGuid(), DateTimeOffset.UtcNow));
        // One Entra sign-in maps to exactly one user.
        await using var db = NewContext();
        db.AdminIdentities.Add(new AdminIdentity(seed.New.Id, EntraTenant, seed.OldObject, DateTimeOffset.UtcNow));
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task TheHandoverIsOneTransaction_NeverCutsAccess_PreservesAuditRows_AndEveryStepCanBeRolledBack()
    {
        var seed = await SeedAsync();
        await using (var db = NewContext())
        {
            db.AdminAuditLogs.Add(new AdminAuditLog(seed.Old.Id, AdminAuditActions.SupportInquiryStatusChanged, AdminAuditTargets.SupportInquiry, "7", "Pending->InProgress", DateTimeOffset.UtcNow));
            await db.SaveChangesAsync();
        }

        var auditBefore = await AuditAsync();
        var externalBefore = await ExternalAsync();

        // Refusals change nothing.
        Assert.Equal(51101, (await Assert.ThrowsAsync<SqlException>(() => Run("switch-admin-identity.sql", "ZZZZ2222", seed.New.PublicCode))).Number);
        Assert.Equal(51102, (await Assert.ThrowsAsync<SqlException>(() => Run("switch-admin-identity.sql", seed.Old.PublicCode, seed.Old.PublicCode))).Number);
        Assert.Equal(51105, (await Assert.ThrowsAsync<SqlException>(() => Run("switch-admin-identity.sql", seed.Old.PublicCode, seed.Customer.PublicCode))).Number);   // not a Google / Apple account
        Assert.Equal(51103, (await Assert.ThrowsAsync<SqlException>(() => Run("switch-admin-identity.sql", seed.Customer.PublicCode, seed.New.PublicCode))).Number);   // no Owner grant
        Assert.Equal(seed.Old.Id, await AuthorizedUserAsync(EntraTenant, seed.OldObject));
        Assert.Single(await NewContext().AdminUsers.ToListAsync());

        // 1) The switch: the SAME Entra sign-in now authorizes the new account; the old grant is still active (no gap).
        await Run("switch-admin-identity.sql", seed.Old.PublicCode, seed.New.PublicCode);
        Assert.Equal(seed.New.Id, await AuthorizedUserAsync(EntraTenant, seed.OldObject));
        var grants = await NewContext().AdminUsers.AsNoTracking().ToListAsync();
        Assert.Equal(2, grants.Count);
        Assert.All(grants, grant => Assert.True(grant.IsActive && grant.Role == AdminRole.Owner));
        Assert.Equal(seed.Old.Id, grants.Single(grant => grant.UserId == seed.New.Id).GrantedByUserId);
        Assert.Equal(externalBefore, await ExternalAsync());   // the customer identities were not touched
        await Run("switch-admin-identity.sql", seed.Old.PublicCode, seed.New.PublicCode);   // idempotent
        Assert.Equal(2, await NewContext().AdminUsers.CountAsync());

        // 2) The old grant is removed only after that; never while an operator identity still maps to it, never the last Owner.
        await ExecAsync($"UPDATE admin.AdminIdentities SET UserId = {seed.Old.Id}");
        Assert.Equal(51112, (await Assert.ThrowsAsync<SqlException>(() => RunAsync("remove-admin-grant.sql", ("JupleId", seed.Old.PublicCode)))).Number);
        await ExecAsync($"UPDATE admin.AdminIdentities SET UserId = {seed.New.Id}");
        await RunAsync("remove-admin-grant.sql", ("JupleId", seed.Old.PublicCode));
        Assert.Equal(seed.New.Id, Assert.Single(await NewContext().AdminUsers.AsNoTracking().ToListAsync()).UserId);
        // The new account is now the only Owner: refused while it carries the operator identities, and refused as the last Owner even without them.
        Assert.Equal(51112, (await Assert.ThrowsAsync<SqlException>(() => RunAsync("remove-admin-grant.sql", ("JupleId", seed.New.PublicCode)))).Number);
        await ExecAsync($"UPDATE admin.AdminIdentities SET UserId = {seed.Old.Id}");
        Assert.Equal(51113, (await Assert.ThrowsAsync<SqlException>(() => RunAsync("remove-admin-grant.sql", ("JupleId", seed.New.PublicCode)))).Number);
        await ExecAsync($"UPDATE admin.AdminIdentities SET UserId = {seed.New.Id}");
        await RunAsync("remove-admin-grant.sql", ("JupleId", seed.Old.PublicCode));   // idempotent
        Assert.Equal(seed.New.Id, await AuthorizedUserAsync(EntraTenant, seed.OldObject));

        // 3) The finalize step moves ONLY the operator's Entra sign-in rows; the old account then owns no Entra sign-in.
        await Run("finalize-admin-identity-handover.sql", seed.Old.PublicCode, seed.New.PublicCode);
        await using (var db = NewContext())
        {
            Assert.Equal(seed.New.Id, (await db.ExternalIdentities.AsNoTracking().SingleAsync(identity => identity.ObjectId == seed.OldObject)).UserId);
            Assert.Equal(seed.Customer.Id, (await db.ExternalIdentities.AsNoTracking().SingleAsync(identity => identity.ObjectId == seed.CustomerObject)).UserId);
            Assert.Equal(2, await db.ExternalIdentities.CountAsync(identity => identity.UserId == seed.New.Id));   // its Juple one + the operator's
            Assert.False(await db.ExternalIdentities.AnyAsync(identity => identity.UserId == seed.Old.Id));
        }

        // The audit rows written by the old account never changed.
        Assert.Equal(auditBefore, await AuditAsync());

        // 4) The dedicated rollback restores everything, even after the old grant row was removed and the sign-in rows moved.
        await Run("rollback-admin-identity.sql", seed.Old.PublicCode, seed.New.PublicCode);
        Assert.Equal(seed.Old.Id, await AuthorizedUserAsync(EntraTenant, seed.OldObject));
        var restored = await NewContext().AdminUsers.AsNoTracking().ToListAsync();
        Assert.True(restored.Single(grant => grant.UserId == seed.Old.Id).IsActive);
        Assert.False(restored.Single(grant => grant.UserId == seed.New.Id).IsActive);
        Assert.Equal(externalBefore, await ExternalAsync());
        Assert.Equal(auditBefore, await AuditAsync());
        await Run("rollback-admin-identity.sql", seed.Old.PublicCode, seed.New.PublicCode);   // idempotent
        Assert.Equal(seed.Old.Id, await AuthorizedUserAsync(EntraTenant, seed.OldObject));

        // The handover can be repeated after a rollback: the new account's inactive row is reused, never duplicated.
        await Run("switch-admin-identity.sql", seed.Old.PublicCode, seed.New.PublicCode);
        Assert.Equal(seed.New.Id, await AuthorizedUserAsync(EntraTenant, seed.OldObject));
        var again = await NewContext().AdminUsers.AsNoTracking().ToListAsync();
        Assert.Equal(2, again.Count);
        Assert.True(again.Single(grant => grant.UserId == seed.New.Id).IsActive);
    }

    [Fact]
    public async Task FinalizeRefusesWhileTheOldAccountStillHoldsAGrant_AndTheOldAccountCanBeDeletedWithoutReachingTheOperatorIdentity()
    {
        var seed = await SeedAsync();
        await Run("switch-admin-identity.sql", seed.Old.PublicCode, seed.New.PublicCode);

        Assert.Equal(51123, (await Assert.ThrowsAsync<SqlException>(() => Run("finalize-admin-identity-handover.sql", seed.Old.PublicCode, seed.New.PublicCode))).Number);

        await RunAsync("remove-admin-grant.sql", ("JupleId", seed.Old.PublicCode));
        await Run("finalize-admin-identity-handover.sql", seed.Old.PublicCode, seed.New.PublicCode);

        // The old account is deleted the normal way: nothing of the operator's sign-in goes with it.
        await using (var db = NewContext())
        {
            await new Juple.Infrastructure.Users.DeleteAccount.AccountDeletionStore(db).DeleteAllDataAsync(seed.Old.Id, $"test/handover/{seed.Old.Id}/", DateTimeOffset.UtcNow);
        }

        Assert.Equal(seed.New.Id, await AuthorizedUserAsync(EntraTenant, seed.OldObject));
        Assert.True(await NewContext().ExternalIdentities.AnyAsync(identity => identity.ObjectId == seed.OldObject && identity.UserId == seed.New.Id));
    }

    private async Task ExecAsync(string sql)
    {
        await using var db = NewContext();
        await db.Database.ExecuteSqlRawAsync(sql);
    }

    private async Task<string> AuditAsync() =>
        string.Join(";", (await NewContext().AdminAuditLogs.AsNoTracking().OrderBy(log => log.Id).ToListAsync()).Select(log => $"{log.Id}:{log.AdminUserId}:{log.Action}:{log.TargetType}:{log.TargetId}:{log.Detail}:{log.CreatedAtUtc:O}"));

    private async Task<string> ExternalAsync() =>
        string.Join(";", (await NewContext().ExternalIdentities.AsNoTracking().OrderBy(identity => identity.Id).ToListAsync()).Select(identity => $"{identity.Id}:{identity.UserId}:{identity.TenantId}:{identity.ObjectId}"));
}
