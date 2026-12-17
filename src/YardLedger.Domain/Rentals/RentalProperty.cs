using YardLedger.Domain.Exceptions;

namespace YardLedger.Domain.Rentals;

public sealed class RentalProperty
{
    public const int NameMaxLength = 150;
    public const int AddressMaxLength = 300;
    private readonly List<RentalUnit> _units = [];

    private RentalProperty() { }

    public RentalProperty(Guid landlordId, string name, string address)
    {
        RentalGuard.Identifier(landlordId);
        Name = RentalGuard.RequiredText(name, NameMaxLength);
        Address = RentalGuard.RequiredText(address, AddressMaxLength);
        Id = Guid.NewGuid();
        LandlordId = landlordId;
    }

    public Guid Id { get; private set; }
    public Guid LandlordId { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public string Address { get; private set; } = string.Empty;
    public IReadOnlyList<RentalUnit> Units => _units.AsReadOnly();

    public RentalUnit AddUnit(string number)
    {
        var unit = new RentalUnit(this, number);
        if (_units.Any(existing => existing.NormalizedNumber == unit.NormalizedNumber))
        {
            throw new DomainConflictException("The property already contains that unit number.");
        }

        _units.Add(unit);
        return unit;
    }
}
