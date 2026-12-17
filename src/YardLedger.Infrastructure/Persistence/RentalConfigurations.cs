using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using YardLedger.Domain.Rentals;

namespace YardLedger.Infrastructure.Persistence;

internal sealed class PropertyConfiguration : IEntityTypeConfiguration<RentalProperty>
{
    public void Configure(EntityTypeBuilder<RentalProperty> entity)
    {
        entity.ToTable("properties", table =>
        {
            table.HasCheckConstraint("ck_properties_owner", "landlord_id <> '00000000-0000-0000-0000-000000000000'::uuid");
            table.HasCheckConstraint("ck_properties_text", "btrim(name) <> '' AND btrim(address) <> ''");
        });
        entity.HasKey(x => x.Id);
        entity.HasAlternateKey(x => new { x.LandlordId, x.Id });
        entity.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        entity.Property(x => x.LandlordId).HasColumnName("landlord_id");
        entity.Property(x => x.Name).HasColumnName("name").HasMaxLength(RentalProperty.NameMaxLength).IsRequired();
        entity.Property(x => x.Address).HasColumnName("address").HasMaxLength(RentalProperty.AddressMaxLength).IsRequired();
    }
}

internal sealed class UnitConfiguration : IEntityTypeConfiguration<RentalUnit>
{
    public void Configure(EntityTypeBuilder<RentalUnit> entity)
    {
        entity.ToTable("units", table => table.HasCheckConstraint("ck_units_number", "btrim(number) <> ''"));
        entity.HasKey(x => x.Id);
        entity.HasAlternateKey(x => new { x.LandlordId, x.Id });
        entity.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        entity.Property(x => x.LandlordId).HasColumnName("landlord_id");
        entity.Property(x => x.PropertyId).HasColumnName("property_id");
        entity.Property(x => x.Number).HasColumnName("number").HasMaxLength(RentalUnit.NumberMaxLength).IsRequired();
        entity.Property(x => x.NormalizedNumber).HasColumnName("normalized_number")
            .HasComputedColumnSql("upper(btrim(number))", stored: true).IsRequired();
        entity.HasIndex(x => new { x.PropertyId, x.NormalizedNumber }).IsUnique();
        entity.HasOne<RentalProperty>().WithMany(x => x.Units)
            .HasForeignKey(x => new { x.LandlordId, x.PropertyId })
            .HasPrincipalKey(x => new { x.LandlordId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class TenantConfiguration : IEntityTypeConfiguration<Tenant>
{
    public void Configure(EntityTypeBuilder<Tenant> entity)
    {
        entity.ToTable("tenants", table =>
        {
            table.HasCheckConstraint("ck_tenants_owner", "landlord_id <> '00000000-0000-0000-0000-000000000000'::uuid");
            table.HasCheckConstraint("ck_tenants_names", "btrim(first_name) <> '' AND btrim(last_name) <> ''");
            table.HasCheckConstraint("ck_tenants_reference", "payment_reference ~ '^[A-Z0-9][A-Z0-9-]{0,39}$'");
        });
        entity.HasKey(x => x.Id);
        entity.HasAlternateKey(x => new { x.LandlordId, x.Id });
        entity.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        entity.Property(x => x.LandlordId).HasColumnName("landlord_id");
        entity.Property(x => x.FirstName).HasColumnName("first_name").HasMaxLength(Tenant.NameMaxLength).IsRequired();
        entity.Property(x => x.LastName).HasColumnName("last_name").HasMaxLength(Tenant.NameMaxLength).IsRequired();
        entity.Property(x => x.PaymentReference).HasColumnName("payment_reference").HasMaxLength(Tenant.ReferenceMaxLength).IsRequired();
        entity.Property(x => x.PhoneNumber).HasColumnName("phone_number").HasMaxLength(Tenant.PhoneMaxLength);
        entity.Property(x => x.Email).HasColumnName("email").HasMaxLength(Tenant.EmailMaxLength);
        entity.HasIndex(x => new { x.LandlordId, x.PaymentReference }).IsUnique();
    }
}

internal sealed class LeaseConfiguration : IEntityTypeConfiguration<Lease>
{
    public void Configure(EntityTypeBuilder<Lease> entity)
    {
        entity.ToTable("leases", table =>
        {
            table.HasCheckConstraint("ck_leases_dates", "start_date > DATE '0001-01-01' AND (end_date IS NULL OR end_date >= start_date)");
            table.HasCheckConstraint("ck_leases_amounts", "monthly_rent_cents > 0 AND deposit_cents >= 0");
        });
        entity.HasKey(x => x.Id);
        entity.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        entity.Property(x => x.LandlordId).HasColumnName("landlord_id");
        entity.Property(x => x.UnitId).HasColumnName("unit_id");
        entity.Property(x => x.TenantId).HasColumnName("tenant_id");
        entity.Property(x => x.StartDate).HasColumnName("start_date").HasColumnType("date");
        entity.Property(x => x.EndDate).HasColumnName("end_date").HasColumnType("date");
        entity.Property(x => x.MonthlyRentCents).HasColumnName("monthly_rent_cents").HasColumnType("bigint");
        entity.Property(x => x.DepositCents).HasColumnName("deposit_cents").HasColumnType("bigint");
        entity.HasOne<RentalUnit>().WithMany(x => x.Leases)
            .HasForeignKey(x => new { x.LandlordId, x.UnitId })
            .HasPrincipalKey(x => new { x.LandlordId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<Tenant>().WithMany().HasForeignKey(x => new { x.LandlordId, x.TenantId })
            .HasPrincipalKey(x => new { x.LandlordId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
