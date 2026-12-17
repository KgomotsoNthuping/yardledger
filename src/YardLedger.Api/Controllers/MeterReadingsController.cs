using Microsoft.AspNetCore.Mvc;
using YardLedger.Api.Contracts.Electricity;
using YardLedger.Application.Electricity;
using YardLedger.Domain.Electricity;

namespace YardLedger.Api.Controllers;

[Route("api/v1/units/{unitId:guid}/readings")]
[Tags("Electricity")]
public sealed class MeterReadingsController(IElectricityStore electricity) : RentalControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(ReadingResponse[]), StatusCodes.Status200OK)]
    public async Task<ActionResult<ReadingResponse[]>> List(Guid unitId, CancellationToken token) =>
        (await electricity.ReadingsAsync(unitId, token)).Select(x => Map(x, null)).ToArray();

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(ReadingResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<ReadingResponse>> Get(Guid unitId, Guid id, CancellationToken token)
    {
        var result = await electricity.GetReadingAsync(unitId, id, token);
        return Map(result.Reading, result.Charge);
    }

    [HttpPost]
    [ProducesResponseType(typeof(ReadingResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ReadingResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<ReadingResponse>> Create(Guid unitId, CreateReadingRequest request, CancellationToken token)
    {
        var result = await electricity.RecordAsync(unitId, request.Date, request.CumulativeWh, token);
        var response = Map(result.Reading, result.Charge);
        return result.Created ? CreatedAtAction(nameof(Get), new { unitId, id = response.Id }, response) : Ok(response);
    }

    private static ReadingResponse Map(MeterReading reading, ElectricityCharge? charge) =>
        new(reading.Id, reading.UnitId, reading.Date, reading.CumulativeWh,
            charge?.Id, charge?.UsageWh, charge?.AmountCents);
}
