using Grpc.Core;
using Microsoft.Extensions.Logging.Abstractions;
using MiniK8s.Contracts.Order.V1;
using MiniK8s.OpenApi.Contracts.Requests;
using MiniK8s.OpenApi.Exceptions;
using MiniK8s.OpenApi.Gateways;
using MiniK8s.OpenApi.Services;
using Moq;
using NUnit.Framework;

namespace MiniK8s.OpenApi.Tests.Unit;

[TestFixture]
[Category("Unit")]
public sealed class OrderGatewayServiceTests
{
    private Mock<IOrderGrpcClientAdapter> _grpcAdapterMock = null!;
    private OrderGatewayService _sut = null!;

    [SetUp]
    public void SetUp()
    {
        _grpcAdapterMock = new Mock<IOrderGrpcClientAdapter>(MockBehavior.Strict);
        _sut = new OrderGatewayService(_grpcAdapterMock.Object, NullLogger<OrderGatewayService>.Instance);
    }

    [Test]
    public void Constructor_NullDependencies_ThrowArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() =>
            new OrderGatewayService(null!, NullLogger<OrderGatewayService>.Instance));
        Assert.Throws<ArgumentNullException>(() =>
            new OrderGatewayService(_grpcAdapterMock.Object, null!));
    }

    [Test]
    public async Task CreateOrderAsync_ValidRequest_DelegatesToGrpcAndReturnsDto()
    {
        using var cts = new CancellationTokenSource();
        var createdMs = new DateTimeOffset(2026, 11, 23, 8, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();

        _grpcAdapterMock
            .Setup(x => x.CreateOrderAsync(
                It.Is<CreateOrderRequest>(r =>
                    r.IdempotencyKey == "idem-123" &&
                    r.CustomerId == "cust-1" &&
                    r.Sku == "PROMO-1" &&
                    r.Quantity == 2u &&
                    r.UnitPrice == "49.99" &&
                    r.CallbackUrl == "http://mock-webhook:8090/cb" &&
                    r.SimulateWorkMs == 10u),
                cts.Token))
            .ReturnsAsync(new CreateOrderResponse
            {
                OrderCode = "ord-abc",
                Status = OrderStatus.Pending,
                Deduplicated = false,
                CreatedAtUnixMs = createdMs
            });

        var request = new CreateOrderHttpRequest("cust-1", "PROMO-1", 2, 49.99m, "http://mock-webhook:8090/cb", 10);
        var result = await _sut.CreateOrderAsync(request, "idem-123", cts.Token);

        Assert.That(result.OrderCode, Is.EqualTo("ord-abc"));
        Assert.That(result.Status, Is.EqualTo("PENDING"));
        Assert.That(result.Deduplicated, Is.False);
        Assert.That(result.CreatedAtUtc, Is.EqualTo(new DateTime(2026, 11, 23, 8, 0, 0, DateTimeKind.Utc)));
        _grpcAdapterMock.VerifyAll();
    }

    [Test]
    public void CreateOrderAsync_InvalidRequest_ThrowsBeforeCallingGrpc()
    {
        var invalidRequest = new CreateOrderHttpRequest("cust-1", "SKU-1", 0, 10m);

        Assert.ThrowsAsync<RequestValidationException>(() =>
            _sut.CreateOrderAsync(invalidRequest, "idem-1", CancellationToken.None));

        _grpcAdapterMock.Verify(
            x => x.CreateOrderAsync(It.IsAny<CreateOrderRequest>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Test]
    public async Task GetOrderAsync_Found_ReturnsMappedOrderItem()
    {
        var nowMs = new DateTimeOffset(2026, 11, 23, 9, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        _grpcAdapterMock
            .Setup(x => x.GetOrderAsync(
                It.Is<GetOrderRequest>(r => r.OrderCode == "ord-555"),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GetOrderResponse
            {
                Order = new OrderItem
                {
                    OrderCode = "ord-555",
                    CustomerId = "cust-9",
                    Sku = "SKU-9",
                    Quantity = 1,
                    UnitPrice = "25.50",
                    TotalAmount = "25.50",
                    Status = OrderStatus.Confirmed,
                    CallbackUrl = "https://cb.local/hook",
                    CreatedAtUnixMs = nowMs,
                    UpdatedAtUnixMs = nowMs
                }
            });

        var result = await _sut.GetOrderAsync(" ord-555 ", CancellationToken.None);

        Assert.That(result.OrderCode, Is.EqualTo("ord-555"));
        Assert.That(result.Status, Is.EqualTo("CONFIRMED"));
        Assert.That(result.TotalAmount, Is.EqualTo(25.50m));
        _grpcAdapterMock.VerifyAll();
    }

    [Test]
    public void GetOrderAsync_NullOrderPayload_ThrowsRpcNotFound()
    {
        _grpcAdapterMock
            .Setup(x => x.GetOrderAsync(It.IsAny<GetOrderRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GetOrderResponse { Order = null });

        var ex = Assert.ThrowsAsync<RpcException>(() => _sut.GetOrderAsync("ord-missing", CancellationToken.None));

        Assert.That(ex!.StatusCode, Is.EqualTo(StatusCode.NotFound));
        _grpcAdapterMock.VerifyAll();
    }

    [Test]
    public void GetOrderAsync_BlankOrderCode_ThrowsValidationWithoutGrpcCall()
    {
        Assert.ThrowsAsync<RequestValidationException>(() => _sut.GetOrderAsync("  ", CancellationToken.None));

        _grpcAdapterMock.Verify(
            x => x.GetOrderAsync(It.IsAny<GetOrderRequest>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Test]
    public async Task ListOrdersAsync_ValidQuery_DelegatesToGrpcAndMapsResponse()
    {
        var query = new ListOrdersQueryParameters("cust-1", 20, "next-cursor-1", null);
        var protoResp = new ListOrdersResponse
        {
            NextCursor = "next-cursor-2",
            PrevCursor = "prev-cursor-1",
            HasNext = true,
            HasPrev = true
        };
        protoResp.Items.Add(new OrderSummary
        {
            OrderCode = "ord-1",
            CustomerId = "cust-1",
            Sku = "SKU-1",
            Quantity = 2,
            UnitPrice = "15.00",
            TotalAmount = "30.00",
            Status = OrderStatus.Pending,
            CreatedAtUnixMs = 1_700_000_000_000
        });

        _grpcAdapterMock
            .Setup(x => x.ListOrdersAsync(
                It.Is<ListOrdersRequest>(r =>
                    r.CustomerId == "cust-1" &&
                    r.PageSize == 20u &&
                    r.NextCursor == "next-cursor-1" &&
                    r.PrevCursor == string.Empty),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(protoResp);

        var result = await _sut.ListOrdersAsync(query, CancellationToken.None);

        Assert.That(result.Items, Has.Count.EqualTo(1));
        Assert.That(result.NextCursor, Is.EqualTo("next-cursor-2"));
        Assert.That(result.PrevCursor, Is.EqualTo("prev-cursor-1"));
        Assert.That(result.HasNext, Is.True);
        Assert.That(result.HasPrev, Is.True);
        _grpcAdapterMock.VerifyAll();
    }

    [Test]
    public void ListOrdersAsync_BothCursors_ThrowsValidationWithoutGrpcCall()
    {
        var query = new ListOrdersQueryParameters(null, 20, "next", "prev");

        Assert.ThrowsAsync<RequestValidationException>(() => _sut.ListOrdersAsync(query, CancellationToken.None));

        _grpcAdapterMock.Verify(
            x => x.ListOrdersAsync(It.IsAny<ListOrdersRequest>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }
}
