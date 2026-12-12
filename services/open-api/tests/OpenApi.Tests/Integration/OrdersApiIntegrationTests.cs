using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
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
        grpcResponse.Items.Add(new OrderSummary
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
}
