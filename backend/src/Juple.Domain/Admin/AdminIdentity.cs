using Juple.Domain.Identity;

namespace Juple.Domain.Admin;

/// <summary>
/// The Entra sign-in (tenant id + object id) an operator uses for the Admin Web, mapped to the internal Juple user that holds the admin
/// grant. The Admin API resolves an operator ONLY through this table - never through <c>identity.ExternalIdentities</c>, which is the
/// customer sign-in - so the customer sign-in and the operator sign-in are independent: changing or ending one never changes the other.
/// Nothing here is matched by email or any other attribute, and no API creates a row: an operator creates it out of band
/// (infra/sql/admin, docs/admin.md). A Juple (Google / Apple) identity can never be an operator identity.
/// </summary>
public sealed class AdminIdentity
{
    private AdminIdentity()
    {
    }

    public AdminIdentity(long userId, Guid tenantId, Guid objectId, DateTimeOffset createdAtUtc)
    {
        if (tenantId == Guid.Empty || objectId == Guid.Empty)
        {
            throw new ArgumentException("An admin identity needs a tenant id and an object id.");
        }

        if (tenantId == JupleIdentity.TenantId)
        {
            throw new ArgumentException("A Juple (Google / Apple) sign-in can never be an admin identity.", nameof(tenantId));
        }

        UserId = userId;
        TenantId = tenantId;
        ObjectId = objectId;
        CreatedAtUtc = createdAtUtc;
    }

    public long Id { get; private set; }

    /// <summary>The internal Juple user (Users.Id) that holds the grant in admin.AdminUsers - the only source of admin authority.</summary>
    public long UserId { get; private set; }

    public Guid TenantId { get; private set; }

    public Guid ObjectId { get; private set; }

    public DateTimeOffset CreatedAtUtc { get; private set; }
}
