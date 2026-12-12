using Grpc.Core;
using Microsoft.Extensions.Options;
using MiniK8s.Contracts.Order.V1;
using MiniK8s.OpenApi.Configuration;
using MiniK8s.OpenApi.Gateways;
using Moq;
using NUnit.Framework;

namespace MiniK8s.OpenApi.Tests.Unit;

[TestFixture]
[Category("Unit")]
public sealed class OrderGrpcClientAdapterTests
{
    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private Mock<OrderService.OrderServiceClient> _clientMock = null!;
    private DateTimeOffset _fixedNow;
    private OrderGrpcClientAdapter _sut = null!;

    [SetUp]
    public void SetUp()
    {
        _clientMock = new Mock<OrderService.OrderServiceClient>(MockBehavior.Strict);
        _fixedNow = new DateTimeOffset(2026, 11, 23, 12, 0, 0, TimeSpan.Zero);
        var options = Options.Create(new OrderServiceOptions
        {
            Address = "http://order-service:5001",
            TimeoutSeconds = 7
        });
        _sut = new OrderGrpcClientAdapter(_clientMock.Object, options, new FixedTimeProvider(_fixedNow));
    }

    [Test]
    public void Constructor_NullArguments_ThrowArgumentNullException()
    {
        var options = Options.Create(new OrderServiceOptions());
        Assert.Throws<ArgumentNullException>(() => new OrderGrpcClientAdapter(null!, options, TimeProvider.System));
        Assert.Throws<ArgumentNullException>(() => new OrderGrpcClientAdapter(_clientMock.Object, null!, TimeProvider.System));
        Assert.Throws<ArgumentNullException>(() => new OrderGrpcClientAdapter(_clientMock.Object, options, null!));
    }

    [Test]
    public async Task CreateOrderAsync_PassesStrictDeadlineAndCancellationToken()
    {
        using var cts = new CancellationTokenSource();
        var request = new CreateOrderRequest { IdempotencyKey = "k-1" };
        var expectedResponse = new CreateOrderResponse { OrderCode = "ord-1", Status = OrderStatus.Pending };
        var expectedDeadline = _fixedNow.UtcDateTime.AddSeconds(7);

        _clientMock
            .Setup(c => c.CreateOrderAsync(
                request,
                It.Is<CallOptions>(o => o.Deadline == expectedDeadline && o.CancellationToken == cts.Token)))
            .Returns(CreateAsyncUnaryCall(expectedResponse));

        var actual = await _sut.CreateOrderAsync(request, cts.Token);

        Assert.That(actual, Is.SameAs(expectedResponse));
        _clientMock.VerifyAll();
    }

    [Test]
    public async Task GetOrderAsync_PassesStrictDeadlineAndCancellationToken()
    {
        using var cts = new CancellationTokenSource();
        var request = new GetOrderRequest { OrderCode = "ord-2" };
        var expectedResponse = new GetOrderResponse { Order = new OrderItem { OrderCode = "ord-2" } };
        var expectedDeadline = _fixedNow.UtcDateTime.AddSeconds(7);

        _clientMock
            .Setup(c => c.GetOrderAsync(
                request,
                It.Is<CallOptions>(o => o.Deadline == expectedDeadline && o.CancellationToken == cts.Token)))
            .Returns(CreateAsyncUnaryCall(expectedResponse));

        var actual = await _sut.GetOrderAsync(request, cts.Token);

        Assert.That(actual, Is.SameAs(expectedResponse));
        _clientMock.VerifyAll();
    }

    [Test]
    public async Task ListOrdersAsync_PassesStrictDeadlineAndCancellationToken()
    {
        using var cts = new CancellationTokenSource();
        var request = new ListOrdersRequest { PageSize = 20 };
        var expectedResponse = new ListOrdersResponse { HasNext = false };
        var expectedDeadline = _fixedNow.UtcDateTime.AddSeconds(7);

        _clientMock
            .Setup(c => c.ListOrdersAsync(
                request,
                It.Is<CallOptions>(o => o.Deadline == expectedDeadline && o.CancellationToken == cts.Token)))
            .Returns(CreateAsyncUnaryCall(expectedResponse));

        var actual = await _sut.ListOrdersAsync(request, cts.Token);

        Assert.That(actual, Is.SameAs(expectedResponse));
        _clientMock.VerifyAll();
    }

    [Test]
    public async Task UpdateOrderAsync_PassesStrictDeadlineAndCancellationToken()
    {
        using var cts = new CancellationTokenSource();
        var request = new UpdateOrderRequest { OrderCode = "ord-3", Sku = "SKU-3" };
        var expectedResponse = new UpdateOrderResponse { Order = new OrderItem { OrderCode = "ord-3" } };
        var expectedDeadline = _fixedNow.UtcDateTime.AddSeconds(7);

        _clientMock
            .Setup(c => c.UpdateOrderAsync(
                request,
                It.Is<CallOptions>(o => o.Deadline == expectedDeadline && o.CancellationToken == cts.Token)))
            .Returns(CreateAsyncUnaryCall(expectedResponse));

        var actual = await _sut.UpdateOrderAsync(request, cts.Token);

        Assert.That(actual, Is.SameAs(expectedResponse));
        _clientMock.VerifyAll();
    }

    [Test]
    public async Task GetOrderInvoiceAsync_PassesStrictDeadlineAndCancellationToken()
    {
        using var cts = new CancellationTokenSource();
        var request = new GetOrderInvoiceRequest { OrderCode = "ord-4" };
        var expectedResponse = new GetOrderInvoiceResponse { FileName = "invoice-ord-4.pdf" };
        var expectedDeadline = _fixedNow.UtcDateTime.AddSeconds(7);

        _clientMock
            .Setup(c => c.GetOrderInvoiceAsync(
                request,
                It.Is<CallOptions>(o => o.Deadline == expectedDeadline && o.CancellationToken == cts.Token)))
            .Returns(CreateAsyncUnaryCall(expectedResponse));

        var actual = await _sut.GetOrderInvoiceAsync(request, cts.Token);

        Assert.That(actual, Is.SameAs(expectedResponse));
        _clientMock.VerifyAll();
    }

    [Test]
    public void NullRequests_ThrowArgumentNullException()
    {
        Assert.ThrowsAsync<ArgumentNullException>(() => _sut.CreateOrderAsync(null!, CancellationToken.None));
        Assert.ThrowsAsync<ArgumentNullException>(() => _sut.GetOrderAsync(null!, CancellationToken.None));
        Assert.ThrowsAsync<ArgumentNullException>(() => _sut.ListOrdersAsync(null!, CancellationToken.None));
        Assert.ThrowsAsync<ArgumentNullException>(() => _sut.UpdateOrderAsync(null!, CancellationToken.None));
        Assert.ThrowsAsync<ArgumentNullException>(() => _sut.GetOrderInvoiceAsync(null!, CancellationToken.None));
    }

    private static AsyncUnaryCall<TResponse> CreateAsyncUnaryCall<TResponse>(TResponse response) =>
        new(
            Task.FromResult(response),
            Task.FromResult(new Metadata()),
            static () => Status.DefaultSuccess,
            static () => new Metadata(),
            static () => { });
}
