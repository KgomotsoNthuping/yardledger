using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using YardLedger.Domain.Billing;
using YardLedger.Domain.Electricity;
using YardLedger.Domain.Ledger;
using YardLedger.Domain.Payments;
using YardLedger.Domain.Rentals;

namespace YardLedger.Infrastructure.Persistence;

internal sealed class PaymentConfiguration : IEntityTypeConfiguration<Payment>
{
    public void Configure(EntityTypeBuilder<Payment> entity)
    {
        entity.ToTable("payments", table =>
        {
            table.HasCheckConstraint("ck_payments_amount", "amount_cents > 0");
            table.HasCheckConstraint("ck_payments_method", "method IN (1, 2)");
        });
        entity.HasKey(x => new { x.LandlordId, x.Id });
        entity.HasAlternateKey(x => new { x.LandlordId, x.TenantId, x.Id });
        entity.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        entity.Property(x => x.LandlordId).HasColumnName("landlord_id");
        entity.Property(x => x.TenantId).HasColumnName("tenant_id");
        entity.Property(x => x.Date).HasColumnName("payment_date").HasColumnType("date");
        entity.Property(x => x.AmountCents).HasColumnName("amount_cents");
        entity.Property(x => x.Method).HasColumnName("method").HasConversion<int>();
        entity.Property(x => x.JournalId).HasColumnName("journal_id");
        entity.HasIndex(x => new { x.LandlordId, x.JournalId }).IsUnique();
        entity.HasOne<Tenant>().WithMany().HasForeignKey(x => new { x.LandlordId, x.TenantId })
            .HasPrincipalKey(x => new { x.LandlordId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<Journal>().WithMany().HasForeignKey(x => new { x.LandlordId, x.JournalId })
            .HasPrincipalKey(x => new { x.LandlordId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class PaymentAllocationConfiguration : IEntityTypeConfiguration<PaymentAllocation>
{
    public void Configure(EntityTypeBuilder<PaymentAllocation> entity)
    {
        entity.ToTable("payment_allocations", table =>
        {
            table.HasCheckConstraint("ck_payment_allocations_target", "(rent_charge_id IS NULL) <> (electricity_charge_id IS NULL)");
            table.HasCheckConstraint("ck_payment_allocations_amount", "amount_cents > 0");
        });
        entity.HasKey(x => x.Id);
        entity.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        entity.Property(x => x.LandlordId).HasColumnName("landlord_id");
        entity.Property(x => x.TenantId).HasColumnName("tenant_id");
        entity.Property(x => x.PaymentId).HasColumnName("payment_id");
        entity.Property(x => x.RentChargeId).HasColumnName("rent_charge_id");
        entity.Property(x => x.ElectricityChargeId).HasColumnName("electricity_charge_id");
        entity.Property(x => x.AmountCents).HasColumnName("amount_cents");
        entity.HasIndex(x => new { x.LandlordId, x.PaymentId, x.RentChargeId }).IsUnique();
        entity.HasIndex(x => new { x.LandlordId, x.PaymentId, x.ElectricityChargeId }).IsUnique();
        entity.HasIndex(x => new { x.LandlordId, x.TenantId, x.RentChargeId });
        entity.HasIndex(x => new { x.LandlordId, x.TenantId, x.ElectricityChargeId });
        entity.HasOne<Payment>().WithMany().HasForeignKey(x => new { x.LandlordId, x.TenantId, x.PaymentId })
            .HasPrincipalKey(x => new { x.LandlordId, x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<RentCharge>().WithMany().HasForeignKey(x => new { x.LandlordId, x.TenantId, x.RentChargeId })
            .HasPrincipalKey(x => new { x.LandlordId, x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<ElectricityCharge>().WithMany().HasForeignKey(x => new { x.LandlordId, x.TenantId, x.ElectricityChargeId })
            .HasPrincipalKey(x => new { x.LandlordId, x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
