using YardLedger.Domain.Exceptions;

namespace YardLedger.Domain.Ledger;

public sealed record StatementMovement(Guid JournalId, DateOnly Date, string SourceType,
    long DebitCents, long CreditCents);

public sealed record StatementLine(Guid JournalId, DateOnly Date, string SourceType,
    long DebitCents, long CreditCents, long BalanceCents);

public sealed record TenantStatement(Guid TenantId, DateOnly From, DateOnly To,
    long OpeningBalanceCents, long ClosingBalanceCents, IReadOnlyList<StatementLine> Lines)
{
    public static TenantStatement Build(Guid tenantId, DateOnly from, DateOnly to, long openingBalanceCents,
        IReadOnlyList<StatementMovement> movements)
    {
        if (tenantId == Guid.Empty || from == default || to == default || from > to || movements is null)
            throw new DomainValidationException("The statement range is invalid.");
        var lines = new List<StatementLine>(movements.Count);
        decimal balance = openingBalanceCents;
        foreach (var movement in movements.OrderBy(x => x.Date).ThenBy(x => x.JournalId))
        {
            if (movement.JournalId == Guid.Empty || movement.Date < from || movement.Date > to ||
                string.IsNullOrWhiteSpace(movement.SourceType) || movement.DebitCents < 0 || movement.CreditCents < 0)
                throw new DomainValidationException("The statement movement is invalid.");
            balance += (decimal)movement.DebitCents - movement.CreditCents;
            if (balance > long.MaxValue || balance < long.MinValue)
                throw new DomainConflictException("The statement balance exceeds the supported range.");
            lines.Add(new(movement.JournalId, movement.Date, movement.SourceType,
                movement.DebitCents, movement.CreditCents, (long)balance));
        }
        return new(tenantId, from, to, openingBalanceCents, (long)balance, lines);
    }
}
