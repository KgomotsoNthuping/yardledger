using System.ComponentModel.DataAnnotations;
using YardLedger.Domain.Rentals;

namespace YardLedger.Api.Contracts.Rentals;

public sealed class CreatePropertyRequest
{
    [Required, StringLength(RentalProperty.NameMaxLength)]
    public string Name { get; init; } = string.Empty;

    [Required, StringLength(RentalProperty.AddressMaxLength)]
    public string Address { get; init; } = string.Empty;
}
