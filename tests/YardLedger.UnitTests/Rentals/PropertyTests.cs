using Xunit;
using YardLedger.Domain.Exceptions;
using YardLedger.Domain.Rentals;

namespace YardLedger.UnitTests.Rentals;

public sealed class PropertyTests
{
    [Fact]
    public void Units_inherit_property_and_landlord_identity()
    {
        var landlord = Guid.NewGuid();
        var property = new RentalProperty(landlord, "  Synthetic Yard  ", "  Synthetic address  ");

        var unit = property.AddUnit("  Room 1  ");

        Assert.NotEqual(Guid.Empty, property.Id);
        Assert.Equal("Synthetic Yard", property.Name);
        Assert.Equal("Synthetic address", property.Address);
        Assert.Equal(property.Id, unit.PropertyId);
        Assert.Equal(landlord, unit.LandlordId);
        Assert.Equal("Room 1", unit.Number);
        Assert.Equal("ROOM 1", unit.NormalizedNumber);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Room\n1")]
    public void Invalid_unit_numbers_do_not_mutate_the_property(string? number)
    {
        var property = new RentalProperty(Guid.NewGuid(), "Synthetic Yard", "Synthetic address");

        Assert.Throws<DomainValidationException>(() => property.AddUnit(number!));

        Assert.Empty(property.Units);
    }

    [Fact]
    public void Unit_numbers_are_unique_after_trimming_and_case_normalisation()
    {
        var owner = Guid.NewGuid();
        var first = new RentalProperty(owner, "First Yard", "Synthetic address");
        var second = new RentalProperty(owner, "Second Yard", "Synthetic address");
        first.AddUnit("Room 1");

        Assert.Throws<DomainConflictException>(() => first.AddUnit(" room 1 "));
        var independent = second.AddUnit("ROOM 1");

        Assert.Single(first.Units);
        Assert.Single(second.Units);
        Assert.Equal(second.Id, independent.PropertyId);
    }

    [Fact]
    public void Missing_owner_or_required_property_details_are_rejected()
    {
        var owner = Guid.NewGuid();

        Assert.Throws<DomainValidationException>(() => new RentalProperty(Guid.Empty, "Yard", "Address"));
        Assert.Throws<DomainValidationException>(() => new RentalProperty(owner, " ", "Address"));
        Assert.Throws<DomainValidationException>(() => new RentalProperty(owner, "Yard", " "));
        Assert.Throws<DomainValidationException>(() => new RentalProperty(owner, new string('A', 151), "Address"));
        Assert.Throws<DomainValidationException>(() => new RentalProperty(owner, "Yard", new string('A', 301)));
    }

    [Fact]
    public void Unit_labels_cannot_exceed_the_storage_limit()
    {
        var property = new RentalProperty(Guid.NewGuid(), "Yard", "Address");

        Assert.Throws<DomainValidationException>(() => property.AddUnit(new string('A', 51)));

        Assert.Empty(property.Units);
    }

    [Fact]
    public void Callers_cannot_bypass_unit_rules_through_the_public_collection()
    {
        var property = new RentalProperty(Guid.NewGuid(), "Yard", "Address");
        var unit = property.AddUnit("1");

        Assert.Throws<NotSupportedException>(() => ((ICollection<RentalUnit>)property.Units).Add(unit));
        Assert.Single(property.Units);
    }
}
