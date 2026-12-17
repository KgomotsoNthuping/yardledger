using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using YardLedger.Domain.Billing;
using YardLedger.Domain.Rentals;
using YardLedger.Domain.Ledger;

namespace YardLedger.Infrastructure.Persistence;

internal sealed class RentChargeConfiguration : IEntityTypeConfiguration<RentCharge>
{
    public void Configure(EntityTypeBuilder<RentCharge> entity)
    {
        entity.ToTable("rent_charges", table =>
        {
            table.HasCheckConstraint("ck_rent_charges_month", "extract(day from month) = 1");
            table.HasCheckConstraint("ck_rent_charges_amount", "amount_cents > 0");
        });
        entity.HasKey(x => x.Id);
        entity.HasAlternateKey(x => new { x.LandlordId, x.TenantId, x.Id });
        entity.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        entity.Property(x => x.LandlordId).HasColumnName("landlord_id");
        entity.Property(x => x.LeaseId).HasColumnName("lease_id");
        entity.Property(x => x.TenantId).HasColumnName("tenant_id");
        entity.Property(x => x.JournalId).HasColumnName("journal_id");
        entity.Property(x => x.Month).HasColumnName("month").HasColumnType("date");
        entity.Property(x => x.AmountCents).HasColumnName("amount_cents").HasColumnType("bigint");
        entity.HasIndex(x => new { x.LandlordId, x.LeaseId, x.Month }).IsUnique();
        entity.HasIndex(x => new { x.LandlordId, x.JournalId }).IsUnique();
        entity.HasOne<Lease>().WithMany().HasForeignKey(x => x.LeaseId).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<Journal>().WithMany().HasForeignKey(x => new { x.LandlordId, x.JournalId })
            .HasPrincipalKey(x => new { x.LandlordId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
