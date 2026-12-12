using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using MiniK8s.OpenApi.Configuration;
using MiniK8s.OpenApi.Logging;

namespace MiniK8s.OpenApi.Extensions;

// Pattern: Load Shedding — enforces bounded edge rate limits returning 429 + Retry-After before downstream saturation.
public static class RateLimitingExtensions
{
    public const string ApiPolicyName = "api-edge";
    private const string GlobalPartitionKey = "open-api-edge";

    public static IServiceCollection AddApiRateLimiting(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddRateLimiter(static limiterOptions =>
        {
            limiterOptions.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            limiterOptions.AddPolicy(ApiPolicyName, static httpContext =>
            {
                var options = httpContext.RequestServices
                    .GetRequiredService<IOptions<RateLimitingOptions>>()
                    .Value;

                return RateLimitPartition.GetFixedWindowLimiter(
                    GlobalPartitionKey,
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = options.PermitLimit,
                        Window = TimeSpan.FromSeconds(options.WindowSeconds),
                        QueueLimit = options.QueueLimit,
                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                        AutoReplenishment = true
                    });
            });

            limiterOptions.OnRejected = static async (context, cancellationToken) =>
            {
                var options = context.HttpContext.RequestServices
                    .GetRequiredService<IOptions<RateLimitingOptions>>()
                    .Value;

                var retryAfterSeconds = Math.Max(1, options.WindowSeconds);
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    retryAfterSeconds = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds));
                }

                var logger = context.HttpContext.RequestServices
                    .GetRequiredService<ILoggerFactory>()
                    .CreateLogger("MiniK8s.OpenApi.RateLimiting");

                logger.LogRateLimitRejected(
                    context.HttpContext.Request.Method,
                    context.HttpContext.Request.Path.Value ?? string.Empty,
                    retryAfterSeconds);

                context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                context.HttpContext.Response.Headers.RetryAfter = retryAfterSeconds.ToString(CultureInfo.InvariantCulture);

                var problem = new ProblemDetails
                {
                    Status = StatusCodes.Status429TooManyRequests,
                    Title = "Too many requests",
                    Detail = "Edge rate limit exceeded. Retry after the indicated delay.",
                    Type = "https://tools.ietf.org/html/rfc6585#section-4",
                    Instance = context.HttpContext.Request.Path
                };
                problem.Extensions["traceId"] = context.HttpContext.TraceIdentifier;

                await context.HttpContext.Response.WriteAsJsonAsync(
                    problem,
                    options: null,
                    contentType: "application/problem+json",
                    cancellationToken: cancellationToken);
            };
        });

        return services;
    }
}
