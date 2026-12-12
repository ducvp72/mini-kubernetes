using System.Text.Json;
using Grpc.Core;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using MiniK8s.OpenApi.Exceptions;
using MiniK8s.OpenApi.Middleware;
using NUnit.Framework;

namespace MiniK8s.OpenApi.Tests.Unit;

[TestFixture]
[Category("Unit")]
public sealed class GlobalExceptionHandlerTests
{
    private GlobalExceptionHandler _sut = null!;

    [SetUp]
    public void SetUp()
    {
        _sut = new GlobalExceptionHandler(NullLogger<GlobalExceptionHandler>.Instance);
    }

    [Test]
    public void Constructor_NullLogger_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => new GlobalExceptionHandler(null!));
    }

    [Test]
    public async Task TryHandleAsync_ValidationException_Writes400ValidationProblemDetails()
    {
        var context = CreateHttpContext("/api/v1/orders");
        var exception = new RequestValidationException(
            "Validation error",
            new Dictionary<string, string[]> { ["quantity"] = ["quantity must be greater than 0."] });

        var handled = await _sut.TryHandleAsync(context, exception, CancellationToken.None);

        Assert.That(handled, Is.True);
        Assert.That(context.Response.StatusCode, Is.EqualTo(StatusCodes.Status400BadRequest));
        Assert.That(context.Response.ContentType, Does.StartWith("application/problem+json"));

        using var doc = await ReadBodyJsonAsync(context);
        Assert.That(doc.RootElement.GetProperty("status").GetInt32(), Is.EqualTo(400));
        Assert.That(doc.RootElement.GetProperty("errors").GetProperty("quantity")[0].GetString(),
            Is.EqualTo("quantity must be greater than 0."));
        Assert.That(doc.RootElement.GetProperty("traceId").GetString(), Is.EqualTo("trace-test-1"));
    }

    [TestCase(StatusCode.InvalidArgument, StatusCodes.Status400BadRequest)]
    [TestCase(StatusCode.NotFound, StatusCodes.Status404NotFound)]
    [TestCase(StatusCode.Aborted, StatusCodes.Status409Conflict)]
    [TestCase(StatusCode.AlreadyExists, StatusCodes.Status409Conflict)]
    [TestCase(StatusCode.FailedPrecondition, StatusCodes.Status409Conflict)]
    [TestCase(StatusCode.ResourceExhausted, StatusCodes.Status429TooManyRequests)]
    [TestCase(StatusCode.DeadlineExceeded, StatusCodes.Status504GatewayTimeout)]
    [TestCase(StatusCode.Unavailable, StatusCodes.Status503ServiceUnavailable)]
    [TestCase(StatusCode.Cancelled, StatusCodes.Status503ServiceUnavailable)]
    [TestCase(StatusCode.Internal, StatusCodes.Status502BadGateway)]
    public async Task TryHandleAsync_RpcException_MapsExpectedHttpStatusCode(
        StatusCode grpcStatus,
        int expectedHttpStatus)
    {
        var context = CreateHttpContext("/api/v1/orders/ord-1");
        var rpcEx = new RpcException(new Status(grpcStatus, "downstream detail"));

        var handled = await _sut.TryHandleAsync(context, rpcEx, CancellationToken.None);

        Assert.That(handled, Is.True);
        Assert.That(context.Response.StatusCode, Is.EqualTo(expectedHttpStatus));

        if (expectedHttpStatus == StatusCodes.Status429TooManyRequests)
        {
            Assert.That(context.Response.Headers.RetryAfter.ToString(), Is.EqualTo("1"));
        }

        using var doc = await ReadBodyJsonAsync(context);
        Assert.That(doc.RootElement.GetProperty("status").GetInt32(), Is.EqualTo(expectedHttpStatus));
    }

    [Test]
    public async Task TryHandleAsync_FailedPreconditionOnInvoicePath_MapsTo404NotFound()
    {
        var context = CreateHttpContext("/api/v1/orders/550e8400-e29b-41d4-a716-446655440000/invoice");
        var rpcEx = new RpcException(new Status(StatusCode.FailedPrecondition, "Invoice storage is disabled."));

        var handled = await _sut.TryHandleAsync(context, rpcEx, CancellationToken.None);

        Assert.That(handled, Is.True);
        Assert.That(context.Response.StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
        using var doc = await ReadBodyJsonAsync(context);
        Assert.That(doc.RootElement.GetProperty("status").GetInt32(), Is.EqualTo(404));
        Assert.That(doc.RootElement.GetProperty("detail").GetString(), Is.EqualTo("Invoice storage is disabled."));
    }

    [Test]
    public async Task TryHandleAsync_RpcExceptionWithEmptyDetail_UsesStatusCodeName()
    {
        var context = CreateHttpContext("/api/v1/orders/ord-empty");
        var rpcEx = new RpcException(new Status(StatusCode.NotFound, string.Empty));

        await _sut.TryHandleAsync(context, rpcEx, CancellationToken.None);

        using var doc = await ReadBodyJsonAsync(context);
        Assert.That(doc.RootElement.GetProperty("detail").GetString(), Is.EqualTo("NotFound"));
    }

    [Test]
    public async Task TryHandleAsync_RpcCancelledWhenClientAborted_MapsTo499()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var context = CreateHttpContext("/api/v1/orders", cts.Token);
        var rpcEx = new RpcException(new Status(StatusCode.Cancelled, "cancelled"));

        await _sut.TryHandleAsync(context, rpcEx, CancellationToken.None);

        Assert.That(context.Response.StatusCode, Is.EqualTo(499));
    }

    [Test]
    public async Task TryHandleAsync_OperationCanceledWhenClientAborted_MapsTo499()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var context = CreateHttpContext("/api/v1/orders", cts.Token);

        await _sut.TryHandleAsync(context, new OperationCanceledException(), CancellationToken.None);

        Assert.That(context.Response.StatusCode, Is.EqualTo(499));
    }

    [Test]
    public async Task TryHandleAsync_TimeoutException_MapsTo504()
    {
        var context = CreateHttpContext("/api/v1/orders");

        await _sut.TryHandleAsync(context, new TimeoutException("timed out"), CancellationToken.None);

        Assert.That(context.Response.StatusCode, Is.EqualTo(StatusCodes.Status504GatewayTimeout));
    }

    [Test]
    public async Task TryHandleAsync_UnhandledException_MapsTo500WithoutLeakingInternalMessage()
    {
        var context = CreateHttpContext("/api/v1/orders");

        await _sut.TryHandleAsync(context, new InvalidOperationException("secret internal detail"), CancellationToken.None);

        Assert.That(context.Response.StatusCode, Is.EqualTo(StatusCodes.Status500InternalServerError));
        using var doc = await ReadBodyJsonAsync(context);
        Assert.That(doc.RootElement.GetProperty("detail").GetString(), Does.Not.Contain("secret internal detail"));
    }

    private static DefaultHttpContext CreateHttpContext(string path, CancellationToken requestAborted = default)
    {
        var context = new DefaultHttpContext
        {
            TraceIdentifier = "trace-test-1",
            RequestAborted = requestAborted
        };
        context.Request.Method = HttpMethods.Get;
        context.Request.Path = path;
        context.Response.Body = new MemoryStream();
        return context;
    }

    private static async Task<JsonDocument> ReadBodyJsonAsync(HttpContext context)
    {
        context.Response.Body.Position = 0;
        return await JsonDocument.ParseAsync(context.Response.Body);
    }
}
