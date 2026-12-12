namespace MiniK8s.OpenApi.Contracts.Responses;

public sealed record CreateOrderHttpResponse(
    string OrderCode,
    string Status,
    bool Deduplicated,
    DateTime CreatedAtUtc);
