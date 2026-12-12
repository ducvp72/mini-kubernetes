using System.Globalization;
using Google.Protobuf;
using Grpc.Core;
using MiniK8s.Contracts.Order.V1;
using OrderService.Application.Abstractions;
using OrderService.Application.Dtos;
using OrderService.Domain.Exceptions;
using DomainOrderStatus = OrderService.Domain.Enums.OrderStatus;
using ProtoOrderStatus = MiniK8s.Contracts.Order.V1.OrderStatus;

namespace OrderService.Grpc.Services;

public sealed class OrderGrpcService : MiniK8s.Contracts.Order.V1.OrderService.OrderServiceBase
{
    private readonly IOrderApplicationService _applicationService;

    public OrderGrpcService(IOrderApplicationService applicationService)
    {
        ArgumentNullException.ThrowIfNull(applicationService);
        _applicationService = applicationService;
    }

    public override async Task<CreateOrderResponse> CreateOrder(
        CreateOrderRequest request,
        ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);

        try
        {
            var unitPrice = ParseDecimal(request.UnitPrice, "unit_price");

            var command = new CreateOrderCommand(
                request.IdempotencyKey,
                request.CustomerId,
                request.Sku,
                request.Quantity,
                unitPrice,
                string.IsNullOrWhiteSpace(request.CallbackUrl) ? null : request.CallbackUrl,
                request.SimulateWorkMs);

            var result = await _applicationService.CreateOrderAsync(command, context.CancellationToken);

            return new CreateOrderResponse
            {
                OrderCode = result.OrderCode,
                Status = MapStatus(result.Status),
                Deduplicated = result.Deduplicated,
                CreatedAtUnixMs = ToUnixMilliseconds(result.CreatedAtUtc)
            };
        }
        catch (Exception ex) when (GrpcStatusMapper.TryMapDomainException(ex, context.CancellationToken) is { } rpcEx)
        {
            throw rpcEx;
        }
    }

    public override async Task<GetOrderResponse> GetOrder(
        GetOrderRequest request,
        ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);

        try
        {
            var order = await _applicationService.GetOrderAsync(request.OrderCode, context.CancellationToken);

            return new GetOrderResponse
            {
                Order = MapOrderItem(order)
            };
        }
        catch (Exception ex) when (GrpcStatusMapper.TryMapDomainException(ex, context.CancellationToken) is { } rpcEx)
        {
            throw rpcEx;
        }
    }

    public override async Task<ListOrdersResponse> ListOrders(
        ListOrdersRequest request,
        ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);

        try
        {
            var pageSize = request.PageSize > int.MaxValue
                ? throw new DomainValidationException("page_size exceeds maximum supported range.")
                : (int)request.PageSize;

            var query = new ListOrdersQuery(
                string.IsNullOrWhiteSpace(request.CustomerId) ? null : request.CustomerId,
                pageSize,
                string.IsNullOrWhiteSpace(request.NextCursor) ? null : request.NextCursor,
                string.IsNullOrWhiteSpace(request.PrevCursor) ? null : request.PrevCursor);

            var result = await _applicationService.ListOrdersAsync(query, context.CancellationToken);

            var response = new ListOrdersResponse
            {
                NextCursor = result.NextCursor ?? string.Empty,
                PrevCursor = result.PrevCursor ?? string.Empty,
                HasNext = result.HasNext,
                HasPrev = result.HasPrev
            };

            foreach (var item in result.Items)
            {
                response.Items.Add(MapOrderItem(item));
            }

            return response;
        }
        catch (Exception ex) when (GrpcStatusMapper.TryMapDomainException(ex, context.CancellationToken) is { } rpcEx)
        {
            throw rpcEx;
        }
    }

    public override async Task<UpdateOrderResponse> UpdateOrder(
        UpdateOrderRequest request,
        ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);

        try
        {
            var unitPrice = ParseDecimal(request.UnitPrice, "unit_price");

            var command = new UpdateOrderCommand(
                request.OrderCode,
                request.Sku,
                request.Quantity,
                unitPrice,
                string.IsNullOrWhiteSpace(request.CallbackUrl) ? null : request.CallbackUrl,
                MapStatus(request.Status));

            var updated = await _applicationService.UpdateOrderAsync(command, context.CancellationToken);

            return new UpdateOrderResponse
            {
                Order = MapOrderItem(updated)
            };
        }
        catch (Exception ex) when (GrpcStatusMapper.TryMapDomainException(ex, context.CancellationToken) is { } rpcEx)
        {
            throw rpcEx;
        }
    }

    public override async Task<GetOrderInvoiceResponse> GetOrderInvoice(
        GetOrderInvoiceRequest request,
        ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);

        try
        {
            var invoice = await _applicationService.GetOrderInvoiceAsync(request.OrderCode, context.CancellationToken);

            return new GetOrderInvoiceResponse
            {
                Content = ByteString.CopyFrom(invoice.Content),
                ContentType = invoice.ContentType,
                FileName = invoice.FileName,
                Invoice = MapInvoiceInfo(invoice.Invoice)
            };
        }
        catch (Exception ex) when (GrpcStatusMapper.TryMapDomainException(ex, context.CancellationToken) is { } rpcEx)
        {
            throw rpcEx;
        }
    }

    internal static ProtoOrderStatus MapStatus(DomainOrderStatus status) => status switch
    {
        DomainOrderStatus.Pending => ProtoOrderStatus.Pending,
        DomainOrderStatus.Confirmed => ProtoOrderStatus.Confirmed,
        DomainOrderStatus.Failed => ProtoOrderStatus.Failed,
        _ => ProtoOrderStatus.Unspecified
    };

    internal static DomainOrderStatus MapStatus(ProtoOrderStatus status) => status switch
    {
        ProtoOrderStatus.Pending => DomainOrderStatus.Pending,
        ProtoOrderStatus.Confirmed => DomainOrderStatus.Confirmed,
        ProtoOrderStatus.Failed => DomainOrderStatus.Failed,
        _ => DomainOrderStatus.Unspecified
    };

    private static OrderItem MapOrderItem(OrderItemDto dto)
    {
        var item = new OrderItem
        {
            OrderCode = dto.OrderCode,
            CustomerId = dto.CustomerId,
            Sku = dto.Sku,
            Quantity = dto.Quantity,
            UnitPrice = FormatDecimal(dto.UnitPrice),
            TotalAmount = FormatDecimal(dto.TotalAmount),
            Status = MapStatus(dto.Status),
            CallbackUrl = dto.CallbackUrl ?? string.Empty,
            CreatedAtUnixMs = ToUnixMilliseconds(dto.CreatedAtUtc),
            UpdatedAtUnixMs = ToUnixMilliseconds(dto.UpdatedAtUtc)
        };

        if (dto.Invoice is not null)
        {
            item.Invoice = MapInvoiceInfo(dto.Invoice);
        }

        return item;
    }

    private static InvoiceInfo MapInvoiceInfo(InvoiceInfoDto invoice) => new()
    {
        BlobName = invoice.BlobName,
        Version = checked((uint)invoice.Version),
        GeneratedAtUnixMs = ToUnixMilliseconds(invoice.GeneratedAtUtc),
        ContentType = invoice.ContentType,
        DownloadPath = invoice.DownloadPath
    };

    private static decimal ParseDecimal(string? rawValue, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(rawValue) ||
            !decimal.TryParse(rawValue.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed))
        {
            throw new DomainValidationException($"{fieldName} must be a valid decimal string.");
        }

        return parsed;
    }

    private static string FormatDecimal(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);

    private static long ToUnixMilliseconds(DateTime utcDateTime)
    {
        var normalized = utcDateTime.Kind == DateTimeKind.Utc
            ? utcDateTime
            : DateTime.SpecifyKind(utcDateTime, DateTimeKind.Utc);
        return new DateTimeOffset(normalized).ToUnixTimeMilliseconds();
    }
}
