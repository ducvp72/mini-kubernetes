using Confluent.Kafka;
using Microsoft.Extensions.Options;
using OrderService.Application.Abstractions;
using OrderService.Application.Events;
using OrderService.Application.Options;

namespace OrderService.Infrastructure.Messaging;

// Pattern: Adapter — wraps a singleton LZ4-compressed, batched Confluent.Kafka producer for Redpanda publishing.
public sealed class KafkaOrderEventPublisher : IOrderEventPublisher, IDisposable
{
    private readonly IProducer<string, string> _producer;
    private readonly string _defaultTopic;
    private readonly string _orderUpdatedTopic;
    private bool _disposed;

    public KafkaOrderEventPublisher(IOptions<KafkaOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var kafkaOptions = options.Value;
        _defaultTopic = kafkaOptions.Topic;
        _orderUpdatedTopic = kafkaOptions.OrderUpdatedTopic;

        var config = new ProducerConfig
        {
            BootstrapServers = kafkaOptions.BootstrapServers,
            CompressionType = CompressionType.Lz4,
            LingerMs = kafkaOptions.LingerMs,
            BatchSize = kafkaOptions.BatchSizeBytes,
            Acks = Acks.All,
            EnableIdempotence = true,
            MessageTimeoutMs = 10000
        };

        _producer = new ProducerBuilder<string, string>(config).Build();
    }

    public async Task PublishAsync(string eventType, string partitionKey, string payload, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(partitionKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(payload);

        var topic = ResolveTopic(eventType);
        var message = new Message<string, string>
        {
            Key = partitionKey,
            Value = payload
        };

        await _producer.ProduceAsync(topic, message, ct);
    }

    private string ResolveTopic(string eventType)
    {
        if (string.IsNullOrWhiteSpace(eventType) ||
            string.Equals(eventType, OrderEventConstants.OrderCreatedEventType, StringComparison.OrdinalIgnoreCase))
        {
            return _defaultTopic;
        }

        if (string.Equals(eventType, OrderEventConstants.OrderUpdatedEventType, StringComparison.OrdinalIgnoreCase))
        {
            return _orderUpdatedTopic;
        }

        return eventType;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            _producer.Flush(TimeSpan.FromSeconds(5));
        }
        catch (ObjectDisposedException)
        {
            // Producer already disposed during shutdown.
        }
        finally
        {
            _producer.Dispose();
        }
    }
}
