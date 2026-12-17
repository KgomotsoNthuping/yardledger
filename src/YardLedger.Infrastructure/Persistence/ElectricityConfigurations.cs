using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using YardLedger.Domain.Electricity;
using YardLedger.Domain.Rentals;
using YardLedger.Domain.Ledger;

namespace YardLedger.Infrastructure.Persistence;

internal sealed class TariffConfiguration : IEntityTypeConfiguration<Tariff>
{
    public void Configure(EntityTypeBuilder<Tariff> entity)
    {
        entity.ToTable("tariffs", table => table.HasCheckConstraint("ck_tariffs_values",
            "effective_from > DATE '0001-01-01' AND block_threshold_wh > 0 AND first_block_cents_per_kwh > 0 AND second_block_cents_per_kwh > 0"));
        entity.HasKey(x => x.Id);
        entity.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        entity.Property(x => x.LandlordId).HasColumnName("landlord_id");
        entity.Property(x => x.EffectiveFrom).HasColumnName("effective_from").HasColumnType("date");
        entity.Property(x => x.BlockThresholdWh).HasColumnName("block_threshold_wh");
        entity.Property(x => x.FirstBlockCentsPerKwh).HasColumnName("first_block_cents_per_kwh");
        entity.Property(x => x.SecondBlockCentsPerKwh).HasColumnName("second_block_cents_per_kwh");
        entity.HasIndex(x => new { x.LandlordId, x.EffectiveFrom }).IsUnique();
    }
}

internal sealed class MeterReadingConfiguration : IEntityTypeConfiguration<MeterReading>
{
    public void Configure(EntityTypeBuilder<MeterReading> entity)
    {
        entity.ToTable("meter_readings", table => table.HasCheckConstraint("ck_meter_readings_values",
            "reading_date > DATE '0001-01-01' AND cumulative_wh >= 0"));
        entity.HasKey(x => x.Id);
        entity.HasAlternateKey(x => new { x.LandlordId, x.Id });
        entity.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        entity.Property(x => x.LandlordId).HasColumnName("landlord_id");
        entity.Property(x => x.UnitId).HasColumnName("unit_id");
        entity.Property(x => x.Date).HasColumnName("reading_date").HasColumnType("date");
        entity.Property(x => x.CumulativeWh).HasColumnName("cumulative_wh");
        entity.HasIndex(x => new { x.LandlordId, x.UnitId, x.Date }).IsUnique();
        entity.HasOne<RentalUnit>().WithMany().HasForeignKey(x => new { x.LandlordId, x.UnitId })
            .HasPrincipalKey(x => new { x.LandlordId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ElectricityChargeConfiguration : IEntityTypeConfiguration<ElectricityCharge>
{
    public void Configure(EntityTypeBuilder<ElectricityCharge> entity)
    {
        entity.ToTable("electricity_charges", table => table.HasCheckConstraint("ck_electricity_charges_values",
            "usage_wh > 0 AND amount_cents > 0 AND previous_reading_id <> current_reading_id"));
        entity.HasKey(x => x.Id);
        entity.HasAlternateKey(x => new { x.LandlordId, x.Id });
        entity.HasAlternateKey(x => new { x.LandlordId, x.TenantId, x.Id });
        entity.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        entity.Property(x => x.LandlordId).HasColumnName("landlord_id");
        entity.Property(x => x.UnitId).HasColumnName("unit_id");
        entity.Property(x => x.TenantId).HasColumnName("tenant_id");
        entity.Property(x => x.PreviousReadingId).HasColumnName("previous_reading_id");
        entity.Property(x => x.CurrentReadingId).HasColumnName("current_reading_id");
        entity.Property(x => x.JournalId).HasColumnName("journal_id");
        entity.Property(x => x.UsageWh).HasColumnName("usage_wh");
        entity.Property(x => x.AmountCents).HasColumnName("amount_cents");
        entity.HasIndex(x => new { x.LandlordId, x.CurrentReadingId }).IsUnique();
        entity.HasIndex(x => new { x.LandlordId, x.JournalId }).IsUnique();
        entity.HasOne<RentalUnit>().WithMany().HasForeignKey(x => new { x.LandlordId, x.UnitId })
            .HasPrincipalKey(x => new { x.LandlordId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<Tenant>().WithMany().HasForeignKey(x => new { x.LandlordId, x.TenantId })
            .HasPrincipalKey(x => new { x.LandlordId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<MeterReading>().WithMany().HasForeignKey(x => new { x.LandlordId, x.PreviousReadingId })
            .HasPrincipalKey(x => new { x.LandlordId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<MeterReading>().WithMany().HasForeignKey(x => new { x.LandlordId, x.CurrentReadingId })
            .HasPrincipalKey(x => new { x.LandlordId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<Journal>().WithMany().HasForeignKey(x => new { x.LandlordId, x.JournalId })
            .HasPrincipalKey(x => new { x.LandlordId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class MeterUsageDayConfiguration : IEntityTypeConfiguration<MeterUsageDay>
{
    public void Configure(EntityTypeBuilder<MeterUsageDay> entity)
    {
        entity.ToTable("meter_usage_days", table => table.HasCheckConstraint("ck_meter_usage_days_values",
            "usage_date > DATE '0001-01-01' AND usage_wh >= 0"));
        entity.HasKey(x => new { x.LandlordId, x.UnitId, x.Date });
        entity.Property(x => x.LandlordId).HasColumnName("landlord_id");
        entity.Property(x => x.UnitId).HasColumnName("unit_id");
        entity.Property(x => x.ChargeId).HasColumnName("charge_id");
        entity.Property(x => x.Date).HasColumnName("usage_date").HasColumnType("date");
        entity.Property(x => x.UsageWh).HasColumnName("usage_wh");
        entity.HasOne<ElectricityCharge>().WithMany().HasForeignKey(x => new { x.LandlordId, x.ChargeId })
            .HasPrincipalKey(x => new { x.LandlordId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
