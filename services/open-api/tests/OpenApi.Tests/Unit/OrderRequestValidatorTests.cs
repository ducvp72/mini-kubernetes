using MiniK8s.OpenApi.Contracts.Requests;
using MiniK8s.OpenApi.Exceptions;
using MiniK8s.OpenApi.Services;
using NUnit.Framework;

namespace MiniK8s.OpenApi.Tests.Unit;

[TestFixture]
[Category("Unit")]
public sealed class OrderRequestValidatorTests
{
    [Test]
    public void ValidateCreateOrder_NullRequest_ThrowsRequestValidationException()
    {
        var ex = Assert.Throws<RequestValidationException>(() =>
            OrderRequestValidator.ValidateCreateOrder(null, "idem-1"));

        Assert.That(ex, Is.Not.Null);
        Assert.That(ex!.Errors.ContainsKey("body"), Is.True);
    }

    [Test]
    public void ValidateCreateOrder_HeaderKeyTakesPrecedenceOverBodyKey()
    {
        var request = new CreateOrderHttpRequest(
            CustomerId: " cust-1 ",
            Sku: " SKU-01 ",
            Quantity: 3,
            UnitPrice: 19.99m,
            CallbackUrl: "https://example.com/callback",
            SimulateWorkMs: 250,
            IdempotencyKey: "body-key");

        var result = OrderRequestValidator.ValidateCreateOrder(request, " header-key ");

        Assert.That(result.IdempotencyKey, Is.EqualTo("header-key"));
        Assert.That(result.CustomerId, Is.EqualTo("cust-1"));
        Assert.That(result.Sku, Is.EqualTo("SKU-01"));
        Assert.That(result.Quantity, Is.EqualTo(3u));
        Assert.That(result.UnitPrice, Is.EqualTo(19.99m));
        Assert.That(result.CallbackUrl, Is.EqualTo("https://example.com/callback"));
        Assert.That(result.SimulateWorkMs, Is.EqualTo(250u));
    }

    [Test]
    public void ValidateCreateOrder_BodyIdempotencyKeyFallbackAndOptionalCallback_Succeeds()
    {
        var request = new CreateOrderHttpRequest(
            CustomerId: "cust-2",
            Sku: "SKU-02",
            Quantity: 1,
            UnitPrice: 0m,
            CallbackUrl: null,
            SimulateWorkMs: 5000,
            IdempotencyKey: "body-idem-2");

        var result = OrderRequestValidator.ValidateCreateOrder(request, "   ");

        Assert.That(result.IdempotencyKey, Is.EqualTo("body-idem-2"));
        Assert.That(result.CallbackUrl, Is.EqualTo(string.Empty));
        Assert.That(result.UnitPrice, Is.EqualTo(0m));
        Assert.That(result.SimulateWorkMs, Is.EqualTo(5000u));
    }

    [Test]
    public void ValidateCreateOrder_MissingRequiredFieldsAndOutOfRangeValues_CollectsAllErrors()
    {
        var request = new CreateOrderHttpRequest(
            CustomerId: " ",
            Sku: null,
            Quantity: 0,
            UnitPrice: -0.01m,
            CallbackUrl: "ftp://invalid.example.com/hook",
            SimulateWorkMs: 5001,
            IdempotencyKey: null);

        var ex = Assert.Throws<RequestValidationException>(() =>
            OrderRequestValidator.ValidateCreateOrder(request, null));

        Assert.That(ex, Is.Not.Null);
        Assert.That(ex!.Errors.Keys, Is.EquivalentTo(new[]
        {
            "idempotencyKey",
            "customerId",
            "sku",
            "quantity",
            "unitPrice",
            "simulateWorkMs",
            "callbackUrl"
        }));
    }

    [Test]
    public void ValidateCreateOrder_OversizedFieldsAndNegativeSimulateWork_ThrowsValidationErrors()
    {
        var request = new CreateOrderHttpRequest(
            CustomerId: new string('c', 65),
            Sku: new string('s', 65),
            Quantity: -2,
            UnitPrice: 10m,
            CallbackUrl: "http://example.com/" + new string('a', 500),
            SimulateWorkMs: -1,
            IdempotencyKey: null);

        var ex = Assert.Throws<RequestValidationException>(() =>
            OrderRequestValidator.ValidateCreateOrder(request, new string('k', 129)));

        Assert.That(ex, Is.Not.Null);
        Assert.That(ex!.Errors.ContainsKey("idempotencyKey"), Is.True);
        Assert.That(ex.Errors.ContainsKey("customerId"), Is.True);
        Assert.That(ex.Errors.ContainsKey("sku"), Is.True);
        Assert.That(ex.Errors.ContainsKey("quantity"), Is.True);
        Assert.That(ex.Errors.ContainsKey("callbackUrl"), Is.True);
        Assert.That(ex.Errors.ContainsKey("simulateWorkMs"), Is.True);
    }

    [TestCase("http://mock-webhook:8090/callback")]
    [TestCase("https://callbacks.internal/orders")]
    public void ValidateCreateOrder_ValidHttpAndHttpsCallbackUrls_Succeed(string callbackUrl)
    {
        var request = new CreateOrderHttpRequest("cust-1", "SKU-1", 1, 5m, callbackUrl);

        var result = OrderRequestValidator.ValidateCreateOrder(request, "idem-url");

        Assert.That(result.CallbackUrl, Is.EqualTo(callbackUrl));
    }

    [TestCase("/relative/path")]
    [TestCase("not-a-url")]
    [TestCase("javascript:alert(1)")]
    public void ValidateCreateOrder_InvalidCallbackUrls_Throw(string callbackUrl)
    {
        var request = new CreateOrderHttpRequest("cust-1", "SKU-1", 1, 5m, callbackUrl);

        var ex = Assert.Throws<RequestValidationException>(() =>
            OrderRequestValidator.ValidateCreateOrder(request, "idem-url"));

        Assert.That(ex!.Errors.ContainsKey("callbackUrl"), Is.True);
    }

    [Test]
    public void ValidateOrderCode_Valid_ReturnsTrimmed()
    {
        var result = OrderRequestValidator.ValidateOrderCode("  ord-123  ");

        Assert.That(result, Is.EqualTo("ord-123"));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public void ValidateOrderCode_Empty_Throws(string? orderCode)
    {
        var ex = Assert.Throws<RequestValidationException>(() =>
            OrderRequestValidator.ValidateOrderCode(orderCode));

        Assert.That(ex!.Errors.ContainsKey("orderCode"), Is.True);
    }

    [Test]
    public void ValidateOrderCode_TooLong_Throws()
    {
        var ex = Assert.Throws<RequestValidationException>(() =>
            OrderRequestValidator.ValidateOrderCode(new string('o', 65)));

        Assert.That(ex!.Errors.ContainsKey("orderCode"), Is.True);
    }

    [Test]
    public void ValidateListOrders_NullQuery_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => OrderRequestValidator.ValidateListOrders(null));
    }

    [Test]
    public void ValidateListOrders_ValidQueryWithNextCursor_Succeeds()
    {
        var query = new ListOrdersQueryParameters(" cust-1 ", 50, " next-tok ", null);

        var result = OrderRequestValidator.ValidateListOrders(query);

        Assert.That(result.CustomerId, Is.EqualTo("cust-1"));
        Assert.That(result.PageSize, Is.EqualTo(50u));
        Assert.That(result.NextCursor, Is.EqualTo("next-tok"));
        Assert.That(result.PrevCursor, Is.EqualTo(string.Empty));
    }

    [Test]
    public void ValidateListOrders_BothCursorsProvided_ThrowsValidationError()
    {
        var query = new ListOrdersQueryParameters(null, 20, "next-1", "prev-1");

        var ex = Assert.Throws<RequestValidationException>(() =>
            OrderRequestValidator.ValidateListOrders(query));

        Assert.That(ex!.Errors.ContainsKey("cursor"), Is.True);
    }

    [TestCase(0)]
    [TestCase(-5)]
    [TestCase(101)]
    public void ValidateListOrders_InvalidPageSize_ThrowsValidationError(int pageSize)
    {
        var query = new ListOrdersQueryParameters(null, pageSize, null, null);

        var ex = Assert.Throws<RequestValidationException>(() =>
            OrderRequestValidator.ValidateListOrders(query));

        Assert.That(ex!.Errors.ContainsKey("pageSize"), Is.True);
    }

    [Test]
    public void ValidateListOrders_OversizedCustomerAndCursors_CollectsErrors()
    {
        var query = new ListOrdersQueryParameters(
            CustomerId: new string('c', 65),
            PageSize: 20,
            NextCursor: new string('n', 513),
            PrevCursor: new string('p', 513));

        var ex = Assert.Throws<RequestValidationException>(() =>
            OrderRequestValidator.ValidateListOrders(query));

        Assert.That(ex!.Errors.ContainsKey("customerId"), Is.True);
        Assert.That(ex.Errors.ContainsKey("cursor"), Is.True);
        Assert.That(ex.Errors.ContainsKey("nextCursor"), Is.True);
        Assert.That(ex.Errors.ContainsKey("prevCursor"), Is.True);
    }
}
