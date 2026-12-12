using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;
using OrderService.Application.Abstractions;
using OrderService.Application.Dtos;
using OrderService.Application.Events;
using OrderService.Application.Options;
using OrderService.Application.Services;
using OrderService.Domain.Entities;
using OrderService.Domain.Enums;
using OrderService.Domain.Repositories;

namespace OrderService.Tests.Unit.Application;

[TestFixture]
[Category("Unit")]
public sealed class OrderEventProcessorTests
{
    private Mock<IOrderRepository> _orderRepoMock = null!;
    private Mock<IWebhookDispatcher> _webhookMock = null!;
    private Mock<IInvoicePdfGenerator> _pdfGeneratorMock = null!;
    private Mock<IInvoiceStorageService> _invoiceStorageMock = null!;
    private OrderEventProcessor _sut = null!;

    private static readonly DateTime FixedUtc = new(2026, 12, 12, 10, 0, 0, DateTimeKind.Utc);
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    [SetUp]
    public void SetUp()
    {
        _orderRepoMock = new Mock<IOrderRepository>();
        _webhookMock = new Mock<IWebhookDispatcher>();
        _pdfGeneratorMock = new Mock<IInvoicePdfGenerator>();
        _invoiceStorageMock = new Mock<IInvoiceStorageService>();

        _sut = CreateProcessor(new FixedTimeProvider(FixedUtc));
    }

    [Test]
    public async Task ProcessMessageAsync_PendingOrderWithCallback_ConfirmsAndDispatchesWebhook_WhenInvoiceDisabled()
    {
        _invoiceStorageMock.Setup(x => x.IsEnabled).Returns(false);

        var evt = new OrderCreatedIntegrationEvent(
            Guid.NewGuid(),
            42UL,
            Guid.NewGuid().ToString("D"),
            "cust-1",
            "SKU-1",
            2,
            15.00m,
            "http://mock-webhook:8090/callback",
            1,
            1UL,
            DateTime.UtcNow);

        _orderRepoMock
            .Setup(x => x.TryConfirmOrderAsync(42UL, 1UL, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        _webhookMock
            .Setup(x => x.SendOrderCallbackAsync(
                It.Is<WebhookCallbackRequest>(r =>
                    r.OrderCode == evt.OrderCode &&
                    r.Status == "CONFIRMED" &&
                    r.CallbackUrl == evt.CallbackUrl &&
                    r.CorrelationId == evt.EventId.ToString("D")),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new WebhookDispatchResult(true, 200, 1, string.Empty));

        var processed = await _sut.ProcessMessageAsync(evt.OrderCode, JsonSerializer.Serialize(evt, JsonOptions));

        Assert.That(processed, Is.True);
        _webhookMock.Verify(x => x.SendOrderCallbackAsync(It.IsAny<WebhookCallbackRequest>(), It.IsAny<CancellationToken>()), Times.Once);
        _pdfGeneratorMock.Verify(x => x.Generate(It.IsAny<InvoiceDocumentData>()), Times.Never);
        _invoiceStorageMock.Verify(x => x.UploadInvoiceAsync(It.IsAny<InvoiceUploadRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task ProcessMessageAsync_OrderCreatedWithInvoiceEnabled_GeneratesUploadsAndAttachesV1()
    {
        _invoiceStorageMock.Setup(x => x.IsEnabled).Returns(true);
        var orderCode = Guid.NewGuid().ToString("D");
        var pdfBytes = "%PDF-1.4\n%%EOF\n"u8.ToArray();
        var blobName = $"orders/2026/12/{orderCode}/invoice-v1.pdf";

        var evt = new OrderCreatedIntegrationEvent(
            Guid.NewGuid(),
            42UL,
            orderCode,
            "cust-1",
            "SKU-1",
            2,
            15.00m,
            null,
            0,
            1UL,
            FixedUtc);

        _orderRepoMock
            .Setup(x => x.TryConfirmOrderAsync(42UL, 1UL, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        _orderRepoMock
            .Setup(x => x.GetByOrderCodeAsync(orderCode, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Order?)null);
        _pdfGeneratorMock
            .Setup(x => x.Generate(It.Is<InvoiceDocumentData>(d =>
                d.OrderCode == orderCode &&
                d.Version == 1 &&
                d.TotalAmount == 30.00m &&
                d.Status == OrderStatus.Confirmed)))
            .Returns(pdfBytes);
        _invoiceStorageMock
            .Setup(x => x.UploadInvoiceAsync(
                It.Is<InvoiceUploadRequest>(r => r.OrderCode == orderCode && r.Version == 1 && r.PdfBytes == pdfBytes),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(InvoiceUploadResult.Success(blobName));
        _orderRepoMock
            .Setup(x => x.TryAttachInvoiceAsync(42UL, blobName, 1, FixedUtc, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var processed = await _sut.ProcessMessageAsync(
            OrderEventConstants.OrderCreatedEventType,
            orderCode,
            JsonSerializer.Serialize(evt, JsonOptions));

        Assert.That(processed, Is.True);
        _pdfGeneratorMock.Verify(x => x.Generate(It.IsAny<InvoiceDocumentData>()), Times.Once);
        _invoiceStorageMock.Verify(x => x.UploadInvoiceAsync(It.IsAny<InvoiceUploadRequest>(), It.IsAny<CancellationToken>()), Times.Once);
        _orderRepoMock.Verify(x => x.TryAttachInvoiceAsync(42UL, blobName, 1, FixedUtc, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task ProcessMessageAsync_OrderUpdatedWithInvoiceEnabled_UploadsV2AndDeduplicatesReplay()
    {
        _invoiceStorageMock.Setup(x => x.IsEnabled).Returns(true);
        var order = Order.Create("idem-upd", "cust-1", "SKU-1", 3, 20.00m, null, 0, FixedUtc);
        typeof(Order).BaseType!.GetProperty(nameof(Order.Id))!.SetValue(order, 77UL);
        order.MarkConfirmed(FixedUtc);
        order.AttachInvoice($"orders/2026/12/{order.OrderCode}/invoice-v1.pdf", 1, FixedUtc);

        var v2Blob = $"orders/2026/12/{order.OrderCode}/invoice-v2.pdf";
        var v2Pdf = "%PDF-1.4\nv2\n%%EOF\n"u8.ToArray();

        var evt = new OrderUpdatedIntegrationEvent(
            Guid.NewGuid(),
            77UL,
            order.OrderCode,
            order.CustomerId,
            "SKU-UPDATED",
            3,
            20.00m,
            null,
            OrderStatus.Confirmed,
            TargetInvoiceVersion: 2,
            ExpectedRowVersion: 4UL,
            FixedUtc);

        _orderRepoMock
            .Setup(x => x.GetByOrderCodeAsync(order.OrderCode, It.IsAny<CancellationToken>()))
            .ReturnsAsync(order);
        _pdfGeneratorMock
            .Setup(x => x.Generate(It.Is<InvoiceDocumentData>(d => d.Version == 2 && d.Sku == "SKU-UPDATED")))
            .Returns(v2Pdf);
        _invoiceStorageMock
            .Setup(x => x.UploadInvoiceAsync(
                It.Is<InvoiceUploadRequest>(r => r.Version == 2 && r.OrderCode == order.OrderCode),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(InvoiceUploadResult.Success(v2Blob));
        _orderRepoMock
            .Setup(x => x.TryAttachInvoiceAsync(77UL, v2Blob, 2, FixedUtc, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var payload = JsonSerializer.Serialize(evt, JsonOptions);
        var firstRun = await _sut.ProcessMessageAsync(OrderEventConstants.OrderUpdatedEventType, order.OrderCode, payload);
        Assert.That(firstRun, Is.True);

        // Simulate redelivery after v2 is persisted on the order.
        order.AttachInvoice(v2Blob, 2, FixedUtc);
        var replayRun = await _sut.ProcessMessageAsync(OrderEventConstants.OrderUpdatedEventType, order.OrderCode, payload);
        Assert.That(replayRun, Is.False);

        _invoiceStorageMock.Verify(x => x.UploadInvoiceAsync(It.IsAny<InvoiceUploadRequest>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task ProcessMessageAsync_OrderUpdatedWithInvoiceDisabled_SkipsUploadAndReturnsTrue()
    {
        _invoiceStorageMock.Setup(x => x.IsEnabled).Returns(false);
        var orderCode = Guid.NewGuid().ToString("D");

        var evt = new OrderUpdatedIntegrationEvent(
            Guid.NewGuid(),
            77UL,
            orderCode,
            "cust-1",
            "SKU-UPDATED",
            3,
            20.00m,
            null,
            OrderStatus.Confirmed,
            2,
            4UL,
            FixedUtc);

        var processed = await _sut.ProcessMessageAsync(
            OrderEventConstants.OrderUpdatedEventType,
            orderCode,
            JsonSerializer.Serialize(evt, JsonOptions));

        Assert.That(processed, Is.True);
        _pdfGeneratorMock.Verify(x => x.Generate(It.IsAny<InvoiceDocumentData>()), Times.Never);
        _invoiceStorageMock.Verify(x => x.UploadInvoiceAsync(It.IsAny<InvoiceUploadRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task ProcessMessageAsync_OrderUpdatedMalformedOrMissingOrder_ReturnsFalseSafely()
    {
        _invoiceStorageMock.Setup(x => x.IsEnabled).Returns(true);

        var malformed = await _sut.ProcessMessageAsync(OrderEventConstants.OrderUpdatedEventType, "k", "{bad");
        var zeroIds = await _sut.ProcessMessageAsync(OrderEventConstants.OrderUpdatedEventType, "k", """{"orderId":0,"orderCode":""}""");

        var missingCode = Guid.NewGuid().ToString("D");
        _orderRepoMock
            .Setup(x => x.GetByOrderCodeAsync(missingCode, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Order?)null);

        var evt = new OrderUpdatedIntegrationEvent(
            Guid.NewGuid(), 10UL, missingCode, "cust-1", "SKU-1", 1, 10m, null, OrderStatus.Confirmed, 2, 2UL, FixedUtc);
        var missingOrder = await _sut.ProcessMessageAsync(
            OrderEventConstants.OrderUpdatedEventType, missingCode, JsonSerializer.Serialize(evt, JsonOptions));

        Assert.Multiple(() =>
        {
            Assert.That(malformed, Is.False);
            Assert.That(zeroIds, Is.False);
            Assert.That(missingOrder, Is.False);
        });
    }

    [Test]
    public async Task ProcessMessageAsync_DuplicateAlreadyConfirmedOrder_SkipsWebhook()
    {
        var evt = new OrderCreatedIntegrationEvent(
            Guid.NewGuid(),
            42UL,
            Guid.NewGuid().ToString("D"),
            "cust-1",
            "SKU-1",
            1,
            15.00m,
            "http://mock-webhook:8090/callback",
            0,
            1UL,
            DateTime.UtcNow);

        _orderRepoMock
            .Setup(x => x.TryConfirmOrderAsync(42UL, 1UL, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var processed = await _sut.ProcessMessageAsync(evt.OrderCode, JsonSerializer.Serialize(evt, JsonOptions));

        Assert.That(processed, Is.False);
        _webhookMock.Verify(x => x.SendOrderCallbackAsync(It.IsAny<WebhookCallbackRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task ProcessMessageAsync_EmptyCallbackUrl_ConfirmsAndSkipsWebhook()
    {
        var evt = new OrderCreatedIntegrationEvent(
            Guid.NewGuid(),
            55UL,
            Guid.NewGuid().ToString("D"),
            "cust-1",
            "SKU-1",
            1,
            10.00m,
            null,
            0,
            0UL,
            DateTime.UtcNow);

        _orderRepoMock
            .Setup(x => x.TryConfirmOrderAsync(55UL, 1UL, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var processed = await _sut.ProcessMessageAsync(evt.OrderCode, JsonSerializer.Serialize(evt, JsonOptions));

        Assert.That(processed, Is.True);
        _webhookMock.Verify(x => x.SendOrderCallbackAsync(It.IsAny<WebhookCallbackRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task ProcessMessageAsync_WebhookDeliveryFailed_LogsWithoutThrowing()
    {
        var evt = new OrderCreatedIntegrationEvent(
            Guid.NewGuid(),
            99UL,
            Guid.NewGuid().ToString("D"),
            "cust-1",
            "SKU-1",
            1,
            10.00m,
            "http://mock-webhook:8090/callback",
            0,
            1UL,
            DateTime.UtcNow);

        _orderRepoMock
            .Setup(x => x.TryConfirmOrderAsync(99UL, 1UL, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        _webhookMock
            .Setup(x => x.SendOrderCallbackAsync(It.IsAny<WebhookCallbackRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new WebhookDispatchResult(false, 503, 3, "upstream 503"));

        var processed = await _sut.ProcessMessageAsync(evt.OrderCode, JsonSerializer.Serialize(evt, JsonOptions));

        Assert.That(processed, Is.True);
    }

    [TestCase("")]
    [TestCase("   ")]
    [TestCase("{invalid-json")]
    [TestCase("""{"orderId":0,"orderCode":""}""")]
    public async Task ProcessMessageAsync_MalformedPayloads_ReturnsFalseSafely(string payload)
    {
        var processed = await _sut.ProcessMessageAsync("key-1", payload);

        Assert.That(processed, Is.False);
        _orderRepoMock.Verify(x => x.TryConfirmOrderAsync(It.IsAny<ulong>(), It.IsAny<ulong>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private OrderEventProcessor CreateProcessor(TimeProvider timeProvider) => new(
        _orderRepoMock.Object,
        _webhookMock.Object,
        _pdfGeneratorMock.Object,
        _invoiceStorageMock.Object,
        Microsoft.Extensions.Options.Options.Create(new KafkaOptions()),
        timeProvider,
        NullLogger<OrderEventProcessor>.Instance);

    private sealed class FixedTimeProvider(DateTime utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(utcNow, TimeSpan.Zero);
    }
}
