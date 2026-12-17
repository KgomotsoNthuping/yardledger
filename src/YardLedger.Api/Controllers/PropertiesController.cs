using Microsoft.AspNetCore.Mvc;
using YardLedger.Api.Contracts.Rentals;
using YardLedger.Api.Mappings;
using YardLedger.Application.Rentals;

namespace YardLedger.Api.Controllers;

[Route("api/v1/properties")]
[Tags("Properties")]
public sealed class PropertiesController(IRentalStore rentals) : RentalControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(PropertyResponse[]), StatusCodes.Status200OK)]
    public async Task<ActionResult<PropertyResponse[]>> List(CancellationToken cancellationToken) =>
        (await rentals.PropertiesAsync(cancellationToken)).Select(x => x.ToResponse()).ToArray();

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(PropertyResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<PropertyResponse>> Get(Guid id, CancellationToken cancellationToken) =>
        (await rentals.PropertyAsync(id, cancellationToken)).ToResponse();

    [HttpPost]
    [ProducesResponseType(typeof(PropertyResponse), StatusCodes.Status201Created)]
    public async Task<ActionResult<PropertyResponse>> Create(CreatePropertyRequest request, CancellationToken cancellationToken)
    {
        var property = await rentals.AddPropertyAsync(request.Name, request.Address, cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = property.Id }, property.ToResponse());
    }

    [HttpGet("{id:guid}/units")]
    [ProducesResponseType(typeof(UnitResponse[]), StatusCodes.Status200OK)]
    public async Task<ActionResult<UnitResponse[]>> Units(Guid id, CancellationToken cancellationToken) =>
        (await rentals.UnitsAsync(id, cancellationToken)).Select(x => x.ToResponse()).ToArray();

    [HttpPost("{id:guid}/units")]
    [ProducesResponseType(typeof(UnitResponse), StatusCodes.Status201Created)]
    public async Task<ActionResult<UnitResponse>> AddUnit(Guid id, CreateUnitRequest request, CancellationToken cancellationToken)
    {
        var unit = await rentals.AddUnitAsync(id, request.Number, cancellationToken);
        return CreatedAtAction(nameof(UnitsController.Get), "Units", new { id = unit.Id }, unit.ToResponse());
    }
}
