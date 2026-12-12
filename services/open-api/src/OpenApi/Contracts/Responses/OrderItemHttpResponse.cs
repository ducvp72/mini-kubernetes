using System.Text.Json.Serialization;

namespace MiniK8s.OpenApi.Contracts.Responses;

public sealed record OrderItemHttpResponse(
    string OrderCode,
    string CustomerId,
    string Sku,
    uint Quantity,
    decimal UnitPrice,
    decimal TotalAmount,
    string Status,
    string? CallbackUrl,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] InvoiceHttpResponse? Invoice = null);
