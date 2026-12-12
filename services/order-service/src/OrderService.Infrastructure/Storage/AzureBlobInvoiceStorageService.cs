using System.Globalization;
using Azure;
using Azure.Identity;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.Extensions.Options;
using OrderService.Application.Abstractions;
using OrderService.Application.Options;

namespace OrderService.Infrastructure.Storage;

// Pattern: Adapter — isolates Azure Blob Storage / Azurite SDK behind a feature-gated storage port.
public sealed class AzureBlobInvoiceStorageService : IInvoiceStorageService, IDisposable
{
    public const string PdfContentType = "application/pdf";

    private readonly InvoiceStorageOptions _options;
    private readonly Lazy<BlobServiceClient> _blobServiceClient;
    private readonly bool _usesConnectionString;
    private readonly SemaphoreSlim _containerInitGate = new(1, 1);
    private volatile bool _containerEnsured;

    public AzureBlobInvoiceStorageService(IOptions<InvoiceStorageOptions> options)
        : this(options, clientOverride: null)
    {
    }

    internal AzureBlobInvoiceStorageService(
        IOptions<InvoiceStorageOptions> options,
        BlobServiceClient? clientOverride,
        bool? usesConnectionStringOverride = null)
    {
        ArgumentNullException.ThrowIfNull(options);

        _options = options.Value;
        _usesConnectionString = usesConnectionStringOverride
            ?? (string.IsNullOrWhiteSpace(_options.ServiceUri) && !string.IsNullOrWhiteSpace(_options.ConnectionString));

        _blobServiceClient = clientOverride is not null
            ? new Lazy<BlobServiceClient>(() => clientOverride)
            : new Lazy<BlobServiceClient>(() => CreateBlobServiceClient(_options));
    }

    public bool IsEnabled => _options.Enabled;

    public static string BuildBlobName(string orderCode, int version, DateTime generatedAtUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(orderCode);
        if (version <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(version), "version must be positive.");
        }

        var utc = generatedAtUtc.Kind == DateTimeKind.Utc
            ? generatedAtUtc
            : DateTime.SpecifyKind(generatedAtUtc, DateTimeKind.Utc);

        return string.Create(
            CultureInfo.InvariantCulture,
            $"orders/{utc:yyyy}/{utc:MM}/{orderCode.Trim()}/invoice-v{version}.pdf");
    }

    public async Task<InvoiceUploadResult> UploadInvoiceAsync(InvoiceUploadRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!_options.Enabled)
        {
            return InvoiceUploadResult.Skipped();
        }

        var blobName = BuildBlobName(request.OrderCode, request.Version, request.GeneratedAtUtc);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(_options.UploadTimeoutSeconds));
        var linkedCt = timeoutCts.Token;

        var containerClient = _blobServiceClient.Value.GetBlobContainerClient(_options.ContainerName);
        if (_usesConnectionString && !_containerEnsured)
        {
            await EnsurePrivateContainerAsync(containerClient, linkedCt);
        }

        var blobClient = containerClient.GetBlobClient(blobName);
        var uploadOptions = new BlobUploadOptions
        {
            HttpHeaders = new BlobHttpHeaders
            {
                ContentType = PdfContentType
            },
            Metadata = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["order_code"] = request.OrderCode,
                ["customer_id"] = request.CustomerId,
                ["invoice_version"] = request.Version.ToString(CultureInfo.InvariantCulture)
            }
        };

        await blobClient.UploadAsync(BinaryData.FromBytes(request.PdfBytes), uploadOptions, linkedCt);
        return InvoiceUploadResult.Success(blobName);
    }

    public async Task<byte[]?> DownloadInvoiceAsync(string blobName, CancellationToken ct = default)
    {
        if (!_options.Enabled || string.IsNullOrWhiteSpace(blobName))
        {
            return null;
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(_options.DownloadTimeoutSeconds));
        var linkedCt = timeoutCts.Token;

        var containerClient = _blobServiceClient.Value.GetBlobContainerClient(_options.ContainerName);
        var blobClient = containerClient.GetBlobClient(blobName.Trim());

        try
        {
            var response = await blobClient.DownloadContentAsync(linkedCt);
            return response.Value.Content.ToArray();
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return null;
        }
    }

    public void Dispose()
    {
        _containerInitGate.Dispose();
    }

    private async Task EnsurePrivateContainerAsync(BlobContainerClient containerClient, CancellationToken ct)
    {
        if (_containerEnsured)
        {
            return;
        }

        if (!await _containerInitGate.WaitAsync(TimeSpan.FromSeconds(_options.UploadTimeoutSeconds), ct))
        {
            throw new TimeoutException("Timed out waiting to initialize invoice blob container.");
        }

        try
        {
            if (!_containerEnsured)
            {
                await containerClient.CreateIfNotExistsAsync(PublicAccessType.None, cancellationToken: ct);
                _containerEnsured = true;
            }
        }
        finally
        {
            _containerInitGate.Release();
        }
    }

    private static BlobServiceClient CreateBlobServiceClient(InvoiceStorageOptions options)
    {
        if (!string.IsNullOrWhiteSpace(options.ServiceUri))
        {
            return new BlobServiceClient(new Uri(options.ServiceUri.Trim(), UriKind.Absolute), new DefaultAzureCredential());
        }

        if (!string.IsNullOrWhiteSpace(options.ConnectionString))
        {
            return new BlobServiceClient(options.ConnectionString.Trim());
        }

        throw new InvalidOperationException(
            "InvoiceStorage is enabled, but neither ServiceUri nor ConnectionString is configured.");
    }
}
