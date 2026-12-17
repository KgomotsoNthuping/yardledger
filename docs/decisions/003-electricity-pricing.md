# 003 — Effective tariff and block policy

## Decision

Readings are cumulative integer Wh. Price the half-open date interval, distributing residual Wh to earlier days. Use landlord tariff versions effective at each day's start. Apply one block threshold per unit per calendar month, accounting for all previously billed days in that month. Round summed interval milli-cents once to cents, half away from zero. Require a single tenant lease for the entire interval and a tariff for every day. Reject meter resets and gaps for manual review.

## Cost and alternatives

Rounding each day would accumulate cent drift. Resetting blocks when rates change would grant extra allowance. Assigning an interval to a tenant after a lease change risks billing the wrong person. Persisting daily usage costs rows but makes threshold carry-forward auditable and concurrent duplicates enforceable through a unique unit/day key. The landlord advisory lock serializes tariff edits and readings across replicas; it does not replace database uniqueness and owner-scoped foreign keys.

The [hand calculation tests](../../tests/YardLedger.UnitTests/Electricity/TariffHandCalculationTests.cs) and [PostgreSQL proof](../../tests/YardLedger.IntegrationTests/ElectricityPersistenceTests.cs) exercise this policy. The proof calculates July's separate block, uneven daily Wh and a shared allowance across two readings and a midmonth rate change independently of the calculator.
