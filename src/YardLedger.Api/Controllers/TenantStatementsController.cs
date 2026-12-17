using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using YardLedger.Api.Contracts.Ledger;
using YardLedger.Application.Ledger;
using YardLedger.Domain.Exceptions;

namespace YardLedger.Api.Controllers;

[Route("api/v1/tenants/{tenantId:guid}/statements")]
[Tags("Ledger")]
public sealed class TenantStatementsController(IJournalStore journals) : RentalControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(TenantStatementResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<TenantStatementResponse>> Get(Guid tenantId, [FromQuery] string? from,
        [FromQuery] string? to, CancellationToken cancellationToken)
    {
        if (!DateOnly.TryParseExact(from, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var first) ||
            !DateOnly.TryParseExact(to, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var last))
            throw new DomainValidationException("The statement range is invalid.");
        var statement = await journals.StatementAsync(tenantId, first, last, cancellationToken);
        return new TenantStatementResponse(statement.TenantId, statement.From, statement.To,
            statement.OpeningBalanceCents, statement.ClosingBalanceCents,
            statement.Lines.Select(line => new StatementLineResponse(line.JournalId, line.Date,
                line.SourceType, line.DebitCents, line.CreditCents, line.BalanceCents)).ToArray());
    }
}
