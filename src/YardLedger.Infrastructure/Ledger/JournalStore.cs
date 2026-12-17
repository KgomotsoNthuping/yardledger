using System.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using YardLedger.Application.Exceptions;
using YardLedger.Application.Ledger;
using YardLedger.Application.Rentals;
using YardLedger.Domain.Exceptions;
using YardLedger.Domain.Ledger;
using YardLedger.Infrastructure.Persistence;

namespace YardLedger.Infrastructure.Ledger;

public sealed class JournalStore(RentalDbContext database, ILandlordContext landlord) : IJournalStore
{
    public async Task<PostingResult> PostManualAsync(Guid tenantId, Guid sourceId, DateOnly postingDate,
        IReadOnlyCollection<JournalLine> lines, CancellationToken cancellationToken)
    {
        var journal = Journal.CreateManual(landlord.LandlordId, tenantId, sourceId, postingDate, lines);
        if (!await database.Tenants.AnyAsync(x => x.Id == tenantId, cancellationToken))
            throw new ResourceNotFoundException();
        return await PostAsync(journal, cancellationToken);
    }

    public async Task<PostingResult> ReverseAsync(Guid journalId, DateOnly postingDate, CancellationToken cancellationToken)
    {
        var original = await GetAsync(journalId, cancellationToken);
        var reversal = Journal.Reverse(original, postingDate);
        return await PostAsync(reversal, cancellationToken);
    }

    private async Task<PostingResult> PostAsync(Journal journal, CancellationToken cancellationToken)
    {
        var existing = await FindSource(journal, cancellationToken);
        if (existing is not null) return Replay(existing, journal);

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        database.Journals.Add(journal);
        try
        {
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new PostingResult(journal, true);
        }
        catch (Exception error) when (error is DbUpdateException or PostgresException)
        {
            await transaction.DisposeAsync();
            var candidate = journal.Snapshot();
            foreach (var entry in journal.Entries.ToArray()) database.Entry(entry).State = EntityState.Detached;
            database.Entry(journal).State = EntityState.Detached;
            var postgres = error as PostgresException ?? error.InnerException as PostgresException;
            if (postgres?.SqlState == PostgresErrorCodes.UniqueViolation &&
                postgres.ConstraintName is "IX_journals_landlord_id_source_type_source_id" or "IX_journals_landlord_id_reverses_journal_id")
            {
                existing = await FindSource(journal, cancellationToken);
                if (existing is not null) return Replay(existing, candidate);
            }
            if (postgres?.SqlState == PostgresErrorCodes.ForeignKeyViolation)
                throw new ResourceNotFoundException();
            if (postgres?.SqlState == PostgresErrorCodes.CheckViolation)
                throw new DomainValidationException("The journal violates a ledger constraint.");
            throw;
        }
    }

    public async Task<Journal> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await database.Journals.AsNoTracking().Include(x => x.Entries).SingleOrDefaultAsync(x => x.Id == id, cancellationToken)
            ?? throw new ResourceNotFoundException();

    public async Task<long> ReceivableBalanceAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        if (!await database.Tenants.AnyAsync(x => x.Id == tenantId, cancellationToken))
            throw new ResourceNotFoundException();
        var balance = await (from entry in database.JournalEntries
                             join journal in database.Journals on entry.JournalId equals journal.Id
                             where journal.TenantId == tenantId && entry.Account == LedgerAccount.TenantReceivable
                             select (decimal)entry.DebitCents - entry.CreditCents).SumAsync(cancellationToken);
        if (balance > long.MaxValue || balance < long.MinValue)
            throw new DomainConflictException("The receivable balance exceeds the supported range.");
        return checked((long)balance);
    }

    public async Task<TenantStatement> StatementAsync(Guid tenantId, DateOnly from, DateOnly to,
        CancellationToken cancellationToken)
    {
        if (from == default || to == default || from > to)
            throw new DomainValidationException("The statement range is invalid.");
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead,
            cancellationToken);
        if (!await database.Tenants.AsNoTracking().AnyAsync(x => x.Id == tenantId, cancellationToken))
            throw new ResourceNotFoundException();

        var receivables = from entry in database.JournalEntries.AsNoTracking()
                          join journal in database.Journals.AsNoTracking() on entry.JournalId equals journal.Id
                          where journal.TenantId == tenantId && entry.Account == LedgerAccount.TenantReceivable
                          select new { entry, journal };
        var opening = await receivables.Where(x => x.journal.PostingDate < from)
            .SumAsync(x => (decimal)x.entry.DebitCents - x.entry.CreditCents, cancellationToken);
        if (opening > long.MaxValue || opening < long.MinValue)
            throw new DomainConflictException("The statement balance exceeds the supported range.");

        const int maximumLines = 10_000;
        var rows = await receivables.Where(x => x.journal.PostingDate >= from && x.journal.PostingDate <= to)
            .GroupBy(x => new { x.journal.Id, x.journal.PostingDate, x.journal.SourceType })
            .Select(group => new
            {
                group.Key.Id, group.Key.PostingDate, group.Key.SourceType,
                Debit = group.Sum(x => (decimal)x.entry.DebitCents),
                Credit = group.Sum(x => (decimal)x.entry.CreditCents)
            })
            .OrderBy(x => x.PostingDate).ThenBy(x => x.Id).Take(maximumLines + 1).ToArrayAsync(cancellationToken);
        if (rows.Length > maximumLines)
            throw new DomainValidationException("The statement contains too many movements; use a shorter range.");
        var movements = rows.Select(row =>
        {
            if (row.Debit > long.MaxValue || row.Credit > long.MaxValue)
                throw new DomainConflictException("The statement movement exceeds the supported range.");
            return new StatementMovement(row.Id, row.PostingDate, row.SourceType,
                (long)row.Debit, (long)row.Credit);
        }).ToArray();
        var statement = TenantStatement.Build(tenantId, from, to, (long)opening, movements);
        await transaction.CommitAsync(cancellationToken);
        return statement;
    }

    private Task<Journal?> FindSource(Journal candidate, CancellationToken cancellationToken) =>
        database.Journals.AsNoTracking().Include(x => x.Entries).SingleOrDefaultAsync(x =>
            x.SourceType == candidate.SourceType && x.SourceId == candidate.SourceId, cancellationToken);

    private static PostingResult Replay(Journal existing, Journal candidate) => existing.HasSamePosting(candidate)
        ? new PostingResult(existing, false) : throw new ResourceConflictException();
}
