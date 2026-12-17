# YardLedger

[![YardLedger CI](https://github.com/KgomotsoNthuping/yardledger/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/KgomotsoNthuping/yardledger/actions/workflows/ci.yml)

YardLedger is a backend API for South African backyard rental management. It helps landlords manage rental properties, electricity consumption, tenant payments and financial records while maintaining an accurate, auditable ledger.

The application uses ASP.NET Core, Entity Framework Core and PostgreSQL. It exposes a documented REST API through Scalar rather than a separate web frontend.

## Features

- **Rental management:** properties, units, tenants and leases, with protection against overlapping leases.
- **Double-entry accounting:** balanced journals, immutable posted entries, linked reversals and monetary values stored as integer cents.
- **Monthly rent billing:** first-day billing using the South African calendar, with safe catch-up and protection against duplicate charges.
- **Electricity billing:** cumulative meter readings, effective-dated inclining block tariffs, tariff-period splitting and deterministic rounding.
- **Payment allocation:** cash and EFT receipts allocated to the oldest outstanding charges first, with surplus credit preserved.
- **Bank statement imports:** CSV ingestion, transaction deduplication across repeated and overlapping imports, and a review queue for unmatched receipts.
- **Tenant statements:** date-range opening, running and closing receivable balances, available as JSON and paginated PDF with embedded fonts.
- **Access control:** signed landlord tokens, owner-scoped data access, private-response caching prevention and consistent Problem Details errors.

## Technology stack

| Component | Technology |
| --- | --- |
| Language and API | C#, ASP.NET Core, .NET 10 |
| SDK | .NET SDK 11.0.100 (pinned in `global.json`) |
| Persistence | Entity Framework Core, Npgsql, PostgreSQL 18.6 |
| API documentation | OpenAPI 3.0, Scalar |
| PDF generation | PDFsharp, Liberation Sans fonts |
| Testing | xUnit, Testcontainers, Poppler for independent PDF text verification |
| Packaging and automation | Docker, Docker Compose, GitHub Actions |

## Architecture

The solution separates HTTP concerns, business rules and database persistence into four projects.

| Project | Responsibility |
| --- | --- |
| [YardLedger.Api](src/YardLedger.Api) | REST controllers, authentication, request/response contracts, PDF rendering, error handling and billing worker |
| [YardLedger.Application](src/YardLedger.Application) | Application interfaces, CSV parsing and application-level exceptions |
| [YardLedger.Domain](src/YardLedger.Domain) | Rental, ledger, electricity, billing, payment and bank transaction rules |
| [YardLedger.Infrastructure](src/YardLedger.Infrastructure) | PostgreSQL persistence, migrations, transaction handling and implementations of application interfaces |
| [YardLedger.UnitTests](tests/YardLedger.UnitTests) | Domain and financial rule verification |
| [YardLedger.IntegrationTests](tests/YardLedger.IntegrationTests) | HTTP, PostgreSQL, access control and financial reconciliation verification |

Financial calculations use integer cents and electricity consumption uses integer watt-hours. Database constraints and transaction boundaries protect rental and ledger integrity. The JSON and PDF statement endpoints use the same financial projection.

## Getting started

### Prerequisites

- Git.
- Docker Desktop with Linux containers, or Docker Engine with Docker Compose v2.
- PowerShell for the Windows setup instructions below.

For building and testing outside Docker, also install the SDK specified in [global.json](global.json), the ASP.NET Core 10 runtime and Poppler (`pdftotext` on PATH).

### Run locally

From PowerShell:

```powershell
git clone https://github.com/KgomotsoNthuping/yardledger.git
cd yardledger
.\scripts\Initialize-LocalSettings.ps1
docker compose config --quiet
docker compose up --build --detach --wait
docker compose ps -a
```

The settings helper creates or completes the local `.env` file with database credentials and a signing key without replacing existing populated settings. Keep this file private. The Docker Compose stack starts PostgreSQL, applies database migrations and starts the API. The migration service should exit successfully.

The API is bound to the local machine at port 5180; PostgreSQL is not exposed to the host. Database data is retained in a named volume. The first image build requires internet access for dependencies and verified PDF fonts.

To stop the application while preserving its data:

```powershell
docker compose down
```

### API access

| Endpoint | Purpose |
| --- | --- |
| [Scalar](http://127.0.0.1:5180/scalar/v1) | Interactive API reference |
| [OpenAPI](http://127.0.0.1:5180/openapi/v1.json) | API contract |
| [API status](http://127.0.0.1:5180/api/v1/status) | Public status endpoint |
| [Liveness](http://127.0.0.1:5180/health/live) | Application health |
| [Readiness](http://127.0.0.1:5180/health/ready) | Database and migration readiness |

Rental and financial endpoints require a valid landlord token. For a controlled local demonstration, generate one with the offline token issuer:

```powershell
$landlordId = [Guid]::NewGuid()
$token = docker compose run --rm --no-deps api --issue-demo-token $landlordId
$headers = @{ Authorization = "Bearer $($token.Trim())" }
Invoke-RestMethod http://127.0.0.1:5180/api/v1/properties -Headers $headers
```

Enter the token in Scalar's Bearer authentication control to exercise private endpoints. Tokens expire after one hour. Reuse the same landlord ID when issuing another token to access the same demonstration records. Do not publish tokens or signing keys.

The [HTTP request collection](requests/YardLedger.http) provides examples for the API operations. VS Code REST Client users can use [the request environment template](requests/.env.example) to configure a private `requests/.env` file and fill in the resource IDs returned by earlier requests.

## Demonstration

With the local stack running, the following scripts create synthetic records and exercise core workflows:

```powershell
.\scripts\Test-RentalFlow.ps1
.\scripts\Test-LedgerFlow.ps1
```

Use Scalar or the HTTP request collection to demonstrate monthly rent billing outcomes, electricity readings, bank CSV imports, pending transaction review, payment allocation and tenant statements. Synthetic CSV examples are available in [the integration test fixtures](tests/YardLedger.IntegrationTests/Fixtures).

## Build and test

Start Docker before running PostgreSQL integration tests. Install Poppler and verify that `pdftotext -v` works. Provision the checksum-verified PDF fonts before building.

```powershell
dotnet --version
.\scripts\Initialize-PdfFonts.ps1
dotnet restore YardLedger.slnx --locked-mode
dotnet build YardLedger.slnx --configuration Release --no-restore
dotnet test YardLedger.slnx --configuration Release --no-build
```

On Linux, use `bash scripts/Initialize-PdfFonts.sh` instead of the PowerShell font helper.

The [CI workflow](.github/workflows/ci.yml) checks dependency locks, builds the solution, executes tests, builds the Docker image and verifies PostgreSQL connectivity and persistence across two API restarts. Temporary CI credentials are masked and its isolated stack is removed after verification.

The successful [CI run on 17 December 2026](https://github.com/KgomotsoNthuping/yardledger/actions/runs/50037493419) recorded 73 unit tests and 140 integration tests passing (213 total), together with the Docker deployment smoke checks.

### Financial and security proof

| Requirement | Executable evidence |
| --- | --- |
| Rent billing is idempotent, including concurrent billing and vacant units | [RentBillingTests](tests/YardLedger.IntegrationTests/RentBillingTests.cs), [BillingRecoveryTests](tests/YardLedger.IntegrationTests/BillingRecoveryTests.cs) |
| Overlapping and repeated bank imports do not duplicate transactions; review decisions remain consistent | [BankImportTests](tests/YardLedger.IntegrationTests/BankImportTests.cs) |
| Tariff changes split electricity consumption correctly | [TariffHandCalculationTests](tests/YardLedger.UnitTests/Electricity/TariffHandCalculationTests.cs), [ElectricityPersistenceTests](tests/YardLedger.IntegrationTests/ElectricityPersistenceTests.cs) |
| Tenant balances reconcile with independent database totals and PDF statements agree with JSON | [TenantStatementReconciliationTests](tests/YardLedger.IntegrationTests/TenantStatementReconciliationTests.cs) |
| Payments allocate oldest charges first and conserve surplus credit | [PaymentAllocationTests](tests/YardLedger.IntegrationTests/PaymentAllocationTests.cs) |
| Journals balance, preserve posting integrity and support linked reversals | [LedgerPersistenceTests](tests/YardLedger.IntegrationTests/LedgerPersistenceTests.cs), [ReversalProofTests](tests/YardLedger.IntegrationTests/ReversalProofTests.cs) |
| PDF statements paginate and contain embedded fonts | [TenantStatementPdfTests](tests/YardLedger.IntegrationTests/TenantStatementPdfTests.cs), [TenantStatementTests](tests/YardLedger.IntegrationTests/TenantStatementTests.cs) |
| Cross-landlord reads and writes are denied without changing financial data | [FinancialAccessTests](tests/YardLedger.IntegrationTests/FinancialAccessTests.cs), [RentalAccessTests](tests/YardLedger.IntegrationTests/RentalAccessTests.cs) |
| Errors avoid exposing sensitive inputs and the API contract remains consistent | [ApiErrorTests](tests/YardLedger.IntegrationTests/ApiErrorTests.cs), [OpenApiTests](tests/YardLedger.IntegrationTests/OpenApiTests.cs) |

## Security and privacy

Private operations are scoped to the authenticated landlord. The API validates signed tokens, avoids caching private responses and returns `application/problem+json` errors with a correlation identifier. Application logging is configured to avoid exposing personal and financial information. Database credentials and signing keys are provided at runtime rather than stored in source code.

The token issuer supports controlled demonstrations; production account registration, password sign-in, token refresh and individual token revocation are not implemented. Use synthetic data for public demonstrations.

## Deployment

The [Dockerfile](Dockerfile) packages the API using a multi-stage build. The [Compose configuration](compose.yaml) demonstrates the API, PostgreSQL and migration services. A public deployment requires an HTTPS endpoint, persistent PostgreSQL storage, private runtime credentials, migration execution and appropriate access controls. The database configuration supports certificate-verified TLS via `Database__RequireTls=true`.

The [deployment verification script](scripts/Verify-HostedApi.py) exercises health endpoints, imports, PDF output and restart persistence with synthetic data. The successful CI deployment is an isolated Docker verification, not evidence of a public hosting service. A public API URL will be provided after hosting is verified.

## Repository resources

- [OpenAPI contract](openapi/v1.json)
- [HTTP requests](requests/YardLedger.http)
- [API error contract](docs/api-errors.md)
- [AI use log](docs/ai-log.md)
- [PDFsharp licence notice](src/YardLedger.Api/Licenses/PDFsharp.txt)
- [GitHub Actions](https://github.com/KgomotsoNthuping/yardledger/actions)
