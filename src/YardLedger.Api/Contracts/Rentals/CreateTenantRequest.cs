using System.ComponentModel.DataAnnotations;
using YardLedger.Domain.Rentals;

namespace YardLedger.Api.Contracts.Rentals;

public sealed class CreateTenantRequest
{
    [Required, StringLength(Tenant.NameMaxLength)]
    public string FirstName { get; init; } = string.Empty;

    [Required, StringLength(Tenant.NameMaxLength)]
    public string LastName { get; init; } = string.Empty;

    [Required, StringLength(Tenant.ReferenceMaxLength), RegularExpression("[A-Za-z0-9][A-Za-z0-9-]*")]
    public string PaymentReference { get; init; } = string.Empty;

    [StringLength(Tenant.PhoneMaxLength)]
    public string? PhoneNumber { get; init; }

    [EmailAddress, StringLength(Tenant.EmailMaxLength)]
    public string? Email { get; init; }
}
