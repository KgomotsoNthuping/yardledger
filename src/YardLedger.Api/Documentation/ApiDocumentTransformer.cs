using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace YardLedger.Api.Documentation;

public sealed class ApiDocumentTransformer : IOpenApiDocumentTransformer
{
    public Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context,
        CancellationToken cancellationToken)
    {
        document.Info.Title = "YardLedger API";
        document.Info.Version = "v1";
        document.Info.Description = "HTTP API for South African backyard rental management.";
        document.Servers = [new OpenApiServer { Url = "/" }];
        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes["Bearer"] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http, Scheme = "bearer", BearerFormat = "JWT",
            Description = "Use a signed landlord token. Tokens are never prefilled in this reference."
        };

        if (document.Paths.TryGetValue("/api/v1/tenants/{tenantId}/statements/pdf", out var pdfPath) &&
            pdfPath.Operations is not null)
        {
            foreach (var operation in pdfPath.Operations.Values)
            {
                if (operation.Responses is null) continue;
                foreach (var (status, value) in operation.Responses)
                {
                    if (value is not OpenApiResponse response) continue;
                    if (status == "200")
                        response.Content = new Dictionary<string, OpenApiMediaType>
                        {
                            ["application/pdf"] = new() { Schema = new OpenApiSchema { Type = JsonSchemaType.String, Format = "binary" } }
                        };
                    else if (response.Content?.TryGetValue("application/problem+json", out var problem) == true)
                        response.Content = new Dictionary<string, OpenApiMediaType> { ["application/problem+json"] = problem };
                }
            }
        }

        foreach (var path in document.Paths.Values)
        {
            if (path.Operations is null)
            {
                continue;
            }

            foreach (var operation in path.Operations.Values)
            {
                if (operation.Responses is null)
                {
                    continue;
                }

                foreach (var response in operation.Responses.Values.OfType<OpenApiResponse>())
                {
                    response.Headers ??= new Dictionary<string, IOpenApiHeader>();
                    response.Headers["X-Correlation-ID"] = new OpenApiHeader
                    {
                        Description = "Server-generated identifier for tracing this request.",
                        Schema = new OpenApiSchema { Type = JsonSchemaType.String, Pattern = "^[0-9a-f]{32}$" }
                    };
                }
            }
        }

        return Task.CompletedTask;
    }
}
