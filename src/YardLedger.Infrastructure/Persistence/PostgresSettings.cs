using Npgsql;

namespace YardLedger.Infrastructure.Persistence;

public sealed class PostgresSettings
{
    public string Host { get; set; } = "";
    public int Port { get; set; } = 5432;
    public string Name { get; set; } = "";
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public bool RequireTls { get; set; }

    public NpgsqlDataSource CreateDataSource()
    {
        var settings = new NpgsqlConnectionStringBuilder
        {
            Host = Host,
            Port = Port,
            Database = Name,
            Username = Username,
            Password = Password,
            SslMode = RequireTls ? SslMode.VerifyFull : SslMode.Prefer,
            Timeout = 3
        };

        return NpgsqlDataSource.Create(settings.ConnectionString);
    }
}
