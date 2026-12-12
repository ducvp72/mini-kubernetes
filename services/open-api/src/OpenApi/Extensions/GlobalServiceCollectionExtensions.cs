using MiniK8s.OpenApi.Configuration;
using MiniK8s.OpenApi.Middleware;
using MiniK8s.OpenApi.Services;

namespace MiniK8s.OpenApi.Extensions;

public static class GlobalServiceCollectionExtensions
{
    public static IServiceCollection AddGlobalServices(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IReadinessState, ReadinessState>();

        services.AddOptions<OrderServiceOptions>()
            .Bind(configuration.GetSection(OrderServiceOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<RateLimitingOptions>()
            .Bind(configuration.GetSection(RateLimitingOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddProblemDetails();
        services.AddExceptionHandler<GlobalExceptionHandler>();
        services.AddControllers();

        return services;
    }
}
