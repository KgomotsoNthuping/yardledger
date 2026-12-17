using Microsoft.AspNetCore.Mvc;
using YardLedger.Api.Contracts.Payments;
using YardLedger.Application.Payments;

namespace YardLedger.Api.Controllers;

[Route("api/v1/tenants/{tenantId:guid}/payments")]
[Tags("Payments")]
public sealed class PaymentsController(IPaymentStore payments) : RentalControllerBase
{
    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(PaymentResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<PaymentResponse>> Get(Guid tenantId, Guid id, CancellationToken token) =>
        ToResponse(await payments.GetAsync(tenantId, id, token));

    [HttpPost]
    [ProducesResponseType(typeof(PaymentResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(PaymentResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<PaymentResponse>> Create(Guid tenantId, CreatePaymentRequest request, CancellationToken token)
    {
        var result = await payments.PostAsync(tenantId, request.SourceId, request.Date, request.AmountCents, request.Method, token);
        var response = ToResponse(result);
        return result.Created ? CreatedAtAction(nameof(Get), new { tenantId, id = response.Id }, response) : Ok(response);
    }

    private static PaymentResponse ToResponse(PaymentResult result) => new(result.Payment.Id, result.Payment.TenantId,
        result.Payment.Date, result.Payment.AmountCents, result.Payment.Method, result.UnallocatedCents,
        result.Allocations.Select(x => new PaymentAllocationResponse(x.RentChargeId, x.ElectricityChargeId, x.AmountCents)).ToArray());
}
