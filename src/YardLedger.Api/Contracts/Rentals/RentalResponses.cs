namespace YardLedger.Api.Contracts.Rentals;

public sealed record PropertyResponse(Guid Id, string Name, string Address);

public sealed record UnitResponse(Guid Id, Guid PropertyId, string Number);

public sealed record TenantResponse(Guid Id, string FirstName, string LastName,
    string PaymentReference, string? PhoneNumber, string? Email);

public sealed record LeaseResponse(Guid Id, Guid UnitId, Guid TenantId, DateOnly StartDate,
    DateOnly? EndDate, long MonthlyRentCents, long DepositCents);
