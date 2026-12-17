using System.ComponentModel.DataAnnotations;

namespace YardLedger.Api.Contracts.Rentals;

public sealed class CreateLeaseRequest : IValidatableObject
{
    public Guid UnitId { get; init; }
    public Guid TenantId { get; init; }
    public DateOnly StartDate { get; init; }
    public DateOnly? EndDate { get; init; }

    [Range(typeof(long), "1", "9223372036854775807")]
    public long MonthlyRentCents { get; init; }

    [Range(typeof(long), "0", "9223372036854775807")]
    public long DepositCents { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (UnitId == Guid.Empty)
        {
            yield return new ValidationResult("A unit is required.", [nameof(UnitId)]);
        }

        if (TenantId == Guid.Empty)
        {
            yield return new ValidationResult("A tenant is required.", [nameof(TenantId)]);
        }

        if (StartDate == default)
        {
            yield return new ValidationResult("A start date is required.", [nameof(StartDate)]);
        }

        if (EndDate < StartDate)
        {
            yield return new ValidationResult("The end date cannot precede the start date.", [nameof(EndDate)]);
        }
    }
}
