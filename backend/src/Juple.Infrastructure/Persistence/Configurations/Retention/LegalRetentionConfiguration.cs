using Juple.Domain.Retention;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Juple.Infrastructure.Persistence.Configurations.Retention;

public sealed class LegalRecordConfiguration : IEntityTypeConfiguration<LegalRecord>
{
    public void Configure(EntityTypeBuilder<LegalRecord> builder)
    {
        builder.ToTable("LegalRecords", "retention");
        builder.HasKey(record => record.Id);
        builder.Property(record => record.Id).ValueGeneratedOnAdd().UseIdentityColumn();
        builder.Property(record => record.Category).HasColumnType("tinyint").IsRequired();
        builder.Property(record => record.SourceType).HasMaxLength(32).IsRequired();
        builder.Property(record => record.SubjectPublicCode).HasMaxLength(16).IsRequired();
        // The words of a complaint and its answer: longer than any indexed column, read only by an operator in a dispute.
        builder.Property(record => record.PayloadJson).HasColumnType("nvarchar(max)").IsRequired();
        builder.Property(record => record.CreatedAtUtc).HasColumnType("datetimeoffset").IsRequired();
        builder.Property(record => record.RetainUntilUtc).HasColumnType("datetimeoffset").IsRequired();
        // No foreign keys on purpose: the record must outlive the account and its rows.
        builder.HasIndex(record => record.RetainUntilUtc).HasDatabaseName("IX_LegalRecords_RetainUntilUtc");
        builder.HasIndex(record => record.SubjectPublicCode).HasDatabaseName("IX_LegalRecords_SubjectPublicCode");
    }
}

public sealed class LegalHoldConfiguration : IEntityTypeConfiguration<LegalHold>
{
    public void Configure(EntityTypeBuilder<LegalHold> builder)
    {
        builder.ToTable("LegalHolds", "retention");
        builder.HasKey(hold => hold.Id);
        builder.Property(hold => hold.Id).ValueGeneratedOnAdd().UseIdentityColumn();
        builder.Property(hold => hold.RecordType).HasMaxLength(LegalHold.MaxRecordTypeLength).IsRequired();
        builder.Property(hold => hold.Reason).HasMaxLength(LegalHold.MaxReasonLength).IsRequired();
        builder.Property(hold => hold.CreatedAtUtc).HasColumnType("datetimeoffset").IsRequired();
        builder.Property(hold => hold.ReleasedAtUtc).HasColumnType("datetimeoffset");
        // One open hold per record; released holds stay as history.
        builder.HasIndex(hold => new { hold.RecordType, hold.RecordId })
            .IsUnique()
            .HasFilter("[ReleasedAtUtc] IS NULL")
            .HasDatabaseName("UX_LegalHolds_OpenRecord");
    }
}
