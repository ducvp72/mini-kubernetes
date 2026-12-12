using System.Globalization;
using MiniK8s.Contracts.Order.V1;
using MiniK8s.OpenApi.Contracts.Responses;

namespace MiniK8s.OpenApi.Services;

public static class OrderMapper
{
    private const string DefaultInvoiceContentType = "application/pdf";

    public static CreateOrderRequest ToGrpcRequest(ValidatedCreateOrderInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        return new CreateOrderRequest
        {
            IdempotencyKey = input.IdempotencyKey,
            CustomerId = input.CustomerId,
            Sku = input.Sku,
            Quantity = input.Quantity,
            UnitPrice = input.UnitPrice.ToString(CultureInfo.InvariantCulture),
            CallbackUrl = input.CallbackUrl,
            SimulateWorkMs = input.SimulateWorkMs
        };
    }

    public static UpdateOrderRequest ToGrpcRequest(ValidatedUpdateOrderInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        return new UpdateOrderRequest
        {
            OrderCode = input.OrderCode,
            Sku = input.Sku,
            Quantity = input.Quantity,
            UnitPrice = input.UnitPrice.ToString(CultureInfo.InvariantCulture),
            CallbackUrl = input.CallbackUrl,
            Status = input.Status
        };
    }

    public static ListOrdersRequest ToGrpcRequest(ValidatedListOrdersQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);

        return new ListOrdersRequest
        {
            CustomerId = query.CustomerId,
            PageSize = query.PageSize,
            NextCursor = query.NextCursor,
            PrevCursor = query.PrevCursor
        };
    }

    public static CreateOrderHttpResponse ToHttpResponse(CreateOrderResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);

        return new CreateOrderHttpResponse(
            response.OrderCode,
            ToStatusString(response.Status),
            response.Deduplicated,
            FromUnixMs(response.CreatedAtUnixMs));
    }

    public static OrderItemHttpResponse ToHttpResponse(OrderItem item)
    {
        ArgumentNullException.ThrowIfNull(item);

        return new OrderItemHttpResponse(
            item.OrderCode,
            item.CustomerId,
            item.Sku,
            item.Quantity,
            ParseDecimal(item.UnitPrice),
            ParseDecimal(item.TotalAmount),
            ToStatusString(item.Status),
            string.IsNullOrWhiteSpace(item.CallbackUrl) ? null : item.CallbackUrl,
            FromUnixMs(item.CreatedAtUnixMs),
            FromUnixMs(item.UpdatedAtUnixMs),
            ToInvoiceHttpResponse(item.Invoice, item.OrderCode));
    }

    public static ListOrdersHttpResponse ToHttpResponse(ListOrdersResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);

        var items = new OrderItemHttpResponse[response.Items.Count];
        for (var i = 0; i < response.Items.Count; i++)
        {
            items[i] = ToHttpResponse(response.Items[i]);
        }

        return new ListOrdersHttpResponse(
            items,
            string.IsNullOrWhiteSpace(response.NextCursor) ? null : response.NextCursor,
            string.IsNullOrWhiteSpace(response.PrevCursor) ? null : response.PrevCursor,
            response.HasNext,
            response.HasPrev);
    }

    public static InvoiceHttpResponse? ToInvoiceHttpResponse(InvoiceInfo? invoice, string orderCode)
    {
        if (invoice is null || (string.IsNullOrWhiteSpace(invoice.BlobName) && invoice.Version == 0))
        {
            return null;
        }

        var contentType = string.IsNullOrWhiteSpace(invoice.ContentType)
            ? DefaultInvoiceContentType
            : invoice.ContentType;
        var downloadPath = string.IsNullOrWhiteSpace(invoice.DownloadPath)
            ? $"/api/v1/orders/{orderCode}/invoice"
            : invoice.DownloadPath;

        return new InvoiceHttpResponse(
            invoice.BlobName,
            invoice.Version,
            FromUnixMs(invoice.GeneratedAtUnixMs),
            contentType,
            downloadPath);
    }

    public static OrderInvoiceDownload ToHttpResponse(GetOrderInvoiceResponse response, string orderCode)
    {
        ArgumentNullException.ThrowIfNull(response);

        var contentType = string.IsNullOrWhiteSpace(response.ContentType)
            ? DefaultInvoiceContentType
            : response.ContentType;
        var fileName = string.IsNullOrWhiteSpace(response.FileName)
            ? $"invoice-{orderCode}.pdf"
            : response.FileName;

        return new OrderInvoiceDownload(
            response.Content.ToByteArray(),
            contentType,
            fileName,
            ToInvoiceHttpResponse(response.Invoice, orderCode));
    }

    public static string ToStatusString(OrderStatus status) => status switch
    {
        OrderStatus.Pending => "PENDING",
        OrderStatus.Confirmed => "CONFIRMED",
        OrderStatus.Failed => "FAILED",
        _ => "UNSPECIFIED"
    };

    private static decimal ParseDecimal(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return 0m;
        }

        return decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : 0m;
    }

    private static DateTime FromUnixMs(long unixMs) =>
        DateTimeOffset.FromUnixTimeMilliseconds(unixMs).UtcDateTime;
}
