using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MiniK8s.Contracts.Order.V1;
using MiniK8s.OpenApi.Contracts.Requests;
using MiniK8s.OpenApi.Contracts.Responses;
using MiniK8s.OpenApi.Controllers;
using MiniK8s.OpenApi.Extensions;
using MiniK8s.OpenApi.Services;
using Moq;
using NUnit.Framework;

namespace MiniK8s.OpenApi.Tests.Unit;

[TestFixture]
[Category("Unit")]
public sealed class ControllersAndRegistrationTests
{
    [Test]
    public async Task OrdersController_CreateOrder_Returns202AcceptedWithLocation()
    {
        var serviceMock = new Mock<IOrderGatewayService>(MockBehavior.Strict);
        var request = new CreateOrderHttpRequest("cust-1", "SKU-1", 1, 10m);
        var expected = new CreateOrderHttpResponse("ord-101", "PENDING", false, DateTime.UtcNow);

        serviceMock
            .Setup(s => s.CreateOrderAsync(request, "idem-101", CancellationToken.None))
            .ReturnsAsync(expected);

        var controller = new OrdersController(serviceMock.Object);
        var result = await controller.CreateOrderAsync(request, "idem-101", CancellationToken.None);

        var accepted = result.Result as AcceptedResult;
        Assert.That(accepted, Is.Not.Null);
        Assert.That(accepted!.Location, Is.EqualTo("/api/v1/orders/ord-101"));
        Assert.That(accepted.Value, Is.SameAs(expected));
        serviceMock.VerifyAll();
    }

    [Test]
    public async Task OrdersController_GetAndList_Return200Ok()
    {
        var serviceMock = new Mock<IOrderGatewayService>(MockBehavior.Strict);
        var orderItem = new OrderItemHttpResponse(
            "ord-1", "cust-1", "SKU-1", 1, 10m, 10m, "CONFIRMED", null, DateTime.UtcNow, DateTime.UtcNow);
        var listResp = new ListOrdersHttpResponse([], null, null, false, false);

        serviceMock
            .Setup(s => s.GetOrderAsync("ord-1", CancellationToken.None))
            .ReturnsAsync(orderItem);
        serviceMock
            .Setup(s => s.ListOrdersAsync(
                It.Is<ListOrdersQueryParameters>(q => q.CustomerId == "cust-1" && q.PageSize == 20),
                CancellationToken.None))
            .ReturnsAsync(listResp);

        var controller = new OrdersController(serviceMock.Object);

        var getResult = await controller.GetOrderAsync("ord-1", CancellationToken.None);
        Assert.That((getResult.Result as OkObjectResult)?.Value, Is.SameAs(orderItem));

        var listResult = await controller.ListOrdersAsync("cust-1", 20, null, null, CancellationToken.None);
        Assert.That((listResult.Result as OkObjectResult)?.Value, Is.SameAs(listResp));

        serviceMock.VerifyAll();
    }

    [Test]
    public async Task OrdersController_UpdateOrder_Returns200Ok()
    {
        var serviceMock = new Mock<IOrderGatewayService>(MockBehavior.Strict);
        var orderCode = "550e8400-e29b-41d4-a716-446655440000";
        var request = new UpdateOrderHttpRequest("SKU-2", 2, 15m, null, "CONFIRMED");
        var expected = new OrderItemHttpResponse(
            orderCode, "cust-1", "SKU-2", 2, 15m, 30m, "CONFIRMED", null, DateTime.UtcNow, DateTime.UtcNow, null);

        serviceMock
            .Setup(s => s.UpdateOrderAsync(orderCode, request, CancellationToken.None))
            .ReturnsAsync(expected);

        var controller = new OrdersController(serviceMock.Object);
        var result = await controller.UpdateOrderAsync(orderCode, request, CancellationToken.None);

        var ok = result.Result as OkObjectResult;
        Assert.That(ok, Is.Not.Null);
        Assert.That(ok!.Value, Is.SameAs(expected));
        serviceMock.VerifyAll();
    }

    [TestCase(false, "inline; filename=\"invoice-v1.pdf\"")]
    [TestCase(true, "attachment; filename=\"invoice-v1.pdf\"")]
    public async Task OrdersController_GetOrderInvoice_SetsHeadersAndReturnsFile(
        bool download,
        string expectedDisposition)
    {
        var serviceMock = new Mock<IOrderGatewayService>(MockBehavior.Strict);
        var orderCode = "550e8400-e29b-41d4-a716-446655440000";
        var bytes = "%PDF-1.4"u8.ToArray();

        serviceMock
            .Setup(s => s.GetOrderInvoiceAsync(orderCode, CancellationToken.None))
            .ReturnsAsync(new OrderInvoiceDownload(bytes, "application/pdf", "orders/2026/12/invoice-v1.pdf", null));

        var controller = new OrdersController(serviceMock.Object)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };

        var result = await controller.GetOrderInvoiceAsync(orderCode, download, CancellationToken.None);

        var fileResult = result as FileContentResult;
        Assert.That(fileResult, Is.Not.Null);
        Assert.That(fileResult!.ContentType, Is.EqualTo("application/pdf"));
        Assert.That(fileResult.FileContents, Is.EqualTo(bytes));
        Assert.That(controller.Response.Headers.CacheControl.ToString(), Is.EqualTo("private, no-store"));
        Assert.That(controller.Response.Headers.ContentDisposition.ToString(), Is.EqualTo(expectedDisposition));
        serviceMock.VerifyAll();
    }

    [Test]
    public async Task OrdersController_GetOrderInvoice_BlankContentTypeAndUnsafeFileName_UsesSafeFallbacks()
    {
        var serviceMock = new Mock<IOrderGatewayService>(MockBehavior.Strict);
        var orderCode = "550e8400-e29b-41d4-a716-446655440000";
        var bytes = "%PDF-1.4"u8.ToArray();

        serviceMock
            .Setup(s => s.GetOrderInvoiceAsync(orderCode, CancellationToken.None))
            .ReturnsAsync(new OrderInvoiceDownload(bytes, "   ", "\";\r\n", null));

        var controller = new OrdersController(serviceMock.Object)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };

        var result = await controller.GetOrderInvoiceAsync(orderCode, false, CancellationToken.None);

        var fileResult = result as FileContentResult;
        Assert.That(fileResult, Is.Not.Null);
        Assert.That(fileResult!.ContentType, Is.EqualTo("application/pdf"));
        Assert.That(
            controller.Response.Headers.ContentDisposition.ToString(),
            Is.EqualTo($"inline; filename=\"invoice-{orderCode}.pdf\""));
        serviceMock.VerifyAll();
    }

    [Test]
    public void HealthController_Returns200WhenReadyAnd503WhenDraining()
    {
        var readinessMock = new Mock<IReadinessState>();
        readinessMock.SetupGet(r => r.IsReady).Returns(true);

        var controller = new HealthController(readinessMock.Object);

        var liveness = controller.GetLiveness().Result as OkObjectResult;
        Assert.That((liveness?.Value as HealthStatusResponse)?.Status, Is.EqualTo("healthy"));

        var ready = controller.GetReadiness().Result as OkObjectResult;
        Assert.That((ready?.Value as HealthStatusResponse)?.Status, Is.EqualTo("ready"));

        readinessMock.SetupGet(r => r.IsReady).Returns(false);
        var draining = controller.GetReadiness().Result as ObjectResult;
        Assert.That(draining?.StatusCode, Is.EqualTo(StatusCodes.Status503ServiceUnavailable));
        Assert.That((draining?.Value as HealthStatusResponse)?.Status, Is.EqualTo("draining"));
    }

    [Test]
    public void Controllers_NullDependencies_ThrowArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => new OrdersController(null!));
        Assert.Throws<ArgumentNullException>(() => new HealthController(null!));
    }

    [TestCase(2)]
    [TestCase(0)]
    public void AddOrderGrpcClient_ResolvesPooledClientWithConfiguredRetries(int maxRetryAttempts)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["OrderService:Address"] = "http://order-service:5001",
                ["OrderService:TimeoutSeconds"] = "5",
                ["OrderService:MaxRetryAttempts"] = maxRetryAttempts.ToString(),
                ["OrderService:InitialBackoffMs"] = "50",
                ["OrderService:MaxBackoffMs"] = "500"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddOptions<MiniK8s.OpenApi.Configuration.OrderServiceOptions>()
            .Bind(config.GetSection(MiniK8s.OpenApi.Configuration.OrderServiceOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddApplicationServices();
        services.AddOrderGrpcClient();

        using var provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true
        });
        using var scope = provider.CreateScope();

        var grpcClient = scope.ServiceProvider.GetRequiredService<OrderService.OrderServiceClient>();
        var adapter = scope.ServiceProvider.GetRequiredService<MiniK8s.OpenApi.Gateways.IOrderGrpcClientAdapter>();

        Assert.That(grpcClient, Is.Not.Null);
        Assert.That(adapter, Is.Not.Null);
    }

    [Test]
    public async Task CorrelationIdMiddleware_OversizedHeader_GeneratesFreshCorrelationId()
    {
        var nextCalled = false;
        var middleware = new MiniK8s.OpenApi.Middleware.CorrelationIdMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });

        var context = new DefaultHttpContext();
        context.Request.Headers[MiniK8s.OpenApi.Middleware.CorrelationIdMiddleware.HeaderName] = new string('x', 100);

        await middleware.InvokeAsync(context);

        Assert.That(nextCalled, Is.True);
        Assert.That(context.TraceIdentifier, Has.Length.EqualTo(32));
        Assert.That(
            context.Response.Headers[MiniK8s.OpenApi.Middleware.CorrelationIdMiddleware.HeaderName].ToString(),
            Is.EqualTo(context.TraceIdentifier));
    }

    [Test]
    public void Logging_SourceGeneratedMessages_EmitAtExpectedLevels()
    {
        var loggerMock = new Mock<Microsoft.Extensions.Logging.ILogger>();
        loggerMock.Setup(l => l.IsEnabled(It.IsAny<Microsoft.Extensions.Logging.LogLevel>())).Returns(true);

        MiniK8s.OpenApi.Logging.OpenApiLogMessages.LogOrderCreateRequested(loggerMock.Object, "c1", "s1", 2);
        MiniK8s.OpenApi.Logging.OpenApiLogMessages.LogOrderCreated(loggerMock.Object, "o1", "PENDING", false);
        MiniK8s.OpenApi.Logging.OpenApiLogMessages.LogOrderGetRequested(loggerMock.Object, "o1");
        MiniK8s.OpenApi.Logging.OpenApiLogMessages.LogOrderListRequested(loggerMock.Object, "c1", 20);
        MiniK8s.OpenApi.Logging.OpenApiLogMessages.LogOrderUpdateRequested(loggerMock.Object, "o1", "s1", 2, "CONFIRMED");
        MiniK8s.OpenApi.Logging.OpenApiLogMessages.LogOrderUpdated(loggerMock.Object, "o1", "CONFIRMED");
        MiniK8s.OpenApi.Logging.OpenApiLogMessages.LogOrderInvoiceRequested(loggerMock.Object, "o1");
        MiniK8s.OpenApi.Logging.OpenApiLogMessages.LogGrpcCallFailed(loggerMock.Object, Grpc.Core.StatusCode.NotFound, 404, "t1");
        MiniK8s.OpenApi.Logging.OpenApiLogMessages.LogRateLimitRejected(loggerMock.Object, "GET", "/api/v1/orders", 1);
        MiniK8s.OpenApi.Logging.OpenApiLogMessages.LogReadinessDraining(loggerMock.Object);
        MiniK8s.OpenApi.Logging.OpenApiLogMessages.LogUnhandledException(loggerMock.Object, new InvalidOperationException("boom"), "GET", "/x", "t1");

        loggerMock.Verify(l => l.IsEnabled(It.IsAny<Microsoft.Extensions.Logging.LogLevel>()), Times.Exactly(11));
    }
}
