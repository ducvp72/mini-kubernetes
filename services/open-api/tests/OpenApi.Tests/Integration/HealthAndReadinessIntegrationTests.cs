using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using MiniK8s.OpenApi.Services;
using NUnit.Framework;

namespace MiniK8s.OpenApi.Tests.Integration;

[TestFixture]
[Category("Integration")]
public sealed class HealthAndReadinessIntegrationTests
{
    private OpenApiWebApplicationFactory _factory = null!;
    private HttpClient _client = null!;

    [SetUp]
    public void SetUp()
    {
        _factory = new OpenApiWebApplicationFactory();
        _client = _factory.CreateClient();
    }

    [TearDown]
    public void TearDown()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [Test]
    public async Task HealthzAndReadyz_Return200WhenHealthyAnd503OnReadyzWhenDraining()
    {
        using var healthzBefore = await _client.GetAsync("/healthz");
        Assert.That(healthzBefore.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        using (var doc = JsonDocument.Parse(await healthzBefore.Content.ReadAsStringAsync()))
        {
            Assert.That(doc.RootElement.GetProperty("status").GetString(), Is.EqualTo("healthy"));
        }

        using var readyzBefore = await _client.GetAsync("/readyz");
        Assert.That(readyzBefore.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        using (var doc = JsonDocument.Parse(await readyzBefore.Content.ReadAsStringAsync()))
        {
            Assert.That(doc.RootElement.GetProperty("status").GetString(), Is.EqualTo("ready"));
        }

        // Simulate SIGTERM shutdown readiness gate flip
        var readinessState = _factory.Services.GetRequiredService<IReadinessState>();
        readinessState.MarkNotReady();

        using var readyzDraining = await _client.GetAsync("/readyz");
        Assert.That(readyzDraining.StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));
        using (var doc = JsonDocument.Parse(await readyzDraining.Content.ReadAsStringAsync()))
        {
            Assert.That(doc.RootElement.GetProperty("status").GetString(), Is.EqualTo("draining"));
        }

        // Liveness must remain 200 OK during graceful drain
        using var healthzDuringDrain = await _client.GetAsync("/healthz");
        Assert.That(healthzDuringDrain.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }
}
