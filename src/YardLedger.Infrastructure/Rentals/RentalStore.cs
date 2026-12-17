using Microsoft.EntityFrameworkCore;
using Npgsql;
using YardLedger.Application.Exceptions;
using YardLedger.Application.Rentals;
using YardLedger.Domain.Exceptions;
using YardLedger.Domain.Rentals;
using YardLedger.Infrastructure.Persistence;

namespace YardLedger.Infrastructure.Rentals;

public sealed class RentalStore(RentalDbContext database, ILandlordContext landlord) : IRentalStore
{
    public async Task<IReadOnlyList<RentalProperty>> PropertiesAsync(CancellationToken cancellationToken) =>
        await database.Properties.AsNoTracking().OrderBy(x => x.Name).ThenBy(x => x.Id).ToListAsync(cancellationToken);

    public async Task<RentalProperty> PropertyAsync(Guid id, CancellationToken cancellationToken) =>
        await database.Properties.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancellationToken)
        ?? throw new ResourceNotFoundException();

    public async Task<RentalProperty> AddPropertyAsync(string name, string address, CancellationToken cancellationToken)
    {
        var property = new RentalProperty(landlord.LandlordId, name, address);
        database.Properties.Add(property);
        await SaveAsync(cancellationToken);
        return property;
    }

    public async Task<IReadOnlyList<RentalUnit>> UnitsAsync(Guid propertyId, CancellationToken cancellationToken)
    {
        await PropertyAsync(propertyId, cancellationToken);
        return await database.Units.AsNoTracking().Where(x => x.PropertyId == propertyId)
            .OrderBy(x => x.NormalizedNumber).ThenBy(x => x.Id).ToListAsync(cancellationToken);
    }

    public async Task<RentalUnit> UnitAsync(Guid id, CancellationToken cancellationToken) =>
        await database.Units.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancellationToken)
        ?? throw new ResourceNotFoundException();

    public async Task<RentalUnit> AddUnitAsync(Guid propertyId, string number, CancellationToken cancellationToken)
    {
        var property = await database.Properties.Include(x => x.Units)
            .SingleOrDefaultAsync(x => x.Id == propertyId, cancellationToken) ?? throw new ResourceNotFoundException();
        var unit = property.AddUnit(number);
        database.Units.Add(unit);
        await SaveAsync(cancellationToken);
        return unit;
    }

    public async Task<IReadOnlyList<Tenant>> TenantsAsync(CancellationToken cancellationToken) =>
        await database.Tenants.AsNoTracking().OrderBy(x => x.LastName).ThenBy(x => x.Id).ToListAsync(cancellationToken);

    public async Task<Tenant> TenantAsync(Guid id, CancellationToken cancellationToken) =>
        await database.Tenants.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancellationToken)
        ?? throw new ResourceNotFoundException();

    public async Task<Tenant> AddTenantAsync(string firstName, string lastName, string reference,
        string? phone, string? email, CancellationToken cancellationToken)
    {
        var tenant = new Tenant(landlord.LandlordId, firstName, lastName, reference, phone, email);
        database.Tenants.Add(tenant);
        await SaveAsync(cancellationToken);
        return tenant;
    }

    public async Task<IReadOnlyList<Lease>> LeasesAsync(CancellationToken cancellationToken) =>
        await database.Leases.AsNoTracking().OrderBy(x => x.StartDate).ThenBy(x => x.Id).ToListAsync(cancellationToken);

    public async Task<Lease> LeaseAsync(Guid id, CancellationToken cancellationToken) =>
        await database.Leases.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancellationToken)
        ?? throw new ResourceNotFoundException();

    public async Task<Lease> AddLeaseAsync(Guid unitId, Guid tenantId, DateOnly start, DateOnly? end,
        long rentCents, long depositCents, CancellationToken cancellationToken)
    {
        var unit = await database.Units.Include(x => x.Leases)
            .SingleOrDefaultAsync(x => x.Id == unitId, cancellationToken) ?? throw new ResourceNotFoundException();
        var tenant = await database.Tenants.SingleOrDefaultAsync(x => x.Id == tenantId, cancellationToken)
            ?? throw new ResourceNotFoundException();
        var lease = unit.AddLease(tenant, start, end, rentCents, depositCents);
        database.Leases.Add(lease);
        await SaveAsync(cancellationToken);
        return lease;
    }

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await database.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException error) when (error.InnerException is PostgresException postgres &&
            postgres.SqlState is PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.ExclusionViolation)
        {
            throw new ResourceConflictException();
        }
        catch (DbUpdateException error) when (error.InnerException is PostgresException postgres &&
            postgres.SqlState is PostgresErrorCodes.CheckViolation or PostgresErrorCodes.StringDataRightTruncation)
        {
            throw new DomainValidationException("The rental data is invalid.");
        }
        catch (DbUpdateException error) when (error.InnerException is PostgresException postgres &&
            postgres.SqlState == PostgresErrorCodes.ForeignKeyViolation)
        {
            throw new ResourceNotFoundException();
        }
    }
}
