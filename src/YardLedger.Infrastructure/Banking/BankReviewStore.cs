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

public sealed class BankReviewStore(RentalDbContext database, ILandlordContext landlord,
    PaymentStore payments, TimeProvider clock) : IBankReviewStore
{
    public async Task<BankReviewQueue> PendingAsync(Guid accountId, int offset, int limit, CancellationToken token)
    {
        if (offset < 0 || limit is < 1 or > 100 || offset > 1_000_000)
            throw new DomainValidationException("Review pagination is invalid.");
        await CheckAccount(accountId, token);
        var rows = await database.BankTransactions.AsNoTracking()
            .Where(x => x.AccountId == accountId && x.Status == BankTransactionStatus.Pending)
            .OrderBy(x => x.PostedDate).ThenBy(x => x.Id).Skip(offset).Take(limit + 1).ToArrayAsync(token);
        return new(rows.Take(limit).ToArray(), rows.Length > limit ? offset + limit : null);
    }

    public async Task<BankReviewResult> GetAsync(Guid accountId, Guid rowId, CancellationToken token)
    {
        var row = await database.BankTransactions.AsNoTracking()
            .SingleOrDefaultAsync(x => x.AccountId == accountId && x.Id == rowId, token)
            ?? throw new ResourceNotFoundException();
        var decision = await database.BankReviewDecisions.AsNoTracking()
            .SingleOrDefaultAsync(x => x.BankTransactionId == rowId, token);
        return new(row, decision, false);
    }

    public async Task<BankReviewResult> DecideAsync(Guid accountId, Guid rowId, BankReviewAction action,
        Guid? tenantId, BankDismissReason? reason, bool confirmUnidentified, CancellationToken token)
    {
        if ((action == BankReviewAction.Post && (tenantId is null || tenantId == Guid.Empty || reason is not null)) ||
            (action == BankReviewAction.Dismiss && (tenantId is not null || reason is null || !Enum.IsDefined(reason.Value) || confirmUnidentified)) ||
            !Enum.IsDefined(action))
            throw new DomainValidationException("The review decision is invalid.");

        await using var transaction = await database.Database.BeginTransactionAsync(token);
        await BankOwnerLock.LockAsync(database, transaction, landlord.LandlordId, token);
        var row = await database.BankTransactions.SingleOrDefaultAsync(x => x.AccountId == accountId && x.Id == rowId, token)
            ?? throw new ResourceNotFoundException();
        if (row.Status != BankTransactionStatus.Pending)
        {
            var prior = await database.BankReviewDecisions.AsNoTracking()
                .SingleOrDefaultAsync(x => x.BankTransactionId == rowId, token);
            if (prior is not null && prior.Action == action && prior.TenantId == tenantId && prior.Reason == reason)
                return new(row, prior, false);
            throw new ResourceConflictException();
        }

        Payment? payment = null;
        if (action == BankReviewAction.Post)
        {
            if (!row.HasBankId && !confirmUnidentified)
                throw new DomainValidationException("An unidentified bank row requires explicit confirmation.");
            if (!await database.Tenants.AnyAsync(x => x.Id == tenantId, token))
                throw new ResourceNotFoundException();
            payment = (await payments.PostWithinTransactionAsync(transaction, tenantId!.Value, Guid.NewGuid(),
                row.PostedDate, row.AmountCents, PaymentMethod.Eft, token)).Payment;
            row.Resolve(payment);
        }
        else row.Dismiss();

        var decision = new BankReviewDecision(row, action, tenantId, payment?.Id, reason, clock.GetUtcNow());
        database.BankReviewDecisions.Add(decision);
        await database.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return new(row, decision, true);
    }

    private async Task CheckAccount(Guid accountId, CancellationToken token)
    {
        if (!await database.BankAccounts.AnyAsync(x => x.Id == accountId, token))
            throw new ResourceNotFoundException();
    }
}
