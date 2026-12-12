namespace MiniK8s.OpenApi.Contracts.Responses;

public sealed record OrderInvoiceDownload(
    byte[] Content,
    string ContentType,
    string FileName,
    InvoiceHttpResponse? Invoice);
