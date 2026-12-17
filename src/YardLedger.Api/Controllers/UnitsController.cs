using Microsoft.AspNetCore.Mvc;
using YardLedger.Api.Contracts.Rentals;
using YardLedger.Api.Mappings;
using YardLedger.Application.Rentals;

namespace YardLedger.Api.Controllers;

[Route("api/v1/units")]
[Tags("Units")]
public sealed class UnitsController(IRentalStore rentals) : RentalControllerBase
{
    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(UnitResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<UnitResponse>> Get(Guid id, CancellationToken cancellationToken) =>
        (await rentals.UnitAsync(id, cancellationToken)).ToResponse();
}
