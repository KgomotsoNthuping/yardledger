# YardLedger

A backend for South African backyard rentals. The planned API covers leases, rent, sub-meter electricity, payments and tenant statements. The current implementation provides a runnable ASP.NET Core host and South African calendar conversion.

## Run locally

Install the .NET SDK specified in [global.json](global.json), currently 10.0.400. Run the following from the directory containing YardLedger.slnx. No database, credentials or Docker are needed for this milestone.

```powershell
dotnet --version
dotnet restore YardLedger.slnx --locked-mode
dotnet build YardLedger.slnx --configuration Release --no-restore
dotnet test YardLedger.slnx --configuration Release --no-build
dotnet run --project src/YardLedger.Api --configuration Release --no-build --no-launch-profile -- --urls http://127.0.0.1:5180
```

In another PowerShell window, run the following check.

```powershell
Invoke-RestMethod -Uri 'http://127.0.0.1:5180/health/live'
```

Expect HTTP 200 and `Healthy`. Stop the host with Ctrl+C. The root path has no route. Liveness verifies the HTTP process only. Database readiness and Scalar arrive in later milestones.

## Continuous integration

[YardLedger CI](.github/workflows/ci.yml) runs on pull requests and pushes to `main`. Its **Build and test** job installs the SDK from `global.json`, restores locked dependencies, builds the solution in Release and runs the unit and integration tests against that build. The job uses read-only repository access and needs no application secrets.

## Solution

| Project | Responsibility |
|---|---|
| Api | Host and HTTP endpoints |
| Application | Use cases and contracts, reserved for upcoming features |
| Domain | Business rules and calendar conversion |
| Infrastructure | Persistence and adapters, reserved for upcoming features |
| UnitTests | Isolated rules and boundary cases |
| IntegrationTests | Requests against the running application pipeline |

## Proof

| Current behaviour | Executable evidence |
|---|---|
| South African dates change at the correct instant, including year-end and a non-UTC input | [Calendar tests](tests/YardLedger.UnitTests/SouthAfricanCalendarTests.cs) |
| The API serves a liveness request without database credentials | [HTTP test](tests/YardLedger.IntegrationTests/LivenessTests.cs) |

The financial proofs are still planned. See the [implementation plan](docs/implementation-plan.md), [handover](docs/handover.md) and [AI log](docs/ai-log.md).
