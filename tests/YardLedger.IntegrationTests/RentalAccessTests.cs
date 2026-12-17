using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Xunit;
using YardLedger.IntegrationTests.Support;

namespace YardLedger.IntegrationTests;

public sealed class RentalAccessTests
{
    [Theory]
    [InlineData("GET", "/api/v1/properties")]
    [InlineData("POST", "/api/v1/properties")]
    [InlineData("GET", "/api/v1/properties/11111111-1111-1111-1111-111111111111")]
    [InlineData("GET", "/api/v1/properties/11111111-1111-1111-1111-111111111111/units")]
    [InlineData("POST", "/api/v1/properties/11111111-1111-1111-1111-111111111111/units")]
    [InlineData("GET", "/api/v1/units/11111111-1111-1111-1111-111111111111")]
    [InlineData("GET", "/api/v1/tenants")]
    [InlineData("POST", "/api/v1/tenants")]
    [InlineData("GET", "/api/v1/tenants/11111111-1111-1111-1111-111111111111")]
    [InlineData("GET", "/api/v1/leases")]
    [InlineData("POST", "/api/v1/leases")]
    [InlineData("GET", "/api/v1/leases/11111111-1111-1111-1111-111111111111")]
    public async Task All_rental_operations_require_authentication(string method, string path)
    {
        await using var application = new ErrorApplication(includeProbes: false);
        using var client = application.CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (method == "POST") request.Content = JsonContent.Create(new { });
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains(response.Headers.WwwAuthenticate, header => header.Scheme == "Bearer");
    }

    [Theory]
    [InlineData("expired", 401)]
    [InlineData("wrong-key", 401)]
    [InlineData("invalid-subject", 403)]
    public async Task Invalid_tokens_cannot_reach_private_data(string scenario, int status)
    {
        await using var application = new ErrorApplication(includeProbes: false);
        using var client = application.CreateClient();
        var token = TestTokens.Create(Guid.NewGuid(),
            key: scenario == "wrong-key" ? Guid.NewGuid().ToString("N") : null,
            expired: scenario == "expired", subject: scenario == "invalid-subject" ? "invalid-subject" : null);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.GetAsync("/api/v1/tenants");
        Assert.Equal((HttpStatusCode)status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain(token, await response.Content.ReadAsStringAsync());
        Assert.DoesNotContain(token, string.Join('\n', application.Logs.Entries));
        if (status == 401)
        {
            Assert.All(response.Headers.WwwAuthenticate, header => Assert.Null(header.Parameter));
        }
    }
}
