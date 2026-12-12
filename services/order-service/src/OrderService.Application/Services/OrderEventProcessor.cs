using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OrderService.Application.Abstractions;
using OrderService.Application.Dtos;
using OrderService.Application.Events;
using OrderService.Application.Logging;
using OrderService.Application.Options;
using OrderService.Domain.Common;
using OrderService.Domain.Entities;
using OrderService.Domain.Enums;
using OrderService.Domain.Repositories;

namespace OrderService.Application.Services;

// Pattern: Idempotent Consumer — confirms PENDING orders, generates versioned PDF invoices, and dispatches webhooks idempotently.
public sealed class OrderEventProcessor
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IOrderRepository _orderRepository;
    private readonly IWebhookDispatcher _webhookDispatcher;
    private readonly IInvoicePdfGenerator _invoicePdfGenerator;
    private readonly IInvoiceStorageService _invoiceStorageService;
    private readonly KafkaOptions _kafkaOptions;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<OrderEventProcessor> _logger;

    public OrderEventProcessor(
        IOrderRepository orderRepository,
        IWebhookDispatcher webhookDispatcher,
        IInvoicePdfGenerator invoicePdfGenerator,
        IInvoiceStorageService invoiceStorageService,
        IOptions<KafkaOptions> kafkaOptions,
        TimeProvider timeProvider,
        ILogger<OrderEventProcessor> logger)
    {
        ArgumentNullException.ThrowIfNull(orderRepository);
        ArgumentNullException.ThrowIfNull(webhookDispatcher);
        ArgumentNullException.ThrowIfNull(invoicePdfGenerator);
        ArgumentNullException.ThrowIfNull(invoiceStorageService);
        ArgumentNullException.ThrowIfNull(kafkaOptions);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _orderRepository = orderRepository;
        _webhookDispatcher = webhookDispatcher;
        _invoicePdfGenerator = invoicePdfGenerator;
        _invoiceStorageService = invoiceStorageService;
        _kafkaOptions = kafkaOptions.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public Task<bool> ProcessMessageAsync(string messageKey, string payloadJson, CancellationToken ct = default)
    {
        return ProcessMessageAsync(string.Empty, messageKey, payloadJson, ct);
    }

    public async Task<bool> ProcessMessageAsync(
        string topic,
        string messageKey,
        string payloadJson,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(payloadJson))
        {
            _logger.LogMalformedOrderEvent(messageKey ?? string.Empty);
            return false;
        }

        if (IsOrderUpdatedTopic(topic) || (string.IsNullOrWhiteSpace(topic) && LooksLikeOrderUpdatedPayload(payloadJson)))
        {
            return await ProcessOrderUpdatedAsync(messageKey, payloadJson, ct);
        }

        return await ProcessOrderCreatedAsync(messageKey, payloadJson, ct);
    }

    private async Task<bool> ProcessOrderCreatedAsync(string messageKey, string payloadJson, CancellationToken ct)
    {
        OrderCreatedIntegrationEvent? orderEvent;
        try
        {
            orderEvent = JsonSerializer.Deserialize<OrderCreatedIntegrationEvent>(payloadJson, SerializerOptions);
        }
        catch (JsonException ex)
        {
            _logger.LogMalformedOrderEvent(messageKey ?? string.Empty, ex);
            return false;
        }

        if (orderEvent is null || orderEvent.OrderId == 0 || string.IsNullOrWhiteSpace(orderEvent.OrderCode))
        {
            _logger.LogMalformedOrderEvent(messageKey ?? string.Empty);
            return false;
        }

        var boundedWorkMs = Math.Min(orderEvent.SimulateWorkMs, Order.MaxSimulateWorkMs);
        if (boundedWorkMs > 0)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(boundedWorkMs), ct);
        }

        var expectedVersion = orderEvent.ExpectedRowVersion == 0 ? 1UL : orderEvent.ExpectedRowVersion;
        var confirmed = await _orderRepository.TryConfirmOrderAsync(orderEvent.OrderId, expectedVersion, ct);
        if (!confirmed)
        {
            _logger.LogOrderEventSkippedDuplicate(orderEvent.OrderCode, orderEvent.OrderId);
            return false;
        }

        _logger.LogOrderConfirmed(orderEvent.OrderCode, orderEvent.OrderId);

        await GenerateAndAttachInvoiceAsync(
            orderEvent.OrderId,
            orderEvent.OrderCode,
            orderEvent.CustomerId,
            orderEvent.Sku,
            orderEvent.Quantity,
            orderEvent.UnitPrice,
            OrderStatus.Confirmed,
            targetVersion: 1,
            checkExistingVersion: true,
            ct);

        if (string.IsNullOrWhiteSpace(orderEvent.CallbackUrl))
        {
            _logger.LogWebhookSkippedEmptyUrl(orderEvent.OrderCode);
            return true;
        }

        var callbackRequest = new WebhookCallbackRequest(
            orderEvent.OrderCode,
            "CONFIRMED",
            orderEvent.CallbackUrl,
            orderEvent.EventId.ToString("D"),
            _timeProvider.GetUtcNow().ToUnixTimeMilliseconds());

        var dispatchResult = await _webhookDispatcher.SendOrderCallbackAsync(callbackRequest, ct);
        if (dispatchResult.Delivered)
        {
            _logger.LogWebhookDelivered(orderEvent.OrderCode, dispatchResult.HttpStatusCode, dispatchResult.Attempts);
        }
        else
        {
            _logger.LogWebhookDeliveryFailed(
                orderEvent.OrderCode,
                dispatchResult.HttpStatusCode,
                dispatchResult.Attempts,
                dispatchResult.ErrorMessage);
        }

        return true;
    }

    private async Task<bool> ProcessOrderUpdatedAsync(string messageKey, string payloadJson, CancellationToken ct)
    {
        OrderUpdatedIntegrationEvent? updatedEvent;
        try
        {
            updatedEvent = JsonSerializer.Deserialize<OrderUpdatedIntegrationEvent>(payloadJson, SerializerOptions);
        }
        catch (JsonException ex)
        {
            _logger.LogMalformedOrderEvent(messageKey ?? string.Empty, ex);
            return false;
        }

        if (updatedEvent is null || updatedEvent.OrderId == 0 || string.IsNullOrWhiteSpace(updatedEvent.OrderCode))
        {
            _logger.LogMalformedOrderEvent(messageKey ?? string.Empty);
            return false;
        }

        if (!_invoiceStorageService.IsEnabled)
        {
            _logger.LogInvoiceSkippedDisabled(updatedEvent.OrderCode);
            return true;
        }

        var existingOrder = await _orderRepository.GetByOrderCodeAsync(updatedEvent.OrderCode, ct);
        if (existingOrder is null)
        {
            _logger.LogMalformedOrderEvent(messageKey ?? updatedEvent.OrderCode);
            return false;
        }

        var targetVersion = updatedEvent.TargetInvoiceVersion > 0
            ? updatedEvent.TargetInvoiceVersion
            : existingOrder.InvoiceVersion + 1;

        if (existingOrder.InvoiceVersion >= targetVersion)
        {
            _logger.LogInvoiceSkippedDuplicateVersion(updatedEvent.OrderCode, targetVersion);
            return false;
        }

        return await GenerateAndAttachInvoiceAsync(
            updatedEvent.OrderId,
            updatedEvent.OrderCode,
            updatedEvent.CustomerId,
            updatedEvent.Sku,
            updatedEvent.Quantity,
            updatedEvent.UnitPrice,
            updatedEvent.Status,
            targetVersion,
            checkExistingVersion: false,
            ct);
    }

    private async Task<bool> GenerateAndAttachInvoiceAsync(
        ulong orderId,
        string orderCode,
        string customerId,
        string sku,
        uint quantity,
        decimal unitPrice,
        OrderStatus status,
        int targetVersion,
        bool checkExistingVersion,
        CancellationToken ct)
    {
        if (!_invoiceStorageService.IsEnabled)
        {
            _logger.LogInvoiceSkippedDisabled(orderCode);
            return true;
        }

        if (checkExistingVersion)
        {
            var existingOrder = await _orderRepository.GetByOrderCodeAsync(orderCode, ct);
            if (existingOrder is not null && existingOrder.InvoiceVersion >= targetVersion)
            {
                _logger.LogInvoiceSkippedDuplicateVersion(orderCode, targetVersion);
                return false;
            }
        }

        var generatedAtUtc = TimestampPrecision.ToUtcMicroseconds(_timeProvider.GetUtcNow().UtcDateTime);
        var documentData = new InvoiceDocumentData(
            orderCode,
            customerId,
            sku,
            quantity,
            unitPrice,
            quantity * unitPrice,
            status,
            targetVersion,
            generatedAtUtc);

        var pdfBytes = _invoicePdfGenerator.Generate(documentData);
        var uploadResult = await _invoiceStorageService.UploadInvoiceAsync(
            new InvoiceUploadRequest(orderCode, customerId, targetVersion, generatedAtUtc, pdfBytes),
            ct);

        if (!uploadResult.Uploaded || string.IsNullOrWhiteSpace(uploadResult.BlobName))
        {
            _logger.LogInvoiceSkippedDisabled(orderCode);
            return true;
        }

        var attached = await _orderRepository.TryAttachInvoiceAsync(
            orderId,
            uploadResult.BlobName,
            targetVersion,
            generatedAtUtc,
            ct);

        if (!attached)
        {
            _logger.LogInvoiceSkippedDuplicateVersion(orderCode, targetVersion);
            return false;
        }

        _logger.LogInvoiceUploaded(orderCode, targetVersion, uploadResult.BlobName);
        return true;
    }

    private bool IsOrderUpdatedTopic(string topic)
    {
        if (string.IsNullOrWhiteSpace(topic))
        {
            return false;
        }

        return string.Equals(topic, _kafkaOptions.OrderUpdatedTopic, StringComparison.OrdinalIgnoreCase)
            || string.Equals(topic, OrderEventConstants.OrderUpdatedEventType, StringComparison.OrdinalIgnoreCase);
    }

    private static bool LooksLikeOrderUpdatedPayload(string payloadJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(payloadJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            return doc.RootElement.TryGetProperty("targetInvoiceVersion", out _)
                || doc.RootElement.TryGetProperty("TargetInvoiceVersion", out _)
                || doc.RootElement.TryGetProperty("updatedAtUtc", out _)
                || doc.RootElement.TryGetProperty("UpdatedAtUtc", out _);
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
