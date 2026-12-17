using System.Globalization;
using Xunit;
using YardLedger.Domain.Exceptions;
using YardLedger.Domain.Rentals;

namespace YardLedger.UnitTests.Rentals;

public sealed class LeaseTests
{
    [Theory]
    [InlineData("2026-06-30", false)]
    [InlineData("2026-07-01", true)]
    [InlineData("2026-07-31", true)]
    [InlineData("2026-08-01", false)]
    public void Lease_dates_have_inclusive_boundaries(string date, bool expected)
    {
        var (unit, tenant) = Setup();
        var lease = unit.AddLease(tenant, new(2026, 7, 1), new(2026, 7, 31), 250000, 0);

        Assert.Equal(expected, lease.IsActiveOn(DateOnly.ParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture)));
    }

    [Theory]
    [InlineData("2026-06-01", "2026-07-01")]
    [InlineData("2026-07-31", "2026-08-31")]
    [InlineData("2026-07-15", "2026-07-20")]
    [InlineData("2026-06-01", "2026-08-31")]
    [InlineData("2026-07-01", "2026-07-31")]
    public void Overlapping_periods_are_rejected_without_adding_a_second_lease(string start, string end)
    {
        var (unit, tenant) = Setup();
        unit.AddLease(tenant, new(2026, 7, 1), new(2026, 7, 31), 250000, 250000);

        Assert.Throws<DomainConflictException>(() => unit.AddLease(tenant,
            DateOnly.ParseExact(start, "yyyy-MM-dd", CultureInfo.InvariantCulture),
            DateOnly.ParseExact(end, "yyyy-MM-dd", CultureInfo.InvariantCulture), 250000, 0));
        Assert.Single(unit.Leases);
    }

    [Fact]
    public void Consecutive_periods_can_start_the_day_after_a_lease_ends()
    {
        var (unit, tenant) = Setup();
        unit.AddLease(tenant, new(2026, 7, 1), new(2026, 7, 31), 250000, 250000);

        var next = unit.AddLease(tenant, new(2026, 8, 1), null, 260000, 0);

        Assert.Equal(2, unit.Leases.Count);
        Assert.True(next.IsActiveOn(DateOnly.MaxValue));
    }

    [Fact]
    public void An_open_ended_lease_blocks_future_overlaps()
    {
        var (unit, tenant) = Setup();
        unit.AddLease(tenant, new(2026, 7, 1), null, 250000, 0);

        Assert.Throws<DomainConflictException>(() =>
            unit.AddLease(tenant, new(2027, 1, 1), new(2027, 1, 31), 250000, 0));
        Assert.Single(unit.Leases);
    }

    [Fact]
    public void Tenants_and_units_from_different_landlords_cannot_form_a_lease()
    {
        var (unit, _) = Setup();
        var otherTenant = new Tenant(Guid.NewGuid(), "Other", "Tenant", "YL-002");

        Assert.Throws<DomainValidationException>(() =>
            unit.AddLease(otherTenant, new(2026, 7, 1), null, 250000, 0));
        Assert.Empty(unit.Leases);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(-1, 0)]
    [InlineData(250000, -1)]
    public void Rent_and_deposit_rules_are_enforced(long rent, long deposit)
    {
        var (unit, tenant) = Setup();

        Assert.Throws<DomainValidationException>(() => unit.AddLease(tenant, new(2026, 7, 1), null, rent, deposit));
        Assert.Empty(unit.Leases);
    }

    [Fact]
    public void Invalid_date_periods_are_rejected()
    {
        var (unit, tenant) = Setup();

        Assert.Throws<DomainValidationException>(() => unit.AddLease(tenant, default, null, 250000, 0));
        Assert.Throws<DomainValidationException>(() => unit.AddLease(tenant, new(2026, 7, 2), new(2026, 7, 1), 250000, 0));
        Assert.Empty(unit.Leases);
    }

    [Fact]
    public void Cents_are_preserved_as_integers_and_ownership_is_copied_to_the_lease()
    {
        var (unit, tenant) = Setup();
        const long amount = 9007199254740993;

        var lease = unit.AddLease(tenant, new(2026, 7, 1), new(2026, 7, 1), amount, long.MaxValue);

        Assert.Equal(amount, lease.MonthlyRentCents);
        Assert.Equal(long.MaxValue, lease.DepositCents);
        Assert.Equal(unit.Id, lease.UnitId);
        Assert.Equal(tenant.Id, lease.TenantId);
        Assert.Equal(unit.LandlordId, lease.LandlordId);
        Assert.True(lease.IsActiveOn(new(2026, 7, 1)));
    }

    private static (RentalUnit Unit, Tenant Tenant) Setup()
    {
        var owner = Guid.NewGuid();
        var property = new RentalProperty(owner, "Yard", "Synthetic address");
        return (property.AddUnit("Room 1"), new Tenant(owner, "Synthetic", "Tenant", "YL-001"));
    }
}
