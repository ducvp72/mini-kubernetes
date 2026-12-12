using MiniK8s.OpenApi.Contracts.Requests;
using MiniK8s.OpenApi.Contracts.Responses;

namespace MiniK8s.OpenApi.Services;

public interface IOrderGatewayService
{
    Task<CreateOrderHttpResponse> CreateOrderAsync(
        CreateOrderHttpRequest? request,
        string? idempotencyKeyHeader,
        CancellationToken cancellationToken);

    Task<OrderItemHttpResponse> GetOrderAsync(
        string orderCode,
        CancellationToken cancellationToken);

    Task<ListOrdersHttpResponse> ListOrdersAsync(
        ListOrdersQueryParameters query,
        CancellationToken cancellationToken);

    Task<OrderItemHttpResponse> UpdateOrderAsync(
        string orderCode,
        UpdateOrderHttpRequest? request,
        CancellationToken cancellationToken);

    Task<OrderInvoiceDownload> GetOrderInvoiceAsync(
        string orderCode,
        CancellationToken cancellationToken);
}
