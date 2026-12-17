using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using YardLedger.Api.Contracts.Banking;
using YardLedger.Application.Banking;
using YardLedger.Domain.Banking;

namespace YardLedger.Api.Controllers;

[Route("api/v1/bank-accounts/{accountId:guid}/transactions")]
[Tags("Bank review")]
public sealed class BankReviewsController(IBankReviewStore reviews) : RentalControllerBase
{
    [HttpGet("pending")]
    [ProducesResponseType(typeof(BankReviewQueueResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<BankReviewQueueResponse>> Pending(Guid accountId, CancellationToken token,
        [FromQuery, Range(0, 1_000_000)] int offset = 0, [FromQuery, Range(1, 100)] int limit = 50)
    {
        var page = await reviews.PendingAsync(accountId, offset, limit, token);
        return new BankReviewQueueResponse(page.Items.Select(x => Map(x, null)).ToArray(), page.NextOffset);
    }

    [HttpGet("{rowId:guid}")]
    [ProducesResponseType(typeof(BankReviewResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<BankReviewResponse>> Get(Guid accountId, Guid rowId, CancellationToken token)
    {
        var result = await reviews.GetAsync(accountId, rowId, token);
        return Map(result.Transaction, result.Decision);
    }

    [HttpPost("{rowId:guid}/resolution")]
    [ProducesResponseType(typeof(BankReviewResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(BankReviewResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<BankReviewResponse>> Decide(Guid accountId, Guid rowId,
        DecideBankTransactionRequest request, CancellationToken token)
    {
        var result = await reviews.DecideAsync(accountId, rowId, request.Action, request.TenantId,
            request.Reason, request.ConfirmUnidentified, token);
        var response = Map(result.Transaction, result.Decision);
        return result.Created ? CreatedAtAction(nameof(Get), new { accountId, rowId }, response) : Ok(response);
    }

    private static BankReviewResponse Map(BankTransaction row, BankReviewDecision? decision) => new(
        row.Id, row.AccountId, row.TransactionId, row.PostedDate, row.AmountCents, row.Reference,
        row.HasBankId, row.Status, row.TenantId, row.PaymentId, decision is null ? null : new BankDecisionResponse(
            decision.Action, decision.TenantId, decision.PaymentId, decision.Reason, decision.DecidedAtUtc));
}
