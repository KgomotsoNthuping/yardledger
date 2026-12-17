using System.ComponentModel.DataAnnotations;
using YardLedger.Domain.Rentals;

namespace YardLedger.Api.Contracts.Rentals;

public sealed class CreateUnitRequest
{
    [Required, StringLength(RentalUnit.NumberMaxLength)]
    public string Number { get; init; } = string.Empty;
}
