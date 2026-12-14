# YardLedger

A backend for South African backyard rentals. The planned API covers leases, rent, sub-meter electricity, payments and tenant statements. The current application provides South African calendar conversion, HTTP liveness and PostgreSQL readiness checks.

## Start with Docker Compose

Run Docker Desktop in Linux container mode. From the folder containing `YardLedger.slnx`, run these commands in PowerShell. The first block creates a local configuration only if one does not exist. It uses a random password and writes UTF-8 without a byte order mark.

```powershell
if (-not (Test-Path .env)) {
    $password = [Guid]::NewGuid().ToString('N')
    $settings = @(
        'POSTGRES_DB=yardledger'
        'POSTGRES_USER=yardledger'
        "POSTGRES_PASSWORD=$password"
    ) -join [Environment]::NewLine
    [IO.File]::WriteAllText((Join-Path $PWD '.env'), $settings, [Text.UTF8Encoding]::new($false))
    Remove-Variable password,settings
}
```

```powershell
docker compose config --quiet
docker compose up --build --detach --wait
docker compose ps
Invoke-RestMethod http://127.0.0.1:5180/health/live
Invoke-RestMethod http://127.0.0.1:5180/health/ready
docker compose exec postgres postgres --version
```

Both endpoints should return `Healthy`. Allow a few seconds for the API to start. The database should report PostgreSQL 18.6. The root path has no route. If startup fails, check Docker Desktop, port 5180, the three required variables and `docker compose logs --tail 40 api`. Keep configuration values and logs private.

Only the API is published on the host, bound to loopback. Compose waits for PostgreSQL to accept TCP connections before starting the API. The API uses the internal service name `postgres` on port 5432. The named volume mounts at `/var/lib/postgresql` for PostgreSQL 18.

Stop the services with `docker compose down`. To reuse the database, keep the same project folder, volume and credentials. Changing the variables in .env does not update an initialised database. The bootstrap database role is for local development and disposable CI only. A hosted deployment needs a restricted application role and protected settings.

## Check a database outage

Run this exercise only on your local development stack. The readiness endpoint executes `SELECT 1`. Liveness tests the HTTP process independently.

```powershell
docker compose stop postgres
try {
    curl.exe -s -o NUL -w "%{http_code}\n" http://127.0.0.1:5180/health/live
    curl.exe -s -o NUL -w "%{http_code}\n" http://127.0.0.1:5180/health/ready
} finally {
    docker compose start postgres
}
```

Expect 200 for liveness and 503 for readiness. Once PostgreSQL is healthy, repeat the readiness request and expect 200 without restarting the API.

## Build and test outside Docker

The SDK is pinned to 11.0.100 in [global.json](global.json). The projects still target `net10.0` in [Directory.Build.props](Directory.Build.props). Install the .NET 10 and ASP.NET Core 10 runtimes alongside the SDK for local test execution. Docker users do not need a local SDK to start the stack.

```powershell
dotnet --version
dotnet --list-runtimes
dotnet restore YardLedger.slnx --locked-mode
dotnet build YardLedger.slnx --configuration Release --no-restore
dotnet test YardLedger.slnx --configuration Release --no-build
```

Tests provide isolated settings and require no running database. For a standalone API process, supply `Database__Host`, `Database__Name`, `Database__Username` and `Database__Password` in the process environment. The optional `Database__Port` defaults to 5432. Use a reachable PostgreSQL server. The Compose database has no host port. Missing configuration stops startup before accepting requests.

## Continuous integration

[YardLedger CI](.github/workflows/ci.yml) runs on pull requests and pushes to `main`. After locked restore, Release build and tests, the workflow builds the API image, starts a disposable Compose stack and checks both health endpoints. CI generates its own credentials for each run and removes only its temporary stack and volume.

## Solution

| Project | Responsibility |
|---|---|
| Api | HTTP host, configuration validation and health checks |
| Application | Upcoming use cases and contracts |
| Domain | Business rules and calendar conversion |
| Infrastructure | PostgreSQL data source and connection settings |
| UnitTests | Isolated rules and boundary cases |
| IntegrationTests | HTTP behaviour and startup validation |

## Proof

| Current behaviour | Executable evidence |
|---|---|
| Local dates change at the correct South African midnight | [Calendar tests](tests/YardLedger.UnitTests/SouthAfricanCalendarTests.cs) |
| An unreachable database returns 503 for readiness and 200 for liveness | [HTTP tests](tests/YardLedger.IntegrationTests/LivenessTests.cs) |
| A missing database password prevents startup | [Startup validation test](tests/YardLedger.IntegrationTests/LivenessTests.cs) |
| The published API can reach PostgreSQL | [Compose check](.github/workflows/ci.yml) and [outage exercise](#check-a-database-outage) |

Financial proof tests are still planned. See the [AI use log](docs/ai-log.md).
