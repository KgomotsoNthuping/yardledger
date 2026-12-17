using YardLedger.Domain.Payments;

namespace YardLedger.Application.Payments;

public sealed record AllocationResult(Guid? RentChargeId, Guid? ElectricityChargeId, long AmountCents);
public sealed record PaymentResult(Payment Payment, IReadOnlyList<AllocationResult> Allocations,
    long UnallocatedCents, bool Created);

public interface IPaymentStore
{
    Task<PaymentResult> PostAsync(Guid tenantId, Guid paymentId, DateOnly date, long amountCents,
        PaymentMethod method, CancellationToken cancellationToken);
    Task<PaymentResult> GetAsync(Guid tenantId, Guid paymentId, CancellationToken cancellationToken);
}
