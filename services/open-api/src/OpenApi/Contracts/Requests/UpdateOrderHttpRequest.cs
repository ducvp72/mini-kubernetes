namespace MiniK8s.OpenApi.Contracts.Requests;

public sealed record UpdateOrderHttpRequest(
    string? Sku,
    int Quantity,
    decimal UnitPrice,
    string? CallbackUrl = null,
    string? Status = null);
