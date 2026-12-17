using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using YardLedger.Application.Exceptions;
using YardLedger.Domain.Exceptions;

namespace YardLedger.Api.Errors;

public sealed class ApiExceptionHandler(
    ProblemDetailsFactory problems, ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext context, Exception exception, CancellationToken cancellationToken)
    {
        var status = exception switch
        {
            DomainValidationException => StatusCodes.Status400BadRequest,
            DomainConflictException => StatusCodes.Status409Conflict,
            ResourceNotFoundException => StatusCodes.Status404NotFound,
            ResourceConflictException => StatusCodes.Status409Conflict,
            BadHttpRequestException request when request.StatusCode is 400 or 413 => request.StatusCode,
            _ => StatusCodes.Status500InternalServerError
        };

        if (status >= 500)
        {
            logger.LogError("Request failed with status {StatusCode}. CorrelationId {CorrelationId}.",
                status, context.TraceIdentifier);
        }

        context.Response.StatusCode = status;
        await context.Response.WriteAsJsonAsync(problems.CreateProblemDetails(context, status),
            options: null, contentType: "application/problem+json", cancellationToken: cancellationToken);
        return true;
    }
}
