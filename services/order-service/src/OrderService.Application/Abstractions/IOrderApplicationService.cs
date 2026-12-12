using OrderService.Application.Dtos;

namespace OrderService.Application.Abstractions;

public interface IOrderApplicationService
{
    Task<CreateOrderResult> CreateOrderAsync(CreateOrderCommand command, CancellationToken ct = default);

    Task<OrderItemDto> GetOrderAsync(string orderCode, CancellationToken ct = default);

    Task<ListOrdersResult> ListOrdersAsync(ListOrdersQuery query, CancellationToken ct = default);

    Task<OrderItemDto> UpdateOrderAsync(UpdateOrderCommand command, CancellationToken ct = default);

    Task<GetOrderInvoiceResult> GetOrderInvoiceAsync(string orderCode, CancellationToken ct = default);
}
