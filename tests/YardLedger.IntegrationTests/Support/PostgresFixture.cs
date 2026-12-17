using Microsoft.EntityFrameworkCore;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;
using YardLedger.Application.Rentals;
using YardLedger.Infrastructure.Persistence;

namespace YardLedger.IntegrationTests.Support;

[CollectionDefinition("PostgreSQL rentals")]
public sealed class PostgresCollection : ICollectionFixture<PostgresFixture>;

public sealed class PostgresFixture : IAsyncLifetime
{
    private PostgreSqlContainer? _container;
    private string? _adminConnection;
    private string? _databaseName;
    public string ConnectionString { get; private set; } = string.Empty;

    public async Task InitializeAsync()
    {
        var external = Environment.GetEnvironmentVariable("YARDLEDGER_TEST_POSTGRES");
        if (string.IsNullOrWhiteSpace(external))
        {
            _container = new PostgreSqlBuilder("postgres:18.6")
                .WithDatabase("yardledger_tests").WithUsername("yardledger")
                .WithPassword(Guid.NewGuid().ToString("N"))
                .WithCommand("-c", "log_error_verbosity=terse", "-c", "log_min_error_statement=panic", "-c", "log_parameter_max_length_on_error=0").Build();
            await _container.StartAsync();
            ConnectionString = _container.GetConnectionString();
        }
        else
        {
            _adminConnection = external;
            _databaseName = "yardledger_test_" + Guid.NewGuid().ToString("N");
            await using var connection = new NpgsqlConnection(external);
            await connection.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{_databaseName}\"", connection);
            await create.ExecuteNonQueryAsync();
            var builder = new NpgsqlConnectionStringBuilder(external) { Database = _databaseName };
            ConnectionString = builder.ConnectionString;
        }

        await using var database = CreateDatabase(Guid.Empty);
        await database.Database.MigrateAsync();
        await using var postgres = new NpgsqlConnection(ConnectionString);
        await postgres.OpenAsync();
        await using var version = new NpgsqlCommand("SHOW server_version_num", postgres);
        Assert.Equal("180006", await version.ExecuteScalarAsync());
    }

    public RentalDbContext CreateDatabase(Guid landlord) => new(
        new DbContextOptionsBuilder<RentalDbContext>().UseNpgsql(ConnectionString).Options,
        new TestLandlord(landlord));

    public async Task DisposeAsync()
    {
        if (_container is not null)
        {
            await _container.DisposeAsync();
        }
        else if (_adminConnection is not null && _databaseName is not null)
        {
            NpgsqlConnection.ClearAllPools();
            await using var connection = new NpgsqlConnection(_adminConnection);
            await connection.OpenAsync();
            await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{_databaseName}\" WITH (FORCE)", connection);
            await drop.ExecuteNonQueryAsync();
        }
    }

    private sealed class TestLandlord(Guid id) : ILandlordContext
    {
        public Guid LandlordId => id;
    }
}
