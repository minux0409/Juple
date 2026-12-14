using Juple.Domain.Admin;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Juple.Infrastructure.Persistence.Configurations.Admin;

public sealed class MemberDeletionRequestConfiguration : IEntityTypeConfiguration<MemberDeletionRequest>
{
    public void Configure(EntityTypeBuilder<MemberDeletionRequest> builder)
    {
        builder.ToTable("MemberDeletionRequests", "admin");
        builder.HasKey(request => request.Id);
        builder.Property(request => request.Id).ValueGeneratedOnAdd().UseIdentityColumn();
        builder.Property(request => request.Reference).HasMaxLength(MemberDeletionRequest.ReferenceMaxLength).IsRequired();
        builder.Property(request => request.CodeHash).HasColumnType($"binary({MemberDeletionRequest.CodeHashLength})").IsRequired();
        builder.HasIndex(request => request.TargetUserId).HasDatabaseName("IX_MemberDeletionRequests_TargetUserId");
    }
}
