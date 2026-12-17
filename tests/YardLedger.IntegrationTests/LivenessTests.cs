using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Options;
using Xunit;
using YardLedger.IntegrationTests.Support;

namespace YardLedger.IntegrationTests;

public sealed class LivenessTests
{
    [Fact]
    public async Task Database_outage_changes_readiness_but_keeps_the_host_alive()
    {
        using var reservedPort = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        reservedPort.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        var port = ((IPEndPoint)reservedPort.LocalEndPoint!).Port;
        await using var application = CreateApplication(port, Guid.NewGuid().ToString("N"));
        using var client = application.CreateClient();

        using var ready = await client.GetAsync("/health/ready");
        using var live = await client.GetAsync("/health/live");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);
        Assert.Equal("Unhealthy", await ready.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Equal("Healthy", await live.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Missing_database_password_prevents_startup()
    {
        await using var application = CreateApplication(5432, "");

        var exception = Assert.Throws<OptionsValidationException>(() => application.CreateClient());

        Assert.Contains("Database:Password is required.", exception.Failures);
    }

    private static WebApplicationFactory<Program> CreateApplication(int port, string password) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseSetting("Auth:SigningKey", TestTokens.SigningKey);
            host.UseSetting("Database:Host", "127.0.0.1");
            host.UseSetting("Database:Port", port.ToString());
            host.UseSetting("Database:Name", "test");
            host.UseSetting("Database:Username", "test");
            host.UseSetting("Database:Password", password);
        });
}
