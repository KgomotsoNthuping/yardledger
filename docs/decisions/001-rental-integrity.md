# 001 — Rental integrity across application instances

The application can run on multiple replicas. A landlord's records must remain separate and a unit cannot have overlapping leases.

Considered application checks with process locks, serialisable transactions and PostgreSQL constraints. Selected global ownership query filters, composite ownership foreign keys, unique indexes and a GiST exclusion constraint over the inclusive lease date range. Loaded domain collections provide early validation, while PostgreSQL decides conflicting concurrent writes.

The cost is PostgreSQL-specific migration SQL and the btree_gist extension. Database administrators retain privileged database access. Application query filters do not replace database administration controls. Both stale-context saves and HTTP requests are tested against a real database.

Private routes require signed landlord bearer tokens. An offline issuer supports controlled demonstrations. Integration tests verify private-route authentication and cross-owner financial isolation; full account sign-in and session lifecycle remain future work. See [rental persistence tests](../../tests/YardLedger.IntegrationTests/RentalPersistenceTests.cs) and [financial access tests](../../tests/YardLedger.IntegrationTests/FinancialAccessTests.cs).
