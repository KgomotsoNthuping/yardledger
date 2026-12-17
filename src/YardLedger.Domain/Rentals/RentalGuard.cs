using YardLedger.Domain.Exceptions;

namespace YardLedger.Domain.Rentals;

internal static class RentalGuard
{
    internal static void Identifier(Guid value)
    {
        if (value == Guid.Empty)
        {
            throw new DomainValidationException("A valid landlord identifier is required.");
        }
    }

    internal static string RequiredText(string? value, int maximumLength)
    {
        var text = value?.Trim();
        if (string.IsNullOrWhiteSpace(text) || text.Length > maximumLength || text.Any(char.IsControl))
        {
            throw new DomainValidationException("A required text field is missing or invalid.");
        }

        return text;
    }

    internal static string? OptionalText(string? value, int maximumLength) =>
        string.IsNullOrWhiteSpace(value) ? null : RequiredText(value, maximumLength);
}
