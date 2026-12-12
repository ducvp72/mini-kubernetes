using Grpc.Core;

namespace MiniK8s.OpenApi.Logging;

public static partial class OpenApiLogMessages
{
    [LoggerMessage(
        EventId = 1001,
        Level = LogLevel.Information,
        Message = "Accepting order creation request for customer {CustomerId} and SKU {Sku} (qty={Quantity})")]
    public static partial void LogOrderCreateRequested(
        this ILogger logger,
        string customerId,
        string sku,
        int quantity);

    [LoggerMessage(
        EventId = 1002,
        Level = LogLevel.Information,
        Message = "Order {OrderCode} accepted with status {Status} (deduplicated={Deduplicated})")]
    public static partial void LogOrderCreated(
        this ILogger logger,
        string orderCode,
        string status,
        bool deduplicated);

    [LoggerMessage(
        EventId = 1003,
        Level = LogLevel.Debug,
        Message = "Fetching order {OrderCode} via order-service gRPC")]
    public static partial void LogOrderGetRequested(
        this ILogger logger,
        string orderCode);

    [LoggerMessage(
        EventId = 1004,
        Level = LogLevel.Debug,
        Message = "Listing orders (customerId={CustomerId}, pageSize={PageSize})")]
    public static partial void LogOrderListRequested(
        this ILogger logger,
        string customerId,
        int pageSize);

    [LoggerMessage(
        EventId = 1005,
        Level = LogLevel.Information,
        Message = "Updating order {OrderCode} with SKU {Sku} (qty={Quantity}, status={Status})")]
    public static partial void LogOrderUpdateRequested(
        this ILogger logger,
        string orderCode,
        string sku,
        int quantity,
        string status);

    [LoggerMessage(
        EventId = 1006,
        Level = LogLevel.Information,
        Message = "Order {OrderCode} updated with status {Status}")]
    public static partial void LogOrderUpdated(
        this ILogger logger,
        string orderCode,
        string status);

    [LoggerMessage(
        EventId = 1007,
        Level = LogLevel.Debug,
        Message = "Fetching invoice for order {OrderCode} via order-service gRPC")]
    public static partial void LogOrderInvoiceRequested(
        this ILogger logger,
        string orderCode);

    [LoggerMessage(
        EventId = 2001,
        Level = LogLevel.Warning,
        Message = "Downstream gRPC call failed with status {GrpcStatusCode} mapped to HTTP {HttpStatusCode} (traceId={TraceId})")]
    public static partial void LogGrpcCallFailed(
        this ILogger logger,
        StatusCode grpcStatusCode,
        int httpStatusCode,
        string traceId);

    [LoggerMessage(
        EventId = 2002,
        Level = LogLevel.Warning,
        Message = "Edge rate limit exceeded for {Method} {Path}; shedding with HTTP 429 (retryAfterSeconds={RetryAfterSeconds})")]
    public static partial void LogRateLimitRejected(
        this ILogger logger,
        string method,
        string path,
        int retryAfterSeconds);

    [LoggerMessage(
        EventId = 2003,
        Level = LogLevel.Information,
        Message = "Application stopping signal received; flipping readiness probe to draining (503)")]
    public static partial void LogReadinessDraining(this ILogger logger);

    [LoggerMessage(
        EventId = 3001,
        Level = LogLevel.Error,
        Message = "Unhandled exception processing {Method} {Path} (traceId={TraceId})")]
    public static partial void LogUnhandledException(
        this ILogger logger,
        Exception exception,
        string method,
        string path,
        string traceId);

    [LoggerMessage(
        EventId = 4001,
        Level = LogLevel.Information,
        Message = "Loaded configuration for environment {EnvironmentName} from {ConfigPath}")]
    public static partial void LogConfigurationLoaded(
        this ILogger logger,
        string environmentName,
        string configPath);

    [LoggerMessage(
        EventId = 4002,
        Level = LogLevel.Critical,
        Message = "Startup aborted: invalid or missing configuration at {ConfigPath}. Errors: {ValidationErrors}")]
    public static partial void LogConfigurationLoadFailed(
        this ILogger logger,
        string configPath,
        string validationErrors);
}
