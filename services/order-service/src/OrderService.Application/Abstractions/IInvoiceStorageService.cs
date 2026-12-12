namespace OrderService.Application.Abstractions;

public sealed record InvoiceUploadRequest(
    string OrderCode,
    string CustomerId,
    int Version,
    DateTime GeneratedAtUtc,
    byte[] PdfBytes);

public sealed record InvoiceUploadResult(
    bool Uploaded,
    string? BlobName)
{
    public static InvoiceUploadResult Skipped() => new(false, null);

    public static InvoiceUploadResult Success(string blobName) => new(true, blobName);
}

public interface IInvoiceStorageService
{
    bool IsEnabled { get; }

    Task<InvoiceUploadResult> UploadInvoiceAsync(InvoiceUploadRequest request, CancellationToken ct = default);

    Task<byte[]?> DownloadInvoiceAsync(string blobName, CancellationToken ct = default);
}
