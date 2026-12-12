using MiniK8s.OpenApi.Gateways;
using MiniK8s.OpenApi.Services;

namespace MiniK8s.OpenApi.Extensions;

public static class ApplicationServiceCollectionExtensions
{
    public static IServiceCollection AddApplicationServices(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddScoped<IOrderGrpcClientAdapter, OrderGrpcClientAdapter>();
        services.AddScoped<IOrderGatewayService, OrderGatewayService>();

        return services;
    }
}
