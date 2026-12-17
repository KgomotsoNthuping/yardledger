using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using YardLedger.Domain.Banking;
using YardLedger.Domain.Payments;

namespace YardLedger.Infrastructure.Persistence;

internal sealed class BankAccountConfiguration : IEntityTypeConfiguration<BankAccount>
{
    public void Configure(EntityTypeBuilder<BankAccount> entity)
    {
        entity.ToTable("bank_accounts", table => table.HasCheckConstraint("ck_bank_accounts_label", "btrim(label) <> ''"));
        entity.HasKey(x => x.Id);
        entity.HasAlternateKey(x => new { x.LandlordId, x.Id });
        entity.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        entity.Property(x => x.LandlordId).HasColumnName("landlord_id");
        entity.Property(x => x.Label).HasColumnName("label").HasMaxLength(80).IsRequired();
    }
}

internal sealed class BankTransactionConfiguration : IEntityTypeConfiguration<BankTransaction>
{
    public void Configure(EntityTypeBuilder<BankTransaction> entity)
    {
        entity.ToTable("bank_transactions", table =>
        {
            table.HasCheckConstraint("ck_bank_transactions_values", "posted_date > DATE '0001-01-01' AND amount_cents > 0 AND btrim(transaction_id) <> '' AND length(transaction_id) <= 160 AND length(reference) <= 256 AND ((has_bank_id AND transaction_id NOT LIKE 'MISSING:%') OR (NOT has_bank_id AND transaction_id LIKE 'MISSING:%'))");
            table.HasCheckConstraint("ck_bank_transactions_status", "(status IN (1, 3) AND tenant_id IS NULL AND payment_id IS NULL) OR (status = 2 AND tenant_id IS NOT NULL AND payment_id IS NOT NULL)");
        });
        entity.HasKey(x => x.Id);
        entity.HasAlternateKey(x => new { x.LandlordId, x.Id });
        entity.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        entity.Property(x => x.LandlordId).HasColumnName("landlord_id");
        entity.Property(x => x.AccountId).HasColumnName("account_id");
        entity.Property(x => x.TransactionId).HasColumnName("transaction_id").HasMaxLength(160).IsRequired();
        entity.Property(x => x.PostedDate).HasColumnName("posted_date").HasColumnType("date");
        entity.Property(x => x.AmountCents).HasColumnName("amount_cents");
        entity.Property(x => x.Reference).HasColumnName("reference").HasMaxLength(256).IsRequired();
        entity.Property(x => x.HasBankId).HasColumnName("has_bank_id");
        entity.Property(x => x.Status).HasColumnName("status").HasConversion<int>();
        entity.Property(x => x.TenantId).HasColumnName("tenant_id");
        entity.Property(x => x.PaymentId).HasColumnName("payment_id");
        entity.HasIndex(x => new { x.LandlordId, x.AccountId, x.TransactionId }).IsUnique();
        entity.HasIndex(x => new { x.LandlordId, x.PaymentId }).IsUnique();
        entity.HasOne<BankAccount>().WithMany().HasForeignKey(x => new { x.LandlordId, x.AccountId })
            .HasPrincipalKey(x => new { x.LandlordId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<Payment>().WithMany().HasForeignKey(x => new { x.LandlordId, x.TenantId, x.PaymentId })
            .HasPrincipalKey(x => new { x.LandlordId, x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class BankReviewDecisionConfiguration : IEntityTypeConfiguration<BankReviewDecision>
{
    public void Configure(EntityTypeBuilder<BankReviewDecision> entity)
    {
        entity.ToTable("bank_review_decisions", table =>
        {
            table.HasCheckConstraint("ck_bank_review_decisions_action", "(action = 1 AND tenant_id IS NOT NULL AND payment_id IS NOT NULL AND reason IS NULL) OR (action = 2 AND tenant_id IS NULL AND payment_id IS NULL AND reason IN (1, 2, 3))");
            table.HasCheckConstraint("ck_bank_review_decisions_date", "decided_at_utc > TIMESTAMPTZ '0001-01-01 00:00:00+00'");
        });
        entity.HasKey(x => new { x.LandlordId, x.BankTransactionId });
        entity.Property(x => x.LandlordId).HasColumnName("landlord_id");
        entity.Property(x => x.BankTransactionId).HasColumnName("bank_transaction_id");
        entity.Property(x => x.Action).HasColumnName("action").HasConversion<int>();
        entity.Property(x => x.TenantId).HasColumnName("tenant_id");
        entity.Property(x => x.PaymentId).HasColumnName("payment_id");
        entity.Property(x => x.Reason).HasColumnName("reason").HasConversion<int?>();
        entity.Property(x => x.DecidedAtUtc).HasColumnName("decided_at_utc").HasColumnType("timestamp with time zone");
        entity.HasOne<BankTransaction>().WithMany().HasForeignKey(x => new { x.LandlordId, x.BankTransactionId })
            .HasPrincipalKey(x => new { x.LandlordId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<YardLedger.Domain.Payments.Payment>().WithMany()
            .HasForeignKey(x => new { x.LandlordId, x.TenantId, x.PaymentId })
            .HasPrincipalKey(x => new { x.LandlordId, x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
