using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using YardLedger.Api.Contracts.Banking;
using YardLedger.Application.Banking;
using YardLedger.Domain.Exceptions;

namespace YardLedger.Api.Controllers;

[Route("api/v1/bank-accounts")]
[Tags("Bank imports")]
public sealed class BankAccountsController(IBankImportStore imports) : RentalControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(BankAccountResponse[]), StatusCodes.Status200OK)]
    public async Task<ActionResult<BankAccountResponse[]>> List(CancellationToken token) =>
        (await imports.AccountsAsync(token)).Select(x => new BankAccountResponse(x.Id, x.Label)).ToArray();

    [HttpGet("{accountId:guid}")]
    [ProducesResponseType(typeof(BankAccountResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<BankAccountResponse>> Get(Guid accountId, CancellationToken token)
    {
        var account = await imports.GetAccountAsync(accountId, token);
        return new BankAccountResponse(account.Id, account.Label);
    }

    [HttpPost]
    [ProducesResponseType(typeof(BankAccountResponse), StatusCodes.Status201Created)]
    public async Task<ActionResult<BankAccountResponse>> Register(RegisterBankAccountRequest request, CancellationToken token)
    {
        var account = await imports.RegisterAsync(request.Label, token);
        return CreatedAtAction(nameof(Get), new { accountId = account.Id }, new BankAccountResponse(account.Id, account.Label));
    }

    [HttpPost("{accountId:guid}/imports")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(1_048_576)]
    [RequestFormLimits(MultipartBodyLengthLimit = 1_048_576)]
    [ProducesResponseType(typeof(BankImportResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<BankImportResponse>> Import(Guid accountId, IFormFile? file, CancellationToken token)
    {
        if (file is null || file.Length is < 1 or > 524_288)
            throw new DomainValidationException("The bank CSV must be between 1 byte and 512 KiB.");
        await imports.GetAccountAsync(accountId, token);
        await using var stream = new MemoryStream();
        await file.CopyToAsync(stream, token);
        var data = stream.ToArray();
        if (data.Length != file.Length) throw new DomainValidationException("The bank CSV upload is incomplete.");
        string csv;
        try { csv = new UTF8Encoding(false, true).GetString(data); }
        catch (DecoderFallbackException) { throw new DomainValidationException("The bank CSV must be UTF-8."); }
        var rows = BankCsvParser.Parse(csv);
        var hash = Convert.ToHexStringLower(SHA256.HashData(data));
        var result = await imports.ImportAsync(accountId, rows, hash, token);
        return new BankImportResponse(result.Posted, result.Replayed, result.Pending);
    }
}
