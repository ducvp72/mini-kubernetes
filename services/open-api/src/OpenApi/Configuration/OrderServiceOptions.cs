using System.ComponentModel.DataAnnotations;

namespace MiniK8s.OpenApi.Configuration;

public sealed class OrderServiceOptions
{
    public const string SectionName = "OrderService";

    [Required]
    [Url]
    public string Address { get; init; } = "http://localhost:5001";

    [Range(1, 60)]
    public int TimeoutSeconds { get; init; } = 5;

    [Range(0, 5)]
    public int MaxRetryAttempts { get; init; } = 2;

    [Range(10, 5000)]
    public int InitialBackoffMs { get; init; } = 50;

    [Range(50, 10000)]
    public int MaxBackoffMs { get; init; } = 500;
}
