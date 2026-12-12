using Google.Protobuf;
using MiniK8s.Contracts.Order.V1;
using MiniK8s.OpenApi.Services;
using NUnit.Framework;

namespace MiniK8s.OpenApi.Tests.Unit;

[TestFixture]
[Category("Unit")]
public sealed class OrderMapperTests
{
    [Test]
    public void ToGrpcRequest_CreateOrder_MapsAllFieldsWithInvariantDecimal()
    {
        var input = new ValidatedCreateOrderInput(
            "idem-1",
            "cust-1",
            "SKU-99",
            4,
            123.45m,
            "http://mock-webhook:8090/cb",
            150);

        var proto = OrderMapper.ToGrpcRequest(input);

        Assert.That(proto.IdempotencyKey, Is.EqualTo("idem-1"));
        Assert.That(proto.CustomerId, Is.EqualTo("cust-1"));
        Assert.That(proto.Sku, Is.EqualTo("SKU-99"));
        Assert.That(proto.Quantity, Is.EqualTo(4u));
        Assert.That(proto.UnitPrice, Is.EqualTo("123.45"));
        Assert.That(proto.CallbackUrl, Is.EqualTo("http://mock-webhook:8090/cb"));
        Assert.That(proto.SimulateWorkMs, Is.EqualTo(150u));
    }

    [Test]
    public void ToGrpcRequest_UpdateOrder_MapsAllFieldsWithInvariantDecimal()
    {
        var input = new ValidatedUpdateOrderInput(
            "550e8400-e29b-41d4-a716-446655440000",
            "SKU-UPDATED",
            5,
            88.50m,
            "https://example.com/hook",
            OrderStatus.Confirmed);

        var proto = OrderMapper.ToGrpcRequest(input);

        Assert.That(proto.OrderCode, Is.EqualTo("550e8400-e29b-41d4-a716-446655440000"));
        Assert.That(proto.Sku, Is.EqualTo("SKU-UPDATED"));
        Assert.That(proto.Quantity, Is.EqualTo(5u));
        Assert.That(proto.UnitPrice, Is.EqualTo("88.50"));
        Assert.That(proto.CallbackUrl, Is.EqualTo("https://example.com/hook"));
        Assert.That(proto.Status, Is.EqualTo(OrderStatus.Confirmed));
    }

    [Test]
    public void ToGrpcRequest_ListOrders_MapsAllFields()
    {
        var query = new ValidatedListOrdersQuery("cust-9", 25, "next-c", string.Empty);

        var proto = OrderMapper.ToGrpcRequest(query);

        Assert.That(proto.CustomerId, Is.EqualTo("cust-9"));
        Assert.That(proto.PageSize, Is.EqualTo(25u));
        Assert.That(proto.NextCursor, Is.EqualTo("next-c"));
        Assert.That(proto.PrevCursor, Is.EqualTo(string.Empty));
    }

    [Test]
    public void ToHttpResponse_CreateOrderResponse_MapsCorrectly()
    {
        var createdMs = new DateTimeOffset(2026, 11, 23, 6, 30, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        var proto = new CreateOrderResponse
        {
            OrderCode = "ord-001",
            Status = OrderStatus.Pending,
            Deduplicated = true,
            CreatedAtUnixMs = createdMs
        };

        var dto = OrderMapper.ToHttpResponse(proto);

        Assert.That(dto.OrderCode, Is.EqualTo("ord-001"));
        Assert.That(dto.Status, Is.EqualTo("PENDING"));
        Assert.That(dto.Deduplicated, Is.True);
        Assert.That(dto.CreatedAtUtc, Is.EqualTo(new DateTime(2026, 11, 23, 6, 30, 0, DateTimeKind.Utc)));
    }

    [Test]
    public void ToHttpResponse_OrderItem_MapsAllFieldsIncludingInvoiceAndNullInvoice()
    {
        var createdMs = new DateTimeOffset(2026, 11, 23, 6, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        var updatedMs = new DateTimeOffset(2026, 11, 23, 6, 5, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        var invoiceMs = new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();

        var itemWithUrlAndInvoice = new OrderItem
        {
            OrderCode = "ord-1",
            CustomerId = "cust-1",
            Sku = "SKU-1",
            Quantity = 2,
            UnitPrice = "49.99",
            TotalAmount = "99.98",
            Status = OrderStatus.Confirmed,
            CallbackUrl = "http://mock-webhook:8090/callback",
            CreatedAtUnixMs = createdMs,
            UpdatedAtUnixMs = updatedMs,
            Invoice = new InvoiceInfo
            {
                BlobName = "orders/2026/12/ord-1/invoice-v1.pdf",
                Version = 1,
                GeneratedAtUnixMs = invoiceMs,
                ContentType = "application/pdf",
                DownloadPath = "/api/v1/orders/ord-1/invoice"
            }
        };

        var mapped = OrderMapper.ToHttpResponse(itemWithUrlAndInvoice);
        Assert.That(mapped.UnitPrice, Is.EqualTo(49.99m));
        Assert.That(mapped.TotalAmount, Is.EqualTo(99.98m));
        Assert.That(mapped.Status, Is.EqualTo("CONFIRMED"));
        Assert.That(mapped.CallbackUrl, Is.EqualTo("http://mock-webhook:8090/callback"));
        Assert.That(mapped.CreatedAtUtc, Is.EqualTo(new DateTime(2026, 11, 23, 6, 0, 0, DateTimeKind.Utc)));
        Assert.That(mapped.UpdatedAtUtc, Is.EqualTo(new DateTime(2026, 11, 23, 6, 5, 0, DateTimeKind.Utc)));
        Assert.That(mapped.Invoice, Is.Not.Null);
        Assert.That(mapped.Invoice!.BlobName, Is.EqualTo("orders/2026/12/ord-1/invoice-v1.pdf"));
        Assert.That(mapped.Invoice.Version, Is.EqualTo(1u));
        Assert.That(mapped.Invoice.GeneratedAtUtc, Is.EqualTo(new DateTime(2026, 12, 12, 10, 0, 0, DateTimeKind.Utc)));
        Assert.That(mapped.Invoice.ContentType, Is.EqualTo("application/pdf"));
        Assert.That(mapped.Invoice.DownloadPath, Is.EqualTo("/api/v1/orders/ord-1/invoice"));

        var itemWithoutUrlOrInvoice = new OrderItem
        {
            OrderCode = "ord-2",
            CustomerId = "cust-2",
            Sku = "SKU-2",
            Quantity = 1,
            UnitPrice = "",
            TotalAmount = "not-a-decimal",
            Status = OrderStatus.Failed,
            CallbackUrl = "   ",
            CreatedAtUnixMs = createdMs,
            UpdatedAtUnixMs = updatedMs
        };

        var mappedFallback = OrderMapper.ToHttpResponse(itemWithoutUrlOrInvoice);
        Assert.That(mappedFallback.UnitPrice, Is.EqualTo(0m));
        Assert.That(mappedFallback.TotalAmount, Is.EqualTo(0m));
        Assert.That(mappedFallback.Status, Is.EqualTo("FAILED"));
        Assert.That(mappedFallback.CallbackUrl, Is.Null);
        Assert.That(mappedFallback.Invoice, Is.Null);
    }

    [Test]
    public void ToInvoiceHttpResponse_HandlesEmptyAndFallbackDefaults()
    {
        Assert.That(OrderMapper.ToInvoiceHttpResponse(null, "ord-1"), Is.Null);
        Assert.That(OrderMapper.ToInvoiceHttpResponse(new InvoiceInfo(), "ord-1"), Is.Null);

        var mapped = OrderMapper.ToInvoiceHttpResponse(
            new InvoiceInfo
            {
                BlobName = "orders/2026/12/ord-1/invoice-v2.pdf",
                Version = 2,
                GeneratedAtUnixMs = 1_765_000_000_000,
                ContentType = "",
                DownloadPath = ""
            },
            "ord-1");

        Assert.That(mapped, Is.Not.Null);
        Assert.That(mapped!.Version, Is.EqualTo(2u));
        Assert.That(mapped.ContentType, Is.EqualTo("application/pdf"));
        Assert.That(mapped.DownloadPath, Is.EqualTo("/api/v1/orders/ord-1/invoice"));
    }

    [Test]
    public void ToHttpResponse_ListOrdersResponse_MapsUnifiedOrderItemsAndNullableCursors()
    {
        var createdMs = new DateTimeOffset(2026, 11, 23, 7, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        var updatedMs = new DateTimeOffset(2026, 11, 23, 7, 1, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        var proto = new ListOrdersResponse
        {
            NextCursor = "cur-next",
            PrevCursor = "",
            HasNext = true,
            HasPrev = false
        };
        proto.Items.Add(new OrderItem
        {
            OrderCode = "ord-a",
            CustomerId = "cust-a",
            Sku = "SKU-A",
            Quantity = 3,
            UnitPrice = "10.00",
            TotalAmount = "30.00",
            Status = OrderStatus.Confirmed,
            CallbackUrl = "https://cb.example/a",
            CreatedAtUnixMs = createdMs,
            UpdatedAtUnixMs = updatedMs,
            Invoice = new InvoiceInfo
            {
                BlobName = "orders/2026/12/ord-a/invoice-v1.pdf",
                Version = 1,
                GeneratedAtUnixMs = updatedMs
            }
        });
        proto.Items.Add(new OrderItem
        {
            OrderCode = "ord-b",
            CustomerId = "cust-b",
            Sku = "SKU-B",
            Quantity = 1,
            UnitPrice = "5.00",
            TotalAmount = "5.00",
            Status = OrderStatus.Pending,
            CreatedAtUnixMs = createdMs,
            UpdatedAtUnixMs = updatedMs
        });

        var result = OrderMapper.ToHttpResponse(proto);

        Assert.That(result.Items, Has.Count.EqualTo(2));
        Assert.That(result.Items[0].OrderCode, Is.EqualTo("ord-a"));
        Assert.That(result.Items[0].TotalAmount, Is.EqualTo(30.00m));
        Assert.That(result.Items[0].CallbackUrl, Is.EqualTo("https://cb.example/a"));
        Assert.That(result.Items[0].Invoice, Is.Not.Null);
        Assert.That(result.Items[0].Invoice!.DownloadPath, Is.EqualTo("/api/v1/orders/ord-a/invoice"));
        Assert.That(result.Items[1].OrderCode, Is.EqualTo("ord-b"));
        Assert.That(result.Items[1].Invoice, Is.Null);
        Assert.That(result.NextCursor, Is.EqualTo("cur-next"));
        Assert.That(result.PrevCursor, Is.Null);
        Assert.That(result.HasNext, Is.True);
        Assert.That(result.HasPrev, Is.False);
    }

    [Test]
    public void ToHttpResponse_GetOrderInvoiceResponse_MapsBytesAndFallbacks()
    {
        var pdfBytes = "%PDF-1.4\n"u8.ToArray();
        var proto = new GetOrderInvoiceResponse
        {
            Content = ByteString.CopyFrom(pdfBytes),
            ContentType = string.Empty,
            FileName = string.Empty,
            Invoice = new InvoiceInfo
            {
                BlobName = "orders/2026/12/ord-1/invoice-v1.pdf",
                Version = 1,
                GeneratedAtUnixMs = 1_765_000_000_000
            }
        };

        var mapped = OrderMapper.ToHttpResponse(proto, "ord-1");

        Assert.That(mapped.Content, Is.EqualTo(pdfBytes));
        Assert.That(mapped.ContentType, Is.EqualTo("application/pdf"));
        Assert.That(mapped.FileName, Is.EqualTo("invoice-ord-1.pdf"));
        Assert.That(mapped.Invoice, Is.Not.Null);
        Assert.That(mapped.Invoice!.Version, Is.EqualTo(1u));
    }

    [TestCase(OrderStatus.Pending, "PENDING")]
    [TestCase(OrderStatus.Confirmed, "CONFIRMED")]
    [TestCase(OrderStatus.Failed, "FAILED")]
    [TestCase(OrderStatus.Unspecified, "UNSPECIFIED")]
    [TestCase((OrderStatus)99, "UNSPECIFIED")]
    public void ToStatusString_MapsAllEnumValues(OrderStatus status, string expected)
    {
        Assert.That(OrderMapper.ToStatusString(status), Is.EqualTo(expected));
    }

    [Test]
    public void NullArguments_ThrowArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => OrderMapper.ToGrpcRequest((ValidatedCreateOrderInput)null!));
        Assert.Throws<ArgumentNullException>(() => OrderMapper.ToGrpcRequest((ValidatedUpdateOrderInput)null!));
        Assert.Throws<ArgumentNullException>(() => OrderMapper.ToGrpcRequest((ValidatedListOrdersQuery)null!));
        Assert.Throws<ArgumentNullException>(() => OrderMapper.ToHttpResponse((CreateOrderResponse)null!));
        Assert.Throws<ArgumentNullException>(() => OrderMapper.ToHttpResponse((OrderItem)null!));
        Assert.Throws<ArgumentNullException>(() => OrderMapper.ToHttpResponse((ListOrdersResponse)null!));
        Assert.Throws<ArgumentNullException>(() => OrderMapper.ToHttpResponse((GetOrderInvoiceResponse)null!, "ord-1"));
    }
}
