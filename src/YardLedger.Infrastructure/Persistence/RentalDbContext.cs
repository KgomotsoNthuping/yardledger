using Microsoft.EntityFrameworkCore;
using YardLedger.Application.Rentals;
using YardLedger.Domain.Exceptions;
using YardLedger.Domain.Rentals;
using YardLedger.Domain.Ledger;
using YardLedger.Domain.Billing;
using YardLedger.Domain.Electricity;
using YardLedger.Domain.Payments;
using YardLedger.Domain.Banking;

namespace YardLedger.Infrastructure.Persistence;

public sealed class RentalDbContext(DbContextOptions<RentalDbContext> options, ILandlordContext landlord)
    : DbContext(options)
{
    private readonly Guid _landlordId = landlord.LandlordId;
    public DbSet<RentalProperty> Properties => Set<RentalProperty>();
    public DbSet<RentalUnit> Units => Set<RentalUnit>();
    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<Lease> Leases => Set<Lease>();
    public DbSet<Journal> Journals => Set<Journal>();
    public DbSet<JournalEntry> JournalEntries => Set<JournalEntry>();
    public DbSet<RentCharge> RentCharges => Set<RentCharge>();
    public DbSet<Tariff> Tariffs => Set<Tariff>();
    public DbSet<MeterReading> MeterReadings => Set<MeterReading>();
    public DbSet<ElectricityCharge> ElectricityCharges => Set<ElectricityCharge>();
    public DbSet<MeterUsageDay> MeterUsageDays => Set<MeterUsageDay>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<PaymentAllocation> PaymentAllocations => Set<PaymentAllocation>();
    public DbSet<BankAccount> BankAccounts => Set<BankAccount>();
    public DbSet<BankTransaction> BankTransactions => Set<BankTransaction>();
    public DbSet<BankReviewDecision> BankReviewDecisions => Set<BankReviewDecision>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasPostgresExtension("btree_gist");
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(RentalDbContext).Assembly);
        modelBuilder.Entity<RentalProperty>().Navigation(x => x.Units).UsePropertyAccessMode(PropertyAccessMode.Field);
        modelBuilder.Entity<RentalUnit>().Navigation(x => x.Leases).UsePropertyAccessMode(PropertyAccessMode.Field);
        modelBuilder.Entity<RentalProperty>().HasQueryFilter(x => x.LandlordId == _landlordId);
        modelBuilder.Entity<RentalUnit>().HasQueryFilter(x => x.LandlordId == _landlordId);
        modelBuilder.Entity<Tenant>().HasQueryFilter(x => x.LandlordId == _landlordId);
        modelBuilder.Entity<Lease>().HasQueryFilter(x => x.LandlordId == _landlordId);
        modelBuilder.Entity<Journal>().Navigation(x => x.Entries).UsePropertyAccessMode(PropertyAccessMode.Field);
        modelBuilder.Entity<Journal>().HasQueryFilter(x => x.LandlordId == _landlordId);
        modelBuilder.Entity<JournalEntry>().HasQueryFilter(x => x.LandlordId == _landlordId);
        modelBuilder.Entity<RentCharge>().HasQueryFilter(x => x.LandlordId == _landlordId);
        modelBuilder.Entity<Tariff>().HasQueryFilter(x => x.LandlordId == _landlordId);
        modelBuilder.Entity<MeterReading>().HasQueryFilter(x => x.LandlordId == _landlordId);
        modelBuilder.Entity<ElectricityCharge>().HasQueryFilter(x => x.LandlordId == _landlordId);
        modelBuilder.Entity<MeterUsageDay>().HasQueryFilter(x => x.LandlordId == _landlordId);
        modelBuilder.Entity<Payment>().HasQueryFilter(x => x.LandlordId == _landlordId);
        modelBuilder.Entity<PaymentAllocation>().HasQueryFilter(x => x.LandlordId == _landlordId);
        modelBuilder.Entity<BankAccount>().HasQueryFilter(x => x.LandlordId == _landlordId);
        modelBuilder.Entity<BankTransaction>().HasQueryFilter(x => x.LandlordId == _landlordId);
        modelBuilder.Entity<BankReviewDecision>().HasQueryFilter(x => x.LandlordId == _landlordId);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        ValidateOwnership();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        ValidateOwnership();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void ValidateOwnership()
    {
        foreach (var entry in ChangeTracker.Entries().Where(entry => entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted))
        {
            if ((entry.Entity is Journal or JournalEntry or RentCharge or Tariff or MeterReading or ElectricityCharge or MeterUsageDay or Payment or PaymentAllocation or BankAccount or BankReviewDecision) &&
                (entry.State is EntityState.Modified or EntityState.Deleted))
                throw new DomainConflictException("Posted journals are immutable.");
            var owner = entry.Metadata.FindProperty("LandlordId");
            if (owner is not null && (_landlordId == Guid.Empty || (Guid)entry.Property("LandlordId").CurrentValue! != _landlordId))
            {
                throw new DomainValidationException("The write is outside the current landlord scope.");
            }
        }
    }
}
