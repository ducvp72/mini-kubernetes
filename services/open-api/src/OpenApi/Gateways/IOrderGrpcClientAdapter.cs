using MiniK8s.Contracts.Order.V1;

namespace MiniK8s.OpenApi.Gateways;

public interface IOrderGrpcClientAdapter
{
    Task<CreateOrderResponse> CreateOrderAsync(
        CreateOrderRequest request,
        CancellationToken cancellationToken);

    Task<GetOrderResponse> GetOrderAsync(
        GetOrderRequest request,
        CancellationToken cancellationToken);

    Task<ListOrdersResponse> ListOrdersAsync(
        ListOrdersRequest request,
        CancellationToken cancellationToken);

    Task<UpdateOrderResponse> UpdateOrderAsync(
        UpdateOrderRequest request,
        CancellationToken cancellationToken);

    Task<GetOrderInvoiceResponse> GetOrderInvoiceAsync(
        GetOrderInvoiceRequest request,
        CancellationToken cancellationToken);
}
