using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using YardLedger.IntegrationTests.Support;
using Xunit;

namespace YardLedger.IntegrationTests;

public sealed class ApiErrorTests
{
    [Theory]
    [InlineData("Production")]
    [InlineData("Development")]
    public async Task Unexpected_errors_hide_details_and_can_be_traced_in_logs(string environment)
    {
        await using var application = new ErrorApplication(environment);
        using var client = application.CreateClient();
        using var response = await client.GetAsync("/__tests/errors/unexpected");

        var id = await AssertProblem(response, 500);
        var logs = string.Join('\n', application.Logs.Entries);
        Assert.Contains(id, logs);
        Assert.Contains("Request failed with status 500", logs);
        Assert.DoesNotContain(ErrorProbeController.PrivateMarker, logs);
        Assert.DoesNotContain("InvalidOperationException", logs);
    }

    [Theory]
    [InlineData("/__tests/errors/not-found", 404)]
    [InlineData("/__tests/errors/conflict", 409)]
    [InlineData("/__tests/errors/domain-validation", 400)]
    [InlineData("/__tests/errors/domain-conflict", 409)]
    [InlineData("/__tests/errors/detail", 500)]
    [InlineData("/__tests/errors/bad-request/400", 400)]
    [InlineData("/__tests/errors/bad-request/413", 413)]
    [InlineData("/__tests/errors/status/400", 400)]
    [InlineData("/__tests/errors/status/401", 401)]
    [InlineData("/__tests/errors/status/403", 403)]
    [InlineData("/__tests/errors/status/404", 404)]
    [InlineData("/__tests/errors/status/409", 409)]
    [InlineData("/__tests/errors/status/413", 413)]
    [InlineData("/__tests/errors/status/429", 429)]
    public async Task Application_and_status_errors_share_the_same_contract(string path, int status)
    {
        await using var application = new ErrorApplication();
        using var client = application.CreateClient();

        using var response = await client.GetAsync(path);

        await AssertProblem(response, status);
        Assert.DoesNotContain(ErrorProbeController.PrivateMarker, string.Join('\n', application.Logs.Entries));
    }

    [Theory]
    [InlineData("application/json")]
    [InlineData("text/html")]
    public async Task Unknown_routes_return_a_problem_without_echoing_request_data(string accept)
    {
        await using var application = new ErrorApplication();
        using var client = application.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get,
            "/api/v1/missing/" + ErrorProbeController.PrivateMarker + "?reference=" + ErrorProbeController.PrivateMarker);
        request.Headers.Accept.ParseAdd(accept);
        request.Headers.Add("X-Correlation-ID", ErrorProbeController.PrivateMarker);

        using var response = await client.SendAsync(request);

        var id = await AssertProblem(response, 404);
        Assert.NotEqual(ErrorProbeController.PrivateMarker, id);
        Assert.DoesNotContain(ErrorProbeController.PrivateMarker, string.Join('\n', application.Logs.Entries));
    }

    [Fact]
    public async Task Unsupported_methods_return_a_problem_and_keep_the_allow_header()
    {
        await using var application = new ErrorApplication();
        using var client = application.CreateClient();

        using var response = await client.PostAsync("/__tests/errors/query", null);

        await AssertProblem(response, 405);
        Assert.Contains("GET", response.Content.Headers.Allow);
    }

    [Fact]
    public async Task Invalid_DTO_values_produce_a_safe_validation_problem()
    {
        await using var application = new ErrorApplication();
        using var client = application.CreateClient();

        using var response = await client.PostAsJsonAsync("/__tests/errors/validate",
            new { amountCents = -250000 });

        await AssertProblem(response, 400, validation: true);
        Assert.DoesNotContain("250000", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Malformed_JSON_does_not_echo_a_parser_error_or_submitted_property()
    {
        await using var application = new ErrorApplication();
        using var client = application.CreateClient();
        using var body = new StringContent("{\"" + ErrorProbeController.PrivateMarker + "\":", Encoding.UTF8, "application/json");

        using var response = await client.PostAsync("/__tests/errors/validate", body);

        await AssertProblem(response, 400, validation: true);
        Assert.DoesNotContain(ErrorProbeController.PrivateMarker, string.Join('\n', application.Logs.Entries));
    }

    [Fact]
    public async Task Invalid_query_values_produce_a_safe_validation_problem()
    {
        await using var application = new ErrorApplication();
        using var client = application.CreateClient();

        using var response = await client.GetAsync("/__tests/errors/query?count=" + ErrorProbeController.PrivateMarker);

        await AssertProblem(response, 400, validation: true);
        Assert.DoesNotContain(ErrorProbeController.PrivateMarker, string.Join('\n', application.Logs.Entries));
    }

    [Fact]
    public async Task Unsupported_body_content_types_return_a_problem()
    {
        await using var application = new ErrorApplication();
        using var client = application.CreateClient();
        using var body = new StringContent(ErrorProbeController.PrivateMarker);

        using var response = await client.PostAsync("/__tests/errors/validate", body);

        await AssertProblem(response, 415);
    }

    [Fact]
    public async Task Correlation_IDs_are_generated_per_request_including_successful_requests()
    {
        await using var application = new ErrorApplication();
        using var client = application.CreateClient();
        client.DefaultRequestHeaders.Add("X-Correlation-ID", Guid.NewGuid().ToString("N"));

        using var first = await client.GetAsync("/health/live");
        using var second = await client.GetAsync("/health/live");
        using var empty = await client.GetAsync("/__tests/errors/status/204");

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal("Healthy", await first.Content.ReadAsStringAsync());
        var firstId = Assert.Single(first.Headers.GetValues("X-Correlation-ID"));
        var secondId = Assert.Single(second.Headers.GetValues("X-Correlation-ID"));
        Assert.True(Guid.TryParseExact(firstId, "N", out _));
        Assert.NotEqual(firstId, secondId);
        Assert.NotEqual(client.DefaultRequestHeaders.GetValues("X-Correlation-ID").Single(), firstId);
        Assert.Equal(HttpStatusCode.NoContent, empty.StatusCode);
        Assert.Empty(await empty.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Test_probe_endpoints_are_absent_from_the_application()
    {
        await using var application = new ErrorApplication(includeProbes: false);
        using var client = application.CreateClient();

        using var response = await client.GetAsync("/__tests/errors/unexpected");

        await AssertProblem(response, 404);
    }

    private static async Task<string> AssertProblem(HttpResponseMessage response, int status, bool validation = false)
    {
        Assert.Equal((HttpStatusCode)status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(ErrorProbeController.PrivateMarker, body);
        Assert.DoesNotContain("stackTrace", body);
        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;
        Assert.Equal(status, root.GetProperty("status").GetInt32());
        Assert.Equal("about:blank", root.GetProperty("type").GetString());
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("title").GetString()));
        Assert.False(root.TryGetProperty("instance", out _));
        var id = root.GetProperty("correlationId").GetString()!;
        Assert.True(Guid.TryParseExact(id, "N", out _));
        Assert.Equal(id, Assert.Single(response.Headers.GetValues("X-Correlation-ID")));
        if (validation)
        {
            Assert.Equal("Check the request body and parameter values.",
                root.GetProperty("errors").GetProperty("request")[0].GetString());
        }

        return id;
    }
}
