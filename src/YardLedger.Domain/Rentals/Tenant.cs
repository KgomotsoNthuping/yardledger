using YardLedger.Domain.Exceptions;

namespace YardLedger.Domain.Rentals;

public sealed class Tenant
{
    public const int NameMaxLength = 100;
    public const int ReferenceMaxLength = 40;
    public const int PhoneMaxLength = 30;
    public const int EmailMaxLength = 254;

    private Tenant() { }

    public Tenant(Guid landlordId, string firstName, string lastName, string paymentReference,
        string? phoneNumber = null, string? email = null)
    {
        RentalGuard.Identifier(landlordId);
        FirstName = RentalGuard.RequiredText(firstName, NameMaxLength);
        LastName = RentalGuard.RequiredText(lastName, NameMaxLength);
        PaymentReference = RentalGuard.RequiredText(paymentReference, ReferenceMaxLength).ToUpperInvariant();
        if (!char.IsAsciiLetterOrDigit(PaymentReference[0]) ||
            PaymentReference.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '-'))
        {
            throw new DomainValidationException("The payment reference must contain letters, digits or hyphens.");
        }

        PhoneNumber = RentalGuard.OptionalText(phoneNumber, PhoneMaxLength);
        Email = RentalGuard.OptionalText(email, EmailMaxLength);
        Id = Guid.NewGuid();
        LandlordId = landlordId;
    }

    public Guid Id { get; private set; }
    public Guid LandlordId { get; private set; }
    public string FirstName { get; private set; } = string.Empty;
    public string LastName { get; private set; } = string.Empty;
    public string PaymentReference { get; private set; } = string.Empty;
    public string? PhoneNumber { get; private set; }
    public string? Email { get; private set; }
}
