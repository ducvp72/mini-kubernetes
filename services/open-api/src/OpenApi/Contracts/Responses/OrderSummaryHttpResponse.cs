namespace MiniK8s.OpenApi.Contracts.Responses;

public sealed record OrderSummaryHttpResponse(
    string OrderCode,
    string CustomerId,
    string Sku,
    uint Quantity,
    decimal UnitPrice,
    decimal TotalAmount,
    string Status,
    DateTime CreatedAtUtc);
