# 002 — Balanced immutable journals

## Decision

Use a tenant-scoped journal header and 2–100 immutable entries with fixed account codes and positive integer-cent debits or credits. Canonical line ordering supports deterministic replay comparison. Tenant balances are derived from account 1100 without a mutable stored balance. Deposit liabilities remain separate from rental income.

One immutable source key per landlord and source type identifies a financial event. Manual posting owns one transaction containing the header and every entry. The unique source index decides concurrent winners. Identical replay returns the existing journal; changed content conflicts. Automated source records join the same transaction as their journal and allocations.

Application validation provides early errors. PostgreSQL checks, composite foreign keys, deferred balance triggers and transaction-stamped entry insertion provide authoritative persistence rules. Update, delete and truncate triggers keep committed journals append-only. Manual journal corrections use linked reversing journals; the original entries are preserved.

## Alternatives and costs

A running tenant balance alone cannot explain individual changes. Application-only validation can be bypassed by another writer and cannot arbitrate replica races. An ordinary row CHECK cannot validate a sum across journal entries. Persisted editable drafts add a lifecycle that this backend does not need for manual postings.

Deferred triggers allow an atomic multi-row insert before checking the final journal. Entry-level triggers keep balance validation active if a client changes constraint timing. The xid8 stamp blocks later additions to committed journals. The cost is PostgreSQL-specific migration SQL, repeated bounded aggregate checks and a requirement to preserve these triggers in later migrations. Runtime roles must be restricted because a privileged database owner can disable triggers.

PostgreSQL documents [constraint trigger timing](https://www.postgresql.org/docs/18/sql-createtrigger.html), [SET CONSTRAINTS](https://www.postgresql.org/docs/18/sql-set-constraints.html) and [transaction IDs](https://www.postgresql.org/docs/18/functions-info.html).

Executable evidence: [journal domain tests](../../tests/YardLedger.UnitTests/Ledger/JournalTests.cs), [database posting constraints and replay](../../tests/YardLedger.IntegrationTests/LedgerPersistenceTests.cs), [reversal proof](../../tests/YardLedger.IntegrationTests/ReversalProofTests.cs) and [independent statement reconciliation](../../tests/YardLedger.IntegrationTests/TenantStatementReconciliationTests.cs).
