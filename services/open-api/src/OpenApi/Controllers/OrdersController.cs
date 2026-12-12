using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using MiniK8s.OpenApi.Contracts.Requests;
using MiniK8s.OpenApi.Contracts.Responses;
using MiniK8s.OpenApi.Extensions;
using MiniK8s.OpenApi.Services;

namespace MiniK8s.OpenApi.Controllers;

[ApiController]
[Route("api/v1/orders")]
[EnableRateLimiting(RateLimitingExtensions.ApiPolicyName)]
public sealed class OrdersController : ControllerBase
{
    private const string DefaultInvoiceContentType = "application/pdf";
    private readonly IOrderGatewayService _orderGatewayService;

    public OrdersController(IOrderGatewayService orderGatewayService)
    {
        ArgumentNullException.ThrowIfNull(orderGatewayService);
        _orderGatewayService = orderGatewayService;
    }

    [HttpPost]
    [ProducesResponseType(typeof(CreateOrderHttpResponse), StatusCodes.Status202Accepted)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<CreateOrderHttpResponse>> CreateOrderAsync(
        [FromBody] CreateOrderHttpRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        var response = await _orderGatewayService.CreateOrderAsync(request, idempotencyKey, cancellationToken);
        return Accepted($"/api/v1/orders/{response.OrderCode}", response);
    }

    [HttpGet("{orderCode}")]
    [ProducesResponseType(typeof(OrderItemHttpResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<OrderItemHttpResponse>> GetOrderAsync(
        [FromRoute] string orderCode,
        CancellationToken cancellationToken)
    {
        var response = await _orderGatewayService.GetOrderAsync(orderCode, cancellationToken);
        return Ok(response);
    }

    [HttpGet]
    [ProducesResponseType(typeof(ListOrdersHttpResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<ListOrdersHttpResponse>> ListOrdersAsync(
        [FromQuery] string? customerId = null,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? nextCursor = null,
        [FromQuery] string? prevCursor = null,
        CancellationToken cancellationToken = default)
    {
        var query = new ListOrdersQueryParameters(customerId, pageSize, nextCursor, prevCursor);
        var response = await _orderGatewayService.ListOrdersAsync(query, cancellationToken);
        return Ok(response);
    }

    [HttpPut("{orderCode}")]
    [ProducesResponseType(typeof(OrderItemHttpResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<OrderItemHttpResponse>> UpdateOrderAsync(
        [FromRoute] string orderCode,
        [FromBody] UpdateOrderHttpRequest? request,
        CancellationToken cancellationToken)
    {
        var response = await _orderGatewayService.UpdateOrderAsync(orderCode, request, cancellationToken);
        return Ok(response);
    }

    [HttpGet("{orderCode}/invoice")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetOrderInvoiceAsync(
        [FromRoute] string orderCode,
        [FromQuery] bool download = false,
        CancellationToken cancellationToken = default)
    {
        var invoice = await _orderGatewayService.GetOrderInvoiceAsync(orderCode, cancellationToken);
        var contentType = string.IsNullOrWhiteSpace(invoice.ContentType)
            ? DefaultInvoiceContentType
            : invoice.ContentType;
        var fileName = SanitizeFileName(invoice.FileName, orderCode);
        var dispositionType = download ? "attachment" : "inline";

        Response.Headers.CacheControl = "private, no-store";
        Response.Headers.ContentDisposition = $"{dispositionType}; filename=\"{fileName}\"";

        return File(invoice.Content, contentType);
    }

    private static string SanitizeFileName(string? rawFileName, string orderCode)
    {
        var fileName = Path.GetFileName(rawFileName?.Trim() ?? string.Empty);
        if (!string.IsNullOrWhiteSpace(fileName))
        {
            fileName = fileName
                .Replace("\"", string.Empty, StringComparison.Ordinal)
                .Replace(";", string.Empty, StringComparison.Ordinal)
                .Replace("\r", string.Empty, StringComparison.Ordinal)
                .Replace("\n", string.Empty, StringComparison.Ordinal);
        }

        if (!string.IsNullOrWhiteSpace(fileName))
        {
            return fileName;
        }

        var safeOrderCode = Path.GetFileName(orderCode.Trim());
        return string.IsNullOrWhiteSpace(safeOrderCode) ? "invoice.pdf" : $"invoice-{safeOrderCode}.pdf";
    }
}
