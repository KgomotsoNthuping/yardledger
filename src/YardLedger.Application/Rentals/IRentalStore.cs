using YardLedger.Domain.Rentals;

namespace YardLedger.Application.Rentals;

public interface IRentalStore
{
    Task<IReadOnlyList<RentalProperty>> PropertiesAsync(CancellationToken cancellationToken);
    Task<RentalProperty> PropertyAsync(Guid id, CancellationToken cancellationToken);
    Task<RentalProperty> AddPropertyAsync(string name, string address, CancellationToken cancellationToken);
    Task<IReadOnlyList<RentalUnit>> UnitsAsync(Guid propertyId, CancellationToken cancellationToken);
    Task<RentalUnit> UnitAsync(Guid id, CancellationToken cancellationToken);
    Task<RentalUnit> AddUnitAsync(Guid propertyId, string number, CancellationToken cancellationToken);
    Task<IReadOnlyList<Tenant>> TenantsAsync(CancellationToken cancellationToken);
    Task<Tenant> TenantAsync(Guid id, CancellationToken cancellationToken);
    Task<Tenant> AddTenantAsync(string firstName, string lastName, string reference, string? phone,
        string? email, CancellationToken cancellationToken);
    Task<IReadOnlyList<Lease>> LeasesAsync(CancellationToken cancellationToken);
    Task<Lease> LeaseAsync(Guid id, CancellationToken cancellationToken);
    Task<Lease> AddLeaseAsync(Guid unitId, Guid tenantId, DateOnly start, DateOnly? end,
        long rentCents, long depositCents, CancellationToken cancellationToken);
}
