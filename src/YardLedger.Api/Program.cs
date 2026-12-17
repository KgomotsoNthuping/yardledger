using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using Microsoft.EntityFrameworkCore;
using System.Text;
using YardLedger.Api.Authentication;
using YardLedger.Application.Rentals;
using YardLedger.Application.Ledger;
using YardLedger.Infrastructure.Ledger;
using YardLedger.Infrastructure.Rentals;
using Microsoft.OpenApi;
using Scalar.AspNetCore;
using YardLedger.Api.Documentation;
using YardLedger.Api.Errors;
using YardLedger.Api.Health;
using YardLedger.Api.Middleware;
using YardLedger.Infrastructure.Persistence;
using YardLedger.Infrastructure.Billing;
using YardLedger.Api.Billing;
using YardLedger.Application.Electricity;
using YardLedger.Infrastructure.Electricity;
using YardLedger.Application.Payments;
using YardLedger.Infrastructure.Payments;
using YardLedger.Application.Banking;
using YardLedger.Infrastructure.Banking;

var migrationMode = args.Length == 1 && args[0] == "--migrate";
var tokenMode = args.Length == 2 && args[0] == "--issue-demo-token";
var builder = WebApplication.CreateBuilder(migrationMode || tokenMode ? [] : args);

builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.None);
builder.Logging.AddFilter("Npgsql", LogLevel.None);
builder.Logging.AddFilter("Microsoft.EntityFrameworkCore", LogLevel.None);

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ILandlordContext, LandlordContext>();
builder.Services.AddScoped<IRentalStore, RentalStore>();
builder.Services.AddScoped<IJournalStore, JournalStore>();
builder.Services.AddScoped<RentBillingService>();
builder.Services.AddScoped<IElectricityStore, ElectricityStore>();
builder.Services.AddScoped<PaymentStore>();
builder.Services.AddScoped<IPaymentStore>(services => services.GetRequiredService<PaymentStore>());
builder.Services.AddScoped<IBankImportStore, BankImportStore>();
builder.Services.AddScoped<IBankReviewStore, BankReviewStore>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddHostedService<RentBillingWorker>();
builder.Services.AddOptions<AuthSettings>().BindConfiguration("Auth")
    .Validate(settings => Encoding.UTF8.GetByteCount(settings.SigningKey) >= 32,
        "Auth:SigningKey must contain at least 32 UTF-8 bytes.").ValidateOnStart();
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<IOptions<AuthSettings>>((options, auth) =>
    {
        options.MapInboundClaims = false;
        options.IncludeErrorDetails = false;
        options.SaveToken = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true, ValidIssuer = AuthSettings.Issuer,
            ValidateAudience = true, ValidAudience = AuthSettings.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(auth.Value.SigningKey)),
            ValidateLifetime = true, RequireExpirationTime = true, RequireSignedTokens = true,
            ClockSkew = TimeSpan.FromSeconds(30), ValidAlgorithms = [SecurityAlgorithms.HmacSha256]
        };
    });
builder.Services.AddAuthorization(options => options.AddPolicy("Landlord", policy => policy
    .RequireAuthenticatedUser()
    .RequireAssertion(context => Guid.TryParse(context.User.FindFirst("sub")?.Value, out var id) && id != Guid.Empty)));

builder.Services.AddControllers();
builder.Services.AddTransient<ProblemDetailsFactory, ApiProblemDetailsFactory>();
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi("v1", options =>
{
    options.OpenApiVersion = OpenApiSpecVersion.OpenApi3_0;
    options.ShouldInclude = description =>
        description.RelativePath?.StartsWith("api/v1/", StringComparison.OrdinalIgnoreCase) == true;
    options.AddOperationTransformer((operation, context, cancellationToken) =>
    {
        if (context.Description.ActionDescriptor.EndpointMetadata.OfType<Microsoft.AspNetCore.Authorization.IAuthorizeData>().Any())
        {
            operation.Security = [new OpenApiSecurityRequirement
            {
                [new OpenApiSecuritySchemeReference("Bearer", context.Document)] = []
            }];
        }
        return Task.CompletedTask;
    });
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

builder.Services.AddDbContext<RentalDbContext>((services, options) => options
    .UseNpgsql(services.GetRequiredService<Npgsql.NpgsqlDataSource>(), postgres => postgres.SetPostgresVersion(18, 6))
    .EnableSensitiveDataLogging(false));

builder.Services.AddHealthChecks()
    .AddCheck<PostgresHealthCheck>("postgres", tags: ["ready"], timeout: TimeSpan.FromSeconds(5));

var app = builder.Build();

if (tokenMode)
{
    if (!Guid.TryParse(args[1], out var landlordId) || landlordId == Guid.Empty)
    {
        Console.Error.WriteLine("A nonempty landlord GUID is required.");
        Environment.ExitCode = 2;
        return;
    }
    var settings = app.Services.GetRequiredService<IOptions<AuthSettings>>().Value;
    Console.WriteLine(DemoTokenIssuer.Create(landlordId, settings.SigningKey, TimeProvider.System));
    return;
}

if (migrationMode)
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<RentalDbContext>().Database.MigrateAsync();
    return;
}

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

app.UseAuthentication();
app.UseAuthorization();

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
