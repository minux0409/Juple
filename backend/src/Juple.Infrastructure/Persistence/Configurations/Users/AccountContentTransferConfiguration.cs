using Juple.Domain.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Juple.Infrastructure.Persistence.Configurations.Users;

public sealed class AccountContentTransferConfiguration : IEntityTypeConfiguration<AccountContentTransfer>
{
    public void Configure(EntityTypeBuilder<AccountContentTransfer> builder)
    {
        builder.ToTable("AccountContentTransfers", "users");
        builder.HasKey(transfer => transfer.Id);
        builder.Property(transfer => transfer.Id).ValueGeneratedOnAdd().UseIdentityColumn();

        // Deliberately NO foreign key to users.Users: the record outlives the earlier account's deletion.
        builder.Property(transfer => transfer.SourceUserId).HasColumnType("bigint").IsRequired();
        builder.Property(transfer => transfer.SourcePublicCode).HasMaxLength(UserPublicCode.Length).IsUnicode(false).IsRequired();
        builder.Property(transfer => transfer.TargetUserId).HasColumnType("bigint").IsRequired();
        builder.Property(transfer => transfer.TargetPublicCode).HasMaxLength(UserPublicCode.Length).IsUnicode(false).IsRequired();
        builder.Property(transfer => transfer.Status).HasMaxLength(16).IsUnicode(false).IsRequired();
        builder.Property(transfer => transfer.OperatorNote).HasMaxLength(500).IsRequired();
        builder.Property(transfer => transfer.PlanHash).HasMaxLength(64).IsUnicode(false);
        builder.Property(transfer => transfer.StartedAtUtc).HasColumnType("datetimeoffset").IsRequired();
        builder.Property(transfer => transfer.LeaseExpiresAtUtc).HasColumnType("datetimeoffset").IsRequired();
        builder.Property(transfer => transfer.CompletedAtUtc).HasColumnType("datetimeoffset");
        builder.Property(transfer => transfer.FailureCode).HasMaxLength(64).IsUnicode(false);
        builder.Property(transfer => transfer.SummaryJson).HasMaxLength(4000);

        // One live (Running / Completed) transfer per earlier account and per new account: a repeat or a conflicting second run cannot start.
        builder.HasIndex(transfer => transfer.SourceUserId)
            .IsUnique()
            .HasFilter("[Status] IN ('Running', 'Completed')")
            .HasDatabaseName("UX_AccountContentTransfers_Source_Active");
        builder.HasIndex(transfer => transfer.TargetUserId)
            .IsUnique()
            .HasFilter("[Status] IN ('Running', 'Completed')")
            .HasDatabaseName("UX_AccountContentTransfers_Target_Active");
    }
}

public sealed class AccountContentTransferChangeConfiguration : IEntityTypeConfiguration<AccountContentTransferChange>
{
    public void Configure(EntityTypeBuilder<AccountContentTransferChange> builder)
    {
        // No foreign keys: the changes are written with OUTPUT ... INTO, which SQL Server only allows into a table without them.
        builder.ToTable("AccountContentTransferChanges", "users");
        builder.HasKey(change => change.Id);
        builder.Property(change => change.Id).ValueGeneratedOnAdd().UseIdentityColumn();

        builder.Property(change => change.TransferId).HasColumnType("bigint").IsRequired();
        builder.Property(change => change.TableName).HasMaxLength(64).IsUnicode(false).IsRequired();
        builder.Property(change => change.RowId).HasColumnType("bigint").IsRequired();
        builder.Property(change => change.ColumnName).HasMaxLength(48).IsUnicode(false).IsRequired();
        builder.Property(change => change.Kind).HasMaxLength(16).IsUnicode(false).IsRequired();
        builder.Property(change => change.PreviousValue).HasMaxLength(400);
        builder.Property(change => change.NewValue).HasMaxLength(400);

        builder.HasIndex(change => new { change.TransferId, change.Kind, change.TableName })
            .HasDatabaseName("IX_AccountContentTransferChanges_Transfer_Kind_Table");
    }
}
