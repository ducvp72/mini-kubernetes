using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.Extensions.Options;
using Moq;
using NUnit.Framework;
using OrderService.Application.Abstractions;
using OrderService.Application.Options;
using OrderService.Infrastructure.Storage;

namespace OrderService.Tests.Unit.Infrastructure;

[TestFixture]
[Category("Unit")]
public sealed class AzureBlobInvoiceStorageServiceTests
{
    private static readonly DateTime FixedUtc = new(2026, 12, 12, 10, 0, 0, DateTimeKind.Utc);

    [Test]
    public async Task WhenDisabled_UploadAndDownloadAreImmediateNoOps()
    {
        var serviceClientMock = new Mock<BlobServiceClient>(MockBehavior.Strict);
        using var sut = new AzureBlobInvoiceStorageService(
            Microsoft.Extensions.Options.Options.Create(new InvoiceStorageOptions { Enabled = false }),
            serviceClientMock.Object);

        Assert.That(sut.IsEnabled, Is.False);

        var uploadResult = await sut.UploadInvoiceAsync(new InvoiceUploadRequest(
            "01936a1b-7c4d-7000-8000-000000000001",
            "cust-1",
            1,
            FixedUtc,
            "%PDF-1.4\n%%EOF\n"u8.ToArray()));

        var downloaded = await sut.DownloadInvoiceAsync("orders/2026/12/ord-1/invoice-v1.pdf");

        Assert.Multiple(() =>
        {
            Assert.That(uploadResult.Uploaded, Is.False);
            Assert.That(uploadResult.BlobName, Is.Null);
            Assert.That(downloaded, Is.Null);
        });

        serviceClientMock.VerifyNoOtherCalls();
    }

    [Test]
    public async Task WhenEnabledWithConnectionString_EnsuresPrivateContainerAndUploadsPdfWithMetadata()
    {
        var orderCode = "01936a1b-7c4d-7000-8000-000000000001";
        var expectedBlobName = $"orders/2026/12/{orderCode}/invoice-v2.pdf";
        var pdfBytes = "%PDF-1.4\n%%EOF\n"u8.ToArray();

        var blobClientMock = new Mock<BlobClient>();
        blobClientMock
            .Setup(x => x.UploadAsync(
                It.IsAny<BinaryData>(),
                It.Is<BlobUploadOptions>(o =>
                    o.HttpHeaders != null &&
                    o.HttpHeaders.ContentType == "application/pdf" &&
                    o.Metadata != null &&
                    o.Metadata["order_code"] == orderCode &&
                    o.Metadata["customer_id"] == "cust-99" &&
                    o.Metadata["invoice_version"] == "2"),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Mock.Of<Response<BlobContentInfo>>());

        var containerMock = new Mock<BlobContainerClient>();
        containerMock
            .Setup(x => x.CreateIfNotExistsAsync(
                PublicAccessType.None,
                null,
                null,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Mock.Of<Response<BlobContainerInfo>>());
        containerMock
            .Setup(x => x.GetBlobClient(expectedBlobName))
            .Returns(blobClientMock.Object);

        var serviceClientMock = new Mock<BlobServiceClient>();
        serviceClientMock
            .Setup(x => x.GetBlobContainerClient("invoices"))
            .Returns(containerMock.Object);

        using var sut = new AzureBlobInvoiceStorageService(
            Microsoft.Extensions.Options.Options.Create(new InvoiceStorageOptions
            {
                Enabled = true,
                ConnectionString = "UseDevelopmentStorage=true",
                ContainerName = "invoices"
            }),
            serviceClientMock.Object,
            usesConnectionStringOverride: true);

        var result = await sut.UploadInvoiceAsync(new InvoiceUploadRequest(orderCode, "cust-99", 2, FixedUtc, pdfBytes));

        Assert.Multiple(() =>
        {
            Assert.That(result.Uploaded, Is.True);
            Assert.That(result.BlobName, Is.EqualTo(expectedBlobName));
        });

        containerMock.Verify(
            x => x.CreateIfNotExistsAsync(PublicAccessType.None, null, null, It.IsAny<CancellationToken>()),
            Times.Once);
        blobClientMock.VerifyAll();
    }

    [Test]
    public async Task WhenEnabled_DownloadReturnsBytesAndMaps404ToNull()
    {
        var blobName = "orders/2026/12/01936a1b-7c4d-7000-8000-000000000001/invoice-v1.pdf";
        var pdfBytes = "%PDF-1.4\n%%EOF\n"u8.ToArray();

        var blobClientMock = new Mock<BlobClient>();
        var downloadResult = BlobsModelFactory.BlobDownloadResult(content: BinaryData.FromBytes(pdfBytes));
        blobClientMock
            .SetupSequence(x => x.DownloadContentAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Response.FromValue(downloadResult, Mock.Of<Response>()))
            .ThrowsAsync(new RequestFailedException(404, "BlobNotFound"));

        var containerMock = new Mock<BlobContainerClient>();
        containerMock
            .Setup(x => x.GetBlobClient(blobName))
            .Returns(blobClientMock.Object);

        var serviceClientMock = new Mock<BlobServiceClient>();
        serviceClientMock
            .Setup(x => x.GetBlobContainerClient("invoices"))
            .Returns(containerMock.Object);

        using var sut = new AzureBlobInvoiceStorageService(
            Microsoft.Extensions.Options.Options.Create(new InvoiceStorageOptions
            {
                Enabled = true,
                ServiceUri = "https://stminik8sstaging.blob.core.windows.net",
                ContainerName = "invoices"
            }),
            serviceClientMock.Object,
            usesConnectionStringOverride: false);

        var found = await sut.DownloadInvoiceAsync(blobName);
        var missing = await sut.DownloadInvoiceAsync(blobName);

        Assert.Multiple(() =>
        {
            Assert.That(found, Is.EqualTo(pdfBytes));
            Assert.That(missing, Is.Null);
        });
    }

    [Test]
    public void BuildBlobName_FormatsDeterministicHierarchicalPath()
    {
        var blobName = AzureBlobInvoiceStorageService.BuildBlobName("ord-123", 3, FixedUtc);
        Assert.That(blobName, Is.EqualTo("orders/2026/12/ord-123/invoice-v3.pdf"));
    }

    [Test]
    public void WhenEnabledWithoutServiceUriOrConnectionString_ThrowsInvalidOperationExceptionOnUse()
    {
        using var sut = new AzureBlobInvoiceStorageService(
            Microsoft.Extensions.Options.Options.Create(new InvoiceStorageOptions
            {
                Enabled = true,
                ServiceUri = null,
                ConnectionString = null,
                ContainerName = "invoices"
            }));

        Assert.ThrowsAsync<InvalidOperationException>(() =>
            sut.UploadInvoiceAsync(new InvoiceUploadRequest("ord-123", "cust-1", 1, FixedUtc, [1, 2, 3])));
    }
}
