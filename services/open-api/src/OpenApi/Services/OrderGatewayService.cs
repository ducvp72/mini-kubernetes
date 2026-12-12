using Grpc.Core;
using MiniK8s.Contracts.Order.V1;
using MiniK8s.OpenApi.Contracts.Requests;
using MiniK8s.OpenApi.Contracts.Responses;
using MiniK8s.OpenApi.Gateways;
using MiniK8s.OpenApi.Logging;

namespace MiniK8s.OpenApi.Services;

// Pattern: Facade — orchestrates edge validation, gRPC delegation, and DTO mapping for order endpoints.
public sealed class OrderGatewayService : IOrderGatewayService
{
    private readonly IOrderGrpcClientAdapter _grpcClient;
    private readonly ILogger<OrderGatewayService> _logger;

    public OrderGatewayService(
        IOrderGrpcClientAdapter grpcClient,
        ILogger<OrderGatewayService> logger)
    {
        ArgumentNullException.ThrowIfNull(grpcClient);
        ArgumentNullException.ThrowIfNull(logger);

        _grpcClient = grpcClient;
        _logger = logger;
    }

    public async Task<CreateOrderHttpResponse> CreateOrderAsync(
        CreateOrderHttpRequest? request,
        string? idempotencyKeyHeader,
        CancellationToken cancellationToken)
    {
        var validated = OrderRequestValidator.ValidateCreateOrder(request, idempotencyKeyHeader);
        _logger.LogOrderCreateRequested(validated.CustomerId, validated.Sku, (int)validated.Quantity);

        var grpcRequest = OrderMapper.ToGrpcRequest(validated);
        var grpcResponse = await _grpcClient.CreateOrderAsync(grpcRequest, cancellationToken);

        var httpResponse = OrderMapper.ToHttpResponse(grpcResponse);
        _logger.LogOrderCreated(httpResponse.OrderCode, httpResponse.Status, httpResponse.Deduplicated);
        return httpResponse;
    }

    public async Task<OrderItemHttpResponse> GetOrderAsync(
        string orderCode,
        CancellationToken cancellationToken)
    {
        var validatedOrderCode = OrderRequestValidator.ValidateOrderCode(orderCode);
        _logger.LogOrderGetRequested(validatedOrderCode);

        var grpcResponse = await _grpcClient.GetOrderAsync(
            new GetOrderRequest { OrderCode = validatedOrderCode },
            cancellationToken);

        if (grpcResponse.Order is null)
        {
            throw new RpcException(new Status(StatusCode.NotFound, $"Order '{validatedOrderCode}' was not found."));
        }

        return OrderMapper.ToHttpResponse(grpcResponse.Order);
    }

    public async Task<ListOrdersHttpResponse> ListOrdersAsync(
        ListOrdersQueryParameters query,
        CancellationToken cancellationToken)
    {
        var validated = OrderRequestValidator.ValidateListOrders(query);
        _logger.LogOrderListRequested(validated.CustomerId, (int)validated.PageSize);

        var grpcRequest = OrderMapper.ToGrpcRequest(validated);
        var grpcResponse = await _grpcClient.ListOrdersAsync(grpcRequest, cancellationToken);

        return OrderMapper.ToHttpResponse(grpcResponse);
    }

    public async Task<OrderItemHttpResponse> UpdateOrderAsync(
        string orderCode,
        UpdateOrderHttpRequest? request,
        CancellationToken cancellationToken)
    {
        var validated = OrderRequestValidator.ValidateUpdateOrder(orderCode, request);
        var statusString = OrderMapper.ToStatusString(validated.Status);
        _logger.LogOrderUpdateRequested(validated.OrderCode, validated.Sku, (int)validated.Quantity, statusString);

        var grpcRequest = OrderMapper.ToGrpcRequest(validated);
        var grpcResponse = await _grpcClient.UpdateOrderAsync(grpcRequest, cancellationToken);

        if (grpcResponse.Order is null)
        {
            throw new RpcException(new Status(StatusCode.NotFound, $"Order '{validated.OrderCode}' was not found."));
        }

        var httpResponse = OrderMapper.ToHttpResponse(grpcResponse.Order);
        _logger.LogOrderUpdated(httpResponse.OrderCode, httpResponse.Status);
        return httpResponse;
    }

    public async Task<OrderInvoiceDownload> GetOrderInvoiceAsync(
        string orderCode,
        CancellationToken cancellationToken)
    {
        var validatedOrderCode = OrderRequestValidator.ValidateOrderCodeUuid(orderCode);
        _logger.LogOrderInvoiceRequested(validatedOrderCode);

        var grpcResponse = await _grpcClient.GetOrderInvoiceAsync(
            new GetOrderInvoiceRequest { OrderCode = validatedOrderCode },
            cancellationToken);

        if (grpcResponse.Content is null || grpcResponse.Content.IsEmpty)
        {
            throw new RpcException(new Status(StatusCode.NotFound, $"Invoice for order '{validatedOrderCode}' was not found."));
        }

        return OrderMapper.ToHttpResponse(grpcResponse, validatedOrderCode);
    }
}
