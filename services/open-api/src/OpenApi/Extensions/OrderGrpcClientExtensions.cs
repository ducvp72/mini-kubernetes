using Grpc.Core;
using Grpc.Net.Client.Configuration;
using Microsoft.Extensions.Options;
using MiniK8s.Contracts.Order.V1;
using MiniK8s.OpenApi.Configuration;

namespace MiniK8s.OpenApi.Extensions;

// Pattern: Connection Multiplexing & Jittered Retry — reuses pooled HTTP/2 cleartext (h2c) sockets with gRFC A6 retries.
public static class OrderGrpcClientExtensions
{
    public static IServiceCollection AddOrderGrpcClient(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        AppContext.SetSwitch("System.Net.Http.SocketsHttpHandler.Http2UnencryptedSupport", true);

        services
            .AddGrpcClient<OrderService.OrderServiceClient>(static (serviceProvider, grpcOptions) =>
            {
                var options = serviceProvider.GetRequiredService<IOptions<OrderServiceOptions>>().Value;
                grpcOptions.Address = new Uri(options.Address);
            })
            .ConfigurePrimaryHttpMessageHandler(static () => new SocketsHttpHandler
            {
                EnableMultipleHttp2Connections = true,
                PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2),
                KeepAlivePingDelay = TimeSpan.FromSeconds(60),
                KeepAlivePingTimeout = TimeSpan.FromSeconds(30)
            })
            .ConfigureChannel(static (serviceProvider, channelOptions) =>
            {
                var options = serviceProvider.GetRequiredService<IOptions<OrderServiceOptions>>().Value;
                if (options.MaxRetryAttempts > 0)
                {
                    channelOptions.ServiceConfig = new ServiceConfig
                    {
                        MethodConfigs =
                        {
                            new MethodConfig
                            {
                                Names = { MethodName.Default },
                                RetryPolicy = new RetryPolicy
                                {
                                    MaxAttempts = options.MaxRetryAttempts + 1,
                                    InitialBackoff = TimeSpan.FromMilliseconds(options.InitialBackoffMs),
                                    MaxBackoff = TimeSpan.FromMilliseconds(options.MaxBackoffMs),
                                    BackoffMultiplier = 2,
                                    RetryableStatusCodes = { StatusCode.Unavailable }
                                }
                            }
                        }
                    };
                }
            });

        return services;
    }
}
