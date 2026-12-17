using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using YardLedger.IntegrationTests.Support;
using Xunit;

namespace YardLedger.IntegrationTests;

public sealed class OpenApiTests
{
    [Fact]
    public async Task Private_operations_declare_bearer_security_and_status_remains_public()
    {
        await using var application = new ErrorApplication(includeProbes: false);
        using var client = application.CreateClient();
        using var document = JsonDocument.Parse(await client.GetStringAsync("/openapi/v1.json"));
        var root = document.RootElement;
        Assert.Equal("bearer", root.GetProperty("components").GetProperty("securitySchemes")
            .GetProperty("Bearer").GetProperty("scheme").GetString());
        var paths = root.GetProperty("paths");
        Assert.False(paths.GetProperty("/api/v1/status").GetProperty("get").TryGetProperty("security", out _));
        Assert.True(paths.GetProperty("/api/v1/properties").GetProperty("get")
            .GetProperty("security")[0].TryGetProperty("Bearer", out _));
        var pdf = paths.GetProperty("/api/v1/tenants/{tenantId}/statements/pdf").GetProperty("get");
        Assert.True(pdf.GetProperty("security")[0].TryGetProperty("Bearer", out _));
        var schema = pdf.GetProperty("responses").GetProperty("200").GetProperty("content")
            .GetProperty("application/pdf").GetProperty("schema");
        Assert.Equal("binary", schema.GetProperty("format").GetString());
    }

    [Fact]
    public async Task Published_document_matches_the_committed_contract()
    {
        await using var application = new ErrorApplication(includeProbes: false);
        using var client = application.CreateClient();
        using var response = await client.GetAsync("/openapi/v1.json");
        response.EnsureSuccessStatusCode();
        var actual = JsonNode.Parse(await response.Content.ReadAsStringAsync());
        var contractPath = Path.Combine(AppContext.BaseDirectory, "openapi", "v1.json");
        var expected = JsonNode.Parse(await File.ReadAllTextAsync(contractPath));

        Assert.True(JsonNode.DeepEquals(expected, actual),
            "The generated OpenAPI document differs from openapi/v1.json. Review the API change, export its document and rebuild before running this test again.");
    }

    [Fact]
    public async Task Document_exposes_the_versioned_status_and_the_actual_error_contract()
    {
        await using var application = new ErrorApplication();
        using var client = application.CreateClient();
        using var response = await client.GetAsync("/openapi/v1.json");
        response.EnsureSuccessStatusCode();
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = document.RootElement;
        Assert.StartsWith("3.0.", root.GetProperty("openapi").GetString());
        Assert.Equal("v1", root.GetProperty("info").GetProperty("version").GetString());
        Assert.Equal("/", root.GetProperty("servers")[0].GetProperty("url").GetString());
        var paths = root.GetProperty("paths");
        Assert.All(paths.EnumerateObject(), path => Assert.StartsWith("/api/v1/", path.Name));
        var operation = paths.GetProperty("/api/v1/status").GetProperty("get");
        Assert.Equal("GetApiStatus", operation.GetProperty("operationId").GetString());
        var responses = operation.GetProperty("responses");
        Assert.True(responses.GetProperty("200").GetProperty("content").TryGetProperty("application/json", out _));
        Assert.True(responses.GetProperty("500").GetProperty("content").TryGetProperty("application/problem+json", out _));
        Assert.True(responses.GetProperty("500").GetProperty("headers").TryGetProperty("X-Correlation-ID", out _));
        var problem = root.GetProperty("components").GetProperty("schemas").GetProperty("ProblemDetails");
        Assert.Equal("string", problem.GetProperty("properties").GetProperty("correlationId").GetProperty("type").GetString());
        Assert.Contains(problem.GetProperty("required").EnumerateArray(), field => field.GetString() == "correlationId");
    }

    [Fact]
    public async Task Contract_is_independent_of_the_request_host()
    {
        await using var application = new ErrorApplication(includeProbes: false);
        using var client = application.CreateClient();

        var local = JsonNode.Parse(await client.GetStringAsync("http://localhost/openapi/v1.json"));
        var hosted = JsonNode.Parse(await client.GetStringAsync("https://yardledger.example/openapi/v1.json"));

        Assert.True(JsonNode.DeepEquals(local, hosted));
    }

    [Fact]
    public async Task Status_returns_only_public_service_metadata()
    {
        await using var application = new ErrorApplication(includeProbes: false);
        using var client = application.CreateClient();

        using var response = await client.GetAsync("/api/v1/status");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("YardLedger", body.RootElement.GetProperty("service").GetString());
        Assert.Equal("v1", body.RootElement.GetProperty("apiVersion").GetString());
        Assert.Equal(2, body.RootElement.EnumerateObject().Count());
        Assert.True(Guid.TryParseExact(Assert.Single(response.Headers.GetValues("X-Correlation-ID")), "N", out _));
    }

    [Theory]
    [InlineData("/scalar/v1", "text/html")]
    [InlineData("/scalar/scalar.js", "javascript")]
    [InlineData("/scalar/scalar.aspnetcore.js", "javascript")]
    public async Task Scalar_serves_its_page_and_bundled_assets(string path, string contentType)
    {
        await using var application = new ErrorApplication(includeProbes: false);
        using var client = application.CreateClient();

        using var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(contentType, response.Content.Headers.ContentType?.MediaType);
        if (contentType == "text/html")
        {
            var html = await response.Content.ReadAsStringAsync();
            Assert.Contains("YardLedger API", html);
            Assert.Contains("openapi/v1.json", html);
            Assert.Contains("\"telemetry\":false", html);
        }
    }

    [Fact]
    public async Task Unknown_document_versions_keep_the_existing_problem_contract()
    {
        await using var application = new ErrorApplication(includeProbes: false);
        using var client = application.CreateClient();

        using var response = await client.GetAsync("/openapi/v2.json");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(Assert.Single(response.Headers.GetValues("X-Correlation-ID")),
            body.RootElement.GetProperty("correlationId").GetString());
    }
}
