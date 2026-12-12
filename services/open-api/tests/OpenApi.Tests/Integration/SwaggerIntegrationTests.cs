using System.Net;
using System.Text.Json;
using NUnit.Framework;

namespace MiniK8s.OpenApi.Tests.Integration;

[TestFixture]
[Category("Integration")]
public sealed class SwaggerIntegrationTests
{
    [Test]
    public async Task SwaggerEndpoints_WhenEnabled_ServeOpenApiSpecAndUi()
    {
        using var factory = new OpenApiWebApplicationFactory(swaggerEnabled: true);
        using var client = factory.CreateClient();

        using var specResponse = await client.GetAsync("/swagger/v1/swagger.json");
        Assert.That(specResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var specJson = await specResponse.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(specJson);
        var paths = doc.RootElement.GetProperty("paths");

        Assert.That(paths.TryGetProperty("/api/v1/orders", out _), Is.True);
        Assert.That(paths.TryGetProperty("/api/v1/orders/{orderCode}", out _), Is.True);
        Assert.That(paths.TryGetProperty("/api/v1/orders/{orderCode}/invoice", out _), Is.True);
        Assert.That(paths.TryGetProperty("/healthz", out _), Is.True);
        Assert.That(paths.TryGetProperty("/readyz", out _), Is.True);

        using var uiResponse = await client.GetAsync("/swagger/index.html");
        Assert.That(uiResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var html = await uiResponse.Content.ReadAsStringAsync();
        Assert.That(html, Does.Contain("swagger-ui"));
    }

    [Test]
    public async Task SwaggerEndpoints_WhenDisabled_Return404()
    {
        using var factory = new OpenApiWebApplicationFactory(swaggerEnabled: false);
        using var client = factory.CreateClient();

        using var specResponse = await client.GetAsync("/swagger/v1/swagger.json");
        Assert.That(specResponse.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

        using var uiResponse = await client.GetAsync("/swagger/index.html");
        Assert.That(uiResponse.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }
}
