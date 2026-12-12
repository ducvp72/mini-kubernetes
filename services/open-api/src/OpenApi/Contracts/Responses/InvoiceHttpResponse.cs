namespace MiniK8s.OpenApi.Contracts.Responses;

public sealed record InvoiceHttpResponse(
    string BlobName,
    uint Version,
    DateTime GeneratedAtUtc,
    string ContentType,
    string DownloadPath);
