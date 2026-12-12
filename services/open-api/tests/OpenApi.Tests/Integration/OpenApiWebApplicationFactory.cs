using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MiniK8s.OpenApi.Gateways;
using Moq;

namespace MiniK8s.OpenApi.Tests.Integration;

// Pattern: Test Harness — hosts the full ASP.NET Core pipeline with a mockable gRPC adapter boundary.
public sealed class OpenApiWebApplicationFactory : WebApplicationFactory<Program>
{
    private readonly int _permitLimit;
    private readonly int _windowSeconds;
    private readonly int _queueLimit;
    private readonly bool _swaggerEnabled;

    public OpenApiWebApplicationFactory(
        int permitLimit = 1000,
        int windowSeconds = 60,
        int queueLimit = 0,
        bool swaggerEnabled = true)
    {
        _permitLimit = permitLimit;
        _windowSeconds = windowSeconds;
        _queueLimit = queueLimit;
        _swaggerEnabled = swaggerEnabled;
    }

    public Mock<IOrderGrpcClientAdapter> GrpcAdapterMock { get; } = new(MockBehavior.Strict);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Production");

        builder.ConfigureAppConfiguration((_, configBuilder) =>
        {
            configBuilder.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["OrderService:Address"] = "http://localhost:5001",
                ["OrderService:TimeoutSeconds"] = "5",
                ["RateLimiting:PermitLimit"] = _permitLimit.ToString(),
                ["RateLimiting:WindowSeconds"] = _windowSeconds.ToString(),
                ["RateLimiting:QueueLimit"] = _queueLimit.ToString(),
                ["Swagger:Enabled"] = _swaggerEnabled.ToString()
            });
        });

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IOrderGrpcClientAdapter>();
            services.AddScoped<IOrderGrpcClientAdapter>(_ => GrpcAdapterMock.Object);
        });
    }
}
