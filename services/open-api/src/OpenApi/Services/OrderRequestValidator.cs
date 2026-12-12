using MiniK8s.OpenApi.Contracts.Requests;
using MiniK8s.OpenApi.Exceptions;

namespace MiniK8s.OpenApi.Services;

public sealed record ValidatedCreateOrderInput(
    string IdempotencyKey,
    string CustomerId,
    string Sku,
    uint Quantity,
    decimal UnitPrice,
    string CallbackUrl,
    uint SimulateWorkMs);

public sealed record ValidatedListOrdersQuery(
    string CustomerId,
    uint PageSize,
    string NextCursor,
    string PrevCursor);

public static class OrderRequestValidator
{
    public const int MaxIdempotencyKeyLength = 128;
    public const int MaxCustomerIdLength = 64;
    public const int MaxSkuLength = 64;
    public const int MaxOrderCodeLength = 64;
    public const int MaxCallbackUrlLength = 512;
    public const int MaxCursorLength = 512;
    public const int MaxSimulateWorkMs = 5000;
    public const int MinPageSize = 1;
    public const int MaxPageSize = 100;

    public static ValidatedCreateOrderInput ValidateCreateOrder(
        CreateOrderHttpRequest? request,
        string? idempotencyKeyHeader)
    {
        if (request is null)
        {
            throw new RequestValidationException(
                "Order request payload is invalid.",
                new Dictionary<string, string[]>(StringComparer.Ordinal)
                {
                    ["body"] = ["Request body is required."]
                });
        }

        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

        var resolvedIdempotencyKey = !string.IsNullOrWhiteSpace(idempotencyKeyHeader)
            ? idempotencyKeyHeader.Trim()
            : request.IdempotencyKey?.Trim();

        if (string.IsNullOrWhiteSpace(resolvedIdempotencyKey))
        {
            errors["idempotencyKey"] = ["Idempotency-Key header or idempotencyKey field is required."];
        }
        else if (resolvedIdempotencyKey.Length > MaxIdempotencyKeyLength)
        {
            errors["idempotencyKey"] = [$"idempotencyKey must be at most {MaxIdempotencyKeyLength} characters."];
        }

        var customerId = request.CustomerId?.Trim();
        if (string.IsNullOrWhiteSpace(customerId))
        {
            errors["customerId"] = ["customerId is required."];
        }
        else if (customerId.Length > MaxCustomerIdLength)
        {
            errors["customerId"] = [$"customerId must be at most {MaxCustomerIdLength} characters."];
        }

        var sku = request.Sku?.Trim();
        if (string.IsNullOrWhiteSpace(sku))
        {
            errors["sku"] = ["sku is required."];
        }
        else if (sku.Length > MaxSkuLength)
        {
            errors["sku"] = [$"sku must be at most {MaxSkuLength} characters."];
        }

        if (request.Quantity <= 0)
        {
            errors["quantity"] = ["quantity must be greater than 0."];
        }

        if (request.UnitPrice < 0m)
        {
            errors["unitPrice"] = ["unitPrice must be greater than or equal to 0."];
        }

        if (request.SimulateWorkMs < 0 || request.SimulateWorkMs > MaxSimulateWorkMs)
        {
            errors["simulateWorkMs"] = [$"simulateWorkMs must be between 0 and {MaxSimulateWorkMs}."];
        }

        var callbackUrl = string.Empty;
        if (!string.IsNullOrWhiteSpace(request.CallbackUrl))
        {
            callbackUrl = request.CallbackUrl.Trim();
            if (callbackUrl.Length > MaxCallbackUrlLength)
            {
                errors["callbackUrl"] = [$"callbackUrl must be at most {MaxCallbackUrlLength} characters."];
            }
            else if (!Uri.TryCreate(callbackUrl, UriKind.Absolute, out var parsedUri)
                || (parsedUri.Scheme != Uri.UriSchemeHttp && parsedUri.Scheme != Uri.UriSchemeHttps))
            {
                errors["callbackUrl"] = ["callbackUrl must be a valid absolute http:// or https:// URI."];
            }
        }

        if (errors.Count > 0)
        {
            throw new RequestValidationException("One or more order fields failed validation.", errors);
        }

        return new ValidatedCreateOrderInput(
            resolvedIdempotencyKey!,
            customerId!,
            sku!,
            (uint)request.Quantity,
            request.UnitPrice,
            callbackUrl,
            (uint)request.SimulateWorkMs);
    }

    public static string ValidateOrderCode(string? orderCode)
    {
        var trimmed = orderCode?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            throw new RequestValidationException(
                "Order code is invalid.",
                new Dictionary<string, string[]>(StringComparer.Ordinal)
                {
                    ["orderCode"] = ["orderCode is required."]
                });
        }

        if (trimmed.Length > MaxOrderCodeLength)
        {
            throw new RequestValidationException(
                "Order code is invalid.",
                new Dictionary<string, string[]>(StringComparer.Ordinal)
                {
                    ["orderCode"] = [$"orderCode must be at most {MaxOrderCodeLength} characters."]
                });
        }

        return trimmed;
    }

    public static ValidatedListOrdersQuery ValidateListOrders(ListOrdersQueryParameters? query)
    {
        ArgumentNullException.ThrowIfNull(query);

        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

        if (query.PageSize < MinPageSize || query.PageSize > MaxPageSize)
        {
            errors["pageSize"] = [$"pageSize must be between {MinPageSize} and {MaxPageSize}."];
        }

        var customerId = query.CustomerId?.Trim() ?? string.Empty;
        if (customerId.Length > MaxCustomerIdLength)
        {
            errors["customerId"] = [$"customerId must be at most {MaxCustomerIdLength} characters."];
        }

        var nextCursor = query.NextCursor?.Trim() ?? string.Empty;
        var prevCursor = query.PrevCursor?.Trim() ?? string.Empty;

        if (nextCursor.Length > 0 && prevCursor.Length > 0)
        {
            errors["cursor"] = ["nextCursor and prevCursor are mutually exclusive."];
        }

        if (nextCursor.Length > MaxCursorLength)
        {
            errors["nextCursor"] = [$"nextCursor must be at most {MaxCursorLength} characters."];
        }

        if (prevCursor.Length > MaxCursorLength)
        {
            errors["prevCursor"] = [$"prevCursor must be at most {MaxCursorLength} characters."];
        }

        if (errors.Count > 0)
        {
            throw new RequestValidationException("One or more query parameters failed validation.", errors);
        }

        return new ValidatedListOrdersQuery(
            customerId,
            (uint)query.PageSize,
            nextCursor,
            prevCursor);
    }
}
