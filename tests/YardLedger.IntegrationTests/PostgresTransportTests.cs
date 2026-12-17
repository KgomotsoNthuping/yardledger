using Npgsql;
using Xunit;
using YardLedger.Infrastructure.Persistence;

namespace YardLedger.IntegrationTests;

public sealed class PostgresTransportTests
{
    [Theory]
    [InlineData(false, SslMode.Prefer)]
    [InlineData(true, SslMode.VerifyFull)]
    public void Connection_transport_uses_the_configured_certificate_policy(bool requireTls, SslMode expected)
    {
        var settings = new PostgresSettings
        {
            Host = "db.example.invalid", Name = "yardledger", Username = "synthetic",
            Password = "synthetic;password", RequireTls = requireTls
        };
        using var source = settings.CreateDataSource();
        var connection = new NpgsqlConnectionStringBuilder(source.ConnectionString);
        Assert.Equal(expected, connection.SslMode);
        Assert.Equal(settings.Host, connection.Host);
        Assert.Equal(3, connection.Timeout);
    }
}
