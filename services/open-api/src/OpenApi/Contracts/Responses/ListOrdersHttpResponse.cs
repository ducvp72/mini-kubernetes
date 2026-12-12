namespace MiniK8s.OpenApi.Contracts.Responses;

public sealed record ListOrdersHttpResponse(
    IReadOnlyList<OrderSummaryHttpResponse> Items,
    string? NextCursor,
    string? PrevCursor,
    bool HasNext,
    bool HasPrev);
