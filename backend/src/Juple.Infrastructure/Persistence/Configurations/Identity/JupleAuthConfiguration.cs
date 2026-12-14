using Juple.Domain.Identity;
using Juple.Domain.Users;
using Juple.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Juple.Infrastructure.Persistence.Configurations.Identity;

public sealed class SocialIdentityConfiguration : IEntityTypeConfiguration<SocialIdentity>
{
    public void Configure(EntityTypeBuilder<SocialIdentity> builder)
    {
        builder.ToTable("SocialIdentities", "identity");
        builder.HasKey(identity => identity.Id);
        builder.Property(identity => identity.Id).ValueGeneratedOnAdd().UseIdentityColumn();
        builder.Property(identity => identity.Provider).HasColumnType("tinyint").IsRequired();
        // A provider subject is an opaque, case-sensitive identifier: the database must never treat two that differ by case as one.
        builder.Property(identity => identity.Subject).HasMaxLength(SocialIdentity.SubjectMaxLength).UseCollation("Latin1_General_100_BIN2").IsRequired();
        builder.Property(identity => identity.Email).HasMaxLength(SocialIdentity.EmailMaxLength);
        builder.HasIndex(identity => new { identity.Provider, identity.Subject }).IsUnique().HasDatabaseName("UX_SocialIdentities_Provider_Subject");
        // One sign-in provider per account (no linking or merging) - a product policy, not a technical limit.
        builder.HasIndex(identity => identity.UserId).IsUnique().HasDatabaseName("UX_SocialIdentities_UserId");
        builder.HasOne<User>().WithMany().HasForeignKey(identity => identity.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class ProviderTokenConfiguration : IEntityTypeConfiguration<ProviderToken>
{
    public void Configure(EntityTypeBuilder<ProviderToken> builder)
    {
        builder.ToTable("ProviderTokens", "identity");
        builder.HasKey(token => token.Id);
        builder.Property(token => token.Id).ValueGeneratedOnAdd().UseIdentityColumn();
        builder.Property(token => token.Provider).HasColumnType("tinyint").IsRequired();
        builder.Property(token => token.ClientId).HasMaxLength(ProviderToken.ClientIdMaxLength).IsRequired();
        builder.Property(token => token.SealedRefreshToken).HasColumnType("varbinary(2048)").IsRequired();
        builder.HasIndex(token => new { token.SocialIdentityId, token.ClientId }).IsUnique()
            .HasFilter("[SocialIdentityId] IS NOT NULL").HasDatabaseName("UX_ProviderTokens_SocialIdentityId_ClientId");
        builder.HasIndex(token => token.RevocationRequestedAtUtc)
            .HasFilter("[RevocationRequestedAtUtc] IS NOT NULL").HasDatabaseName("IX_ProviderTokens_RevocationRequested");
        builder.HasOne<SocialIdentity>().WithMany().HasForeignKey(token => token.SocialIdentityId).OnDelete(DeleteBehavior.NoAction);
        builder.Property(token => token.SubjectHash).HasColumnType("binary(32)");
        builder.Property(token => token.LastRevocationErrorCode).HasMaxLength(ProviderToken.ErrorCodeMaxLength);
        builder.HasIndex(token => token.SubjectHash).HasFilter("[SubjectHash] IS NOT NULL").HasDatabaseName("IX_ProviderTokens_SubjectHash");
    }
}

public sealed class AuthFlowConfiguration : IEntityTypeConfiguration<AuthFlow>
{
    public void Configure(EntityTypeBuilder<AuthFlow> builder)
    {
        builder.ToTable("AuthFlows", "identity");
        builder.HasKey(flow => flow.Id);
        builder.Property(flow => flow.Id).ValueGeneratedOnAdd().UseIdentityColumn();
        builder.Property(flow => flow.Kind).HasColumnType("tinyint").IsRequired();
        builder.Property(flow => flow.KeyHash).HasColumnType($"binary({AuthFlow.HashLength})").IsRequired();
        builder.Property(flow => flow.Provider).HasColumnType("tinyint");
        builder.Property(flow => flow.BinderHash).HasColumnType($"binary({AuthFlow.HashLength})");
        builder.Property(flow => flow.Nonce).HasMaxLength(AuthFlow.NonceMaxLength);
        builder.Property(flow => flow.AuthorizeQuery).HasMaxLength(AuthFlow.AuthorizeQueryMaxLength);
        builder.Property(flow => flow.TicketHash).HasColumnType($"binary({AuthFlow.HashLength})");
        builder.Property(flow => flow.Failure).HasMaxLength(AuthFlow.FailureMaxLength);
        builder.Property(flow => flow.Purpose).HasColumnType("tinyint");
        builder.HasIndex(flow => flow.KeyHash).IsUnique().HasDatabaseName("UX_AuthFlows_KeyHash");
        builder.HasIndex(flow => flow.TicketHash).IsUnique().HasFilter("[TicketHash] IS NOT NULL").HasDatabaseName("UX_AuthFlows_TicketHash");
        builder.HasIndex(flow => flow.ExpiresAtUtc).HasDatabaseName("IX_AuthFlows_ExpiresAtUtc");
    }
}

public sealed class ProviderEventConfiguration : IEntityTypeConfiguration<ProviderEvent>
{
    public void Configure(EntityTypeBuilder<ProviderEvent> builder)
    {
        builder.ToTable("ProviderEvents", "identity");
        builder.HasKey(providerEvent => providerEvent.Id);
        builder.Property(providerEvent => providerEvent.Id).ValueGeneratedOnAdd().UseIdentityColumn();
        builder.Property(providerEvent => providerEvent.Provider).HasColumnType("tinyint").IsRequired();
        builder.Property(providerEvent => providerEvent.EventId).HasMaxLength(ProviderEvent.EventIdMaxLength).UseCollation("Latin1_General_100_BIN2").IsRequired();
        builder.Property(providerEvent => providerEvent.Type).HasMaxLength(ProviderEvent.TypeMaxLength).IsRequired();
        builder.Property(providerEvent => providerEvent.Outcome).HasMaxLength(ProviderEvent.OutcomeMaxLength).IsRequired();
        builder.HasIndex(providerEvent => new { providerEvent.Provider, providerEvent.EventId }).IsUnique().HasDatabaseName("UX_ProviderEvents_Provider_EventId");
        builder.HasIndex(providerEvent => providerEvent.ReceivedAtUtc).HasDatabaseName("IX_ProviderEvents_ReceivedAtUtc");
        builder.Property(providerEvent => providerEvent.ReviewResolution).HasMaxLength(ProviderEvent.ResolutionMaxLength);
        builder.HasIndex(providerEvent => providerEvent.ReviewUserId)
            .HasFilter("[ReviewUserId] IS NOT NULL").HasDatabaseName("IX_ProviderEvents_ReviewUserId");
    }
}

public sealed class JupleOAuthClientConfiguration : IEntityTypeConfiguration<JupleOAuthClient>
{
    public void Configure(EntityTypeBuilder<JupleOAuthClient> builder) => builder.ToTable("OAuthClients", "identity");
}

public sealed class JupleOAuthSessionConfiguration : IEntityTypeConfiguration<JupleOAuthSession>
{
    public void Configure(EntityTypeBuilder<JupleOAuthSession> builder)
    {
        builder.ToTable("OAuthSessions", "identity");
        builder.HasIndex(session => session.ParentSessionId).HasFilter("[ParentSessionId] IS NOT NULL").HasDatabaseName("IX_OAuthSessions_ParentSessionId");
    }
}

public sealed class JupleOAuthScopeConfiguration : IEntityTypeConfiguration<JupleOAuthScope>
{
    public void Configure(EntityTypeBuilder<JupleOAuthScope> builder) => builder.ToTable("OAuthScopes", "identity");
}

public sealed class JupleOAuthTokenConfiguration : IEntityTypeConfiguration<JupleOAuthToken>
{
    public void Configure(EntityTypeBuilder<JupleOAuthToken> builder) => builder.ToTable("OAuthTokens", "identity");
}
