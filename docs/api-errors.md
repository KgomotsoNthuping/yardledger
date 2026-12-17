# API errors

The API produces `application/problem+json` for controller validation failures, application exceptions and empty HTTP error responses. The response HTTP status and JSON `status` agree. Error responses use `Cache-Control: no-store`.

Every request receives a server-generated correlation identifier. The `X-Correlation-ID` response header matches the `correlationId` in an error body and the identifier in the application completion log. Incoming identifiers are ignored. This prevents clients from injecting personal data into correlation logs.

An unknown route produces a response with this structure. The identifier changes on every request.

```json
{
  "type": "about:blank",
  "title": "Not Found",
  "status": 404,
  "detail": "The requested resource was not found.",
  "correlationId": "c46de40be11f4c1ab6398a478111512e"
}
```

| Condition | HTTP status | Owner |
|---|---|---|
| Invalid DTO, malformed JSON or invalid parameter | 400 | Automatic API controller validation |
| Authentication required | 401 | Authentication and status response |
| Operation denied | 403 | Authorisation and status response |
| Resource missing | 404 | ResourceNotFoundException or status response |
| Unsupported method | 405 | Routing, preserving the Allow header |
| Resource state conflict | 409 | ResourceConflictException or status response |
| Request too large | 413 | BadHttpRequestException or status response |
| Unsupported request content type | 415 | Controller content negotiation |
| Request rate exceeded | 429 | Status response |
| Unexpected exception | 500 | Central exception handler |

Authentication, rate limits and business resources are upcoming work. The table describes how their HTTP errors will be rendered. No financial endpoints exist yet.

Validation responses use a request-level `errors` object with a fixed message. Parser messages, submitted values and arbitrary JSON property names never become error text. This intentionally gives less detail than field-by-field validation. If future forms need field errors, add an explicit allowlist of public field names and reviewed messages, together with privacy tests.

```json
{
  "type": "about:blank",
  "title": "One or more request fields are invalid.",
  "status": 400,
  "errors": {
    "request": ["Check the request body and parameter values."]
  },
  "correlationId": "c46de40be11f4c1ab6398a478111512e"
}
```

`ApiProblemDetailsFactory` owns error bodies for MVC and the middleware. It supplies reviewed messages and omits request paths and exception details. Raw `Problem` arguments are deliberately replaced with safe defaults. `ApiExceptionHandler` maps application exceptions and unexpected failures to HTTP responses. `CorrelationIdMiddleware` generates identifiers and records completion status.

Framework request logs under `Microsoft.AspNetCore` are disabled because they can include full URLs, route values and exception messages. Npgsql logs are disabled for the same privacy boundary. Application logs record completion status and correlation identifiers. Unexpected failures add an error-level event without the exception object. This applies in Production and Development. More detailed diagnostics would require a reviewed scrubber before enabling an exporter.

The HTTP tests in `tests/YardLedger.IntegrationTests/ApiErrorTests.cs` exercise the pipeline with controllers and DTOs loaded only by the test host. Those routes are absent from the published application. The tests check responses, headers and captured logs, including both hosting environments, malformed JSON, rejected identifiers and an exception containing synthetic personal and financial details.

Run the README's locked restore, Release build and test commands from the solution directory. To inspect an actual response from the Compose application, run this command after startup.

```powershell
curl.exe -i http://127.0.0.1:5180/api/v1/missing
```

Expect HTTP 404, `application/problem+json`, a correlation header and the same identifier in the body. The [OpenAPI contract and Scalar reference](openapi.md) include the correlation response header and error schema. Keep the privacy and health tests passing as real DTOs and business routes are added.
