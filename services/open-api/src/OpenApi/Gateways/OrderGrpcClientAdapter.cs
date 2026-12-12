using Grpc.Core;
using Microsoft.Extensions.Options;
using MiniK8s.Contracts.Order.V1;
using MiniK8s.OpenApi.Configuration;

namespace MiniK8s.OpenApi.Gateways;

// Pattern: Adapter — wraps generated gRPC client with bounded per-call deadlines so services stay decoupled and mockable.
public sealed class OrderGrpcClientAdapter : IOrderGrpcClientAdapter
{
    private readonly OrderService.OrderServiceClient _client;
    private readonly OrderServiceOptions _options;
    private readonly TimeProvider _timeProvider;

    public OrderGrpcClientAdapter(
        OrderService.OrderServiceClient client,
        IOptions<OrderServiceOptions> options,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _client = client;
        _options = options.Value;
        _timeProvider = timeProvider;
    }

    public async Task<CreateOrderResponse> CreateOrderAsync(
        CreateOrderRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var callOptions = CreateCallOptions(cancellationToken);
        return await _client.CreateOrderAsync(request, callOptions).ResponseAsync;
    }

    public async Task<GetOrderResponse> GetOrderAsync(
        GetOrderRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var callOptions = CreateCallOptions(cancellationToken);
        return await _client.GetOrderAsync(request, callOptions).ResponseAsync;
    }

    public async Task<ListOrdersResponse> ListOrdersAsync(
        ListOrdersRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var callOptions = CreateCallOptions(cancellationToken);
        return await _client.ListOrdersAsync(request, callOptions).ResponseAsync;
    }

    public async Task<UpdateOrderResponse> UpdateOrderAsync(
        UpdateOrderRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var callOptions = CreateCallOptions(cancellationToken);
        return await _client.UpdateOrderAsync(request, callOptions).ResponseAsync;
    }

    public async Task<GetOrderInvoiceResponse> GetOrderInvoiceAsync(
        GetOrderInvoiceRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var callOptions = CreateCallOptions(cancellationToken);
        return await _client.GetOrderInvoiceAsync(request, callOptions).ResponseAsync;
    }

    private CallOptions CreateCallOptions(CancellationToken cancellationToken)
    {
        var deadline = _timeProvider.GetUtcNow().UtcDateTime.AddSeconds(_options.TimeoutSeconds);
        return new CallOptions(deadline: deadline, cancellationToken: cancellationToken);
    }
}
