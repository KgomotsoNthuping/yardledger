using Microsoft.AspNetCore.Mvc;
using YardLedger.Api.Contracts.Rentals;
using YardLedger.Api.Mappings;
using YardLedger.Application.Rentals;

namespace YardLedger.Api.Controllers;

[Route("api/v1/leases")]
[Tags("Leases")]
public sealed class LeasesController(IRentalStore rentals) : RentalControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(LeaseResponse[]), StatusCodes.Status200OK)]
    public async Task<ActionResult<LeaseResponse[]>> List(CancellationToken cancellationToken) =>
        (await rentals.LeasesAsync(cancellationToken)).Select(x => x.ToResponse()).ToArray();

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(LeaseResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<LeaseResponse>> Get(Guid id, CancellationToken cancellationToken) =>
        (await rentals.LeaseAsync(id, cancellationToken)).ToResponse();

    [HttpPost]
    [ProducesResponseType(typeof(LeaseResponse), StatusCodes.Status201Created)]
    public async Task<ActionResult<LeaseResponse>> Create(CreateLeaseRequest request, CancellationToken cancellationToken)
    {
        var lease = await rentals.AddLeaseAsync(request.UnitId, request.TenantId, request.StartDate, request.EndDate,
            request.MonthlyRentCents, request.DepositCents, cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = lease.Id }, lease.ToResponse());
    }
}
