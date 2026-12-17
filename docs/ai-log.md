# AI use log

## Planning and foundation

- Requested a review of Project 3, a GitHub workflow, hosting feasibility and a first implementation that can continue across sessions.
- The assistant proposed the 24-step sequence, synthetic reconciliation examples and a separate deployment from the existing company website. The first source package implements the .NET solution, exact package pins, local liveness check, calendar conversion, tests and continuity documents.

##  Continuous integration

- The assistant added a GitHub Actions workflow that reads the SDK version from global.json and checks the whole solution. 

## Docker and PostgreSQL

- Requested .NET SDK 11.0.100 and PostgreSQL 18.6. I added Docker Compose and tested how the API responds when PostgreSQL stops and restarts.

## PostgreSQL persistence and scoped rental access

- Selected a PostgreSQL exclusion constraint for overlapping leases. Application collection checks alone cannot coordinate two processes.
- Corrected a transitive EF Core Relational version conflict by pinning it to the existing EF Core 10.0.12 baseline. Replaced a vulnerable transitive cryptography package and runtime with 10.0.16 after restore identified CVE-2026-128145.
- Corrected the PostgreSQL Testcontainers command configuration after reviewing the pinned module source.

## Linked reversal and independent ledger proof

- Added immutable reversal journals with one linked reversal per original manual journal.
- Added a PostgreSQL constraint trigger that checks reversed entries, ownership and tenant against the original. Tests compare tenant balances to independent SQL sums and exercise concurrent reversal requests.

## Billing concurrency and recovery proof

- Injected an interruption after rows were saved but before commit and verified a new context can retry from an empty database state. Replayed a committed charge after a simulated lost acknowledgement.
- Used an adjustable UTC clock to exercise the actual worker cycle immediately before and at South African midnight, then catch up a missed month after downtime.
- The first full run exposed two older tests failing while integration collections ran together. Serialised integration collections to keep shared host and database fixture activity isolated; the explicit two-context race remains concurrent. The full suite then passed.
