using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.WebUtilities;

namespace YardLedger.Api.Errors;

public sealed class ApiProblemDetailsFactory : ProblemDetailsFactory
{
    public override ProblemDetails CreateProblemDetails(
        HttpContext httpContext, int? statusCode = null, string? title = null,
        string? type = null, string? detail = null, string? instance = null)
    {
        var status = statusCode ?? StatusCodes.Status500InternalServerError;
        var problem = new ProblemDetails
        {
            Status = status,
            Type = "about:blank",
            Title = ReasonPhrases.GetReasonPhrase(status),
            Detail = status switch
            {
                400 => "Check the request body and parameter values.",
                401 => "Authentication is required to access this resource.",
                403 => "Access to this operation is denied.",
                404 => "The requested resource was not found.",
                405 => "This resource does not support the requested HTTP method.",
                409 => "The request conflicts with the current resource state.",
                413 => "The request exceeds the permitted size.",
                415 => "Use a supported request content type.",
                429 => "Too many requests. Try again later.",
                _ => "The request could not be completed. Provide the correlation identifier when requesting assistance."
            }
        };

        Complete(httpContext, problem);
        return problem;
    }

    public override ValidationProblemDetails CreateValidationProblemDetails(
        HttpContext httpContext, ModelStateDictionary modelStateDictionary,
        int? statusCode = null, string? title = null, string? type = null,
        string? detail = null, string? instance = null)
    {
        var problem = new ValidationProblemDetails(new Dictionary<string, string[]>
        {
            ["request"] = ["Check the request body and parameter values."]
        })
        {
            Status = statusCode ?? StatusCodes.Status400BadRequest,
            Type = "about:blank",
            Title = "One or more request fields are invalid."
        };

        Complete(httpContext, problem);
        return problem;
    }

    private static void Complete(HttpContext context, ProblemDetails problem)
    {
        context.Response.Headers.CacheControl = "no-store";
        problem.Extensions["correlationId"] = context.TraceIdentifier;
    }
}
