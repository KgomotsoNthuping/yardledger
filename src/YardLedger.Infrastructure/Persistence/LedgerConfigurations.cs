using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using YardLedger.Domain.Ledger;
using YardLedger.Domain.Rentals;

namespace YardLedger.Infrastructure.Persistence;

internal sealed class JournalConfiguration : IEntityTypeConfiguration<Journal>
{
    public void Configure(EntityTypeBuilder<Journal> entity)
    {
        entity.ToTable("journals", table =>
        {
            table.HasCheckConstraint("ck_journals_identifiers", "id <> '00000000-0000-0000-0000-000000000000'::uuid AND landlord_id <> '00000000-0000-0000-0000-000000000000'::uuid AND source_id <> '00000000-0000-0000-0000-000000000000'::uuid");
            table.HasCheckConstraint("ck_journals_date", "posting_date > DATE '0001-01-01' AND posting_date <= DATE '9999-12-31'");
            table.HasCheckConstraint("ck_journals_source", "(source_type IN ('manual', 'rent', 'electricity', 'payment') AND reverses_journal_id IS NULL) OR (source_type = 'reversal' AND reverses_journal_id IS NOT NULL AND source_id = reverses_journal_id AND id <> reverses_journal_id)");
        });
        entity.HasKey(x => x.Id);
        entity.HasAlternateKey(x => new { x.LandlordId, x.Id });
        entity.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        entity.Property(x => x.LandlordId).HasColumnName("landlord_id");
        entity.Property(x => x.TenantId).HasColumnName("tenant_id");
        entity.Property(x => x.SourceType).HasColumnName("source_type").HasMaxLength(32).IsRequired();
        entity.Property(x => x.SourceId).HasColumnName("source_id");
        entity.Property(x => x.ReversesJournalId).HasColumnName("reverses_journal_id");
        entity.Property(x => x.PostingDate).HasColumnName("posting_date").HasColumnType("date");
        entity.HasIndex(x => new { x.LandlordId, x.SourceType, x.SourceId }).IsUnique();
        entity.HasIndex(x => new { x.LandlordId, x.ReversesJournalId }).IsUnique();
        entity.HasIndex(x => new { x.LandlordId, x.TenantId, x.PostingDate });
        entity.HasOne<Tenant>().WithMany().HasForeignKey(x => new { x.LandlordId, x.TenantId })
            .HasPrincipalKey(x => new { x.LandlordId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<Journal>().WithMany().HasForeignKey(x => new { x.LandlordId, x.ReversesJournalId })
            .HasPrincipalKey(x => new { x.LandlordId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class JournalEntryConfiguration : IEntityTypeConfiguration<JournalEntry>
{
    public void Configure(EntityTypeBuilder<JournalEntry> entity)
    {
        entity.ToTable("journal_entries", table =>
        {
            table.HasCheckConstraint("ck_journal_entries_line", "line_number BETWEEN 1 AND 100");
            table.HasCheckConstraint("ck_journal_entries_account", "account IN (1000, 1010, 1100, 2000, 3000, 4000, 4100)");
            table.HasCheckConstraint("ck_journal_entries_amount", "(debit_cents > 0 AND credit_cents = 0) OR (credit_cents > 0 AND debit_cents = 0)");
        });
        entity.HasKey(x => new { x.JournalId, x.LineNumber });
        entity.Property(x => x.JournalId).HasColumnName("journal_id");
        entity.Property(x => x.LandlordId).HasColumnName("landlord_id");
        entity.Property(x => x.LineNumber).HasColumnName("line_number").ValueGeneratedNever();
        entity.Property(x => x.Account).HasColumnName("account").HasConversion<int>();
        entity.Property(x => x.DebitCents).HasColumnName("debit_cents").HasColumnType("bigint");
        entity.Property(x => x.CreditCents).HasColumnName("credit_cents").HasColumnType("bigint");
        entity.HasOne<Journal>().WithMany(x => x.Entries).HasForeignKey(x => new { x.LandlordId, x.JournalId })
            .HasPrincipalKey(x => new { x.LandlordId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
