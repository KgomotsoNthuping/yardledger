using YardLedger.Api.Contracts.Rentals;
using YardLedger.Domain.Rentals;

namespace YardLedger.Api.Mappings;

public static class RentalMappings
{
    public static PropertyResponse ToResponse(this RentalProperty property) =>
        new(property.Id, property.Name, property.Address);

    public static UnitResponse ToResponse(this RentalUnit unit) =>
        new(unit.Id, unit.PropertyId, unit.Number);

    public static TenantResponse ToResponse(this Tenant tenant) =>
        new(tenant.Id, tenant.FirstName, tenant.LastName, tenant.PaymentReference, tenant.PhoneNumber, tenant.Email);

    public static LeaseResponse ToResponse(this Lease lease) =>
        new(lease.Id, lease.UnitId, lease.TenantId, lease.StartDate, lease.EndDate,
            lease.MonthlyRentCents, lease.DepositCents);
}
