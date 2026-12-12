namespace MiniK8s.OpenApi.Contracts.Requests;

public sealed record ListOrdersQueryParameters(
    string? CustomerId = null,
    int PageSize = 20,
    string? NextCursor = null,
    string? PrevCursor = null);
