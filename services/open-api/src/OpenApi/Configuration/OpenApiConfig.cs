using System.Globalization;

namespace MiniK8s.OpenApi.Configuration;

public sealed class OpenApiConfig
{
    public ServerConfig? Server { get; set; }
    public OrderServiceConfig? OrderService { get; set; }
    public RateLimitingConfig? RateLimiting { get; set; }
    public SwaggerConfig? Swagger { get; set; }
    public LoggingConfig? Logging { get; set; }

    public IDictionary<string, string?> ToConfigurationDictionary()
    {
        var server = Server ?? new ServerConfig();
        var orderService = OrderService ?? new OrderServiceConfig();
        var rateLimiting = RateLimiting ?? new RateLimitingConfig();
        var swagger = Swagger ?? new SwaggerConfig();
        var logging = Logging ?? new LoggingConfig();

        return new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["AllowedHosts"] = string.IsNullOrWhiteSpace(server.AllowedHosts) ? "*" : server.AllowedHosts,
            ["OrderService:Address"] = orderService.Address,
            ["OrderService:TimeoutSeconds"] = orderService.TimeoutSeconds.ToString(CultureInfo.InvariantCulture),
            ["OrderService:MaxRetryAttempts"] = orderService.MaxRetryAttempts.ToString(CultureInfo.InvariantCulture),
            ["OrderService:InitialBackoffMs"] = orderService.InitialBackoffMs.ToString(CultureInfo.InvariantCulture),
            ["OrderService:MaxBackoffMs"] = orderService.MaxBackoffMs.ToString(CultureInfo.InvariantCulture),
            ["RateLimiting:PermitLimit"] = rateLimiting.PermitLimit.ToString(CultureInfo.InvariantCulture),
            ["RateLimiting:WindowSeconds"] = rateLimiting.WindowSeconds.ToString(CultureInfo.InvariantCulture),
            ["RateLimiting:QueueLimit"] = rateLimiting.QueueLimit.ToString(CultureInfo.InvariantCulture),
            ["Swagger:Enabled"] = swagger.Enabled.ToString(),
            ["Logging:LogLevel:Default"] = string.IsNullOrWhiteSpace(logging.Default) ? "Information" : logging.Default,
            ["Logging:LogLevel:Microsoft.AspNetCore"] = string.IsNullOrWhiteSpace(logging.MicrosoftAspNetCore) ? "Warning" : logging.MicrosoftAspNetCore,
            ["Logging:LogLevel:Grpc"] = string.IsNullOrWhiteSpace(logging.Grpc) ? "Warning" : logging.Grpc
        };
    }
}

public sealed class SwaggerConfig
{
    public bool Enabled { get; set; } = true;
}

public sealed class ServerConfig
{
    public int? Port { get; set; }
    public string AllowedHosts { get; set; } = "*";
}

public sealed class OrderServiceConfig
{
    public string Address { get; set; } = string.Empty;
    public int TimeoutSeconds { get; set; }
    public int MaxRetryAttempts { get; set; } = 2;
    public int InitialBackoffMs { get; set; } = 50;
    public int MaxBackoffMs { get; set; } = 500;
}

public sealed class RateLimitingConfig
{
    public int PermitLimit { get; set; }
    public int WindowSeconds { get; set; }
    public int QueueLimit { get; set; }
}

public sealed class LoggingConfig
{
    public string Default { get; set; } = "Information";
    public string MicrosoftAspNetCore { get; set; } = "Warning";
    public string Grpc { get; set; } = "Warning";
}
