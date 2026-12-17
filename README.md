# YardLedger

A backend for South African backyard rentals. The API manages owned properties, units, tenants and leases; posts balanced rent, electricity and payment journals; allocates receipts; imports overlapping bank CSV statements; reviews pending bank rows; and produces dated tenant receivable statements with scoped PostgreSQL persistence. PDF statements use the same receivable projection as JSON.

## Start locally

Run Docker Desktop in Linux container mode. From the folder containing YardLedger.slnx, initialise the local settings. Existing populated database credentials are preserved. The helper adds the signing key needed by the private rental routes.

```powershell
.\scripts\Initialize-LocalSettings.ps1
docker compose config --quiet
docker compose up --build --detach --wait
docker compose ps -a
```

The migration service should finish with exit code 0. PostgreSQL should be healthy and the API should be running. The first build can take several minutes. Only the API is published to the host, bound to 127.0.0.1 on port 5180. PostgreSQL uses a named volume at /var/lib/postgresql for version 18.6. Stop with docker compose down to retain the volume.

## Try the API

- [Scalar reference](http://127.0.0.1:5180/scalar/v1)
- [OpenAPI document](http://127.0.0.1:5180/openapi/v1.json)
- [Public API status](http://127.0.0.1:5180/api/v1/status)

The reference and status routes are public. All rental and financial routes require a signed landlord token. A local command issues the demonstration token. Its output should be captured as shown.

```powershell
$landlordId = [Guid]::NewGuid()
$token = docker compose run --rm --no-deps api --issue-demo-token $landlordId
$headers = @{ Authorization = "Bearer $($token.Trim())" }
Invoke-RestMethod http://127.0.0.1:5180/api/v1/properties -Headers $headers
```

Use the token in Scalar's Bearer authentication control. Reuse the landlord ID to access the same records later. Tokens expire after one hour. The offline token is for controlled demonstrations only; password sign-in, account provisioning, refresh and individual revocation remain future account-management work. See [persistence and identity details](docs/persistence.md).

To create and retrieve a synthetic property, unit, tenant and lease automatically, run this helper after Compose startup.

```powershell
.\scripts\Test-RentalFlow.ps1
```

To verify manual posting, replay, changed-source conflict, linked reversal and receivable cancellation, run the ledger helper. It creates its own synthetic rental workspace.

```powershell
.\scripts\Test-LedgerFlow.ps1
```

See [ledger rules](docs/ledger.md) for account codes, [payment allocation](docs/payments.md) for cash, EFT and surplus credit, [bank imports](docs/bank-imports.md) for CSV format and replay behavior, and [statements](docs/statements.md) for date-range balances.

The [HTTP request collection](requests/YardLedger.http) contains all current routes. For VS Code REST Client, supply the token through the Git-ignored requests/.env file using requests/.env.example. Populate the returned resource IDs locally. Scalar can also execute every operation. Follow the [synthetic HTTP walkthrough](docs/proof.md#http-walkthrough) for request order, expected balances and distinct review IDs.

## Build and test

The SDK is pinned to 11.0.100 and the application targets net10.0. Install an ASP.NET Core 10 runtime alongside the SDK for local tests. The deployed image uses the security-patched 10.0.16 runtime. Docker must be running for PostgreSQL Testcontainers tests. Install Poppler `pdftotext` on the test machine and put it on PATH (Ubuntu: `sudo apt-get install poppler-utils`; Windows: install a trusted Poppler distribution and add its binary directory to PATH). Verify with `pdftotext -v`. This test-only dependency is installed by CI and is not included in the API image.

```powershell
dotnet --version
.\scripts\Initialize-PdfFonts.ps1
dotnet restore YardLedger.slnx --locked-mode
dotnet build YardLedger.slnx --configuration Release --no-restore
dotnet test YardLedger.slnx --configuration Release --no-build
```

GitHub Actions runs the same checks and then builds and starts the Compose stack, reruns migrations and verifies the actual API before and after two restarts. CI creates and masks its temporary credentials and removes its own stack and volume afterward.

## Hosted deployment

Follow the [deployment and verification runbook](docs/deployment.md) for certificate-verified PostgreSQL, migration release jobs, HTTPS, Scalar, upload boundaries, PDF inspection and restart proof. It includes a synthetic-only Python smoke probe used by CI. No hosted URL is claimed until the deployment evidence is recorded.

## Health and API errors

```powershell
Invoke-RestMethod http://127.0.0.1:5180/health/live
Invoke-RestMethod http://127.0.0.1:5180/health/ready
```

Both return Healthy when startup is complete. Readiness returns 503 while PostgreSQL is unavailable or migrations remain pending. Liveness stays independent of the database. After a temporary database outage, readiness recovers without an API restart.

Errors use application/problem+json and a correlationId matching the X-Correlation-ID response header. Validation and database errors do not expose raw inputs or database details. See the [error contract](docs/api-errors.md).

## Proof

The [financial proof runbook](docs/proof.md) maps the four capstone reference cases to their exact test methods and expected integer-cent results, with targeted execution commands and a separate HTTP walkthrough. Expected assertions are not a report of a new passing run.

| Behaviour | Evidence |
|---|---|
| Every seeded tenant reconciles to independent PostgreSQL receivable totals and the downloaded PDF agrees with JSON across date ranges | [Statement reconciliation proof](tests/YardLedger.IntegrationTests/TenantStatementReconciliationTests.cs) |
| PDF statements paginate and use embedded fonts with landlord-only access | [PDF renderer proofs](tests/YardLedger.IntegrationTests/TenantStatementPdfTests.cs) and [statement HTTP proof](tests/YardLedger.IntegrationTests/TenantStatementTests.cs) |
| Dated statements preserve opening balances and running receivables through rent, payments and reversals | [Statement PostgreSQL proofs](tests/YardLedger.IntegrationTests/TenantStatementTests.cs) and [domain rules](tests/YardLedger.UnitTests/Ledger/TenantStatementTests.cs) |
| Pending bank rows require one authorised posting or dismissal; replays preserve the decision and concurrent reviewers cannot duplicate receipts | [Bank review PostgreSQL proofs](tests/YardLedger.IntegrationTests/BankImportTests.cs) and [decision rules](tests/YardLedger.UnitTests/Banking/BankReviewDecisionTests.cs) |
| Reordered and concurrent overlapping CSV statements post each bank ID once while preserving distinct same-day lookalike receipts and unmatched rows | [Bank import PostgreSQL proofs](tests/YardLedger.IntegrationTests/BankImportTests.cs) and [quoted CSV proofs](tests/YardLedger.UnitTests/Banking/BankCsvParserTests.cs) |
| Cash and EFT payments allocate oldest charges, conserve partial and surplus amounts and serialize concurrent posting | [Payment allocation and database proofs](tests/YardLedger.IntegrationTests/PaymentAllocationTests.cs) |
| July tariff split, residual Wh and rounding match hand calculations | [Hand calculation proofs](tests/YardLedger.UnitTests/Electricity/TariffHandCalculationTests.cs) and [two-reading PostgreSQL proof](tests/YardLedger.IntegrationTests/ElectricityPersistenceTests.cs) |
| Tariff versions and cumulative readings produce a single scoped electricity journal | [Electricity persistence tests](tests/YardLedger.IntegrationTests/ElectricityPersistenceTests.cs) |
| Wh conservation, block carry-forward and cent rounding | [Calculator tests](tests/YardLedger.UnitTests/Electricity/ElectricityPricerTests.cs) |
| Concurrent stale billing, interrupted posting and South African midnight recover safely | [Billing recovery proofs](tests/YardLedger.IntegrationTests/BillingRecoveryTests.cs) |
| July reference case: three eligible leases total 630000 cents, a vacant unit is not charged, and concurrent runs/replay cannot add rent | [July reference test](tests/YardLedger.IntegrationTests/RentBillingTests.cs) |
| Rent catch-up bills first-day eligible leases once across independent contexts | [Billing proof](tests/YardLedger.IntegrationTests/RentBillingTests.cs) |
| Linked reversals preserve originals, mirror every entry and resist concurrent duplicates | [Reversal and independent reconciliation proofs](tests/YardLedger.IntegrationTests/ReversalProofTests.cs) |
| Complete journals balance, use exact cents and reject overflow | [Journal rules](tests/YardLedger.UnitTests/Ledger/JournalTests.cs) |
| PostgreSQL rolls back partial postings and prevents edits or later entries | [Ledger database proofs](tests/YardLedger.IntegrationTests/LedgerPersistenceTests.cs) |
| Concurrent stale posters produce one journal and identical replay returns it | [Posting concurrency proof](tests/YardLedger.IntegrationTests/LedgerPersistenceTests.cs) |
| Tenant receivables include only account 1100 and preserve overpayments | [Receivable and API proofs](tests/YardLedger.IntegrationTests/LedgerPersistenceTests.cs) |
| Owned records persist across application instances and foreign IDs return 404 | [Persistence tests](tests/YardLedger.IntegrationTests/RentalPersistenceTests.cs) |
| PostgreSQL permits one of two concurrent overlapping leases | [Stale-context and HTTP concurrency tests](tests/YardLedger.IntegrationTests/RentalPersistenceTests.cs) |
| Every private operation requires valid landlord tokens; foreign financial reads and writes return 404 without mutation | [Financial access tests](tests/YardLedger.IntegrationTests/FinancialAccessTests.cs) and [rental access tests](tests/YardLedger.IntegrationTests/RentalAccessTests.cs) |
| Bank CSV file limits and private response/error handling | [Financial access tests](tests/YardLedger.IntegrationTests/FinancialAccessTests.cs) |
| Domain rules preserve exact cents and inclusive dates | [Domain tests](tests/YardLedger.UnitTests/Rentals) |
| API documentation matches the committed contract | [OpenAPI tests](tests/YardLedger.IntegrationTests/OpenApiTests.cs) |
| Responses and application logs omit sensitive input | [API error tests](tests/YardLedger.IntegrationTests/ApiErrorTests.cs) |

The new PDF, reconciliation, landlord access and July reference proofs in recovered milestones 19–23 and the hosted proof in milestone 22 are implemented but await fresh runtime validation; see [handover](docs/handover.md).

- [Rental model](docs/rental-model.md)
- [Ledger model and delivery verification](docs/ledger.md)
- [Monthly rent billing](docs/billing.md)
- [Electricity pricing](docs/electricity.md)
- [Persistence, migrations and demonstration identity](docs/persistence.md)
- [OpenAPI updates](docs/openapi.md)
- [Decision 001: rental integrity](docs/decisions/001-rental-integrity.md)
- [Decision 002: immutable ledger](docs/decisions/002-ledger-posting.md)
- [Decision 003: tariff calculation](docs/decisions/003-electricity-pricing.md)
- [Decision 004: bank import identity](docs/decisions/004-bank-import-identity.md)
- [Decision 005: billing and allocation](docs/decisions/005-billing-and-allocation.md)
- [AI use log](docs/ai-log.md)
- [Current handover](docs/handover.md)
