using System.Net;
using System.Text.Json;
using MiniK8s.Contracts.Order.V1;
using Moq;
using NUnit.Framework;

namespace MiniK8s.OpenApi.Tests.Integration;

[TestFixture]
[Category("Integration")]
public sealed class RateLimitingIntegrationTests
{
    private OpenApiWebApplicationFactory _factory = null!;
    private HttpClient _client = null!;

    [SetUp]
    public void SetUp()
    {
        _factory = new OpenApiWebApplicationFactory(permitLimit: 2, windowSeconds: 60, queueLimit: 0);
        _factory.GrpcAdapterMock
            .Setup(x => x.ListOrdersAsync(It.IsAny<ListOrdersRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ListOrdersResponse());
        _client = _factory.CreateClient();
    }

    [TearDown]
    public void TearDown()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [Test]
    public async Task ApiEndpoints_ExceedingPermitLimit_Returns429WithRetryAfterWhileProbesStay200()
    {
        using var first = await _client.GetAsync("/api/v1/orders");
        using var second = await _client.GetAsync("/api/v1/orders");
        using var third = await _client.GetAsync("/api/v1/orders");

        Assert.That(first.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(second.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(third.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
        Assert.That(third.Headers.Contains("Retry-After"), Is.True);
        Assert.That(third.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/problem+json"));

        using var doc = JsonDocument.Parse(await third.Content.ReadAsStringAsync());
        Assert.That(doc.RootElement.GetProperty("status").GetInt32(), Is.EqualTo(429));

        // Health and readiness probes must bypass rate limiting during saturation
        using var healthz = await _client.GetAsync("/healthz");
        using var readyz = await _client.GetAsync("/readyz");
        Assert.That(healthz.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(readyz.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }
}
