using OrderService.Domain.Enums;

namespace OrderService.Application.Abstractions;

public sealed record InvoiceDocumentData(
    string OrderCode,
    string CustomerId,
    string Sku,
    uint Quantity,
    decimal UnitPrice,
    decimal TotalAmount,
    OrderStatus Status,
    int Version,
    DateTime GeneratedAtUtc);

public interface IInvoicePdfGenerator
{
    byte[] Generate(InvoiceDocumentData data);
}
