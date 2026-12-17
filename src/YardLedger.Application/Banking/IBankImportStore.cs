using YardLedger.Domain.Banking;

namespace YardLedger.Application.Banking;

public sealed record BankImportResult(int Posted, int Replayed, int Pending);

public interface IBankImportStore
{
    Task<BankAccount> RegisterAsync(string label, CancellationToken token);
    Task<IReadOnlyList<BankAccount>> AccountsAsync(CancellationToken token);
    Task<BankAccount> GetAccountAsync(Guid accountId, CancellationToken token);
    Task<BankImportResult> ImportAsync(Guid accountId, IReadOnlyList<BankCsvRow> rows,
        string fileHash, CancellationToken token);
}
