using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using YardLedger.Api.Health;
using YardLedger.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOptions<PostgresSettings>()
    .BindConfiguration("Database")
    .Validate(s => !string.IsNullOrWhiteSpace(s.Host), "Database:Host is required.")
    .Validate(s => s.Port is >= 1 and <= 65535, "Database:Port must be between 1 and 65535.")
    .Validate(s => !string.IsNullOrWhiteSpace(s.Name), "Database:Name is required.")
    .Validate(s => !string.IsNullOrWhiteSpace(s.Username), "Database:Username is required.")
    .Validate(s => !string.IsNullOrWhiteSpace(s.Password), "Database:Password is required.")
    .ValidateOnStart();

builder.Services.AddSingleton(services =>
    services.GetRequiredService<IOptions<PostgresSettings>>().Value.CreateDataSource());

builder.Services.AddHealthChecks()
    .AddCheck<PostgresHealthCheck>("postgres", tags: ["ready"], timeout: TimeSpan.FromSeconds(5));

var app = builder.Build();

app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = _ => false
});

app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready")
});

app.Run();

public partial class Program { }
