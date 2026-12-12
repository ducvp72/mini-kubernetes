using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Google.Protobuf;
using Grpc.Core;
using MiniK8s.Contracts.Order.V1;
using MiniK8s.OpenApi.Middleware;
using Moq;
using NUnit.Framework;

namespace MiniK8s.OpenApi.Tests.Integration;

[TestFixture]
[Category("Integration")]
public sealed class OrdersApiIntegrationTests
{
    private OpenApiWebApplicationFactory _factory = null!;
    private HttpClient _client = null!;

    [SetUp]
    public void SetUp()
    {
        _factory = new OpenApiWebApplicationFactory();
        _client = _factory.CreateClient();
    }

    [TearDown]
    public void TearDown()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [Test]
    public async Task PostOrders_ValidRequestWithHeaderKey_Returns202AcceptedAndCorrelationId()
    {
        var createdMs = new DateTimeOffset(2026, 11, 23, 6, 30, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        _factory.GrpcAdapterMock
            .Setup(x => x.CreateOrderAsync(
                It.Is<CreateOrderRequest>(r =>
                    r.IdempotencyKey == "idem-int-1" &&
                    r.CustomerId == "cust-int-1" &&
                    r.Sku == "PROMO-FLASH-01" &&
                    r.Quantity == 2u &&
                    r.UnitPrice == "49.99" &&
                    r.CallbackUrl == "http://mock-webhook:8090/callback" &&
                    r.SimulateWorkMs == 10u),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CreateOrderResponse
            {
                OrderCode = "ord-int-001",
                Status = OrderStatus.Pending,
                Deduplicated = false,
                CreatedAtUnixMs = createdMs
            });

        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, "/api/v1/orders")
        {
            Content = JsonContent.Create(new
            {
                customerId = "cust-int-1",
                sku = "PROMO-FLASH-01",
                quantity = 2,
                unitPrice = 49.99m,
                callbackUrl = "http://mock-webhook:8090/callback",
                simulateWorkMs = 10
            })
        };
        httpRequest.Headers.Add("Idempotency-Key", "idem-int-1");
        httpRequest.Headers.Add(CorrelationIdMiddleware.HeaderName, "corr-12345");

        using var response = await _client.SendAsync(httpRequest);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Accepted));
        Assert.That(response.Headers.Location?.ToString(), Is.EqualTo("/api/v1/orders/ord-int-001"));
        Assert.That(response.Headers.GetValues(CorrelationIdMiddleware.HeaderName).Single(), Is.EqualTo("corr-12345"));

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.That(doc.RootElement.GetProperty("orderCode").GetString(), Is.EqualTo("ord-int-001"));
        Assert.That(doc.RootElement.GetProperty("status").GetString(), Is.EqualTo("PENDING"));
        Assert.That(doc.RootElement.GetProperty("deduplicated").GetBoolean(), Is.False);
        Assert.That(doc.RootElement.GetProperty("createdAtUtc").GetDateTime(),
            Is.EqualTo(new DateTime(2026, 11, 23, 6, 30, 0, DateTimeKind.Utc)));
        _factory.GrpcAdapterMock.VerifyAll();
    }

    [Test]
    public async Task PostOrders_DuplicateIdempotencyKeyWithBodyFallback_Returns202WithDeduplicatedTrue()
    {
        var createdMs = new DateTimeOffset(2026, 11, 23, 6, 31, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        _factory.GrpcAdapterMock
            .Setup(x => x.CreateOrderAsync(
                It.Is<CreateOrderRequest>(r => r.IdempotencyKey == "idem-body-dup"),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CreateOrderResponse
            {
                OrderCode = "ord-int-001",
                Status = OrderStatus.Pending,
                Deduplicated = true,
                CreatedAtUnixMs = createdMs
            });

        using var response = await _client.PostAsJsonAsync("/api/v1/orders", new
        {
            customerId = "cust-int-1",
            sku = "PROMO-FLASH-01",
            quantity = 1,
            unitPrice = 19.50m,
            idempotencyKey = "idem-body-dup"
        });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Accepted));
        Assert.That(response.Headers.Contains(CorrelationIdMiddleware.HeaderName), Is.True);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.That(doc.RootElement.GetProperty("orderCode").GetString(), Is.EqualTo("ord-int-001"));
        Assert.That(doc.RootElement.GetProperty("deduplicated").GetBoolean(), Is.True);
        _factory.GrpcAdapterMock.VerifyAll();
    }

    [Test]
    public async Task PostOrders_InvalidPayload_Returns400ProblemDetails()
    {
        using var response = await _client.PostAsJsonAsync("/api/v1/orders", new
        {
            customerId = "",
            sku = "PROMO-1",
            quantity = 0,
            unitPrice = -5m,
            callbackUrl = "ftp://bad-scheme",
            simulateWorkMs = 9999
        });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/problem+json"));

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var errors = doc.RootElement.GetProperty("errors");
        Assert.That(errors.TryGetProperty("idempotencyKey", out _), Is.True);
        Assert.That(errors.TryGetProperty("customerId", out _), Is.True);
        Assert.That(errors.TryGetProperty("quantity", out _), Is.True);
        Assert.That(errors.TryGetProperty("unitPrice", out _), Is.True);
        Assert.That(errors.TryGetProperty("callbackUrl", out _), Is.True);
        Assert.That(errors.TryGetProperty("simulateWorkMs", out _), Is.True);
    }

    [Test]
    public async Task GetOrderByCode_Found_Returns200WithAllFields()
    {
        var createdMs = new DateTimeOffset(2026, 11, 23, 6, 30, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        var updatedMs = new DateTimeOffset(2026, 11, 23, 6, 30, 2, TimeSpan.Zero).ToUnixTimeMilliseconds();

        _factory.GrpcAdapterMock
            .Setup(x => x.GetOrderAsync(
                It.Is<GetOrderRequest>(r => r.OrderCode == "ord-200"),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GetOrderResponse
            {
                Order = new OrderItem
                {
                    OrderCode = "ord-200",
                    CustomerId = "cust-200",
                    Sku = "SKU-200",
                    Quantity = 3,
                    UnitPrice = "10.50",
                    TotalAmount = "31.50",
                    Status = OrderStatus.Confirmed,
                    CallbackUrl = "http://mock-webhook:8090/callback",
                    CreatedAtUnixMs = createdMs,
                    UpdatedAtUnixMs = updatedMs
                }
            });

        using var response = await _client.GetAsync("/api/v1/orders/ord-200");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.That(doc.RootElement.GetProperty("orderCode").GetString(), Is.EqualTo("ord-200"));
        Assert.That(doc.RootElement.GetProperty("customerId").GetString(), Is.EqualTo("cust-200"));
        Assert.That(doc.RootElement.GetProperty("sku").GetString(), Is.EqualTo("SKU-200"));
        Assert.That(doc.RootElement.GetProperty("quantity").GetUInt32(), Is.EqualTo(3u));
        Assert.That(doc.RootElement.GetProperty("unitPrice").GetDecimal(), Is.EqualTo(10.50m));
        Assert.That(doc.RootElement.GetProperty("totalAmount").GetDecimal(), Is.EqualTo(31.50m));
        Assert.That(doc.RootElement.GetProperty("status").GetString(), Is.EqualTo("CONFIRMED"));
        Assert.That(doc.RootElement.GetProperty("callbackUrl").GetString(), Is.EqualTo("http://mock-webhook:8090/callback"));
        _factory.GrpcAdapterMock.VerifyAll();
    }

    [TestCase(StatusCode.InvalidArgument, HttpStatusCode.BadRequest)]
    [TestCase(StatusCode.NotFound, HttpStatusCode.NotFound)]
    [TestCase(StatusCode.Aborted, HttpStatusCode.Conflict)]
    [TestCase(StatusCode.ResourceExhausted, HttpStatusCode.TooManyRequests)]
    [TestCase(StatusCode.DeadlineExceeded, HttpStatusCode.GatewayTimeout)]
    [TestCase(StatusCode.Unavailable, HttpStatusCode.ServiceUnavailable)]
    public async Task GetOrderByCode_GrpcErrors_MapToRfc7807ProblemDetails(
        StatusCode grpcStatus,
        HttpStatusCode expectedHttpStatus)
    {
        _factory.GrpcAdapterMock
            .Setup(x => x.GetOrderAsync(It.IsAny<GetOrderRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new RpcException(new Status(grpcStatus, $"gRPC failure: {grpcStatus}")));

        using var response = await _client.GetAsync("/api/v1/orders/ord-err");

        Assert.That(response.StatusCode, Is.EqualTo(expectedHttpStatus));
        Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/problem+json"));

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.That(doc.RootElement.GetProperty("status").GetInt32(), Is.EqualTo((int)expectedHttpStatus));
        Assert.That(doc.RootElement.GetProperty("detail").GetString(), Does.Contain(grpcStatus.ToString()));
    }

    [Test]
    public async Task ListOrders_ValidBidirectionalPaginationQuery_Returns200WithCursors()
    {
        var grpcResponse = new ListOrdersResponse
        {
            NextCursor = "cur-next-2",
            PrevCursor = "cur-prev-1",
            HasNext = true,
            HasPrev = true
        };
        grpcResponse.Items.Add(new OrderItem
        {
            OrderCode = "ord-page-1",
            CustomerId = "cust-p",
            Sku = "SKU-P",
            Quantity = 2,
            UnitPrice = "19.50",
            TotalAmount = "39.00",
            Status = OrderStatus.Confirmed,
            CreatedAtUnixMs = 1_760_000_000_000
        });

        _factory.GrpcAdapterMock
            .Setup(x => x.ListOrdersAsync(
                It.Is<ListOrdersRequest>(r =>
                    r.CustomerId == "cust-p" &&
                    r.PageSize == 2u &&
                    r.NextCursor == "cur-next-1" &&
                    r.PrevCursor == string.Empty),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(grpcResponse);

        using var response = await _client.GetAsync("/api/v1/orders?customerId=cust-p&pageSize=2&nextCursor=cur-next-1");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.That(doc.RootElement.GetProperty("items").GetArrayLength(), Is.EqualTo(1));
        Assert.That(doc.RootElement.GetProperty("nextCursor").GetString(), Is.EqualTo("cur-next-2"));
        Assert.That(doc.RootElement.GetProperty("prevCursor").GetString(), Is.EqualTo("cur-prev-1"));
        Assert.That(doc.RootElement.GetProperty("hasNext").GetBoolean(), Is.True);
        Assert.That(doc.RootElement.GetProperty("hasPrev").GetBoolean(), Is.True);
        _factory.GrpcAdapterMock.VerifyAll();
    }

    [Test]
    public async Task ListOrders_BothNextAndPrevCursorProvided_Returns400ProblemDetails()
    {
        using var response = await _client.GetAsync("/api/v1/orders?pageSize=20&nextCursor=a&prevCursor=b");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/problem+json"));

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.That(doc.RootElement.GetProperty("errors").TryGetProperty("cursor", out _), Is.True);
    }

    [TestCase(0)]
    [TestCase(101)]
    public async Task ListOrders_InvalidPageSize_Returns400(int pageSize)
    {
        using var response = await _client.GetAsync($"/api/v1/orders?pageSize={pageSize}");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task UnifiedOrderItemParity_ListGetAndPut_ProduceIdenticalJsonSchemaWithAndWithoutInvoice()
    {
        var orderCodeWithInvoice = "550e8400-e29b-41d4-a716-446655440001";
        var orderCodeWithoutInvoice = "550e8400-e29b-41d4-a716-446655440002";
        var createdMs = new DateTimeOffset(2026, 12, 12, 8, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        var updatedMs = new DateTimeOffset(2026, 12, 12, 8, 5, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();

        var protoWithInvoice = new OrderItem
        {
            OrderCode = orderCodeWithInvoice,
            CustomerId = "cust-parity",
            Sku = "SKU-PARITY-1",
            Quantity = 2,
            UnitPrice = "25.00",
            TotalAmount = "50.00",
            Status = OrderStatus.Confirmed,
            CallbackUrl = "https://example.com/cb",
            CreatedAtUnixMs = createdMs,
            UpdatedAtUnixMs = updatedMs,
            Invoice = new InvoiceInfo
            {
                BlobName = $"orders/2026/12/{orderCodeWithInvoice}/invoice-v1.pdf",
                Version = 1,
                GeneratedAtUnixMs = updatedMs,
                ContentType = "application/pdf",
                DownloadPath = $"/api/v1/orders/{orderCodeWithInvoice}/invoice"
            }
        };

        var protoWithoutInvoice = new OrderItem
        {
            OrderCode = orderCodeWithoutInvoice,
            CustomerId = "cust-parity",
            Sku = "SKU-PARITY-2",
            Quantity = 1,
            UnitPrice = "10.00",
            TotalAmount = "10.00",
            Status = OrderStatus.Pending,
            CreatedAtUnixMs = createdMs,
            UpdatedAtUnixMs = updatedMs
        };

        var listResponse = new ListOrdersResponse { HasNext = false, HasPrev = false };
        listResponse.Items.Add(protoWithInvoice);
        listResponse.Items.Add(protoWithoutInvoice);

        _factory.GrpcAdapterMock
            .Setup(x => x.ListOrdersAsync(It.IsAny<ListOrdersRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(listResponse);
        _factory.GrpcAdapterMock
            .Setup(x => x.GetOrderAsync(
                It.Is<GetOrderRequest>(r => r.OrderCode == orderCodeWithInvoice),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GetOrderResponse { Order = protoWithInvoice });
        _factory.GrpcAdapterMock
            .Setup(x => x.UpdateOrderAsync(
                It.Is<UpdateOrderRequest>(r => r.OrderCode == orderCodeWithoutInvoice),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UpdateOrderResponse { Order = protoWithoutInvoice });

        using var listHttpResp = await _client.GetAsync("/api/v1/orders");
        using var getHttpResp = await _client.GetAsync($"/api/v1/orders/{orderCodeWithInvoice}");
        using var putHttpResp = await _client.PutAsJsonAsync($"/api/v1/orders/{orderCodeWithoutInvoice}", new
        {
            sku = "SKU-PARITY-2",
            quantity = 1,
            unitPrice = 10.00m,
            status = "PENDING"
        });

        Assert.That(listHttpResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(getHttpResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(putHttpResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        using var listDoc = JsonDocument.Parse(await listHttpResp.Content.ReadAsStringAsync());
        using var getDoc = JsonDocument.Parse(await getHttpResp.Content.ReadAsStringAsync());
        using var putDoc = JsonDocument.Parse(await putHttpResp.Content.ReadAsStringAsync());

        var listItemWithInvoice = listDoc.RootElement.GetProperty("items")[0];
        var listItemWithoutInvoice = listDoc.RootElement.GetProperty("items")[1];
        var getItem = getDoc.RootElement;
        var putItem = putDoc.RootElement;

        // Exact property-name parity across GET /orders items, GET /orders/{id}, and PUT /orders/{id}.
        Assert.That(GetPropertyNames(listItemWithInvoice), Is.EquivalentTo(GetPropertyNames(getItem)));
        Assert.That(GetPropertyNames(listItemWithoutInvoice), Is.EquivalentTo(GetPropertyNames(putItem)));

        // Populated invoice matches identically across list and detail.
        Assert.That(listItemWithInvoice.GetRawText(), Is.EqualTo(getItem.GetRawText()));
        Assert.That(getItem.GetProperty("invoice").GetProperty("version").GetUInt32(), Is.EqualTo(1u));
        Assert.That(getItem.GetProperty("invoice").GetProperty("downloadPath").GetString(),
            Is.EqualTo($"/api/v1/orders/{orderCodeWithInvoice}/invoice"));

        // Absent invoice is explicitly serialized as JSON null in both list and put/detail.
        Assert.That(listItemWithoutInvoice.TryGetProperty("invoice", out var listNullInvoice), Is.True);
        Assert.That(listNullInvoice.ValueKind, Is.EqualTo(JsonValueKind.Null));
        Assert.That(putItem.TryGetProperty("invoice", out var putNullInvoice), Is.True);
        Assert.That(putNullInvoice.ValueKind, Is.EqualTo(JsonValueKind.Null));

        _factory.GrpcAdapterMock.VerifyAll();
    }

    [Test]
    public async Task PutOrder_ValidRequest_Returns200WithUpdatedOrder()
    {
        var orderCode = "550e8400-e29b-41d4-a716-446655440010";
        var createdMs = new DateTimeOffset(2026, 12, 12, 9, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        var updatedMs = new DateTimeOffset(2026, 12, 12, 9, 10, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();

        _factory.GrpcAdapterMock
            .Setup(x => x.UpdateOrderAsync(
                It.Is<UpdateOrderRequest>(r =>
                    r.OrderCode == orderCode &&
                    r.Sku == "SKU-UPD" &&
                    r.Quantity == 5u &&
                    r.UnitPrice == "20.5" &&
                    r.CallbackUrl == "https://callbacks.example.com/updated" &&
                    r.Status == OrderStatus.Confirmed),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UpdateOrderResponse
            {
                Order = new OrderItem
                {
                    OrderCode = orderCode,
                    CustomerId = "cust-upd",
                    Sku = "SKU-UPD",
                    Quantity = 5,
                    UnitPrice = "20.50",
                    TotalAmount = "102.50",
                    Status = OrderStatus.Confirmed,
                    CallbackUrl = "https://callbacks.example.com/updated",
                    CreatedAtUnixMs = createdMs,
                    UpdatedAtUnixMs = updatedMs
                }
            });

        using var response = await _client.PutAsJsonAsync($"/api/v1/orders/{orderCode.ToUpperInvariant()}", new
        {
            sku = "SKU-UPD",
            quantity = 5,
            unitPrice = 20.5m,
            callbackUrl = "https://callbacks.example.com/updated",
            status = "CONFIRMED"
        });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.That(doc.RootElement.GetProperty("orderCode").GetString(), Is.EqualTo(orderCode));
        Assert.That(doc.RootElement.GetProperty("totalAmount").GetDecimal(), Is.EqualTo(102.50m));
        Assert.That(doc.RootElement.GetProperty("status").GetString(), Is.EqualTo("CONFIRMED"));
        Assert.That(doc.RootElement.GetProperty("invoice").ValueKind, Is.EqualTo(JsonValueKind.Null));
        _factory.GrpcAdapterMock.VerifyAll();
    }

    [Test]
    public async Task PutOrder_InvalidUuid_Returns400ProblemDetails()
    {
        using var response = await _client.PutAsJsonAsync("/api/v1/orders/not-a-uuid", new
        {
            sku = "SKU-1",
            quantity = 1,
            unitPrice = 10m,
            status = "PENDING"
        });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/problem+json"));

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.That(doc.RootElement.GetProperty("errors").TryGetProperty("orderCode", out _), Is.True);
    }

    [Test]
    public async Task PutOrder_InvalidPayload_Returns400ValidationProblemDetails()
    {
        var orderCode = "550e8400-e29b-41d4-a716-446655440011";
        using var response = await _client.PutAsJsonAsync($"/api/v1/orders/{orderCode}", new
        {
            sku = "",
            quantity = 0,
            unitPrice = -1m,
            callbackUrl = "ftp://bad",
            status = "UNKNOWN"
        });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/problem+json"));

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var errors = doc.RootElement.GetProperty("errors");
        Assert.That(errors.TryGetProperty("sku", out _), Is.True);
        Assert.That(errors.TryGetProperty("quantity", out _), Is.True);
        Assert.That(errors.TryGetProperty("unitPrice", out _), Is.True);
        Assert.That(errors.TryGetProperty("callbackUrl", out _), Is.True);
        Assert.That(errors.TryGetProperty("status", out _), Is.True);
    }

    [TestCase(StatusCode.InvalidArgument, HttpStatusCode.BadRequest)]
    [TestCase(StatusCode.NotFound, HttpStatusCode.NotFound)]
    [TestCase(StatusCode.Aborted, HttpStatusCode.Conflict)]
    [TestCase(StatusCode.FailedPrecondition, HttpStatusCode.Conflict)]
    public async Task PutOrder_GrpcErrors_MapToExpectedProblemDetails(
        StatusCode grpcStatus,
        HttpStatusCode expectedHttpStatus)
    {
        var orderCode = "550e8400-e29b-41d4-a716-446655440012";
        _factory.GrpcAdapterMock
            .Setup(x => x.UpdateOrderAsync(It.IsAny<UpdateOrderRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new RpcException(new Status(grpcStatus, $"update failure: {grpcStatus}")));

        using var response = await _client.PutAsJsonAsync($"/api/v1/orders/{orderCode}", new
        {
            sku = "SKU-1",
            quantity = 1,
            unitPrice = 10m,
            status = "CONFIRMED"
        });

        Assert.That(response.StatusCode, Is.EqualTo(expectedHttpStatus));
        Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/problem+json"));
    }

    [Test]
    public async Task GetOrderInvoice_DefaultInline_ReturnsPdfWithInlineDispositionAndNoStoreCache()
    {
        var orderCode = "550e8400-e29b-41d4-a716-446655440020";
        var pdfBytes = "%PDF-1.4\n1 0 obj\n<<>>\nendobj\n"u8.ToArray();

        _factory.GrpcAdapterMock
            .Setup(x => x.GetOrderInvoiceAsync(
                It.Is<GetOrderInvoiceRequest>(r => r.OrderCode == orderCode),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GetOrderInvoiceResponse
            {
                Content = ByteString.CopyFrom(pdfBytes),
                ContentType = "application/pdf",
                FileName = $"invoice-{orderCode}-v1.pdf",
                Invoice = new InvoiceInfo
                {
                    BlobName = $"orders/2026/12/{orderCode}/invoice-v1.pdf",
                    Version = 1,
                    GeneratedAtUnixMs = 1_765_000_000_000
                }
            });

        using var response = await _client.GetAsync($"/api/v1/orders/{orderCode}/invoice");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/pdf"));
        Assert.That(response.Headers.CacheControl?.Private, Is.True);
        Assert.That(response.Headers.CacheControl?.NoStore, Is.True);
        Assert.That(response.Content.Headers.ContentDisposition?.DispositionType, Is.EqualTo("inline"));
        Assert.That(response.Content.Headers.ContentDisposition?.FileName?.Trim('"'),
            Is.EqualTo($"invoice-{orderCode}-v1.pdf"));

        var actualBytes = await response.Content.ReadAsByteArrayAsync();
        Assert.That(actualBytes, Is.EqualTo(pdfBytes));
        _factory.GrpcAdapterMock.VerifyAll();
    }

    [Test]
    public async Task GetOrderInvoice_DownloadTrue_ReturnsAttachmentDisposition()
    {
        var orderCode = "550e8400-e29b-41d4-a716-446655440021";
        var pdfBytes = "%PDF-1.4\nattachment\n"u8.ToArray();

        _factory.GrpcAdapterMock
            .Setup(x => x.GetOrderInvoiceAsync(
                It.Is<GetOrderInvoiceRequest>(r => r.OrderCode == orderCode),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GetOrderInvoiceResponse
            {
                Content = ByteString.CopyFrom(pdfBytes),
                ContentType = "",
                FileName = $"invoice-{orderCode}-v2.pdf"
            });

        using var response = await _client.GetAsync($"/api/v1/orders/{orderCode}/invoice?download=true");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/pdf"));
        Assert.That(response.Headers.CacheControl?.Private, Is.True);
        Assert.That(response.Headers.CacheControl?.NoStore, Is.True);
        Assert.That(response.Content.Headers.ContentDisposition?.DispositionType, Is.EqualTo("attachment"));
        Assert.That(response.Content.Headers.ContentDisposition?.FileName?.Trim('"'),
            Is.EqualTo($"invoice-{orderCode}-v2.pdf"));
        _factory.GrpcAdapterMock.VerifyAll();
    }

    [Test]
    public async Task GetOrderInvoice_InvalidUuid_Returns400ProblemDetails()
    {
        using var response = await _client.GetAsync("/api/v1/orders/not-a-uuid/invoice");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/problem+json"));

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.That(doc.RootElement.GetProperty("errors").TryGetProperty("orderCode", out _), Is.True);
    }

    [TestCase(StatusCode.NotFound)]
    [TestCase(StatusCode.FailedPrecondition)]
    public async Task GetOrderInvoice_MissingOrDisabled_Returns404ProblemDetails(StatusCode grpcStatus)
    {
        var orderCode = "550e8400-e29b-41d4-a716-446655440022";
        _factory.GrpcAdapterMock
            .Setup(x => x.GetOrderInvoiceAsync(It.IsAny<GetOrderInvoiceRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new RpcException(new Status(grpcStatus, "Invoice unavailable")));

        using var response = await _client.GetAsync($"/api/v1/orders/{orderCode}/invoice");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/problem+json"));
    }

    private static string[] GetPropertyNames(JsonElement element)
    {
        var names = new List<string>();
        foreach (var prop in element.EnumerateObject())
        {
            names.Add(prop.Name);
        }
        return names.ToArray();
    }
}
