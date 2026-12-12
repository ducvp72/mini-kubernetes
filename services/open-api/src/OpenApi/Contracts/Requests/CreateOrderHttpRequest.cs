namespace MiniK8s.OpenApi.Contracts.Requests;

public sealed record CreateOrderHttpRequest(
    string? CustomerId,
    string? Sku,
    int Quantity,
    decimal UnitPrice,
    string? CallbackUrl = null,
    int SimulateWorkMs = 0,
    string? IdempotencyKey = null);
