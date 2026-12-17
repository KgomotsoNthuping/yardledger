using System.ComponentModel.DataAnnotations;

namespace YardLedger.Api.Contracts.Banking;

public sealed class RegisterBankAccountRequest
{
    [Required, StringLength(80, MinimumLength = 1)] public string Label { get; init; } = string.Empty;
}

public sealed record BankAccountResponse(Guid Id, string Label);
public sealed record BankImportResponse(int Posted, int Replayed, int Pending);
