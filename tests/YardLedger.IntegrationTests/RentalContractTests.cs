using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Xunit;
using YardLedger.Api.Contracts.Rentals;
using YardLedger.Api.Mappings;
using YardLedger.Domain.Rentals;

namespace YardLedger.IntegrationTests;

public sealed class RentalContractTests
{
    public static IEnumerable<object[]> InvalidRequests()
    {
        yield return ["property name", new CreatePropertyRequest { Address = "Address" }];
        yield return ["property address length", new CreatePropertyRequest { Name = "Yard", Address = new string('A', 301) }];
        yield return ["unit number", new CreateUnitRequest { Number = " " }];
        yield return ["unit number length", new CreateUnitRequest { Number = new string('A', 51) }];
        yield return ["tenant name", new CreateTenantRequest { FirstName = "A", PaymentReference = "YL-001" }];
        yield return ["tenant reference", new CreateTenantRequest { FirstName = "A", LastName = "B", PaymentReference = "YL 001" }];
        yield return ["tenant email", new CreateTenantRequest { FirstName = "A", LastName = "B", PaymentReference = "YL-001", Email = "invalid-email" }];
        yield return ["lease identifiers", new CreateLeaseRequest { StartDate = new(2026, 7, 1), MonthlyRentCents = 250000 }];
        yield return ["lease dates", LeaseRequest(new(2026, 7, 1), new(2026, 6, 30), 250000, 0)];
        yield return ["lease start date", LeaseRequest(default, null, 250000, 0)];
        yield return ["zero rent", LeaseRequest(new(2026, 7, 1), null, 0, 0)];
        yield return ["negative deposit", LeaseRequest(new(2026, 7, 1), null, 250000, -1)];
    }

    [Theory]
    [MemberData(nameof(InvalidRequests))]
    public void Request_validation_rejects_invalid_inputs(string scenario, object request)
    {
        var errors = new List<ValidationResult>();

        var valid = Validator.TryValidateObject(request, new ValidationContext(request), errors, validateAllProperties: true);

        Assert.False(valid, scenario);
        Assert.NotEmpty(errors);
    }

    [Fact]
    public void Valid_contracts_accept_the_supported_text_and_integer_boundaries()
    {
        object[] requests =
        [
            new CreatePropertyRequest { Name = new string('A', 150), Address = new string('B', 300) },
            new CreateUnitRequest { Number = new string('A', 50) },
            new CreateTenantRequest { FirstName = new string('A', 100), LastName = new string('B', 100), PaymentReference = new string('A', 40), Email = "tenant@example.test" },
            LeaseRequest(new(2026, 7, 1), null, long.MaxValue, 0),
            LeaseRequest(new(2026, 7, 1), new(2026, 7, 1), 1, long.MaxValue)
        ];

        foreach (var request in requests)
        {
            Assert.True(Validator.TryValidateObject(request, new ValidationContext(request), [], validateAllProperties: true));
        }
    }

    [Fact]
    public void Response_mapping_preserves_dates_and_exact_cents_without_serialising_navigation_collections()
    {
        var owner = Guid.NewGuid();
        var property = new RentalProperty(owner, "Yard", "Synthetic address");
        var unit = property.AddUnit("Room 1");
        var tenant = new Tenant(owner, "Synthetic", "Tenant", "yl-001");
        const long amount = 9007199254740993;
        var lease = unit.AddLease(tenant, new(2026, 7, 1), null, amount, 0);
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);

        var body = JsonSerializer.SerializeToElement(lease.ToResponse(), options);
        var propertyBody = JsonSerializer.SerializeToElement(property.ToResponse(), options);
        var unitBody = JsonSerializer.SerializeToElement(unit.ToResponse(), options);
        var tenantBody = JsonSerializer.SerializeToElement(tenant.ToResponse(), options);

        Assert.Equal(JsonValueKind.Number, body.GetProperty("monthlyRentCents").ValueKind);
        Assert.Equal(amount, body.GetProperty("monthlyRentCents").GetInt64());
        Assert.Equal(0, body.GetProperty("depositCents").GetInt64());
        Assert.Equal("2026-07-01", body.GetProperty("startDate").GetString());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("endDate").ValueKind);
        Assert.Equal(unit.Id, body.GetProperty("unitId").GetGuid());
        Assert.Equal(tenant.Id, body.GetProperty("tenantId").GetGuid());
        Assert.Equal(property.Id, unitBody.GetProperty("propertyId").GetGuid());
        Assert.Equal("YL-001", tenantBody.GetProperty("paymentReference").GetString());
        Assert.False(propertyBody.TryGetProperty("units", out _));
        Assert.False(unitBody.TryGetProperty("leases", out _));
        Assert.False(body.TryGetProperty("landlordId", out _));
    }

    [Fact]
    public void Ownership_is_not_a_writable_request_field()
    {
        Type[] requests = [typeof(CreatePropertyRequest), typeof(CreateUnitRequest), typeof(CreateTenantRequest), typeof(CreateLeaseRequest)];

        Assert.All(requests, type => Assert.Null(type.GetProperty("LandlordId")));
    }

    private static CreateLeaseRequest LeaseRequest(DateOnly start, DateOnly? end, long rent, long deposit) =>
        new()
        {
            UnitId = Guid.NewGuid(), TenantId = Guid.NewGuid(), StartDate = start, EndDate = end,
            MonthlyRentCents = rent, DepositCents = deposit
        };
}
