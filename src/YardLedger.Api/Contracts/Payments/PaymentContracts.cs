using System.ComponentModel.DataAnnotations;
using YardLedger.Domain.Payments;

namespace YardLedger.Api.Contracts.Payments;

public sealed class CreatePaymentRequest
{
    [Required] public Guid SourceId { get; init; }
    [Required] public DateOnly Date { get; init; }
    [Range(1, long.MaxValue)] public long AmountCents { get; init; }
    [Required] public PaymentMethod Method { get; init; }
}

public sealed record PaymentAllocationResponse(Guid? RentChargeId, Guid? ElectricityChargeId, long AmountCents);
public sealed record PaymentResponse(Guid Id, Guid TenantId, DateOnly Date, long AmountCents,
    PaymentMethod Method, long UnallocatedCents, PaymentAllocationResponse[] Allocations);
