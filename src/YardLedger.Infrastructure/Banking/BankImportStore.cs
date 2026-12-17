using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using YardLedger.Application.Banking;
using YardLedger.Application.Exceptions;
using YardLedger.Application.Rentals;
using YardLedger.Domain.Banking;
using YardLedger.Domain.Exceptions;
using YardLedger.Domain.Payments;
using YardLedger.Infrastructure.Payments;
using YardLedger.Infrastructure.Persistence;

namespace YardLedger.Infrastructure.Banking;

public sealed class BankImportStore(RentalDbContext database, ILandlordContext landlord, PaymentStore payments)
    : IBankImportStore
{
    public async Task<BankAccount> RegisterAsync(string label, CancellationToken token)
    {
        var account = new BankAccount(landlord.LandlordId, label);
        database.BankAccounts.Add(account);
        await database.SaveChangesAsync(token);
        return account;
    }

    public async Task<IReadOnlyList<BankAccount>> AccountsAsync(CancellationToken token) =>
        await database.BankAccounts.AsNoTracking().OrderBy(x => x.Label).ThenBy(x => x.Id).ToArrayAsync(token);

    public async Task<BankAccount> GetAccountAsync(Guid accountId, CancellationToken token) =>
        await database.BankAccounts.AsNoTracking().SingleOrDefaultAsync(x => x.Id == accountId, token)
            ?? throw new ResourceNotFoundException();

    public async Task<BankImportResult> ImportAsync(Guid accountId, IReadOnlyList<BankCsvRow> rows,
        string fileHash, CancellationToken token)
    {
        if (fileHash.Length != 64 || fileHash.Any(x => !char.IsAsciiHexDigit(x)))
            throw new DomainValidationException("The bank CSV is invalid.");
        await using var transaction = await database.Database.BeginTransactionAsync(token);
        await LockLandlord(transaction, token);
        if (!await database.BankAccounts.AnyAsync(x => x.Id == accountId, token))
            throw new ResourceNotFoundException();

        var posted = 0; var replayed = 0; var pending = 0;
        var seen = new Dictionary<string, BankCsvRow>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            var identity = row.TransactionId ?? $"MISSING:{fileHash}:{row.RowNumber:D4}";
            if (seen.TryGetValue(identity, out var earlier))
            {
                if (earlier.PostedDate != row.PostedDate || earlier.AmountCents != row.AmountCents ||
                    earlier.Reference != row.Reference || (earlier.TransactionId is null) != (row.TransactionId is null))
                    throw new ResourceConflictException();
                replayed++;
                continue;
            }
            seen.Add(identity, row);
            var existing = await database.BankTransactions.AsNoTracking().SingleOrDefaultAsync(x =>
                x.AccountId == accountId && x.TransactionId == identity, token);
            if (existing is not null)
            {
                if (!existing.Matches(row.PostedDate, row.AmountCents, row.Reference, row.TransactionId is not null))
                    throw new ResourceConflictException();
                replayed++;
                continue;
            }

            Payment? payment = null;
            if (row.TransactionId is not null && row.Reference.Length > 0)
            {
                var tenant = await database.Tenants.AsNoTracking()
                    .SingleOrDefaultAsync(x => x.PaymentReference == row.Reference, token);
                if (tenant is not null)
                {
                    payment = (await payments.PostWithinTransactionAsync(transaction, tenant.Id, Guid.NewGuid(),
                        row.PostedDate, row.AmountCents, PaymentMethod.Eft, token)).Payment;
                }
            }
            database.BankTransactions.Add(new BankTransaction(landlord.LandlordId, accountId, identity,
                row.PostedDate, row.AmountCents, row.Reference, row.TransactionId is not null, payment));
            if (payment is null) pending++; else posted++;
        }
        await database.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return new(posted, replayed, pending);
    }

    private async Task LockLandlord(IDbContextTransaction transaction, CancellationToken token)
    {
        await using var command = database.Database.GetDbConnection().CreateCommand();
        command.Transaction = transaction.GetDbTransaction();
        command.CommandText = "SELECT pg_advisory_xact_lock(hashtextextended(@owner, 0))";
        var parameter = command.CreateParameter(); parameter.ParameterName = "owner";
        parameter.Value = landlord.LandlordId.ToString("N"); command.Parameters.Add(parameter);
        await command.ExecuteScalarAsync(token);
    }
}
