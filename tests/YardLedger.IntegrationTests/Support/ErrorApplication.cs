using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace YardLedger.IntegrationTests.Support;

internal sealed class ErrorApplication(string environment = "Production", bool includeProbes = true, string? connectionString = null)
    : WebApplicationFactory<Program>
{
    public RecordingLoggerProvider Logs { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(environment);
        builder.UseSetting("Auth:SigningKey", TestTokens.SigningKey);
        builder.UseSetting("Database:Host", "127.0.0.1");
        builder.UseSetting("Database:Name", "test");
        builder.UseSetting("Database:Username", "test");
        builder.UseSetting("Database:Password", Guid.NewGuid().ToString("N"));
        if (connectionString is not null)
        {
            var database = new NpgsqlConnectionStringBuilder(connectionString);
            builder.UseSetting("Database:Host", database.Host);
            builder.UseSetting("Database:Port", database.Port.ToString());
            builder.UseSetting("Database:Name", database.Database);
            builder.UseSetting("Database:Username", database.Username);
            builder.UseSetting("Database:Password", database.Password);
        }

        builder.ConfigureLogging(logging => logging.ClearProviders().AddProvider(Logs));

        if (includeProbes)
        {
            builder.ConfigureTestServices(services =>
                services.AddControllers().AddApplicationPart(typeof(ErrorProbeController).Assembly));
        }
    }
}
