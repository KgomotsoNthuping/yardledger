namespace YardLedger.Api.Middleware;

public sealed class CorrelationIdMiddleware(RequestDelegate next, ILogger<CorrelationIdMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        context.TraceIdentifier = Guid.NewGuid().ToString("N");
        context.Response.OnStarting(() =>
        {
            context.Response.Headers["X-Correlation-ID"] = context.TraceIdentifier;
            return Task.CompletedTask;
        });

        await next(context);

        logger.LogInformation("Request completed with status {StatusCode}. CorrelationId {CorrelationId}.",
            context.Response.StatusCode, context.TraceIdentifier);
    }
}
