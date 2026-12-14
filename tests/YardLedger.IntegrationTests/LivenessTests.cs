using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace YardLedger.IntegrationTests;

public sealed class LivenessTests
{
    [Fact]
    public async Task Liveness_responds_without_database_credentials()
    {
        await using var application = new WebApplicationFactory<Program>();
        using var client = application.CreateClient();

        using var response = await client.GetAsync("/health/live");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
    }
}
