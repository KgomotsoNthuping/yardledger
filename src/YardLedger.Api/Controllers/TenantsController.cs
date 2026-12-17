using Microsoft.AspNetCore.Mvc;
using YardLedger.Api.Contracts.Rentals;
using YardLedger.Api.Mappings;
using YardLedger.Application.Rentals;

namespace YardLedger.Api.Controllers;

[Route("api/v1/tenants")]
[Tags("Tenants")]
public sealed class TenantsController(IRentalStore rentals) : RentalControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(TenantResponse[]), StatusCodes.Status200OK)]
    public async Task<ActionResult<TenantResponse[]>> List(CancellationToken cancellationToken) =>
        (await rentals.TenantsAsync(cancellationToken)).Select(x => x.ToResponse()).ToArray();

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(TenantResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<TenantResponse>> Get(Guid id, CancellationToken cancellationToken) =>
        (await rentals.TenantAsync(id, cancellationToken)).ToResponse();

    [HttpPost]
    [ProducesResponseType(typeof(TenantResponse), StatusCodes.Status201Created)]
    public async Task<ActionResult<TenantResponse>> Create(CreateTenantRequest request, CancellationToken cancellationToken)
    {
        var tenant = await rentals.AddTenantAsync(request.FirstName, request.LastName, request.PaymentReference,
            request.PhoneNumber, request.Email, cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = tenant.Id }, tenant.ToResponse());
    }
}
