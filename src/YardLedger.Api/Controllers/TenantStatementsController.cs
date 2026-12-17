using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using YardLedger.Api.Contracts.Ledger;
using YardLedger.Application.Ledger;
using YardLedger.Domain.Exceptions;
using YardLedger.Domain.Ledger;
using YardLedger.Api.Statements;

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
        var statement = await ReadStatementAsync(tenantId, from, to, cancellationToken);
        return new TenantStatementResponse(statement.TenantId, statement.From, statement.To,
            statement.OpeningBalanceCents, statement.ClosingBalanceCents,
            statement.Lines.Select(line => new StatementLineResponse(line.JournalId, line.Date,
                line.SourceType, line.DebitCents, line.CreditCents, line.BalanceCents)).ToArray());
    }

    [HttpGet("pdf")]
    [ProducesResponseType(typeof(void), StatusCodes.Status200OK, "application/pdf")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> GetPdf(Guid tenantId, [FromQuery] string? from,
        [FromQuery] string? to, CancellationToken cancellationToken)
    {
        var statement = await ReadStatementAsync(tenantId, from, to, cancellationToken);
        return File(TenantStatementPdf.Render(statement, cancellationToken), "application/pdf", "tenant-statement.pdf");
    }

    private async Task<TenantStatement> ReadStatementAsync(Guid tenantId, string? from,
        string? to, CancellationToken cancellationToken)
    {
        if (!DateOnly.TryParseExact(from, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var first) ||
            !DateOnly.TryParseExact(to, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var last))
            throw new DomainValidationException("The statement range is invalid.");
        return await journals.StatementAsync(tenantId, first, last, cancellationToken);
    }
}
