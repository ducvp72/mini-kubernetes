using OrderService.Domain.Enums;

namespace OrderService.Domain.Events;

// Pattern: Domain Event — captures immutable Order update facts for decoupled Transactional Outbox persistence.
public sealed record OrderUpdatedDomainEvent(
    Guid EventId,
    string OrderCode,
    string CustomerId,
    string Sku,
    uint Quantity,
    decimal UnitPrice,
    string? CallbackUrl,
    OrderStatus Status,
    int CurrentInvoiceVersion,
    ulong RowVersion,
    DateTime OccurredAtUtc) : IDomainEvent;
