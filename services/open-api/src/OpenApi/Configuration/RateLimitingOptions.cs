using System.ComponentModel.DataAnnotations;

namespace MiniK8s.OpenApi.Configuration;

public sealed class RateLimitingOptions
{
    public const string SectionName = "RateLimiting";

    [Range(1, 1_000_000)]
    public int PermitLimit { get; init; } = 1000;

    [Range(1, 3600)]
    public int WindowSeconds { get; init; } = 1;

    [Range(0, 100_000)]
    public int QueueLimit { get; init; }
}
