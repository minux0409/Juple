using Juple.Domain.Admin;
using Juple.Domain.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Juple.Infrastructure.Persistence.Configurations.Admin;

public sealed class AdminIdentityConfiguration : IEntityTypeConfiguration<AdminIdentity>
{
    public void Configure(EntityTypeBuilder<AdminIdentity> builder)
    {
        builder.ToTable("AdminIdentities", "admin");

        builder.HasKey(identity => identity.Id);
        builder.Property(identity => identity.Id)
            .ValueGeneratedOnAdd()
            .UseIdentityColumn();

        builder.Property(identity => identity.UserId).IsRequired();
        builder.Property(identity => identity.TenantId).IsRequired();
        builder.Property(identity => identity.ObjectId).IsRequired();
        builder.Property(identity => identity.CreatedAtUtc)
            .HasColumnType("datetimeoffset")
            .IsRequired();

        // The authorization lookup is this exact key; one Entra sign-in maps to exactly one user.
        builder.HasIndex(identity => new { identity.TenantId, identity.ObjectId })
            .IsUnique()
            .HasDatabaseName("UX_AdminIdentities_TenantId_ObjectId");

        builder.HasIndex(identity => identity.UserId)
            .HasDatabaseName("IX_AdminIdentities_UserId");

        // The mapping belongs to the person: deleting the account removes it (an operator account is refused deletion anyway).
        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(identity => identity.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
