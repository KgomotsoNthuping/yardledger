using Microsoft.AspNetCore.Mvc;
using YardLedger.Api.Contracts.Electricity;
using YardLedger.Application.Electricity;
using YardLedger.Domain.Electricity;

namespace YardLedger.Api.Controllers;

[Route("api/v1/tariffs")]
[Tags("Electricity")]
public sealed class TariffsController(IElectricityStore electricity) : RentalControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(TariffResponse[]), StatusCodes.Status200OK)]
    public async Task<ActionResult<TariffResponse[]>> List(CancellationToken token) =>
        (await electricity.TariffsAsync(token)).Select(Map).ToArray();

    [HttpPost]
    [ProducesResponseType(typeof(TariffResponse), StatusCodes.Status201Created)]
    public async Task<ActionResult<TariffResponse>> Create(CreateTariffRequest request, CancellationToken token)
    {
        var tariff = await electricity.AddTariffAsync(request.EffectiveFrom, request.BlockThresholdWh,
            request.FirstBlockCentsPerKwh, request.SecondBlockCentsPerKwh, token);
        return Created($"/api/v1/tariffs/{tariff.Id}", Map(tariff));
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(TariffResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<TariffResponse>> Get(Guid id, CancellationToken token)
    {
        var tariff = (await electricity.TariffsAsync(token)).SingleOrDefault(x => x.Id == id);
        return tariff is null ? NotFound() : Map(tariff);
    }

    private static TariffResponse Map(Tariff tariff) => new(tariff.Id, tariff.EffectiveFrom,
        tariff.BlockThresholdWh, tariff.FirstBlockCentsPerKwh, tariff.SecondBlockCentsPerKwh);
}
