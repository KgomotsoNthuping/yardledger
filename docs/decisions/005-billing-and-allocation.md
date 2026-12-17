# 005 — Monthly billing and payment allocation

## Decision

Bill only leases active on the first South African calendar day of each month, with inclusive lease end dates and no automatic proration. A trusted worker catches up at startup and hourly using the injected UTC clock and South African calendar. Use a unique landlord/lease/month charge key and one transaction for the charge and its journal, so replicas cannot both post the same rent. A vacant unit produces no charge.

Payments post the full receipt once to cash or bank and tenant receivables. Inside the same transaction, allocate against unpaid rent and electricity charges dated no later than the receipt, oldest charge date then charge ID. Allocation links do not post money again. Serialize competing payments with a tenant-scoped PostgreSQL transaction advisory lock, backed by unique source keys, scoped foreign keys and deferred validation. Keep surplus as receivable credit; automatic allocation to later charges is deferred. Corrections must preserve the ledger audit trail.

## Alternatives and costs

A process-local mutex cannot protect a multi-replica deployment, and a scheduler that only runs on the first day misses rent when the service sleeps. A mutable balance or an allocation that creates another journal can obscure or double-count receipts. Proration and automatic future-credit application require additional documented rules; neither is silently assumed. Catch-up may perform multiple transactions and compete with another replica. Database constraints and tenant locks trade throughput for correctness, and allocation links add storage. Sleeping hosts cannot execute hourly work until they wake.

## Executable proof

- [July reference case, first-day boundaries and independent replicas](../../tests/YardLedger.IntegrationTests/RentBillingTests.cs): three July charges (250000 + 200000 + 180000 = 630000 cents), one vacant unit, two concurrent scopes, no extra charge after replay and exact balanced journal lines.
- [Forced stale preflight, crash rollback, lost acknowledgement and midnight recovery](../../tests/YardLedger.IntegrationTests/BillingRecoveryTests.cs).
- [Partial and surplus receipts, oldest-first mixed charges, concurrent payments and database allocation limits](../../tests/YardLedger.IntegrationTests/PaymentAllocationTests.cs).
