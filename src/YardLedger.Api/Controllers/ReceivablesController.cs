using Microsoft.AspNetCore.Mvc;
using YardLedger.Api.Contracts.Ledger;
using YardLedger.Application.Ledger;

namespace YardLedger.Api.Controllers;

[Route("api/v1/tenants/{tenantId:guid}/receivable-balance")]
[Tags("Ledger")]
public sealed class ReceivablesController(IJournalStore journals) : RentalControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(ReceivableBalanceResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<ReceivableBalanceResponse>> Get(Guid tenantId, CancellationToken cancellationToken) =>
        new ReceivableBalanceResponse(tenantId, await journals.ReceivableBalanceAsync(tenantId, cancellationToken));
}
