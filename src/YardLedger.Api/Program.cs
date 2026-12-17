using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;
using Scalar.AspNetCore;
using YardLedger.Api.Documentation;
using YardLedger.Api.Errors;
using YardLedger.Api.Health;
using YardLedger.Api.Middleware;
using YardLedger.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.None);
builder.Logging.AddFilter("Npgsql", LogLevel.None);

builder.Services.AddControllers();
builder.Services.AddTransient<ProblemDetailsFactory, ApiProblemDetailsFactory>();
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi("v1", options =>
{
    options.OpenApiVersion = OpenApiSpecVersion.OpenApi3_0;
    options.ShouldInclude = description =>
        description.RelativePath?.StartsWith("api/v1/", StringComparison.OrdinalIgnoreCase) == true;
    options.AddSchemaTransformer<ProblemSchemaTransformer>();
    options.AddDocumentTransformer<ApiDocumentTransformer>();
});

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

app.UseMiddleware<CorrelationIdMiddleware>();
app.UseExceptionHandler(new ExceptionHandlerOptions
{
    SuppressDiagnosticsCallback = _ => true
});
app.UseStatusCodePages(async statusContext =>
{
    var context = statusContext.HttpContext;
    var problems = context.RequestServices.GetRequiredService<ProblemDetailsFactory>();
    await context.Response.WriteAsJsonAsync(problems.CreateProblemDetails(context, context.Response.StatusCode),
        options: null, contentType: "application/problem+json", cancellationToken: context.RequestAborted);
});

app.MapControllers();
app.MapOpenApi("/openapi/{documentName:regex(^v1$)}.json");
app.MapScalarApiReference(options => options
    .WithTitle("YardLedger API")
    .WithOpenApiRoutePattern("/openapi/{documentName}.json")
    .DisableTelemetry());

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
