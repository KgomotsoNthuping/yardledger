using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using YardLedger.Application.Rentals;

namespace YardLedger.Infrastructure.Persistence;

public sealed class RentalDbContextFactory : IDesignTimeDbContextFactory<RentalDbContext>
{
    public RentalDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<RentalDbContext>().UseNpgsql().Options, new MigrationLandlord());

    private sealed class MigrationLandlord : ILandlordContext
    {
        public Guid LandlordId => Guid.Empty;
    }
}
