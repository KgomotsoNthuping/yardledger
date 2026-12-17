using Microsoft.AspNetCore.Mvc;
using YardLedger.Api.Contracts.Ledger;
using YardLedger.Application.Ledger;
using YardLedger.Domain.Ledger;

namespace YardLedger.Api.Controllers;

[Route("api/v1/journals")]
[Tags("Ledger")]
public sealed class JournalsController(IJournalStore journals) : RentalControllerBase
{
    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(JournalResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<JournalResponse>> Get(Guid id, CancellationToken cancellationToken) =>
        ToResponse(await journals.GetAsync(id, cancellationToken));

    [HttpPost]
    [ProducesResponseType(typeof(JournalResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(JournalResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<JournalResponse>> Post(PostJournalRequest request, CancellationToken cancellationToken)
    {
        var result = await journals.PostManualAsync(request.TenantId, request.SourceId, request.PostingDate,
            request.Lines.Select(x => x is null ? null! : new JournalLine(x.Account, x.DebitCents, x.CreditCents)).ToArray(), cancellationToken);
        var response = ToResponse(result.Journal);
        return result.Created ? CreatedAtAction(nameof(Get), new { id = response.Id }, response) : Ok(response);
    }

    [HttpPost("{id:guid}/reversal")]
    [ProducesResponseType(typeof(JournalResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(JournalResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<JournalResponse>> Reverse(Guid id, ReverseJournalRequest request, CancellationToken cancellationToken)
    {
        var result = await journals.ReverseAsync(id, request.PostingDate, cancellationToken);
        var response = ToResponse(result.Journal);
        return result.Created ? CreatedAtAction(nameof(Get), new { id = response.Id }, response) : Ok(response);
    }

    private static JournalResponse ToResponse(Journal journal) => new(journal.Id, journal.TenantId,
        journal.SourceType, journal.SourceId, journal.ReversesJournalId, journal.PostingDate,
        journal.Entries.OrderBy(x => x.LineNumber).Select(x =>
            new JournalEntryResponse(x.LineNumber, x.Account, x.DebitCents, x.CreditCents)).ToArray());
}
