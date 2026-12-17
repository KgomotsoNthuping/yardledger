using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;
using Microsoft.EntityFrameworkCore;
using YardLedger.Infrastructure.Persistence;

namespace YardLedger.Api.Health;

internal sealed class PostgresHealthCheck(NpgsqlDataSource dataSource, RentalDbContext database) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var command = dataSource.CreateCommand("SELECT 1");
            command.CommandTimeout = 3;
            var result = await command.ExecuteScalarAsync(cancellationToken);
            var pendingMigrations = await database.Database.GetPendingMigrationsAsync(cancellationToken);
            return result is 1 && !pendingMigrations.Any() ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy();
        }
        catch (Exception error) when (error is NpgsqlException or TimeoutException or OperationCanceledException)
        {
            return HealthCheckResult.Unhealthy();
        }
    }
}
