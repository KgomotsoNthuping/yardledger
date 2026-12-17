using System.ComponentModel.DataAnnotations;

namespace YardLedger.Api.Contracts.Ledger;

public sealed class ReverseJournalRequest
{
    [Required]
    public DateOnly PostingDate { get; init; }
}
