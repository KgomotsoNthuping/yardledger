using System.ComponentModel.DataAnnotations;
using YardLedger.Domain.Ledger;

namespace YardLedger.Api.Contracts.Ledger;

public sealed class PostJournalRequest
{
    [Required]
    public Guid TenantId { get; init; }
    [Required]
    public Guid SourceId { get; init; }
    [Required]
    public DateOnly PostingDate { get; init; }
    [Required, MinLength(2), MaxLength(Journal.MaximumLines)]
    public JournalLineRequest[] Lines { get; init; } = [];
}

public sealed class JournalLineRequest
{
    [EnumDataType(typeof(LedgerAccount))]
    public LedgerAccount Account { get; init; }
    [Range(typeof(long), "0", "9223372036854775807")]
    public long DebitCents { get; init; }
    [Range(typeof(long), "0", "9223372036854775807")]
    public long CreditCents { get; init; }
}
